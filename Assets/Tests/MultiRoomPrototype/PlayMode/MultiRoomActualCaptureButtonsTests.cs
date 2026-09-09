using System;
using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualProductionButtonsTests
    {
        private CaptureFakeTransport captureWire;
        private CaptureMemoryOutbox captureDisk;
        private IEnumerator PrepareCapture()
        {
            transport.AdvertiseCapture = true;
            captureWire = new() { Utc = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }; captureDisk = new();
            var captureProvider = service.gameObject.AddComponent(service.GetType().Assembly.GetType("MultiRoomProductionSessionService")) as MonoBehaviour;
            Invoke(captureProvider, "ConfigureHardwareForTests", captureWire, captureDisk,
                (Func<double>)(() => Time.realtimeSinceStartupAsDouble), (Func<long>)(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            coordinator.ConfigureCaptureValidation(captureProvider);
            coordinator.AuditRuntimeDependencies();
            yield return ReachConnection(); yield return PassPreflight();
            presenter.State.Areas.Clear();
            presenter.State.Areas.Add(new PrototypeArea("space1", "First", false, true));
            presenter.State.Areas.Add(new PrototypeArea("space2", "Second", false, true));
            presenter.State.Areas.Add(new PrototypeArea("hall", "Hall", true));
            coordinator.Nfc.Registry.Synchronize(presenter.State.Areas.Select(a => a.Id));
            coordinator.Nfc.Registry.Assign("space1", "040001"); coordinator.Nfc.Registry.Assign("space2", "040002"); coordinator.Nfc.Registry.Assign("hall", "040003");
            presenter.State.TryBuildGroups(out _);
            coordinator.NavigateTo(PrototypeScreen.Readiness); coordinator.RefreshPresentation();
            yield return null; yield return null;
            Assert.AreEqual("Start capture session", presenter.Footer.PrimaryLabel.text);
            Assert.IsTrue(coordinator.CanStartCapture);
        }
        private IEnumerator AwaitCapture(CapturePhase phase)
        {
            double until = Time.realtimeSinceStartupAsDouble + (phase == CapturePhase.Completed ? 15 : 3);
            while (coordinator.CaptureSession.Phase != phase && Time.realtimeSinceStartupAsDouble < until) yield return null;
            Assert.AreEqual(phase, coordinator.CaptureSession.Phase, coordinator.CaptureSession.ErrorCode);
            yield return null;
        }
        private void CaptureScan(string uid) => Invoke(bridge, "OnNativeTagScanned",
            "{\"uidHex\":\"" + uid + "\",\"readerOperationId\":\"" + native.Operation + "\",\"callbackSource\":\"android_reader_mode\",\"hasNdef\":false}");
        private IEnumerator OpenCaptureAction()
        {
            coordinator.NavigateTo(PrototypeScreen.ActionReady); yield return null; AcknowledgeNative(); yield return null;
            Assert.IsTrue(coordinator.Nfc.ReaderEnabled);
            Assert.IsFalse(presenter.Footer.PrimaryButton.gameObject.activeInHierarchy, "NFC scans own action start/end.");
        }
        [UnityTest] public IEnumerator CaptureReadinessButtonCallsProductionOnceAndWaitsForBothAcks()
        {
            yield return PrepareCapture();
            captureWire.HoldOperation = "multiroom.session.create"; Click(presenter.Footer.PrimaryButton);
            yield return AwaitCapture(CapturePhase.CreatingSession);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            Assert.AreEqual(1, captureWire.Requests.Count(r => r.Operation == "multiroom.session.create"));
            captureWire.HoldOperation = "sniffer.start"; captureWire.Release(); yield return AwaitCapture(CapturePhase.StartingCapture);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            captureWire.Release(); yield return AwaitCapture(CapturePhase.Active);
            Assert.AreEqual(PrototypeScreen.Baseline, presenter.State.Screen);
            Assert.AreEqual(1, captureWire.Requests.Count(r => r.Operation == "sniffer.start"));
            coordinator.StopPreviewSession(); yield return AwaitCapture(CapturePhase.Completed);
            Assert.AreEqual("stopped", (string)captureWire.Terminal["outcome"]);
        }
        [UnityTest] public IEnumerator CaptureRealNfcBridgeEntryExitWrongUnknownTransitAndMistakePreserveSchedule()
        {
            yield return PrepareCapture(); Click(presenter.Footer.PrimaryButton); yield return AwaitCapture(CapturePhase.Active);
            yield return OpenCaptureAction(); CaptureScan("040001"); yield return null;
            Assert.AreEqual(PrototypeScreen.ActionActive, presenter.State.Screen); CollectionAssert.AreEqual(new[] { 1, 0 }, coordinator.Vectors.Vector);
            CaptureScan("040002"); yield return null; Assert.AreEqual(PrototypeScreen.WrongTag, presenter.State.Screen);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            coordinator.RetryNfcTag(); yield return null; AcknowledgeNative(); CaptureScan("04FFFF"); yield return null;
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            coordinator.RetryNfcTag(); yield return null; AcknowledgeNative(); CaptureScan("040003"); yield return null;
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector);
            coordinator.RetryNfcTag(); yield return null; AcknowledgeNative(); CaptureScan("040001"); yield return null;
            coordinator.ReportPreviewMistake(); yield return null; AcknowledgeNative();
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector); Assert.AreEqual(3, coordinator.Nfc.Registry.Count); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            yield return new WaitForSeconds(1.1f); CaptureScan("040001"); yield return new WaitForSeconds(1.1f); CaptureScan("040001"); yield return null;
            Assert.AreEqual(1, coordinator.DeviceCompletedActions); Assert.AreEqual(PrototypeScreen.Baseline, presenter.State.Screen);
            yield return OpenCaptureAction(); CaptureScan("040002"); yield return new WaitForSeconds(1.1f); CaptureScan("040002");
            yield return AwaitCapture(CapturePhase.Completed);
            Assert.AreEqual(2, coordinator.DeviceCompletedActions); Assert.AreEqual("completed", (string)captureWire.Terminal["outcome"]);
            Assert.AreEqual(1, captureWire.Checkpoints.Count, "First target group produces only its phase-end checkpoint.");
            var checkpoint = JObject.Parse(captureWire.Checkpoints.Values.Single().Json)["body"];
            Assert.AreEqual("phase_end", (string)checkpoint["checkpoint_type"]); Assert.AreEqual(2, (int)checkpoint["action_index"]);
            var events = captureWire.Batches.Values.SelectMany(r => (JArray)JObject.Parse(r.Json)["body"]["events"]).ToArray();
            foreach (string type in new[] { "wrong_registered_tag", "unknown_tag", "transit_started", "mistake_reported", "action_started", "action_finished", "capture_stopped", "session_completed" })
                Assert.IsTrue(events.Any(e => (string)e["event_type"] == type), type);
            StringAssert.Contains("Analysis has not been run", VisibleText()); Assert.IsNull(captureDisk.Json);
        }
        [UnityTest] public IEnumerator CapturePauseInvalidatesReadinessWithoutCancellingDeferredStop()
        {
            yield return PrepareCapture(); Click(presenter.Footer.PrimaryButton); yield return AwaitCapture(CapturePhase.Active);
            yield return OpenCaptureAction(); CaptureScan("040001"); captureWire.DeferCleanup = true;
            typeof(MultiRoomFlowControllerCore).GetMethod("OnApplicationPause", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(coordinator, new object[] { true });
            Assert.IsFalse(coordinator.CanContinueFromConnection); Assert.IsTrue(coordinator.CaptureSession.SafetyCleanupPending);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            captureWire.FlushCleanup(); yield return AwaitCapture(CapturePhase.Aborted);
            Assert.AreEqual(1, captureWire.Requests.Count(r => r.Operation == "sniffer.stop"));
            Assert.IsFalse(captureWire.Running); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
        }
        [UnityTest] public IEnumerator CapturePreflightRejectsLegacyGatewayBeforeRegistrationOrCreate()
        {
            yield return PrepareCapture(); transport.AdvertiseCapture = false;
            coordinator.NavigateTo(PrototypeScreen.Connection); coordinator.RefreshPresentation(); yield return null;
            Click(ConnectionButton()); yield return AwaitPreflight();
            Assert.IsFalse(coordinator.CanContinueFromConnection); Assert.IsFalse(coordinator.CanStartCapture);
            StringAssert.Contains("CAPTURE_ONLY_REQUIRED", coordinator.LatestPreflight.DiagnosticMessage);
            Assert.IsFalse(captureWire.Requests.Any(r => r.Operation.EndsWith("create")));
        }
        [UnityTest] public IEnumerator CorruptCaptureOutboxExposesWorkingEmergencyStopButton()
        {
            yield return PrepareCapture(); captureDisk.Json = "{corrupt recovery"; captureWire.Running = true;
            var provider = coordinator.ProductionSessionService;
            Invoke(provider, "ConfigureHardwareForTests", captureWire, captureDisk,
                (Func<double>)(() => Time.realtimeSinceStartupAsDouble), (Func<long>)(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            coordinator.ConfigureCaptureValidation(provider); coordinator.RefreshPresentation(); yield return null;
            Assert.AreEqual("Stop capture safely", presenter.Footer.PrimaryLabel.text); Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.IsTrue(coordinator.CaptureSession.SafetyCaptureStopped); Assert.IsFalse(captureWire.Running);
            Assert.AreEqual("{corrupt recovery", captureDisk.Json);
            StringAssert.Contains("Capture stopped; session recovery metadata is unreadable.", VisibleText());
            Assert.IsFalse(captureWire.Requests.Any(r => r.Operation.StartsWith("multiroom.session.")));
        }
        [UnityTest] public IEnumerator CaptureDisconnectZerosAndShowsRecoveryWithoutAdvancing()
        {
            yield return PrepareCapture(); Click(presenter.Footer.PrimaryButton); yield return AwaitCapture(CapturePhase.Active);
            yield return OpenCaptureAction(); CaptureScan("040001"); transport.Disconnect(); yield return null;
            Assert.AreEqual(CapturePhase.Recovery, coordinator.CaptureSession.Phase);
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            Assert.IsNotNull(captureDisk.Json); Assert.IsTrue(coordinator.CaptureSession.CaptureMayBeRunning);
            coordinator.ResumeCaptureSynchronization(); yield return AwaitCapture(CapturePhase.Aborted);
            Assert.IsFalse(captureWire.Running); Assert.IsNull(captureDisk.Json);
        }
    }
}
