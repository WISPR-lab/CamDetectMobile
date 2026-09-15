using System.Collections;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        [UnityTest]
        public IEnumerator MissingIncrementalPolicyBlocksActualStartWithoutFallback()
        {
            preflight.AdvertiseIncrementalPolicy = false;
            coordinator.NavigateTo(PrototypeScreen.Connection); coordinator.RefreshPresentation(); yield return null;
            Click(presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connection).Element("runTest").Button);
            double until = Time.realtimeSinceStartupAsDouble + 3;
            while (coordinator.IsPreflightRunning && Time.realtimeSinceStartupAsDouble < until) yield return null;
            coordinator.NavigateTo(PrototypeScreen.Readiness); coordinator.RefreshPresentation(); yield return null;
            Assert.IsFalse(coordinator.CanStartAnalyzedStudy);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            Assert.AreEqual(0, Count("multiroom.session.create")); Assert.AreEqual(0, Count("sniffer.start"));
        }

        [UnityTest]
        public IEnumerator LateResolvingResultKeepsRealActiveIntervalThenFinishesWithoutWaitingForFinalAnalysis()
        {
            presenter.State.Areas[1].IsRoi = false;
            presenter.State.Areas[1].IsTransit = true;
            Assert.IsTrue(presenter.State.TryBuildGroups(out string error), error);
            coordinator.RefreshPresentation(); yield return null;
            bool releaseFirst = false;
            wire.AnalysisReply = request => {
                var body = ResultReply(request, false);
                if ((string)body["state"] == "completed" &&
                    (!releaseFirst || (string)body["checkpoint_id"] != "cp_0001"))
                { body["state"] = "running"; body["spaces"] = new JArray(); }
                return body;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            var study = coordinator.AdaptiveStudy;
            var fourth = study.CompletedActions.Last();
            AdvanceTo(fourth.CompletedAt + 310); yield return new WaitForSeconds(1.1f);
            Assert.AreEqual(PrototypeScreen.ActionReady, presenter.State.Screen);
            AckReader(); yield return null; Scan("040001"); yield return null;
            Assert.AreEqual(PrototypeScreen.ActionActive, presenter.State.Screen);
            string readerOperation = native.Operation;
            releaseFirst = true;
            typeof(MultiRoomCaptureSession).GetField("nextAnalysisPoll", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(coordinator.CaptureSession, now);
            for (int i = 0; i < 30 && !study.GetProgress("space_01").RetirementPending; i++)
            { coordinator.CaptureSession.Tick(); coordinator.TickAdaptiveForTests(); yield return null; }
            Assert.IsTrue(study.GetProgress("space_01").RetirementPending, coordinator.CaptureSession.ErrorCode);
            Assert.IsFalse(study.GetProgress("space_01").Retired);
            Assert.AreEqual(PrototypeScreen.ActionActive, presenter.State.Screen);
            Assert.AreEqual(readerOperation, native.Operation);
            Assert.IsTrue(presenter.State.ActionActive);
            CollectionAssert.AreEqual(new[] { 1 }, coordinator.Vectors.Vector);
            Assert.AreEqual(0, Count("sniffer.stop"));
            Advance(3); yield return new WaitForSeconds(1.1f); Scan("040001"); yield return null;
            Assert.AreEqual(5, study.CompletedActions.Count);
            Assert.IsTrue(study.GetProgress("space_01").Retired);
            Assert.GreaterOrEqual(study.CompletedActions.Last().CompletedAt - study.CompletedActions.Last().StartedAt, 3);
            CollectionAssert.AreEqual(new[] { 0 }, coordinator.Vectors.Vector);
            Advance(13);
            yield return AwaitPhase(CapturePhase.Completed);
            Assert.AreEqual(2, coordinator.CaptureSession.CheckpointCount);
            Assert.Greater(coordinator.CaptureSession.PendingStudyAnalysisCount, 0,
                "Unfinished background results must be reported honestly and never keep capture alive.");
            Assert.AreEqual(1, Count("sniffer.stop"));
            Assert.AreEqual(1, Count("multiroom.session.finalize"));
            Assert.AreEqual(5, coordinator.CaptureSession.CompletedActions);
            var second = JObject.Parse(wire.Inner.Checkpoints["cp_0002"].Json)["body"];
            Assert.AreEqual(2, (int)second["study_context"]["phase_index"]);
            Assert.AreEqual(5, (int)second["study_context"]["eligible_spaces"][0]["valid_action_count"]);
            Assert.IsFalse(coordinator.CaptureSession.Interrupted);
        }
    }
}
