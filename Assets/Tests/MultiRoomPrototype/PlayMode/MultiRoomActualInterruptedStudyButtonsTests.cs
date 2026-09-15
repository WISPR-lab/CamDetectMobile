using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        private sealed class InterruptedUiOutbox : IArchivableCaptureOutbox, ICaptureInterruptionJournal
        {
            public readonly CaptureMemoryOutbox Active = new();
            public readonly List<string> Archives = new();
            public bool FailArchive;
            public CaptureRecoveryRecord Load() => Active.Load();
            public void Save(CaptureRecoveryRecord value) => Active.Save(value);
            public void Delete() => Active.Delete();
            public string Archive(CaptureRecoveryRecord value)
            {
                if (FailArchive) throw new IOException("controlled archive failure");
                Archives.Add(JsonConvert.SerializeObject(value)); Active.Delete();
                return "test-archive/" + value.client_session_id + "/outbox.json";
            }
            public void SaveInterruptedHistory(string path, CaptureInterruptionRecord evidence) { }
        }

        // Real cancellation removes ordinary delivery, while independently sent
        // cleanup and already-transmitted response observations remain possible.
        private sealed class InterruptedUiWire : IMultiRoomCaptureObservedTransport
        {
            private readonly StudyCaptureTransport study;
            public readonly Queue<Action> Cleanup = new();
            public readonly List<CaptureWireRequest> Requests = new();
            public bool HoldCleanup;
            public string HoldOperation, FailOperation;
            public int CancelledNormalCallbacks;
            public string SessionId, CaptureId;
            private int generation;
            private Action held, lateObserved;
            public InterruptedUiWire(StudyCaptureTransport study) { this.study = study; }
            public void Cancel()
            {
                generation++;
                if (held != null) { CancelledNormalCallbacks++; held = null; }
                study.Cancel();
            }
            public void ReleaseLateObserved() { var callback = lateObserved; lateObserved = null; callback?.Invoke(); }
            public void FlushCleanup()
            {
                int limit = 100;
                while (Cleanup.Count > 0 && limit-- > 0) Cleanup.Dequeue()();
                Assert.Greater(limit, 0);
            }
            public void Send(CaptureWireRequest request, Action<string> response) => SendObserved(request, response, _ => { });
            public void SendCleanup(CaptureWireRequest request, Action<string> response)
            {
                Requests.Add(request);
                void Complete() => response(Reply(request));
                if (HoldCleanup) Cleanup.Enqueue(Complete); else Complete();
            }
            public void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed)
            {
                Requests.Add(request); int sentGeneration = generation;
                string json = Reply(request);
                void Complete() { observed(json); if (sentGeneration == generation) response(json); }
                if (request.Operation == HoldOperation)
                { HoldOperation = null; held = Complete; lateObserved = () => observed(json); }
                else Complete();
            }
            private string Reply(CaptureWireRequest request)
            {
                var sent = (JObject)JObject.Parse(request.Json)["body"];
                if (request.Operation == FailOperation)
                {
                    FailOperation = null;
                    return new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = false,
                        ["status"] = 409, ["error"] = "Capture alignment could not be established. token=secret-value uid=04A1B2C3",
                        ["body"] = new JObject { ["code"] = "CAPTURE_ALIGNMENT_UNAVAILABLE" } }.ToString();
                }
                if (request.Operation == "sniffer.preserve_capture")
                    return new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true,
                        ["status"] = 200, ["error"] = null, ["body"] = new JObject {
                            ["schema_version"] = 2, ["session_id"] = sent["session_id"], ["capture_id"] = CaptureId,
                            ["sniffer_t0_unix_ms"] = sent["sniffer_t0_unix_ms"], ["capture_preserved"] = true,
                            ["capture_stopped"] = !study.Inner.Running, ["ownership_verified"] = true,
                            ["capture_path"] = "retained/" + CaptureId + ".pcapng", ["capture_sha256"] = new string('b', 64),
                            ["capture_byte_count"] = 72 } }.ToString();
                if (request.Operation == "multiroom.session.create")
                {
                    SessionId = "ui_" + (string)sent["client_session_id"];
                    study.Inner.Manifest = null; study.Inner.Uploads.Clear(); study.Inner.Batches.Clear(); study.Inner.Checkpoints.Clear();
                    study.Inner.Terminal = null; study.Inner.TerminalState = "created";
                }
                if (request.Operation == "sniffer.start") CaptureId = Guid.NewGuid().ToString("N");
                string result = null; study.Send(request, json => result = json);
                var envelope = JObject.Parse(result); var body = (JObject)envelope["body"];
                if (body["session_id"] != null) body["session_id"] = SessionId;
                if ((request.Operation == "sniffer.start" || request.Operation == "sniffer.status") && CaptureId != null)
                    body["capture_id"] = CaptureId;
                if (request.Operation == "sniffer.start") body["sniffer_t0_unix_ms"] = study.Inner.Utc();
                if (request.Operation == "server_info") ((JArray)body["capabilities"]).Add("sniffer.preserve_capture");
                return envelope.ToString();
            }
        }

        private InterruptedUiWire ConfigureInterruptedUi(out InterruptedUiOutbox storage)
        {
            storage = new InterruptedUiOutbox(); var transport = new InterruptedUiWire(wire);
            Invoke(provider, "ConfigureHardwareForTests", transport, storage,
                (Func<double>)(() => now), (Func<long>)(() => 1000000L + (long)(now * 1000)));
            coordinator.ConfigureAnalyzedStudy(provider); coordinator.RefreshPresentation();
            return transport;
        }
        private string InterruptedTitle => presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness).Element("title").Text.text;
        private string ReadinessText => string.Join("\n", presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness).GetComponentsInChildren<TMP_Text>(true).Select(t => t.text));
        private static string ButtonLabel(UnityEngine.UI.Button button) => button.GetComponentInChildren<TMP_Text>().text;
        private void PauseStudy() => typeof(MultiRoomFlowControllerCore).GetMethod("OnApplicationPause", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(coordinator, new object[] { true });
        private static int DataRequests(InterruptedUiWire transport) => transport.Requests.Count(r => r.Operation.StartsWith("multiroom.session."));

        [UnityTest]
        public IEnumerator ActualInterruptedPauseKeepsIndependentStopAndFreshSessionCannotReceiveCancelledOldReply()
        {
            var transport = ConfigureInterruptedUi(out var storage);
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            var old = coordinator.CaptureSession;
            string oldClient = storage.Load().client_session_id, oldServer = old.ServerSessionId, oldCapture = transport.CaptureId;
            long oldT0 = storage.Load().client_t0_unix_ms;
            transport.HoldOperation = "multiroom.session.upload_action";
            Advance(260); yield return null;
            Assert.IsTrue(old.IsActive, old.ErrorCode);
            transport.HoldCleanup = true; PauseStudy(); yield return null;
            int dataCount = DataRequests(transport);
            Assert.IsTrue(old.Interrupted); Assert.IsFalse(coordinator.DeviceRunning); Assert.IsFalse(presenter.State.ActionActive);
            Assert.Greater(transport.CancelledNormalCallbacks, 0, "Cancel must remove an ordinary callback.");
            Assert.IsTrue(old.SafetyCleanupPending); Assert.IsTrue(wire.Inner.Running);
            Assert.AreEqual("Experiment interrupted", InterruptedTitle);
            StringAssert.DoesNotContain("Resume synchronization", ButtonLabel(presenter.Footer.PrimaryButton));
            Assert.IsFalse(coordinator.CanStartNewAfterInterruption);
            coordinator.ResumeCaptureSynchronization(); coordinator.AbortCaptureRecovery();
            coordinator.enabled = false; yield return null; coordinator.enabled = true;
            Assert.IsTrue(old.SafetyCleanupPending, "Readiness invalidation and cancellation cannot cancel independent cleanup.");
            transport.FlushCleanup(); yield return AwaitPhase(CapturePhase.Archived);
            Assert.AreEqual(dataCount, DataRequests(transport)); Assert.IsFalse(wire.Inner.Running);
            Assert.AreEqual("APP_PAUSED_DURING_ACTION", old.Interruption.original.code);
            Assert.AreEqual("Cooldown", (string)old.Interruption.scheduler["scheduler_state"]);
            Assert.AreEqual(1, storage.Archives.Count);
            string originalArchive = storage.Archives.Single();
            Assert.IsTrue(coordinator.CanStartNewAfterInterruption);
            Assert.AreEqual("Start new experiment", ButtonLabel(presenter.Footer.PrimaryButton));
            StringAssert.Contains("Recorded data has been preserved. This experiment will not resume.", ReadinessText);
            Click(presenter.Footer.SecondaryButton); yield return null;
            Assert.AreEqual("Interrupted experiment details", InterruptedTitle);
            StringAssert.Contains("APP_PAUSED_DURING_ACTION", ReadinessText);
            Assert.IsFalse(presenter.SpaceGraph.gameObject.activeSelf);
            Click(presenter.Footer.PrimaryButton); yield return null;
            Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.AreNotSame(old, coordinator.CaptureSession); Assert.AreEqual(CapturePhase.Idle, coordinator.CaptureSession.Phase);
            Assert.IsNull(coordinator.AdaptiveStudy); Assert.IsFalse(wire.Inner.Running);
            Assert.AreEqual(0, presenter.State.MistakeCount); Assert.AreEqual(0, presenter.State.CompletedActionCount);
            Assert.AreEqual(PrototypeScreen.Connection, presenter.State.Screen);
            Click(presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connection).Element("runTest").Button);
            double until = Time.realtimeSinceStartupAsDouble + 3;
            while (coordinator.IsPreflightRunning && Time.realtimeSinceStartupAsDouble < until) yield return null;
            Assert.IsTrue(coordinator.CanContinueFromConnection);
            coordinator.NavigateTo(PrototypeScreen.Readiness); coordinator.RefreshPresentation(); yield return null;
            now += 1; transport.HoldCleanup = false;
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            Assert.AreNotEqual(oldClient, storage.Load().client_session_id);
            Assert.AreNotEqual(oldServer, coordinator.CaptureSession.ServerSessionId);
            Assert.AreNotEqual(oldCapture, transport.CaptureId);
            Assert.Greater(storage.Load().client_t0_unix_ms, oldT0);
            Assert.AreEqual(300, coordinator.AdaptiveStudy.RemainingSeconds, .01);
            int freshPending = coordinator.CaptureSession.PendingCount, freshActions = coordinator.CaptureSession.CompletedActions;
            transport.ReleaseLateObserved();
            Assert.AreEqual(freshPending, coordinator.CaptureSession.PendingCount);
            Assert.AreEqual(freshActions, coordinator.CaptureSession.CompletedActions);
            Assert.AreEqual(originalArchive, storage.Archives.Single(), "Retained original request bytes are immutable.");
            Assert.IsTrue(old.Interrupted); Assert.AreEqual(CapturePhase.Archived, old.Phase);
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator ActualSynchronousReaderFailureCannotReplaceInterruptionViewWithBaseline()
        {
            var transport = ConfigureInterruptedUi(out var storage);
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            native.FailStart = true;
            Advance(300); yield return AwaitPhase(CapturePhase.Archived);
            Assert.IsTrue(coordinator.CaptureSession.Interrupted);
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            Assert.AreEqual("Experiment interrupted", InterruptedTitle);
            Assert.AreEqual("Start new experiment", ButtonLabel(presenter.Footer.PrimaryButton));
            Assert.IsFalse(coordinator.DeviceRunning); Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            Assert.IsFalse(wire.Inner.Running); Assert.AreEqual(1, storage.Archives.Count);
            Assert.AreEqual(0, Count("multiroom.session.checkpoint"));
            Assert.AreEqual(0, Count("multiroom.session.finalize"));
            int requests = DataRequests(transport);
            coordinator.NavigateTo(PrototypeScreen.ActionReady); coordinator.RetryNfcTag();
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            Assert.AreEqual(requests, DataRequests(transport));
        }

        [UnityTest]
        public IEnumerator ActualInterruptedServerFailureShowsSpecificReasonAndNeverOffersSynchronization()
        {
            var transport = ConfigureInterruptedUi(out var storage);
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            transport.FailOperation = "multiroom.session.upload_action";
            Advance(260); yield return AwaitPhase(CapturePhase.Archived);
            Assert.AreEqual("Experiment interrupted", InterruptedTitle);
            StringAssert.Contains("Capture alignment could not be established", ReadinessText);
            StringAssert.DoesNotContain("secret-value", ReadinessText); StringAssert.DoesNotContain("04A1B2C3", ReadinessText);
            Assert.AreEqual("Start new experiment", ButtonLabel(presenter.Footer.PrimaryButton));
            int requests = DataRequests(transport);
            coordinator.ResumeCaptureSynchronization(); coordinator.AbortCaptureRecovery();
            for (int i = 0; i < 4; i++) coordinator.CaptureSession.Tick();
            Assert.AreEqual(requests, DataRequests(transport)); Assert.AreEqual(1, storage.Archives.Count);
            Click(presenter.Footer.SecondaryButton); yield return null;
            StringAssert.Contains("CAPTURE_ALIGNMENT_UNAVAILABLE", ReadinessText);
            StringAssert.Contains("multiroom.session.upload_action", ReadinessText);
        }

        [UnityTest]
        public IEnumerator ActualInterruptedArchiveFailureRequiresPreservationBeforeFreshButton()
        {
            var transport = ConfigureInterruptedUi(out var storage); storage.FailArchive = true;
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            PauseStudy(); yield return AwaitPhase(CapturePhase.Recovery);
            Assert.IsTrue(coordinator.CaptureSession.InterruptedCaptureStopped);
            Assert.IsTrue(coordinator.CaptureSession.InterruptionPreservationFailed);
            Assert.IsFalse(coordinator.CanStartNewAfterInterruption);
            Assert.AreEqual("Retry preservation", ButtonLabel(presenter.Footer.PrimaryButton));
            StringAssert.Contains("Evidence preservation is incomplete", ReadinessText);
            Assert.IsNotNull(storage.Load()); Assert.IsEmpty(storage.Archives);
            int requests = DataRequests(transport);
            coordinator.StartNewExperimentAfterInterruption(); Assert.IsTrue(coordinator.CaptureSession.Interrupted);
            storage.FailArchive = false; Click(presenter.Footer.PrimaryButton);
            yield return AwaitPhase(CapturePhase.Archived);
            Assert.AreEqual(requests, DataRequests(transport)); Assert.AreEqual(1, storage.Archives.Count);
            Assert.IsTrue(coordinator.CanStartNewAfterInterruption);
            Assert.AreEqual("Start new experiment", ButtonLabel(presenter.Footer.PrimaryButton));
        }
    }
}
