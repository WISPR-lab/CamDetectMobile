using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        private Dictionary<string, JObject> RetainedStudyResults() =>
            (Dictionary<string, JObject>)typeof(MultiRoomFlowControllerCore).GetField("scopedStudyResults",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(coordinator);

        [UnityTest]
        public IEnumerator FilteredResultsKeepNotTestedRoomsAndFullEvidenceWhileMaskingDeviceRows()
        {
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            Assert.AreEqual("Not yet analyzed", coordinator.StudyAnalysisStatus);
            StringAssert.Contains("space1 (space_01): Not yet analyzed", coordinator.StudyResultsWaitingSummary);
            StringAssert.Contains("space2 (space_02): Not yet analyzed", coordinator.StudyResultsWaitingSummary);
            StringAssert.DoesNotContain("space_03", coordinator.StudyResultsWaitingSummary);
            wire.AnalysisReply = request => ResultReply(request, true);
            yield return CompleteResultPhase("040001");
            Assert.AreEqual("Results updated", coordinator.StudyAnalysisStatus);
            StringAssert.Contains("**:**:**:**:00:01 — Monitoring", coordinator.StudyResultsSummary);
            StringAssert.Contains("**:**:**:**:00:03 — TBD", coordinator.StudyResultsSummary);
            StringAssert.DoesNotContain("**:**:**:**:00:02", coordinator.StudyResultsSummary);
            StringAssert.DoesNotContain("AA:00:00:00", coordinator.StudyResultsSummary);
            Assert.AreEqual(4, ((JArray)RetainedStudyResults()["space_01"]["devices"]).Count);
            Assert.AreEqual("AA:00:00:00:00:02", (string)RetainedStudyResults()["space_01"]["devices"][1]["device_id"]);
            StringAssert.Contains("space2 (space_02): Not yet analyzed", coordinator.StudyResultsWaitingSummary);
        }

        [UnityTest]
        public IEnumerator NewAcceptedPhaseMovesTbdToMonitoringAndRemovesConclusiveNegatives()
        {
            wire.AnalysisReply = request => {
                var body = ResultReply(request, true);
                if ((int)body["phase_index"] > 1 && (string)body["state"] == "completed" &&
                    (int)JObject.Parse(wire.Inner.Checkpoints[(string)body["checkpoint_id"]].Json)["body"]["repetition_index"] == 4)
                    foreach (var space in (JArray)body["spaces"])
                    {
                        space["devices"][2]["monitoring"] = true;
                        space["devices"][3]["monitoring"] = false;
                        space["resolved"] = true; space["tbd_count"] = 0; space["unresolved_device_count"] = 0;
                    }
                return body;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            var historical = RetainedStudyResults()["space_01"];
            yield return CompleteResultPhase("040001");
            StringAssert.Contains("**:**:**:**:00:03 — Monitoring", coordinator.StudyResultsSummary);
            StringAssert.DoesNotContain("**:**:**:**:00:03 — TBD", coordinator.StudyResultsSummary);
            StringAssert.DoesNotContain("**:**:**:**:00:04", coordinator.StudyResultsSummary);
            Assert.AreEqual("TBD", (string)historical["devices"][2]["monitoring"]);
            Assert.AreEqual("TBD", (string)historical["devices"][3]["monitoring"]);
            Assert.AreEqual(4, ((JArray)RetainedStudyResults()["space_01"]["devices"]).Count);
            Assert.AreEqual(2, coordinator.AdaptiveStudy.CurrentRound.RoundId);
            Assert.AreEqual(0, Count("sniffer.stop"));
        }

        [UnityTest]
        public IEnumerator SameDeviceHasIndependentRoiStatusAndGroupingUsesCurrentDisplayName()
        {
            wire.AnalysisReply = request => {
                var body = ResultReply(request, false);
                if ((string)body["state"] == "completed")
                    foreach (var space in (JArray)body["spaces"])
                        if ((string)space["space_id"] == "space_02")
                        { space["devices"][0]["monitoring"] = "TBD"; space["tbd_count"] = 1; space["unresolved_device_count"] = 1; space["resolved"] = false; }
                return body;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            yield return CompleteResultPhase("040002");
            presenter.State.Areas.Single(a => a.Id == "space_01").Name = "Renamed room";
            coordinator.RefreshPresentation();
            string summary = coordinator.StudyResultsSummary;
            StringAssert.Contains("Renamed room (space_01)", summary);
            StringAssert.Contains("**:**:**:**:00:01 — Monitoring", summary);
            StringAssert.Contains("space2 (space_02)", summary);
            StringAssert.Contains("**:**:**:**:00:01 — TBD", summary);
            Assert.AreEqual(2, RetainedStudyResults().Count);
            Assert.IsTrue((bool)RetainedStudyResults()["space_01"]["devices"][0]["monitoring"]);
            Assert.AreEqual("TBD", (string)RetainedStudyResults()["space_02"]["devices"][0]["monitoring"]);
        }

        [UnityTest]
        public IEnumerator EmptyFilteredValidListDoesNotClaimNoDevicesOrSkipUntestedRoom()
        {
            wire.AnalysisReply = request => {
                var body = ResultReply(request, false);
                if ((string)body["state"] == "completed")
                    foreach (var space in (JArray)body["spaces"])
                        foreach (var device in (JArray)space["devices"]) device["monitoring"] = false;
                return body;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            StringAssert.Contains("4 observed devices; 0 TBD", coordinator.StudyResultsSummary);
            StringAssert.Contains("does not establish absence", coordinator.StudyResultsSummary);
            StringAssert.DoesNotContain("**:**:**:**:", coordinator.StudyResultsSummary);
            Assert.AreEqual(2, coordinator.AdaptiveStudy.CurrentRound.RoundId);
            Assert.AreEqual(0, coordinator.AdaptiveStudy.CompletedForSpace("space_02"));
            Assert.AreEqual(0, Count("sniffer.stop"));
        }

        [UnityTest]
        public IEnumerator FailedAnalysisWithoutSpacesKeepsScopedFailureVisibleAfterTimingElapses()
        {
            bool fail = false;
            wire.AnalysisReply = request => {
                var body = ResultReply(request, false);
                if ((string)body["state"] == "completed")
                { body["state"] = fail ? "failed" : "running"; body["spaces"] = new JArray(); }
                return body;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            Assert.IsTrue(coordinator.CaptureSession.HasPendingStudyAnalysis);
            StringAssert.Contains("Analysis pending for cp_0001", coordinator.StudyResultsWaitingSummary);
            StringAssert.DoesNotContain("space1 (space_01): Not yet analyzed", coordinator.StudyResultsWaitingSummary);
            StringAssert.Contains("space2 (space_02): Not yet analyzed", coordinator.StudyResultsWaitingSummary);
            fail = true; Advance(3);
            for (int index = 0; index < 30; index++) { coordinator.CaptureSession.Tick(); coordinator.TickAdaptiveForTests(); yield return null; }
            Advance(27); yield return null; coordinator.TickAdaptiveForTests(); coordinator.RefreshPresentation();
            Assert.IsFalse(coordinator.CaptureSession.HasPendingStudyAnalysis);
            Assert.IsTrue(coordinator.CaptureSession.TryGetStudyAnalysisFailure("space_01", "round_01", 1, out string checkpoint));
            Assert.AreEqual("cp_0001", checkpoint);
            Assert.IsFalse(coordinator.CaptureSession.TryGetStudyAnalysisFailure("space_02", "round_01", 1, out _));
            Assert.IsFalse(coordinator.CaptureSession.TryGetStudyAnalysisFailure("space_01", "round_02", 1, out _));
            Assert.IsTrue(coordinator.CaptureSession.TryGetStudyAnalysisFailure("space_01", "round_01", 2, out _), "An old-phase failure remains visible while scheduling continues.");
            Assert.AreEqual("More evidence needed", coordinator.StudyAnalysisStatus);
            string bodyText = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness).Element("body").Text.text;
            StringAssert.Contains("space1 (space_01)", bodyText);
            StringAssert.Contains("Analysis unavailable for cp_0001", bodyText);
            StringAssert.DoesNotContain("Finishing analysis", bodyText);
            StringAssert.DoesNotContain("space1 (space_01): Not yet analyzed", bodyText);
            Assert.AreEqual(AdaptiveStudyState.Cooldown, coordinator.AdaptiveStudy.State);
            Advance(310); yield return null; coordinator.TickAdaptiveForTests();
            Assert.AreEqual(AdaptiveStudyState.Ready, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(0, Count("sniffer.stop")); Assert.IsFalse(coordinator.CaptureSession.Interrupted);
        }

        [UnityTest]
        public IEnumerator InsufficientEmptyResultStaysUnresolvedWithoutInventingTbdDevices()
        {
            wire.AnalysisReply = request => {
                var body = ResultReply(request, false);
                if ((string)body["state"] == "completed")
                    foreach (var space in (JArray)body["spaces"])
                    {
                        space["data_quality"] = "no_eligible_traffic"; space["resolved"] = false;
                        space["device_count"] = 0; space["devices"] = new JArray();
                        space["analyzed_device_count"] = space["carried_device_count"] = space["skipped_device_count"] = 0;
                        space["unassessed_device_count"] = space["unresolved_device_count"] = 0;
                    }
                return body;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            Assert.AreEqual("More evidence needed", coordinator.StudyAnalysisStatus);
            StringAssert.Contains("Unresolved: no_eligible_traffic", coordinator.StudyResultsSummary);
            StringAssert.Contains("This result does not resolve the target.", coordinator.StudyResultsSummary);
            StringAssert.Contains("0 observed devices; 0 TBD", coordinator.StudyResultsSummary);
            Assert.AreEqual(1, coordinator.AdaptiveStudy.CurrentRound.RoundId);
            Assert.AreEqual(AdaptiveStudyState.Cooldown, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(0, Count("sniffer.stop"));
            Assert.IsFalse(coordinator.CaptureSession.Interrupted);
        }

        [UnityTest]
        public IEnumerator TruncatedRelevantDetailsRemainExplicitAndDoNotChangeAggregateTbdCount()
        {
            wire.AnalysisReply = request => {
                var body = ResultReply(request, true);
                if ((string)body["state"] == "completed")
                    foreach (var space in (JArray)body["spaces"])
                    { space["device_count"] = 200; space["tbd_count"] = 130; space["devices_truncated"] = true;
                        space["analyzed_device_count"] = 200; space["unresolved_device_count"] = 130; }
                return body;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            StringAssert.Contains("200 observed devices; 130 TBD", coordinator.StudyResultsSummary);
            StringAssert.Contains("additional Monitoring/TBD entries may be omitted", coordinator.StudyResultsSummary);
            Assert.AreEqual(130, (int)RetainedStudyResults()["space_01"]["tbd_count"]);
            Assert.AreEqual(2, coordinator.AdaptiveStudy.PhaseIndex);
            Assert.AreEqual(0, Count("sniffer.stop"));
        }
    }
}
