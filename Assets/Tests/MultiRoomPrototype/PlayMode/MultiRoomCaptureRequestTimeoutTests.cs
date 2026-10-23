using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomCaptureRequestTimeoutTests
    {
        // Exercise the real adapter and RFCOMM pending-request deadline. Only
        // hardware delivery is controlled; inactive objects prevent mock Update
        // from racing the explicitly delivered native callback.
        private sealed class Adapter : IDisposable
        {
            private readonly GameObject root = new("Checkpoint timeout adapter");
            private readonly object adapter, client;
            private readonly Type adapterType, clientType;
            public readonly IDictionary Pending;
            public Adapter()
            {
                root.SetActive(false);
                adapterType = Type.GetType("BluetoothMonitorServerClient, Assembly-CSharp", true);
                adapter = root.AddComponent(adapterType);
                adapterType.GetMethod("EnsureClient", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(adapter, null);
                client = adapterType.GetField("client", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(adapter);
                clientType = client.GetType();
                clientType.GetField("mockConnected", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(client, true);
                Pending = (IDictionary)clientType.GetField("pendingRequests", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(client);
            }
            public IEnumerator Begin(CaptureWireRequest request, Action<string> completed, Action<CaptureTransportFailure> failed)
            {
                var outer = (IEnumerator)adapterType.GetMethod("SendCaptureValidationRequest").Invoke(adapter,
                    new object[] { request, completed, null, failed });
                Assert.IsTrue(outer.MoveNext());
                var inner = (IEnumerator)outer.Current;
                Assert.IsTrue(inner.MoveNext());
                Assert.IsTrue(Pending.Contains(request.Id));
                return inner;
            }
            public float Deadline(string id) => (float)Pending[id].GetType().GetField("Deadline").GetValue(Pending[id]);
            public void Expire(string id)
            {
                Pending[id].GetType().GetField("Deadline").SetValue(Pending[id], Time.realtimeSinceStartup - 1f);
                clientType.GetMethod("CheckRequestTimeouts", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(client, null);
            }
            public void Reply(CaptureWireRequest request, string raw)
            {
                object pending = Pending[request.Id];
                var callback = (Delegate)pending.GetType().GetField("Callback").GetValue(pending);
                Type responseType = callback.GetType().GenericTypeArguments[0];
                object response = Activator.CreateInstance(responseType);
                responseType.GetField("Id").SetValue(response, request.Id);
                responseType.GetField("Operation").SetValue(response, request.Operation);
                responseType.GetField("RawJson").SetValue(response, raw);
                callback.DynamicInvoke(response);
            }
            public void Dispose() => UnityEngine.Object.DestroyImmediate(root);
        }

        [TestCase("multiroom.session.checkpoint", 120f)]
        [TestCase("sniffer.preserve_capture", 120f)]
        [TestCase("sniffer.status", 10f)]
        [TestCase("multiroom.session.upload_action", 10f)]
        [TestCase("multiroom.session.append_events", 10f)]
        public void ActualAdapterUsesBoundedCheckpointBudgetAndKeepsControlRequestBudget(string operation, float seconds)
        {
            using var adapter = new Adapter();
            var request = CaptureWireRequest.Control(operation, 1000000);
            float before = Time.realtimeSinceStartup;
            adapter.Begin(request, _ => Assert.Fail("No wire reply was delivered."), _ => Assert.Fail("Not timed out."));
            Assert.That(adapter.Deadline(request.Id), Is.InRange(before + seconds, Time.realtimeSinceStartup + seconds));
        }

        [Test] public void ActualAdapterUsesRemainingNegotiatedHealthBudgetWithoutExtendingOtherOperations()
        {
            using var adapter = new Adapter();
            var request = (CaptureWireRequest)typeof(CaptureWireRequest).GetMethod("HealthStatus", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { 1000000L, 113.25f });
            float before = Time.realtimeSinceStartup;
            adapter.Begin(request, _ => Assert.Fail("No wire reply was delivered."), _ => Assert.Fail("Not timed out."));
            Assert.That(adapter.Deadline(request.Id), Is.InRange(before + 113.25f, Time.realtimeSinceStartup + 113.25f));
            Assert.AreEqual(113.25, request.WatchdogTimeoutSeconds);
            Assert.AreEqual(10, CaptureWireRequest.Control("sniffer.stop", 1000000).TimeoutSeconds);
        }

        [Test] public void ActualNativeTimeoutReportsTypedFailureWithoutPassingEmptyJsonToServerParser()
        {
            using var adapter = new Adapter();
            var request = CaptureWireRequest.Control("multiroom.session.checkpoint", 1000000);
            int replies = 0; CaptureTransportFailure? failure = null;
            var coroutine = adapter.Begin(request, _ => replies++, value => failure = value);
            adapter.Expire(request.Id);
            Assert.IsFalse(coroutine.MoveNext());
            Assert.AreEqual(CaptureTransportFailure.Timeout, failure);
            Assert.AreEqual(0, replies);
            Assert.IsFalse(adapter.Pending.Contains(request.Id));
        }

        [TestCase("{malformed-server-json")]
        [TestCase("{\"id\":\"wrong-request\",\"ok\":true}")]
        public void ActualAdapterLeavesNonemptyWireReplyForStrictProtocolValidation(string raw)
        {
            using var adapter = new Adapter();
            var request = CaptureWireRequest.Control("multiroom.session.checkpoint", 1000000);
            string reply = null; CaptureTransportFailure? failure = null;
            var coroutine = adapter.Begin(request, value => reply = value, value => failure = value);
            adapter.Reply(request, raw);
            Assert.IsFalse(coroutine.MoveNext());
            Assert.AreEqual(raw, reply); Assert.IsNull(failure);
        }
    }
}
