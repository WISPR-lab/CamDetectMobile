using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomCaptureStartBarrierTests
    {
        [Test] public void DeferredNativeStartCannotBeOvertakenByPauseCleanupOrCancellation()
        {
            var barrier = new MultiRoomCaptureStartBarrier(); var wire = new List<string>();
            barrier.BeforeNativeStart("start-1");
            Action ordinaryRequest = () => wire.Add("start");
            barrier.AfterStartTransmission(() => wire.Add("stop"));
            // Cancelling the ordinary coroutine or reaching a local timeout is not native-send evidence.
            barrier.WireResponse("start-1", "sniffer.start", false);
            Assert.IsEmpty(wire); Assert.IsTrue(barrier.WaitingForNativeStart);
            ordinaryRequest(); barrier.NativeFrameCompleted("id=start-1 op=sniffer.start jsonBytes=120 binaryBytes=0");
            CollectionAssert.AreEqual(new[] { "start", "stop" }, wire);
        }

        [Test] public void LateFlushStillDispatchesEmergencyStopAfterEngineDeadline()
        {
            var barrier = new MultiRoomCaptureStartBarrier(); int stops = 0; bool engineTimedOut = false;
            barrier.BeforeNativeStart("start-1");
            barrier.AfterStartTransmission(() => { Assert.IsTrue(engineTimedOut); stops++; });
            engineTimedOut = true;
            barrier.NativeFrameCompleted("id=start-1 op=sniffer.start jsonBytes=120 binaryBytes=0");
            barrier.NativeFrameCompleted("id=start-1 op=sniffer.start jsonBytes=120 binaryBytes=0");
            Assert.AreEqual(1, stops);
        }

        [Test] public void UnrelatedFramesAndLocalTimeoutCannotReleaseStartBarrier()
        {
            var barrier = new MultiRoomCaptureStartBarrier(); int stops = 0;
            barrier.BeforeNativeStart("start-1"); barrier.AfterStartTransmission(() => stops++);
            barrier.NativeFrameCompleted("id=other op=sniffer.start");
            barrier.NativeFrameCompleted("id=start-1 op=sniffer.status");
            barrier.WireResponse("start-1", "sniffer.start", false);
            barrier.WireResponse("other", "sniffer.start", true);
            Assert.AreEqual(0, stops); Assert.IsTrue(barrier.WaitingForNativeStart);
        }

        [Test] public void NativeSendErrorOrMatchingWireResponseReleasesCleanupOnce()
        {
            foreach (bool nativeError in new[] { true, false })
            {
                var barrier = new MultiRoomCaptureStartBarrier(); int stops = 0;
                barrier.BeforeNativeStart("start-1"); barrier.AfterStartTransmission(() => stops++);
                if (nativeError) barrier.NativeFrameCompleted("id=start-1 op=sniffer.start error=write_failed");
                else barrier.WireResponse("start-1", "sniffer.start", true);
                barrier.WireResponse("start-1", "sniffer.start", true);
                Assert.AreEqual(1, stops); Assert.IsFalse(barrier.WaitingForNativeStart);
            }
        }

        [Test] public void HealthyActiveCaptureCleanupRemainsImmediate()
        {
            var barrier = new MultiRoomCaptureStartBarrier(); int stops = 0;
            barrier.AfterStartTransmission(() => stops++);
            Assert.AreEqual(1, stops);
        }

        [Test] public void NativeQueueRejectionCannotLeaveCleanupBlocked()
        {
            var barrier = new MultiRoomCaptureStartBarrier(); int stops = 0;
            barrier.BeforeNativeStart("start-1"); barrier.AfterStartTransmission(() => stops++);
            barrier.NativeRequestNotQueued("start-1"); Assert.AreEqual(1, stops);
        }

        [Test] public void ActualAdapterFlushErrorAndLateResponseReachIndependentBarrier()
        {
            var type = Type.GetType("BluetoothMonitorServerClient, Assembly-CSharp", true);
            var go = new GameObject("Capture barrier adapter test"); go.SetActive(false);
            try
            {
                var adapter = go.AddComponent(type);
                var field = type.GetField("captureStartBarrier", BindingFlags.Instance | BindingFlags.NonPublic);
                var barrier = (MultiRoomCaptureStartBarrier)field.GetValue(adapter); int stops = 0;
                foreach (string callback in new[] { "HandleFrameSent", "HandleFrameSendError", "HandleCaptureWireMessage" })
                {
                    barrier.BeforeNativeStart("start-1"); barrier.AfterStartTransmission(() => stops++);
                    string message = callback == "HandleCaptureWireMessage"
                        ? "{\"id\":\"start-1\",\"op\":\"sniffer.start\",\"ok\":true,\"status\":200,\"body\":{}}"
                        : "id=start-1 op=sniffer.start";
                    if (callback == "HandleFrameSendError")
                        LogAssert.Expect(LogType.Error, "[BluetoothMonitorServerClient] FRAME SEND ERROR: " + message);
                    type.GetMethod(callback, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(adapter, new object[] { message });
                    Assert.IsFalse(barrier.WaitingForNativeStart);
                }
                Assert.AreEqual(3, stops);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test] public void ActualAdapterOrdinaryDiagnosticsMaskColonAndBluezAddresses()
        {
            var type = Type.GetType("BluetoothMonitorServerClient, Assembly-CSharp", true);
            var go = new GameObject("Capture privacy adapter test"); go.SetActive(false);
            try
            {
                var adapter = go.AddComponent(type);
                string raw = "connect failed AA:BB:CC:DD:EE:FF /org/bluez/hci0/dev_AA_BB_CC_DD_EE_FF";
                string masked = "connect failed **:**:**:**:EE:FF /org/bluez/hci0/dev_**_**_**_**_EE_FF";
                LogAssert.Expect(LogType.Log, "[BluetoothMonitorServerClient] " + masked);
                type.GetMethod("ReportStatus", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(adapter, new object[] { raw });
                LogAssert.Expect(LogType.Error, "[BluetoothMonitorServerClient] " + masked);
                type.GetMethod("ReportError", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(adapter, new object[] { raw });
                Assert.AreEqual(masked, type.GetProperty("LastError").GetValue(adapter));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test] public void ActualAdapterDefersCleanupNativeQueueUntilStartFlush()
        {
            var type = Type.GetType("BluetoothMonitorServerClient, Assembly-CSharp", true);
            var go = new GameObject("Capture cleanup dispatch test"); go.SetActive(false);
            try
            {
                var adapter = go.AddComponent(type);
                var barrier = (MultiRoomCaptureStartBarrier)type.GetField("captureStartBarrier", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(adapter);
                barrier.BeforeNativeStart("start-1");
                var stop = CaptureWireRequest.Control("sniffer.stop", 1000000);
                type.GetMethod("SendCaptureCleanupRequest").Invoke(adapter, new object[] { stop, (Action<string>)(_ => { }) });
                var client = type.GetField("client", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(adapter);
                var clientType = client.GetType();
                // Only the hardware boundary is substituted by the existing Editor RFCOMM client.
                clientType.GetField("mockConnected", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(client, true);
                var pending = (System.Collections.IDictionary)clientType.GetField("pendingRequests", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(client);
                Assert.AreEqual(0, pending.Count, "Stop must not be queued before the delayed start reaches the wire.");
                type.GetMethod("HandleFrameSent", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(adapter,
                    new object[] { "id=start-1 op=sniffer.start jsonBytes=120 binaryBytes=0" });
                Assert.IsTrue(pending.Contains(stop.Id), "Verified start flush must release the actual adapter cleanup send.");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }
    }
}
