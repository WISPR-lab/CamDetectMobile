using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        [UnityTest]
        public IEnumerator ActualPhaseBoundaryAtTenResultAtFortyLeavesTwoSeventy() =>
            IntegratedWaitingResultAt(40, 270);

        [UnityTest]
        public IEnumerator ActualNextActionOpensAtThreeTenBeforeAnyResult() =>
            IntegratedWaitingResultAt(340, 0);

        private IEnumerator IntegratedWaitingResultAt(int arrivalDelay, int expectedRemaining)
        {
            // One target keeps this end-to-end fixture focused on the same-round
            // phase decision; the other configured spaces remain safe metadata.
            presenter.State.Areas[1].IsRoi = false;
            presenter.State.Areas[1].IsTransit = true;
            Assert.IsTrue(presenter.State.TryBuildGroups(out string error), error);
            coordinator.RefreshPresentation(); yield return null;
            bool completed = false;
            wire.AnalysisReply = request => IntegratedAnalysisReply(request, completed);
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001", 0);
            var study = coordinator.AdaptiveStudy;
            var fourth = study.CompletedActions.Last();
            double anchor = fourth.CompletedAt;
            Assert.AreEqual(AdaptiveStudyState.ObservationTail, study.State);
            Assert.AreEqual(anchor + 10, study.Deadline, .01);
            Assert.AreEqual(1, captureDisk.Load().study_checkpoint_origins.Count);
            int fixedEnd = (int)captureDisk.Load().study_checkpoint_origins[0]["sample_end_index"];
            AdvanceTo(anchor + 10); yield return null;
            Assert.AreEqual(2, study.PhaseIndex);
            Assert.AreEqual(300, study.RemainingSeconds, .01);
            Assert.AreEqual(0, Count("multiroom.session.checkpoint"), "The boundary does not bypass complete bins or snapshot grace.");
            StringAssert.Contains("Phase 2 \u2014 next action in 05:00",
                presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness).Element("detail").Text.text);
            if (arrivalDelay > 310)
            {
                AdvanceTo(anchor + 310); yield return null;
                AckReader(); yield return null;
                Assert.AreEqual(AdaptiveStudyState.Ready, study.State);
                Assert.AreEqual(PrototypeScreen.ActionReady, presenter.State.Screen);
                Assert.IsTrue(coordinator.Nfc.ReaderEnabled);
                Assert.IsTrue(coordinator.CaptureSession.HasPendingStudyAnalysis);
            }
            AdvanceTo(anchor + arrivalDelay);
            for (int i = 0; i < 8; i++) { coordinator.CaptureSession.Tick(); yield return null; }
            coordinator.RefreshPresentation(); yield return null;

            var waiting = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness);
            var graph = presenter.SpaceGraph;
            int graphObjects = graph.MaterializationCount;
            var graphNodes = graph.NodeViews.ToDictionary(p => p.Key, p => p.Value.GetInstanceID());
            Assert.AreEqual(expectedRemaining > 0 ? PrototypeScreen.Readiness : PrototypeScreen.ActionReady, presenter.State.Screen);
            Assert.AreEqual("Wait in the safe area", waiting.Element("title").Text.text);
            if (expectedRemaining > 0) Assert.IsTrue(graph.gameObject.activeInHierarchy && graph.Expanded);
            Assert.IsTrue(graph.Model.Nodes.Single(n => n.Id == "space_01").IsRoundTarget);
            Assert.IsTrue(graph.Model.Nodes.Where(n => n.Id != "space_01").All(n => n.IsSafeArea));
            string pendingBody = waiting.Element("detail").Text.text;
            StringAssert.Contains(MultiRoomSpaceGraphModel.WaitingHint, pendingBody);
            StringAssert.Contains("Analysis running", pendingBody);
            StringAssert.DoesNotContain("Continue after analysis", pendingBody);
            if (expectedRemaining > 0) StringAssert.Contains("Phase 2 \u2014 next action in 04:30", pendingBody);
            StringAssert.DoesNotContain("Finishing analysis", pendingBody);
            StringAssert.DoesNotContain("Analysis \u2014", pendingBody);
            Assert.AreEqual(expectedRemaining, study.RemainingSeconds, .01);
            Assert.AreEqual(2, study.PhaseIndex, "Participant phases advance without a result decision.");
            Assert.IsNull(study.DecisionAvailableAt);
            Assert.AreEqual(expectedRemaining == 0, coordinator.Nfc.ReaderEnabled);
            Assert.IsFalse(presenter.State.ActionActive);
            CollectionAssert.AreEqual(new[] { 0 }, coordinator.Vectors.Vector);
            Assert.IsTrue(coordinator.Vectors.Samples.Where(s => s.Timestamp > anchor + 1).All(s => s.Vector.All(v => v == 0)));
            Assert.AreEqual(0, Count("sniffer.stop"));

            var currentView = presenter.Screens.Single(s => s.Screen == presenter.State.Screen);
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(currentView.Content);
            currentView.ScrollRect.StopMovement(); currentView.ScrollRect.verticalNormalizedPosition = .37f;
            Canvas.ForceUpdateCanvases();
            float scroll = currentView.ScrollRect.verticalNormalizedPosition;
            int timingEvents = IntegratedTimingEvents().Length;
            for (int i = 0; i < 5; i++) { coordinator.RefreshPresentation(); coordinator.TickAdaptiveForTests(); yield return null; }
            Assert.AreEqual(scroll, currentView.ScrollRect.verticalNormalizedPosition, .01, "Binding the unchanged schedule must preserve scroll.");
            Assert.AreEqual(graphObjects, graph.MaterializationCount);
            Assert.IsTrue(graph.NodeViews.All(p => graphNodes[p.Key] == p.Value.GetInstanceID()));
            Assert.AreEqual(timingEvents, IntegratedTimingEvents().Length, "Presentation rebinding must not manufacture timing events.");
            Assert.AreEqual(1, IntegratedRuntimeListenerCount(presenter.Footer.PrimaryButton.onClick));
            Assert.AreEqual(1, IntegratedRuntimeListenerCount(presenter.Footer.SecondaryButton.onClick));
            if (expectedRemaining > 0) Assert.IsTrue(presenter.Footer.SecondaryButton.interactable);

            completed = true;
            // Poll scheduling is also a fake-clock boundary. Make the existing
            // two-second poll eligible now to pin the result receipt to +40/+340,
            // rather than measuring polling quantization in a cooldown test.
            typeof(MultiRoomCaptureSession).GetField("nextAnalysisPoll", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(coordinator.CaptureSession, now);
            for (int i = 0; i < 40 && coordinator.CaptureSession.HasPendingStudyAnalysis; i++)
            { coordinator.CaptureSession.Tick(); coordinator.TickAdaptiveForTests(); yield return null; }
            Assert.AreEqual(2, study.PhaseIndex, coordinator.CaptureSession.ErrorCode);
            Assert.AreEqual(anchor + 10, study.CooldownAnchor);
            Assert.AreEqual(anchor + 10, study.PhaseActivatedAt, .01);
            Assert.AreEqual(anchor + arrivalDelay, study.LastResultReceivedAt.Value, .01);
            Assert.AreEqual(expectedRemaining, study.RemainingSeconds, .01);
            Assert.IsFalse(coordinator.CaptureSession.HasPendingStudyAnalysis);
            Assert.IsFalse(coordinator.CaptureSession.Interrupted, coordinator.CaptureSession.ErrorCode);
            var stored = captureDisk.Load().checkpoint_intents.Single();
            Assert.AreEqual(fixedEnd, stored.required_sample_end_index);
            Assert.AreEqual(1, (int)JObject.Parse(stored.request.json)["body"]["study_context"]["phase_index"]);
            Assert.AreEqual(graphObjects, graph.MaterializationCount);
            Assert.IsTrue(graph.NodeViews.All(p => graphNodes[p.Key] == p.Value.GetInstanceID()));
            coordinator.RefreshPresentation(); yield return null;
            if (expectedRemaining > 0)
            {
                Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
                Assert.IsTrue(graph.Expanded);
                StringAssert.Contains("Results updated", waiting.Element("detail").Text.text);
            }
            else Assert.AreEqual(PrototypeScreen.ActionReady, presenter.State.Screen);

            var transition = IntegratedTimingEvents().Last(e => (int?)e["phase_index"] == 2);
            Assert.AreEqual(MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy, (string)transition["cooldown_timing_policy"]);
            Assert.AreEqual((long)Math.Round((anchor + 10) * 1000), (long)transition["cooldown_anchor_monotonic_ms"]);
            Assert.AreEqual((long)Math.Round(now * 1000), (long)transition["result_received_monotonic_ms"]);
            Assert.AreEqual((long)Math.Round(now * 1000), (long)transition["decision_available_monotonic_ms"]);
            Assert.AreEqual((long)Math.Round((anchor + 10) * 1000), (long)transition["phase_activated_monotonic_ms"]);
            Assert.AreEqual(expectedRemaining * 1000L, (long)transition["remaining_wait_ms"]);
            Assert.AreEqual((long)transition["phase_activated_monotonic_ms"], (long)transition["cooldown_anchor_monotonic_ms"]);
            StringAssert.Contains("cooldown_timing_policy=" + MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy,
                captureDisk.Load().manifest.notes);

            Button stop = presenter.State.Screen == PrototypeScreen.Readiness ? presenter.Footer.SecondaryButton :
                presenter.Screens.Single(s => s.Screen == presenter.State.Screen).Element("stopSession").Button;
            for (int i = 0; i < 3; i++) coordinator.RefreshPresentation();
            Assert.AreEqual(1, IntegratedRuntimeListenerCount(stop.onClick));
            Click(stop); yield return AwaitPhase(CapturePhase.Completed);
            Assert.AreEqual(1, Count("sniffer.stop"), "Repeated presentation binds must leave one effective Stop command.");
            Assert.IsFalse(wire.Inner.Running);
        }

        [UnityTest]
        public IEnumerator ActualOtherRoiResultDuringObservedActionPreservesNfcChannelAndGraphFocus()
        {
            // Both ROIs are independent in this round; each has doorway access
            // to the transit node. No target-to-target conflict edge is present.
            var betweenTargets = presenter.State.Connections.Single(e => e.Connects("space_01", "space_02"));
            presenter.State.Connections.Remove(betweenTargets);
            Assert.IsTrue(presenter.State.TryBuildGroups(out string error), error);
            Assert.AreEqual(presenter.State.Areas[0].Group, presenter.State.Areas[1].Group);
            coordinator.RefreshPresentation(); yield return null;
            bool completed = false;
            wire.AnalysisReply = request => IntegratedAnalysisReply(request, completed);
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            Assert.IsTrue(coordinator.CaptureSession.HasPendingStudyAnalysis);
            Assert.IsNull(coordinator.AdaptiveStudy.EligibleCooldownAnchor);
            var lastA = coordinator.AdaptiveStudy.CompletedActions.Last();
            Assert.AreEqual(lastA.CompletedAt + 90, coordinator.AdaptiveStudy.Deadline);
            AdvanceToDeadline(); yield return new WaitForSeconds(1.1f); AckReader(); yield return null;
            Scan("040002"); yield return null;
            Assert.AreEqual(PrototypeScreen.ActionActive, presenter.State.Screen);
            Assert.AreEqual("space_02", coordinator.AdaptiveStudy.ActiveSpaceId);
            Assert.IsTrue(presenter.State.ActionActive);
            CollectionAssert.AreEqual(new[] { 0, 1 }, coordinator.Vectors.Vector);
            var graph = presenter.SpaceGraph;
            graph.SetExpanded(true);
            int materializations = graph.MaterializationCount;
            string readerOperation = native.Operation;
            var activeView = presenter.Screens.Single(s => s.Screen == PrototypeScreen.ActionActive);
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(activeView.Content);
            activeView.ScrollRect.StopMovement(); activeView.ScrollRect.verticalNormalizedPosition = .43f;
            Canvas.ForceUpdateCanvases(); float scroll = activeView.ScrollRect.verticalNormalizedPosition;
            completed = true; Advance(2);
            for (int i = 0; i < 40 && coordinator.CaptureSession.HasPendingStudyAnalysis; i++)
            { coordinator.CaptureSession.Tick(); coordinator.TickAdaptiveForTests(); yield return null; }
            Assert.IsFalse(coordinator.CaptureSession.HasPendingStudyAnalysis, coordinator.CaptureSession.ErrorCode);
            Assert.IsFalse(coordinator.CaptureSession.Interrupted, coordinator.CaptureSession.ErrorCode);
            Assert.AreEqual(1, coordinator.AdaptiveStudy.PhaseIndex);
            Assert.AreEqual(AdaptiveStudyState.Active, coordinator.AdaptiveStudy.State);
            Assert.AreEqual("space_02", coordinator.AdaptiveStudy.ActiveSpaceId);
            Assert.IsTrue(presenter.State.ActionActive);
            Assert.AreEqual(PrototypeScreen.ActionActive, presenter.State.Screen);
            Assert.AreEqual(readerOperation, native.Operation);
            Assert.IsTrue(coordinator.Nfc.ReaderEnabled);
            Assert.AreEqual(0, coordinator.AdaptiveStudy.CompletedForSpace("space_02"));
            CollectionAssert.AreEqual(new[] { 0, 1 }, coordinator.Vectors.Vector);
            Assert.IsTrue(graph.gameObject.activeInHierarchy && graph.Expanded);
            Assert.IsTrue(graph.Model.Nodes.Single(n => n.Id == "space_02").IsCurrentAction);
            Assert.AreEqual(materializations, graph.MaterializationCount);
            Assert.AreEqual(scroll, activeView.ScrollRect.verticalNormalizedPosition, .01);
            Assert.AreEqual(0, Count("sniffer.stop"));
            yield return new WaitForSeconds(1.1f); Scan("040002"); yield return null;
            Assert.AreEqual(1, coordinator.AdaptiveStudy.CompletedForSpace("space_02"));
            CollectionAssert.AreEqual(new[] { 0, 0 }, coordinator.Vectors.Vector);
            yield return StopStudy();
        }

        private JObject IntegratedAnalysisReply(CaptureWireRequest request, bool completed)
        {
            var reply = ResultReply(request, true);
            if ((string)reply["state"] == "completed" && !completed)
            { reply["state"] = "running"; reply["spaces"] = new JArray(); }
            return reply;
        }

        private JObject[] IntegratedTimingEvents()
        {
            var record = captureDisk.Load();
            IEnumerable<JToken> events = record.events.Select(e => (JToken)JObject.FromObject(e))
                .Concat(record.pending.Where(p => p.operation == "multiroom.session.append_events")
                    .SelectMany(p => (JArray)JObject.Parse(p.json)["body"]["events"]))
                .Concat(wire.Inner.Batches.Values.SelectMany(p => (JArray)JObject.Parse(p.Json)["body"]["events"]));
            return events.GroupBy(e => (string)e["event_id"]).Select(g => g.First()).OrderBy(e => (long)e["sequence"])
                .Where(e => (string)e["details"]?["reason"] == "study_wait_timing")
                .Select(e => (JObject)e["details"]["study"]).ToArray();
        }

        private static int IntegratedRuntimeListenerCount(UnityEventBase unityEvent)
        {
            object calls = typeof(UnityEventBase).GetField("m_Calls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(unityEvent);
            return ((ICollection)calls.GetType().GetField("m_RuntimeCalls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(calls)).Count;
        }
    }
}
