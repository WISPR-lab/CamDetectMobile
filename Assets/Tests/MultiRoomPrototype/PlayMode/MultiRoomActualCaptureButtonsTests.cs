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
            var captureProvider = Behaviours().Single(b => b.GetType().Name == "MultiRoomProductionSessionService");
            Invoke(captureProvider, "ConfigureHardwareForTests", captureWire, captureDisk,
                (Func<double>)(() => Time.realtimeSinceStartupAsDouble), (Func<long>)(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            coordinator.ConfigureCaptureValidation(captureProvider);
            SetField(coordinator, "endPadding", 0f); SetField(coordinator, "postActionAlgoDelay", 0f);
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
            Assert.AreEqual(MultiRoomProductionStage.NfcSessionCaptureValidation, coordinator.ProductionStage);
            Assert.AreEqual(4, coordinator.CaptureRepetitions);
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
            Assert.AreEqual("space1", presenter.State.ActiveArea.Id); Assert.AreEqual(2, presenter.State.CurrentRepetition);
            Assert.AreEqual(8, coordinator.DeviceTotalActions);
            for (int action = 2; action <= 8; action++)
            {
                yield return AwaitNextCaptureAction();
                Assert.AreEqual(action <= 4 ? "space1" : "space2", presenter.State.ActiveArea.Id);
                Assert.AreEqual((action - 1) % 4 + 1, presenter.State.CurrentRepetition);
                yield return OpenCaptureAction();
                // Redesign v2: validation counters live in the action screen's Study details dropdown.
                string counters = presenter.Screens.Single(s => s.Screen == presenter.State.Screen).Element("actionStatus").Text.text;
                StringAssert.Contains($"ACTION {action} OF 8", counters);
                StringAssert.Contains($"REPETITION {(action - 1) % 4 + 1} OF 4", counters);
                string uid = action <= 4 ? "040001" : "040002";
                // The real reader deliberately retains debounce history across action
                // windows. Model removing the tag before a new entry tap.
                yield return new WaitForSeconds((float)coordinator.Nfc.Machine.DebounceSeconds + .1f);
                CaptureScan(uid); yield return null;
                Assert.AreEqual(PrototypeScreen.ActionActive, presenter.State.Screen);
                yield return new WaitForSeconds(1.1f);
                if (action == 8) captureWire.HoldOperation = "multiroom.session.checkpoint";
                CaptureScan(uid); yield return null;
                Assert.AreEqual(action, coordinator.DeviceCompletedActions);
                if (action < 4) Assert.AreEqual(0, captureWire.Checkpoints.Count);
            }
            double checkpointDeadline = Time.realtimeSinceStartupAsDouble + 3;
            while (!captureWire.Requests.Any(r => r.Operation == "multiroom.session.checkpoint" && (string)JObject.Parse(r.Json)["body"]["checkpoint_id"] == "cp_0005") && Time.realtimeSinceStartupAsDouble < checkpointDeadline) yield return null;
            Assert.IsTrue(coordinator.CaptureSession.CheckpointPending);
            Assert.IsFalse(captureWire.Requests.Any(r => r.Operation == "sniffer.stop"), "Final checkpoint acknowledgement must precede capture stop.");
            captureWire.Release();
            yield return AwaitCapture(CapturePhase.Completed);
            Assert.AreEqual(8, coordinator.DeviceCompletedActions); Assert.AreEqual("completed", (string)captureWire.Terminal["outcome"]);
            Assert.AreEqual(5, captureWire.Checkpoints.Count);
            var checkpoints = captureWire.Checkpoints.Values.Select(r => JObject.Parse(r.Json)["body"]).OrderBy(b => (string)b["checkpoint_id"]).ToArray();
            for (int index = 0; index < checkpoints.Length; index++)
            {
                Assert.AreEqual($"cp_{index + 1:0000}", (string)checkpoints[index]["checkpoint_id"]);
                Assert.AreEqual(index == 0 ? "phase_end" : "post_action", (string)checkpoints[index]["checkpoint_type"]);
                Assert.AreEqual(index + 4, (int)checkpoints[index]["action_index"]);
            }
            var events = captureWire.Batches.Values.SelectMany(r => (JArray)JObject.Parse(r.Json)["body"]["events"]).ToArray();
            foreach (string type in new[] { "wrong_registered_tag", "unknown_tag", "transit_started", "mistake_reported", "action_started", "action_finished", "capture_stopped", "session_completed" })
                Assert.IsTrue(events.Any(e => (string)e["event_type"] == type), type);
            // Redesign v2 (18c): title and line on screen; counters in the Capture details dropdown.
            var complete = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Complete);
            StringAssert.Contains("Capture complete", VisibleText());
            StringAssert.Contains("All data was saved.", VisibleText());
            StringAssert.Contains("The network capture and action signals were stored successfully.", complete.Element("body").Text.text);
            string captureDetails = complete.Element("detail").Text.text;
            StringAssert.Contains("Completed actions: 8", captureDetails); StringAssert.Contains("Checkpoints: 5", captureDetails);
            StringAssert.Contains("Capture stopped: Yes", captureDetails); StringAssert.Contains("Session finalized: Yes", captureDetails);
            AssertNoLocalCaptureCompletionText();
            StringAssert.Contains("Analysis has not been run", VisibleText()); Assert.IsNull(captureDisk.Json);
        }
        [UnityTest] public IEnumerator CapturePauseInvalidatesReadinessWithoutCancellingDeferredStop()
        {
            yield return PrepareCapture(); Click(presenter.Footer.PrimaryButton); yield return AwaitCapture(CapturePhase.Active);
            yield return OpenCaptureAction(); CaptureScan("040001"); captureWire.DeferCleanup = true;
            typeof(MultiRoomFlowControllerCore).GetMethod("OnApplicationPause", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(coordinator, new object[] { true });
            Assert.IsFalse(coordinator.CanContinueFromConnection); Assert.IsTrue(coordinator.CaptureSession.SafetyCleanupPending);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            captureWire.FlushCleanup(); yield return AwaitCapture(CapturePhase.Recovery);
            Assert.AreEqual(1, captureWire.Requests.Count(r => r.Operation == "sniffer.stop"));
            Assert.IsFalse(captureWire.Running); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            Assert.IsTrue(coordinator.CaptureSession.Interrupted); Assert.IsNotNull(captureDisk.Load());
            Assert.IsFalse(captureWire.Requests.Any(r => r.Operation == "multiroom.session.abort" || r.Operation == "multiroom.session.finalize"));
        }
        private IEnumerator AwaitNextCaptureAction()
        {
            double until = Time.realtimeSinceStartupAsDouble + 3;
            while ((coordinator.CaptureSession.CheckpointPending || presenter.State.Screen != PrototypeScreen.Baseline) && Time.realtimeSinceStartupAsDouble < until)
                yield return null;
            Assert.IsFalse(coordinator.CaptureSession.CheckpointPending);
            Assert.AreEqual(PrototypeScreen.Baseline, presenter.State.Screen);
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
        [UnityTest] public IEnumerator CorruptCaptureOutboxAutomaticallyStopsAndPreservesUnreadableEvidence()
        {
            yield return PrepareCapture(); captureDisk.Json = "{corrupt recovery"; captureWire.Running = true; captureWire.DeferCleanup = true;
            var provider = coordinator.ProductionSessionService;
            Invoke(provider, "ConfigureHardwareForTests", captureWire, captureDisk,
                (Func<double>)(() => Time.realtimeSinceStartupAsDouble), (Func<long>)(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            coordinator.ConfigureCaptureValidation(provider); coordinator.RefreshPresentation(); yield return null;
            Assert.IsTrue(coordinator.CaptureSession.SafetyCleanupPending); Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            captureWire.FlushCleanup(); yield return AwaitCapture(CapturePhase.Recovery);
            Assert.IsTrue(coordinator.CaptureSession.SafetyCaptureStopped); Assert.IsFalse(captureWire.Running);
            Assert.AreEqual("{corrupt recovery", captureDisk.Json);
            StringAssert.Contains("OUTBOX_UNREADABLE", VisibleText());
            StringAssert.Contains("Evidence preservation is incomplete", VisibleText());
            Assert.IsFalse(coordinator.CanStartNewAfterInterruption);
            Assert.IsFalse(captureWire.Requests.Any(r => r.Operation.StartsWith("multiroom.session.")));
        }
        [UnityTest] public IEnumerator CaptureDisconnectZerosAndShowsRecoveryWithoutAdvancing()
        {
            yield return PrepareCapture(); Click(presenter.Footer.PrimaryButton); yield return AwaitCapture(CapturePhase.Active);
            yield return OpenCaptureAction(); CaptureScan("040001"); transport.Disconnect(); yield return null;
            Assert.AreEqual(CapturePhase.Recovery, coordinator.CaptureSession.Phase);
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            Assert.IsNotNull(captureDisk.Json); Assert.IsTrue(coordinator.CaptureSession.InterruptedCaptureStopped);
            int dataRequests = captureWire.Requests.Count(r => r.Operation.StartsWith("multiroom.session."));
            coordinator.ResumeCaptureSynchronization(); yield return AwaitCapture(CapturePhase.Recovery);
            Assert.IsFalse(captureWire.Running); Assert.IsNotNull(captureDisk.Json);
            Assert.AreEqual(dataRequests, captureWire.Requests.Count(r => r.Operation.StartsWith("multiroom.session.")));
        }
        [UnityTest] public IEnumerator CaptureCannotCompleteWithoutCreatedServerSession()
        {
            yield return PrepareCapture();
            Assert.IsTrue(string.IsNullOrEmpty(coordinator.CaptureSession.ServerSessionId));
            coordinator.NavigateTo(PrototypeScreen.Complete); coordinator.RefreshPresentation(); yield return null;
            Assert.AreNotEqual(PrototypeScreen.Complete, presenter.State.Screen);
            StringAssert.Contains("Capture completion requires a server session", VisibleText());
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            AssertNoLocalCaptureCompletionText();
            StringAssert.DoesNotContain("CAPTURE SESSION COMPLETE", VisibleText());
            Assert.AreEqual(0, captureWire.Requests.Count);
        }
        [UnityTest] public IEnumerator CaptureValidationStartupFailureExplainsThatNoActionsBegan()
        {
            yield return PrepareCapture(); captureWire.FailStart = true;
            Click(presenter.Footer.PrimaryButton); yield return AwaitCapture(CapturePhase.Recovery);
            Assert.AreEqual("CAPTURE_START_FAILED", coordinator.CaptureSession.ErrorCode);
            Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            Assert.AreEqual(0, captureWire.Uploads.Count); Assert.AreEqual(0, captureWire.Checkpoints.Count);
            StringAssert.Contains("Capture couldn't start", VisibleText());
            StringAssert.Contains("No study actions began", VisibleText());
            // Redesign v2 (19a): the error code sits in the Error details dropdown.
            Assert.IsTrue(presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness).Element("statusDetails").Target.activeInHierarchy);
            StringAssert.Contains("CAPTURE_START_FAILED", presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness).Element("statusDetailsBody").Text.text);
            AssertNoLocalCaptureCompletionText(); Assert.IsFalse(captureWire.Running); Assert.IsNotNull(captureDisk.Json);
            Assert.IsTrue(coordinator.CaptureSession.Interrupted);
        }
        [UnityTest] public IEnumerator MissingCheckpointCapabilityDisablesActualStartButton()
        {
            yield return PrepareCapture(); transport.AdvertiseCheckpoints = false;
            coordinator.NavigateTo(PrototypeScreen.Connection); coordinator.RefreshPresentation(); yield return null;
            Click(ConnectionButton()); yield return AwaitPreflight();
            coordinator.NavigateTo(PrototypeScreen.Readiness); coordinator.RefreshPresentation(); yield return null;
            Assert.IsFalse(coordinator.CanStartCapture); Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            StringAssert.Contains("Checkpoint support unavailable on detector.", VisibleText());
            Assert.IsFalse(captureWire.Requests.Any(r => r.Operation == "multiroom.session.create"));
        }
        [UnityTest] public IEnumerator LocalDeviceValidationReadinessStillStartsNeitherSessionNorCapture()
        {
            yield return PrepareCapture();
            SetField(coordinator, "productionStage", MultiRoomProductionStage.NfcDeviceValidation);
            coordinator.RefreshPresentation(); yield return null;
            Assert.AreEqual("Start NFC device test", presenter.Footer.PrimaryLabel.text);
            Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.IsTrue(coordinator.IsNfcDeviceValidation);
            Assert.AreEqual(PrototypeScreen.Baseline, presenter.State.Screen);
            Assert.AreEqual(2, coordinator.DeviceTotalActions, "The deliberately local device test retains one repetition.");
            Assert.IsFalse(captureWire.Requests.Any(r => r.Operation == "multiroom.session.create" || r.Operation == "sniffer.start"));
            Click(presenter.Screens.Single(s => s.Screen == PrototypeScreen.Baseline).Element("stopSession").Button); yield return null;
            // Stopped from the wait, so the title is the stopped variant of the local device test.
            StringAssert.Contains("NFC device test stopped", VisibleText());
            StringAssert.Contains("No server session", VisibleText());
        }
        private void AssertNoLocalCaptureCompletionText()
        {
            foreach (string forbidden in new[] { "LOCAL TEST COMPLETE", "NFC device validation completed", "No server session", "Results remain in memory only" })
                StringAssert.DoesNotContain(forbidden, VisibleText());
        }
    }
}
