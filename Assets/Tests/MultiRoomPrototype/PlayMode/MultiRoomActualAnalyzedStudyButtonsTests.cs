using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    /// <summary>Real authored buttons/coordinator/services; only wire, native reader and clock boundaries are fake.</summary>
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        private MultiRoomStudyCoordinator coordinator;
        private MultiRoomPrototypeController presenter;
        private MonoBehaviour bridge, provider;
        private readonly StudyNativeReader native = new();
        private StudyPreflightTransport preflight;
        private StudyCaptureTransport wire;
        private CaptureMemoryOutbox captureDisk;
        private double now;
        private int mockCalls;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            mockCalls = MultiRoomMockConnectionService.TotalPreflightCalls;
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/Scenes/MultiRoomStudy.unity", new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync("MultiRoomStudy");
#endif
            yield return null; yield return null;
            presenter = UnityEngine.Object.FindObjectOfType<MultiRoomPrototypeController>();
            coordinator = UnityEngine.Object.FindObjectOfType<MultiRoomStudyCoordinator>();
            bridge = Behaviours().Single(b => b.GetType().Name == "NfcBridge");
            provider = Behaviours().Single(b => b.GetType().Name == "MultiRoomProductionSessionService");
            MonoBehaviour connection = Behaviours().Single(b => b.GetType().Name == "MultiRoomProductionConnectionService");
            // Native observations use integer milliseconds. Keep the fake epoch
            // exact so repeated whole-second advances cannot round mapped edges
            // into the future depending on the test runner's fractional uptime.
            now = Math.Ceiling(Time.realtimeSinceStartupAsDouble) + 1;
            wire = new StudyCaptureTransport(() => 1000000L + (long)(now * 1000));
            preflight = new StudyPreflightTransport();
            native.FailStart = false;
            Invoke(connection, "ConfigureTransportForTests", preflight);
            Invoke(bridge, "ConfigureUidReaderForTests", native);
            captureDisk = new CaptureMemoryOutbox();
            Invoke(provider, "ConfigureHardwareForTests", wire, captureDisk,
                (Func<double>)(() => now), (Func<long>)(() => 1000000L + (long)(now * 1000)));
            coordinator.ConfigureAnalyzedStudy(provider);
            coordinator.ConfigureAdaptiveClockForTests(() => now, () => 1000000L + (long)(now * 1000));
            coordinator.AuditRuntimeDependencies();
            Assert.AreSame(coordinator, presenter.CommandSink);
            Assert.AreEqual(MultiRoomProductionStage.NfcAnalyzedStudy, coordinator.ProductionStage);
            Click(presenter.Footer.PrimaryButton); yield return null;
            Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.AreEqual(PrototypeScreen.Connection, presenter.State.Screen);
            Click(presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connection).Element("runTest").Button);
            double until = Time.realtimeSinceStartupAsDouble + 3;
            while (coordinator.IsPreflightRunning && Time.realtimeSinceStartupAsDouble < until) yield return null;
            Assert.IsTrue(coordinator.CanContinueFromConnection, coordinator.LatestPreflight.DiagnosticMessage);

            presenter.State.ConfigureSpaces(3);
            presenter.State.Areas[0].IsRoi = presenter.State.Areas[1].IsRoi = true;
            presenter.State.Areas[2].IsTransit = true;
            // Clearly synthetic automated layout. Conflicts split the targets
            // into rounds; every other configured node is in that round's safe set.
            foreach (PrototypeConnection edge in presenter.State.Connections) edge.DoorOrOpenBoundary = true;
            coordinator.Nfc.Registry.Synchronize(presenter.State.Areas.Select(a => a.Id));
            coordinator.Nfc.Registry.Assign("space_01", "040001");
            coordinator.Nfc.Registry.Assign("space_02", "040002");
            coordinator.Nfc.Registry.Assign("space_03", "040003");
            coordinator.SyncNfcRegistry();
            presenter.State.TryBuildGroups(out _);
            coordinator.NavigateTo(PrototypeScreen.Readiness); coordinator.RefreshPresentation();
            yield return null; yield return null;
            Assert.IsTrue(coordinator.CanStartAnalyzedStudy);
            Assert.IsTrue(presenter.Footer.PrimaryButton.interactable);
        }

        [TearDown]
        public void NoMockOrLegacyAnalysisCalls()
        {
            Assert.AreEqual(mockCalls, MultiRoomMockConnectionService.TotalPreflightCalls);
            if (wire == null) return;
            Assert.IsFalse(wire.Inner.Requests.Any(r => r.Operation == "session.analyze" || r.Operation == "session.results"));
        }

        [UnityTest]
        public IEnumerator AnalyzedReadinessSerializedButtonWaitsForCreateAndStartBeforeBaseline()
        {
            wire.Inner.HoldOperation = "multiroom.session.create";
            Click(presenter.Footer.PrimaryButton);
            yield return AwaitPhase(CapturePhase.CreatingSession);
            Assert.IsNull(coordinator.AdaptiveStudy);
            Assert.IsFalse(presenter.State.ActionActive);
            Assert.AreEqual(1, Count("multiroom.session.create"));
            Assert.AreEqual(0, Count("sniffer.start"));
            wire.Inner.HoldOperation = "sniffer.start";
            wire.Inner.Release();
            yield return AwaitPhase(CapturePhase.StartingCapture);
            Assert.IsNull(coordinator.AdaptiveStudy);
            Assert.IsFalse(coordinator.DeviceRunning);
            wire.Inner.Release();
            yield return AwaitPhase(CapturePhase.Active);
            Assert.IsNotNull(coordinator.AdaptiveStudy);
            Assert.AreEqual(AdaptiveStudyState.Cooldown, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(300, coordinator.AdaptiveStudy.RemainingSeconds, .01);
            Assert.AreEqual(1, Count("multiroom.session.create"));
            Assert.AreEqual(1, Count("sniffer.start"));
            Assert.AreEqual("adaptive_round_phase_v1", (string)wire.Inner.Manifest["study"]["profile"]);
            Assert.AreEqual(2, (int)wire.Inner.Manifest["study"]["waiting_policy_version"]);
            Assert.IsNotNull(wire.Inner.Manifest["study"]["connections"]);
            foreach (var round in (JArray)wire.Inner.Manifest["study"]["rounds"])
            {
                Assert.IsNull(round["waiting_space_id"]);
                Assert.IsNull(round["return_routes"]);
                Assert.AreEqual(3, ((JArray)round["target_space_ids"]).Count + ((JArray)round["safe_space_ids"]).Count);
            }
            string fixture = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.graph-waiting-20260913/fixtures/actual-client-create.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(fixture));
            File.WriteAllText(fixture, wire.Inner.Requests.Single(r => r.Operation == "multiroom.session.create").Json);
            Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator ActualCaptureStartupFailureExplainsCauseWithoutBeginningStudy()
        {
            wire.Inner.FailStart = true;
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Recovery);
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            Assert.IsNull(coordinator.AdaptiveStudy); Assert.IsFalse(coordinator.DeviceRunning);
            Assert.IsFalse(coordinator.Nfc.ReaderEnabled); Assert.IsFalse(wire.Inner.Running);
            Assert.AreEqual("CAPTURE_START_FAILED", coordinator.CaptureSession.ErrorCode);
            Assert.AreEqual(1, Count("multiroom.session.create")); Assert.AreEqual(1, Count("sniffer.start"));
            Assert.IsTrue(coordinator.CaptureSession.InterruptedCaptureStopped);
            Assert.AreEqual(0, Count("multiroom.session.abort")); Assert.AreEqual(0, Count("multiroom.session.finalize"));
            Assert.AreEqual(0, Count("multiroom.session.upload_action")); Assert.AreEqual(0, Count("multiroom.session.checkpoint"));
            var screen = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness);
            Assert.AreEqual("Experiment interrupted", screen.Element("title").Text.text);
            StringAssert.Contains("No study actions began.", screen.Element("body").Text.text);
            StringAssert.Contains("CAPTURE_START_FAILED", screen.Element("detail").Text.text);
            Assert.IsNotNull(captureDisk.Load(), "Nonarchivable test storage retains startup evidence.");
        }

        [UnityTest]
        public IEnumerator ActualCaptureStartupRecoveryKeepsCauseAndStopUncertaintyVisible()
        {
            wire.Inner.FailStart = true; wire.Inner.DropOperation = "sniffer.stop";
            // Startup must first observe a stopped detector. Only the failed
            // start leaves an uncertain launch that requires independent stop.
            wire.Intercept = request => {
                if (request.Operation == "sniffer.start") wire.Inner.StatusOverride = "launching";
                return null;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Recovery);
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            Assert.IsTrue(coordinator.CaptureSession.CaptureStartFailed);
            var screen = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness);
            StringAssert.Contains("No study actions began.", screen.Element("body").Text.text);
            StringAssert.Contains("CAPTURE_STOP_UNCONFIRMED", screen.Element("detail").Text.text);
            Assert.IsNull(coordinator.AdaptiveStudy); Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            coordinator.ResumeCaptureSynchronization(); yield return AwaitPhase(CapturePhase.Recovery);
            Assert.IsTrue(coordinator.CaptureSession.InterruptedCaptureStopped);
            Assert.AreEqual("Experiment interrupted", screen.Element("title").Text.text);
            Assert.AreEqual("CAPTURE_START_FAILED", coordinator.CaptureSession.Interruption.original.code);
            Assert.AreEqual(0, Count("multiroom.session.abort")); Assert.AreEqual(0, Count("multiroom.session.upload_action"));
            Assert.AreEqual(1, Count("sniffer.start"));
        }

        [UnityTest]
        public IEnumerator ActualStoppedStudyRetainsExistingInterruptedCopy()
        {
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return StopStudy();
            Assert.IsFalse(coordinator.CaptureSession.CaptureStartFailed);
            var screen = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Complete);
            Assert.AreEqual("Study interrupted", screen.Element("title").Text.text);
            StringAssert.Contains("Recorded data was retained.", screen.Element("body").Text.text);
            StringAssert.DoesNotContain("CAPTURE_START_FAILED", screen.Element("body").Text.text);
        }

        [UnityTest]
        public IEnumerator ActualWaitingScreenRequiresInitialTimingAndStopsAfterGrace()
        {
            wire.Inner.ClockTimestamp = false;
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            double deadline = coordinator.AdaptiveStudy.Deadline;
            AssertNoWaitingConfirmation();
            Advance(10); yield return null;
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);
            Assert.IsFalse(coordinator.CaptureSession.StudyTimingReady);
            Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            StringAssert.Contains("Checking timing\u2014please keep waiting.",
                presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness).Element("detail").Text.text);
            coordinator.NavigateTo(PrototypeScreen.ActionReady);
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            Advance(6); yield return null;
            Assert.IsFalse(coordinator.CaptureSession.IsActive);
            Assert.IsFalse(wire.Inner.Running);
            Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            Assert.AreEqual(0, coordinator.DeviceCompletedActions);
        }

        [UnityTest]
        public IEnumerator ActualCooldownRejectsPoorObservationWithoutRestartingWait()
        {
            int[] outbound = { 187, 80, 108 }, inbound = { 0, 4, 500 };
            int observations = 0;
            wire.BeforeRunningStatusRequest = () => { if (observations < outbound.Length) now += outbound[observations] / 1000.0; };
            wire.BeforeRunningStatusResponse = () => { if (observations < inbound.Length) now += inbound[observations] / 1000.0; observations++; };
            var logs = new List<string>(); coordinator.CaptureSession.Diagnostic += logs.Add;
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            double deadline = coordinator.AdaptiveStudy.Deadline;
            AssertNoWaitingConfirmation();
            AdvanceTo(deadline - 1); yield return null;
            Assert.IsTrue(logs.Any(s => s.Contains("reason=clock_observation_rejected")));
            Assert.IsTrue(coordinator.CaptureSession.IsActive, coordinator.CaptureSession.ErrorCode);
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);
            Assert.AreEqual(AdaptiveStudyState.Cooldown, coordinator.AdaptiveStudy.State);
            Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            AdvanceTo(deadline); yield return null;
            Assert.AreEqual(PrototypeScreen.ActionReady, presenter.State.Screen);
            Assert.IsTrue(coordinator.CaptureSession.StudyTimingReady);
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator ActualAutomaticCooldownAndNavigationCannotBypassMonotonicDeadline()
        {
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            double deadline = coordinator.AdaptiveStudy.Deadline;
            AssertNoWaitingConfirmation();
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);
            coordinator.NavigateTo(PrototypeScreen.ActionReady); coordinator.RefreshPresentation();
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            Advance(299);
            coordinator.NavigateTo(PrototypeScreen.ActionReady);
            Assert.AreEqual(AdaptiveStudyState.Cooldown, coordinator.AdaptiveStudy.State);
            Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector);
            Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            Advance(1);
            Assert.AreEqual(AdaptiveStudyState.Ready, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(PrototypeScreen.ActionReady, presenter.State.Screen);
            Assert.Greater(Count("sniffer.status"), 20, "Health polling must continue throughout the long cooldown.");
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator ActualAutomaticCooldownSurvivesAsymmetricStatusLatency()
        {
            // Reproduce the lab's 366/55/325 ms status RTTs with synthetic
            // request/response asymmetry and clocks that advance together.
            int[] outboundMs = { 129, 20, 300 }, returnMs = { 237, 35, 25 };
            int observations = 0;
            wire.BeforeRunningStatusRequest = () =>
            {
                if (observations < outboundMs.Length) now += outboundMs[observations] / 1000.0;
            };
            wire.BeforeRunningStatusResponse = () =>
            {
                if (observations < returnMs.Length) now += returnMs[observations] / 1000.0;
                observations++;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            Assert.AreEqual(1, Count("multiroom.session.create"));
            Assert.AreEqual(1, Count("sniffer.start"));
            double deadline = coordinator.AdaptiveStudy.Deadline;

            AssertNoWaitingConfirmation();
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);
            AdvanceTo(deadline - 1); yield return null;
            Assert.GreaterOrEqual(observations, 3, "Every delayed status response must be processed.");
            Assert.AreEqual(CapturePhase.Active, coordinator.CaptureSession.Phase, coordinator.CaptureSession.ErrorCode);
            Assert.AreEqual(AdaptiveStudyState.Cooldown, coordinator.AdaptiveStudy.State);
            Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector);
            AssertNoWaitingConfirmation();
            Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            Assert.AreEqual(0, Count("sniffer.stop"));
            Assert.AreEqual(0, Count("multiroom.session.abort"));

            AdvanceTo(deadline); yield return null;
            Assert.AreEqual(AdaptiveStudyState.Ready, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(PrototypeScreen.ActionReady, presenter.State.Screen);
            Assert.AreEqual(CapturePhase.Active, coordinator.CaptureSession.Phase, coordinator.CaptureSession.ErrorCode);
            Assert.Greater(observations, 20, "Health polling must remain active for the full 300-second cooldown.");
            Assert.AreEqual(0, Count("sniffer.stop"));
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator RealNfcEntryExitRecordsOnlyRoiAndAdvancesOneRepetitionThenWaits()
        {
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            Advance(300); yield return null;
            AckReader(); yield return null;
            Assert.IsTrue(coordinator.Nfc.ReaderEnabled);
            Scan("040001"); yield return null;
            Assert.AreEqual(AdaptiveStudyState.Active, coordinator.AdaptiveStudy.State);
            CollectionAssert.AreEqual(new[] { 1, 0 }, coordinator.Vectors.Vector);
            Advance(2); yield return new WaitForSeconds(1.1f);
            Scan("040001"); yield return null;
            Assert.AreEqual(1, coordinator.AdaptiveStudy.CompletedForSpace("space_01"));
            Assert.AreEqual(0, coordinator.AdaptiveStudy.CompletedForSpace("space_02"));
            Assert.AreEqual(2, coordinator.AdaptiveStudy.RepetitionIndex);
            Assert.AreEqual("space_01", coordinator.AdaptiveStudy.CurrentSpaceId);
            Assert.AreEqual(AdaptiveStudyState.Idle, coordinator.AdaptiveStudy.State);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector);
            Assert.AreEqual(0, Count("multiroom.session.checkpoint"));
            Assert.AreEqual(0, Count("multiroom.session.analyze"));
            Assert.IsTrue(coordinator.Vectors.Samples.Any(sample => sample.Vector[0] == 1));
            Assert.IsTrue(coordinator.Vectors.Samples.All(sample => sample.Vector[1] == 0));
            double deadline = coordinator.AdaptiveStudy.Deadline;
            Advance(29);
            Assert.AreEqual(AdaptiveStudyState.Idle, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);
            Advance(1);
            Assert.AreEqual(AdaptiveStudyState.Ready, coordinator.AdaptiveStudy.State);
            var eventRequests = wire.Inner.Requests.Where(r => r.Operation == "multiroom.session.append_events");
            Assert.IsFalse(eventRequests.Any(r => r.Json.Contains("self_report") || r.Json.Contains("safe_location_verified") || r.Json.Contains("user_arrived_at")));
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator WrongTargetAndMistakeKeepChannelsZeroAndDoNotIncrementValidCount()
        {
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            Advance(300); yield return null; AckReader(); yield return null;
            Scan("040002"); yield return null;
            Assert.AreEqual(AdaptiveStudyState.Idle, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(0, coordinator.AdaptiveStudy.CompletedActions.Count);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector);
            Assert.AreEqual("space_01", coordinator.AdaptiveStudy.CurrentSpaceId);
            coordinator.RetryStudyAction();
            AdvanceToDeadline(); Advance(1); yield return null; AckReader(); yield return null;
            Scan("040001"); yield return null;
            Assert.AreEqual(AdaptiveStudyState.Active, coordinator.AdaptiveStudy.State, "The mistake must invalidate an accepted entry.");
            CollectionAssert.AreEqual(new[] { 1, 0 }, coordinator.Vectors.Vector);
            Advance(2); coordinator.ReportPreviewMistake(); yield return null;
            Assert.AreEqual(0, coordinator.AdaptiveStudy.CompletedActions.Count);
            Assert.AreEqual(1, coordinator.AdaptiveStudy.RepetitionIndex);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector);
            Assert.AreEqual(AdaptiveStudyState.Idle, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(90, coordinator.AdaptiveStudy.RemainingSeconds, .01);
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator UncreatedAnalyzedSessionCannotNavigateToCompletion()
        {
            coordinator.NavigateTo(PrototypeScreen.Complete); coordinator.RefreshPresentation(); yield return null;
            Assert.AreNotEqual(PrototypeScreen.Complete, presenter.State.Screen);
            Assert.AreEqual(0, Count("multiroom.session.create"));
            Assert.IsNull(coordinator.AdaptiveStudy);
        }

        [UnityTest]
        public IEnumerator MissingNegotiatedAnalysisCapabilityDisablesActualStartButton()
        {
            preflight.AdvertiseStudy = false;
            coordinator.NavigateTo(PrototypeScreen.Connection); coordinator.RefreshPresentation(); yield return null;
            Click(presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connection).Element("runTest").Button);
            double until = Time.realtimeSinceStartupAsDouble + 3;
            while (coordinator.IsPreflightRunning && Time.realtimeSinceStartupAsDouble < until) yield return null;
            coordinator.NavigateTo(PrototypeScreen.Readiness); coordinator.RefreshPresentation(); yield return null;
            Assert.IsFalse(coordinator.CanStartAnalyzedStudy);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            Assert.AreEqual(0, Count("multiroom.session.create"));
        }

        [UnityTest]
        public IEnumerator MissingWaitingPolicyCapabilityBlocksSerializedParticipantPath()
        {
            preflight.AdvertiseWaitingPolicy = false;
            coordinator.NavigateTo(PrototypeScreen.Connection); coordinator.RefreshPresentation(); yield return null;
            Click(presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connection).Element("runTest").Button);
            double until = Time.realtimeSinceStartupAsDouble + 3;
            while (coordinator.IsPreflightRunning && Time.realtimeSinceStartupAsDouble < until) yield return null;
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            StringAssert.Contains("waiting policy 2", coordinator.LatestPreflight.ParticipantMessage);
            Assert.AreEqual("WAITING_POLICY_UNSUPPORTED", coordinator.LatestPreflight.DiagnosticMessage);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            Assert.AreEqual(0, Count("multiroom.session.create"));
            Assert.AreEqual(0, Count("sniffer.start"));
        }

        [UnityTest]
        public IEnumerator DelayedNativeCallbackCannotStartAnAdaptiveAction()
        {
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            Advance(300); yield return null; AckReader(); yield return null;
            Scan("040001", -2000); yield return null;
            Assert.AreEqual(0, coordinator.AdaptiveStudy.CompletedActions.Count);
            Assert.IsNull(coordinator.AdaptiveStudy.ActiveSpaceId);
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector);
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator AcceptedNativeDeliveryDelaysPreserveObservedActionBins()
        {
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            Advance(300); yield return null;
            double zero = coordinator.Vectors.Samples[0].Timestamp;
            foreach (int delayMs in new[] { 0, 200, 990 })
            {
                AdvanceToDeadline(); yield return new WaitForSeconds(1.1f); AckReader(); yield return null;
                double entry = zero + Math.Ceiling(now - zero) + .850;
                AdvanceTo(entry + delayMs / 1000.0);
                Scan("040001", -delayMs); yield return null;
                Assert.AreEqual(AdaptiveStudyState.Active, coordinator.AdaptiveStudy.State, "accepted entry delay " + delayMs);
                double exit = entry + 10;
                AdvanceTo(exit + delayMs / 1000.0); yield return new WaitForSeconds(1.1f);
                Scan("040001", -delayMs); yield return null;
                Assert.AreEqual(AdaptiveStudyState.Idle, coordinator.AdaptiveStudy.State, "accepted exit delay " + delayMs);
                int first = (int)Math.Floor(entry - zero) + 1, end = first + 10;
                var positives = coordinator.Vectors.Samples.Where(s => s.Index >= first - 1 && s.Index <= end + 1 && s.Vector[0] == 1).Select(s => s.Index);
                CollectionAssert.AreEqual(Enumerable.Range(first, 10), positives, "same observed grid despite native delay " + delayMs);
                var windows = (Dictionary<string, JArray>)typeof(MultiRoomFlowControllerCore).GetField("validStudyWindows", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(coordinator);
                Assert.AreEqual(first, (int)windows["space_01"].Last["sample_start_index"]);
                Assert.AreEqual(end, (int)windows["space_01"].Last["sample_end_index"]);
                Assert.IsTrue(coordinator.Vectors.Samples.All(s => s.Vector[1] == 0));
            }
            Assert.AreEqual(3, coordinator.AdaptiveStudy.CompletedForSpace("space_01"));
            yield return StopStudy();
        }

        private void AdvanceTo(double destination)
        {
            while (now + 1 < destination) Advance(1);
            now = destination; coordinator.CaptureSession.Tick(); coordinator.TickAdaptiveForTests();
        }

        [UnityTest]
        public IEnumerator RejectedNativeTimingRetainsUncertainWindowUntilExplicitRetry()
        {
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            Advance(300); yield return null; AckReader(); yield return null;
            double zero = coordinator.Vectors.Samples[0].Timestamp;
            double observed = zero + Math.Ceiling(now - zero) + .850;
            AdvanceTo(observed + 1.2); Scan("040001", -1200); yield return null;
            Assert.AreEqual(0, coordinator.AdaptiveStudy.CompletedActions.Count);
            Assert.IsTrue(coordinator.StudyRetryRequired);
            Assert.IsTrue(coordinator.Vectors.Samples.All(s => s.Vector.All(value => value == 0)), "Rejected timing cannot rewrite published zeros.");
            int first = (int)Math.Floor(observed - zero) + 1;
            var field = typeof(MultiRoomFlowControllerCore).GetField("uncertainStudyStart", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.AreEqual(first, (int)field.GetValue(coordinator));
            coordinator.RetryStudyAction();
            var invalid = (JArray)typeof(MultiRoomFlowControllerCore).GetField("invalidStudyWindows", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(coordinator);
            Assert.AreEqual(first, (int)invalid.Last["sample_start_index"]);
            Assert.Greater((int)invalid.Last["sample_end_index"], first);
            Assert.GreaterOrEqual(coordinator.AdaptiveStudy.RemainingSeconds, 90 - 1e-6,
                "Allow only floating-point representation error, far below the native millisecond clock resolution.");
            yield return StopStudy();
        }

        private int Count(string operation) => wire.Inner.Requests.Count(r => r.Operation == operation);
        private void AssertNoWaitingConfirmation()
        {
            foreach (var button in Behaviours().OfType<Button>().Where(b => b.gameObject.activeInHierarchy))
            {
                string label = string.Join(" ", button.GetComponentsInChildren<TMPro.TMP_Text>(true).Select(t => t.text));
                Assert.IsFalse(label.IndexOf("self-report", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    label.IndexOf("I am in", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    label.IndexOf("Confirm waiting", StringComparison.OrdinalIgnoreCase) >= 0, label);
            }
        }
        private void Advance(int seconds)
        {
            for (int i = 0; i < seconds; i++)
            {
                now += 1;
                coordinator.CaptureSession.Tick();
                coordinator.TickAdaptiveForTests();
            }
        }
        private void AdvanceToDeadline() => Advance((int)Math.Ceiling(Math.Max(0, coordinator.AdaptiveStudy.Deadline - now)));
        private IEnumerator AwaitPhase(CapturePhase phase)
        {
            double until = Time.realtimeSinceStartupAsDouble + 3;
            while (coordinator.CaptureSession.Phase != phase && Time.realtimeSinceStartupAsDouble < until)
            { coordinator.CaptureSession.Tick(); yield return null; }
            Assert.AreEqual(phase, coordinator.CaptureSession.Phase, coordinator.CaptureSession.ErrorCode);
            yield return null;
        }
        private IEnumerator StopStudy()
        {
            coordinator.StopPreviewSession();
            yield return AwaitPhase(CapturePhase.Completed);
            Assert.IsFalse(wire.Inner.Running);
        }
        private void AckReader() => Invoke(bridge, "OnNativeUidReaderState", "{\"operation\":\"" + native.Operation + "\",\"active\":true}");
        private void Scan(string uid, long ageOffset = 0) => Invoke(bridge, "OnNativeTagScanned", "{\"uidHex\":\"" + uid + "\",\"readerOperationId\":\"" + native.Operation + "\",\"callbackSource\":\"android_reader_mode\",\"scannedAtUnixMs\":" + (1000000L + (long)(now * 1000) + ageOffset) + ",\"hasNdef\":false}");
        private static void Click(Button button)
        {
            Assert.IsTrue(button.gameObject.activeInHierarchy, button.name);
            Assert.IsTrue(button.interactable, button.name);
            Assert.AreEqual(0, button.onClick.GetPersistentEventCount());
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current)
                { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
        }
        private static IEnumerable<MonoBehaviour> Behaviours() => SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)).Where(b => b != null);
        private static void Invoke(object target, string method, params object[] args) => target.GetType().GetMethod(method).Invoke(target, args);

        private sealed class StudyNativeReader : INfcUidReaderPlatform
        {
            public bool Available => true;
            public bool Enabled => true;
            public string Operation;
            public bool FailStart;
            public bool StartUidReader(string operation) { Operation = operation; return !FailStart; }
            public void StopUidReader() { }
        }
        private static JObject StudyInfo()
        {
            JObject info = new CaptureFakeTransport { CaptureOnly = false }.Info();
            info["analyzed_study"] = true;
            info["multiroom_study_profiles"] = new JArray("adaptive_round_phase_v1");
            info["multiroom_analysis_versions"] = new JArray(MultiRoomProtocolV2Validation.CurrentAnalysisVersion);
            info["multiroom_checkpoint_timing_versions"] = new JArray(1);
            info["multiroom_waiting_policy_versions"] = new JArray(2);
            info["multiroom_network_metrics"] = new JArray(MultiRoomProtocolV2Validation.ByteVolumeMetric);
            info["multiroom_checkpoint_retry_versions"] = new JArray(1);
            info["multiroom_incremental_selection_policies"] = new JArray(MultiRoomProtocolV2Validation.IncrementalSelectionPolicy);
            ((JArray)info["capabilities"]).Add("multiroom.session.analyze");
            ((JArray)info["capabilities"]).Add("multiroom.session.results");
            ((JArray)info["capabilities"]).Add("multiroom.session.checkpoint_state");
            return info;
        }
        private sealed class StudyCaptureTransport : IMultiRoomCaptureTransport
        {
            public readonly CaptureFakeTransport Inner;
            public Action BeforeRunningStatusRequest, BeforeRunningStatusResponse;
            public Func<CaptureWireRequest, JObject> AnalysisReply;
            public Func<CaptureWireRequest, string> Intercept;
            public StudyCaptureTransport(Func<long> utc) { Inner = new CaptureFakeTransport { CaptureOnly = false, Utc = utc }; }
            public void Cancel() => Inner.Cancel();
            public void SendCleanup(CaptureWireRequest request, Action<string> response) => Inner.SendCleanup(request, response);
            public void Send(CaptureWireRequest request, Action<string> response)
            {
                string intercepted = Intercept?.Invoke(request);
                if (intercepted != null) { Inner.Requests.Add(request); response(intercepted); return; }
                if (MultiRoomAnalyzedProtocol.IsAnalysisOperation(request.Operation) && AnalysisReply != null)
                {
                    Inner.Requests.Add(request);
                    response(new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true,
                        ["status"] = 200, ["error"] = null, ["body"] = AnalysisReply(request) }.ToString());
                    return;
                }
                bool runningStatus = request.Operation == "sniffer.status" && Inner.Running;
                if (runningStatus) BeforeRunningStatusRequest?.Invoke();
                Inner.Send(request, json =>
                {
                    if (request.Operation == "server_info") { JObject envelope = JObject.Parse(json); envelope["body"] = StudyInfo(); json = envelope.ToString(); }
                    if (runningStatus) BeforeRunningStatusResponse?.Invoke();
                    response(json);
                });
            }
        }
        private sealed class StudyPreflightTransport : IMultiRoomPreflightTransport
        {
            public bool AdvertiseStudy = true;
            public bool AdvertiseWaitingPolicy = true;
            public bool AdvertiseIncrementalPolicy = true;
            public bool Configured => true;
            public bool HasBluetoothSupport => true;
            public bool HasRequiredPermissions => true;
            public string ServiceUuid => "8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21";
            public event Action<string> Disconnected { add { } remove { } }
            public IEnumerator EnsureConnected(Action<bool, string> completed) { yield return null; completed(true, "fixture"); }
            public IEnumerator ServerInfo(Action<string> created, Action<MultiRoomPreflightReply> completed) => Reply("server_info",
                Info().ToString(), created, completed);
            private JObject Info()
            {
                var info = AdvertiseStudy ? StudyInfo() : new CaptureFakeTransport().Info();
                if (!AdvertiseWaitingPolicy) info.Remove("multiroom_waiting_policy_versions");
                if (!AdvertiseIncrementalPolicy) info.Remove("multiroom_incremental_selection_policies");
                return info;
            }
            public IEnumerator SnifferStatus(Action<string> created, Action<MultiRoomPreflightReply> completed) => Reply("sniffer.status", "{\"status\":\"stopped\"}", created, completed);
            private static IEnumerator Reply(string operation, string json, Action<string> created, Action<MultiRoomPreflightReply> completed)
            { string id = Guid.NewGuid().ToString("N"); created(id); yield return null; completed(new MultiRoomPreflightReply(true, json, id, operation)); }
        }
    }
}
