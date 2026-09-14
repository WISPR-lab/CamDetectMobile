using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomAdaptiveStudySchedulerTests
    {
        private sealed class Harness
        {
            public double Now;
            public int CheckpointOrdinal;
            public readonly MultiRoomAdaptiveStudyScheduler Scheduler;
            public Harness(params AdaptiveStudyRound[] rounds)
            {
                Scheduler = new MultiRoomAdaptiveStudyScheduler("session", rounds, () => Now);
                Scheduler.Start();
            }
            public void Ready()
            {
                Scheduler.ConfirmWaitingLocation(Scheduler.CurrentRound.WaitingSpaceId);
                Now = Math.Max(Now, Scheduler.Deadline);
                Scheduler.Tick();
                Assert.AreEqual(AdaptiveStudyState.Ready, Scheduler.State);
            }
            public AdaptiveCompletedAction Complete()
            {
                Ready();
                string space = Scheduler.CurrentSpaceId;
                Assert.IsTrue(Scheduler.TryBeginAction(space, Now));
                Now += 2;
                Assert.IsTrue(Scheduler.TryCompleteAction(space, Now, out AdaptiveCompletedAction action));
                return action;
            }
            public AdaptiveStudyResult Register(AdaptiveCompletedAction action)
            {
                Now = Math.Max(Now, action.ObservationDeadline);
                string checkpoint = "cp_" + (++CheckpointOrdinal).ToString("0000");
                int end = (int)Math.Floor(Now) - 1;
                Assert.IsTrue(Scheduler.RegisterCheckpoint(action, checkpoint, end, "analysis-v1"));
                return new AdaptiveStudyResult
                {
                    SessionId = "session", RoundId = action.RoundId, PhaseIndex = action.PhaseIndex,
                    SpaceId = action.SpaceId, CheckpointId = checkpoint, SampleEndIndex = end,
                    AnalysisVersion = "analysis-v1", Succeeded = true, Quality = "valid",
                    ObservedDeviceCount = 2, TbdCount = 1
                };
            }
            public void PhaseWithTbd()
            {
                int phase = Scheduler.PhaseIndex;
                int spaces = Scheduler.UnresolvedSpaceIds.Count;
                for (int index = 0; index < spaces * 4; index++)
                {
                    AdaptiveCompletedAction action = Complete();
                    if (action.CheckpointType != null) Assert.IsTrue(Scheduler.ApplyResult(Register(action)));
                }
                Assert.IsTrue(Scheduler.State == AdaptiveStudyState.Complete || Scheduler.PhaseIndex == phase + 1);
            }
        }

        private static AdaptiveStudyRound Round(int id, params string[] targets) => new AdaptiveStudyRound(id, targets,
            "safe", targets.ToDictionary(target => target, target => new[] { "safe", target }));

        [Test]
        public void DeferredPhaseContinuesUnresolvedWithCooldownAnchoredBeforeRetryBudget()
        {
            var h = new Harness(new AdaptiveStudyRound(1, new[] { "roi" }, new[] { "safe" }));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            var unavailable = h.Register(fourth);
            double cutoffSelection = h.Now;
            h.Now += 32;
            Assert.IsTrue(h.Scheduler.MarkCheckpointDeferred(unavailable.CheckpointId));
            Assert.AreEqual(2, h.Scheduler.PhaseIndex);
            Assert.AreEqual(60, h.Scheduler.IntervalSeconds);
            Assert.AreEqual(cutoffSelection + 300, h.Scheduler.Deadline, "Snapshot grace/retries do not become an extra action-idle interval.");
            CollectionAssert.AreEqual(new[] { "roi" }, h.Scheduler.UnresolvedSpaceIds);
            Assert.IsNull(h.Scheduler.AnalysisBlockReason);
            var continuation = h.Scheduler.ContinuationsWithoutResult.Single();
            Assert.AreEqual("continuation_without_result", continuation.Decision);
            Assert.AreEqual("checkpoint_deferred", continuation.Reason);
            Assert.AreEqual(unavailable.CheckpointId, continuation.CheckpointId);
            Assert.AreEqual(unavailable.SampleEndIndex, continuation.SampleEndIndex);
            Assert.AreEqual(1, continuation.PhaseIndex);
            unavailable.TbdCount = 0;
            Assert.IsFalse(h.Scheduler.ApplyResult(unavailable), "An earlier-phase late result cannot resolve the new phase.");
        }

        [Test]
        public void DeferredEarlierRoiCannotSkipUntestedRoiOrMoveItsCleanBaseline()
        {
            var h = new Harness(new AdaptiveStudyRound(1, new[] { "a", "b" }, new[] { "safe" }));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            var unavailable = h.Register(fourth);
            double deadline = h.Scheduler.Deadline;
            h.Now += 32;
            Assert.IsTrue(h.Scheduler.MarkCheckpointDeferred(unavailable.CheckpointId));
            Assert.AreEqual(1, h.Scheduler.PhaseIndex);
            Assert.AreEqual("b", h.Scheduler.CurrentSpaceId);
            Assert.AreEqual(0, h.Scheduler.CompletedForSpace("b"));
            Assert.AreEqual(deadline, h.Scheduler.Deadline);
            Assert.IsEmpty(h.Scheduler.ContinuationsWithoutResult, "Continuation is recorded at a phase decision, not fabricated as a result for an untested target.");
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("b", h.Now));
        }

        [Test]
        public void DeferredIntermediateCheckpointDoesNotMoveNextActionDeadlineOrRepetition()
        {
            var h = new Harness(new AdaptiveStudyRound(1, new[] { "roi" }, new[] { "safe" }));
            h.PhaseWithTbd();
            var action = h.Complete(); var unavailable = h.Register(action);
            double deadline = action.CompletedAt + 60;
            h.Now += 32;
            Assert.IsTrue(h.Scheduler.MarkCheckpointDeferred(unavailable.CheckpointId));
            Assert.AreEqual(deadline, h.Scheduler.Deadline);
            Assert.AreEqual(2, h.Scheduler.RepetitionIndex);
            Assert.IsEmpty(h.Scheduler.ContinuationsWithoutResult);
            h.Now = deadline; h.Scheduler.Tick();
            Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            unavailable.TbdCount = 0;
            Assert.IsFalse(h.Scheduler.ApplyResult(unavailable), "A result preceding the next accepted entry remains stale.");
        }

        [Test]
        public void RepeatedDeferredPhasesExhaustNormalBoundsWithoutInventingTbdResults()
        {
            var h = new Harness(new AdaptiveStudyRound(1, new[] { "roi" }, new[] { "safe" }));
            var intervals = new List<int>();
            while (h.Scheduler.State != AdaptiveStudyState.Complete)
            {
                intervals.Add(h.Scheduler.IntervalSeconds);
                for (int i = 0; i < 4; i++)
                {
                    var action = h.Complete();
                    if (action.CheckpointType == null) continue;
                    var unavailable = h.Register(action); h.Now += 32;
                    Assert.IsTrue(h.Scheduler.MarkCheckpointDeferred(unavailable.CheckpointId));
                }
            }
            CollectionAssert.AreEqual(new[] { 30, 60, 120, 240 }, intervals);
            Assert.AreEqual(16, h.Scheduler.CompletedActions.Count);
            Assert.AreEqual(13, h.CheckpointOrdinal);
            Assert.AreEqual(4, h.Scheduler.ContinuationsWithoutResult.Count);
            CollectionAssert.AreEqual(new[] { "roi" }, h.Scheduler.UnresolvedSpaceIds);
            CollectionAssert.AreEqual(new[] { 1 }, h.Scheduler.ExhaustedRoundIds);
        }

        [TestCase("no_eligible_traffic")]
        [TestCase("timing_invalid")]
        [TestCase("insufficient_action_history")]
        public void DeferredFallbackCannotBypassActualInvalidAnalysis(string quality)
        {
            var h = new Harness(Round(1, "roi"));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            var rejected = h.Register(fourth); rejected.Quality = quality;
            Assert.IsTrue(h.Scheduler.ApplyResult(rejected));
            Assert.IsFalse(h.Scheduler.MarkCheckpointDeferred(rejected.CheckpointId));
            Assert.IsFalse(h.Scheduler.MarkCheckpointDeferred("unrelated_checkpoint"));
            h.Now += 1000; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.AwaitingAnalysis, h.Scheduler.State);
            Assert.AreEqual(quality, h.Scheduler.AnalysisBlockReason);
            Assert.IsEmpty(h.Scheduler.ContinuationsWithoutResult);
        }

        [Test]
        public void ThirtySixtyOneTwentyTwoFortyStopsBeforeExceedingThreeHundred()
        {
            var h = new Harness(Round(1, "roi"));
            var intervals = new List<int>();
            while (h.Scheduler.State != AdaptiveStudyState.Complete)
            {
                intervals.Add(h.Scheduler.IntervalSeconds);
                h.PhaseWithTbd();
            }
            CollectionAssert.AreEqual(new[] { 30, 60, 120, 240 }, intervals);
            Assert.AreEqual(16, h.Scheduler.CompletedActions.Count);
            Assert.AreEqual(13, h.CheckpointOrdinal);
            CollectionAssert.AreEqual(new[] { 1 }, h.Scheduler.ExhaustedRoundIds);
            CollectionAssert.AreEqual(new[] { "roi" }, h.Scheduler.UnresolvedSpaceIds);
        }

        [Test]
        public void InitialAndInterPhaseCooldownAreThreeHundredAndCannotBeBypassed()
        {
            var h = new Harness(Round(1, "roi"));
            Assert.AreEqual(300, h.Scheduler.Deadline);
            Assert.IsTrue(h.Scheduler.ConfirmWaitingLocation("safe"));
            h.Now = 299.99;
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now));
            Assert.AreEqual(AdaptiveStudyState.Cooldown, h.Scheduler.State);
            h.PhaseWithTbd();
            Assert.AreEqual(60, h.Scheduler.IntervalSeconds);
            Assert.AreEqual(h.Now + 300, h.Scheduler.Deadline);
            Assert.AreEqual("inter_phase_cooldown", h.Scheduler.WaitingReason);
        }

        [Test]
        public void LaterAnalysisAtPlusTenDoesNotMovePlusSixtyActionDeadline()
        {
            var h = new Harness(Round(1, "roi"));
            h.PhaseWithTbd();
            AdaptiveCompletedAction action = h.Complete();
            double deadline = action.CompletedAt + 60;
            Assert.AreEqual("post_action", action.CheckpointType);
            Assert.AreEqual(action.CompletedAt + 10, action.ObservationDeadline);
            Assert.IsTrue(h.Scheduler.ApplyResult(h.Register(action)));
            Assert.AreEqual(deadline, h.Scheduler.Deadline);
            h.Scheduler.ConfirmWaitingLocation("safe");
            h.Now = deadline - 0.01;
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now));
            h.Now = deadline;
            Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
        }

        [Test]
        public void EachRoiNeedsItsOwnFirstFourActionsRegardlessOfGlobalOrdinal()
        {
            var h = new Harness(Round(1, "space_02", "space_01"));
            var actions = new List<AdaptiveCompletedAction>();
            for (int i = 0; i < 8; i++)
            {
                AdaptiveCompletedAction action = h.Complete();
                actions.Add(action);
                if (action.CheckpointType != null) h.Scheduler.ApplyResult(h.Register(action));
            }
            CollectionAssert.AreEqual(Enumerable.Repeat("space_01", 4).Concat(Enumerable.Repeat("space_02", 4)), actions.Select(a => a.SpaceId));
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 1, 2, 3, 4 }, actions.Select(a => a.RepetitionIndex));
            CollectionAssert.AreEqual(new[] { 4, 8 }, actions.Where(a => a.CheckpointType != null).Select(a => a.GlobalActionId));
            Assert.AreEqual(2, h.CheckpointOrdinal);
            Assert.AreEqual(2, h.Scheduler.PhaseIndex);
        }

        [Test]
        public void FirstActionOfNextRoiHasNinetySecondsOfUncontaminatedBaseline()
        {
            var h = new Harness(Round(1, "a", "b"));
            AdaptiveCompletedAction last = null;
            for (int i = 0; i < 4; i++) last = h.Complete();
            Assert.AreEqual(last.CompletedAt + 90, h.Scheduler.Deadline);
            Assert.AreEqual("first_roi_clean_baseline", h.Scheduler.WaitingReason);
            h.Scheduler.ApplyResult(h.Register(last));
            Assert.AreEqual(last.CompletedAt + 90, h.Scheduler.Deadline);
            h.Scheduler.ConfirmWaitingLocation("safe");
            h.Now = last.CompletedAt + 30;
            Assert.IsFalse(h.Scheduler.TryBeginAction("b", h.Now));
            h.Now = last.CompletedAt + 90;
            Assert.IsTrue(h.Scheduler.TryBeginAction("b", h.Now));
        }

        [Test]
        public void EligibleCheckpointRequiresFullObservationTail()
        {
            var h = new Harness(Round(1, "roi"));
            AdaptiveCompletedAction action = null;
            for (int i = 0; i < 4; i++) action = h.Complete();
            Assert.AreEqual("phase_end", action.CheckpointType);
            h.Now = action.CompletedAt + 9.99;
            Assert.IsEmpty(h.Scheduler.DueCheckpoints);
            Assert.IsFalse(h.Scheduler.RegisterCheckpoint(action, "early", 1, "v1"));
            h.Now = action.CompletedAt + 10;
            CollectionAssert.AreEqual(new[] { action }, h.Scheduler.DueCheckpoints);
        }

        [Test]
        public void PhaseEndWithoutFirstSuccessfulAnalysisWaitsRegardlessOfElapsedTime()
        {
            var h = new Harness(Round(1, "roi"));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            h.Register(fourth);
            h.Now += 1000; h.Scheduler.ConfirmWaitingLocation("safe"); h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.AwaitingAnalysis, h.Scheduler.State);
            Assert.AreEqual(1, h.Scheduler.PhaseIndex);
            Assert.AreEqual(30, h.Scheduler.IntervalSeconds);
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now));
        }

        [Test]
        public void TwoDueRoiTriggersCanShareOneCheckpointWithoutSharingResultScope()
        {
            var h = new Harness(Round(1, "a", "b"));
            for (int i = 0; i < 8; i++) h.Complete();
            h.Now += 10;
            var due = h.Scheduler.DueCheckpoints;
            Assert.AreEqual(2, due.Count);
            foreach (AdaptiveCompletedAction action in due)
                Assert.IsTrue(h.Scheduler.RegisterCheckpoint(action, "shared", (int)h.Now - 1, "v1"));
            foreach (AdaptiveCompletedAction action in due)
            {
                Assert.IsTrue(h.Scheduler.ApplyResult(new AdaptiveStudyResult
                {
                    SessionId = "session", RoundId = 1, PhaseIndex = 1, SpaceId = action.SpaceId,
                    CheckpointId = "shared", SampleEndIndex = (int)h.Now - 1, AnalysisVersion = "v1",
                    Succeeded = true, Quality = "valid", ObservedDeviceCount = 1, TbdCount = 0
                }));
            }
            Assert.AreEqual(AdaptiveStudyState.Complete, h.Scheduler.State);
        }

        [Test]
        public void RetryCannotReplaceANewerCheckpointExpectationWithAnOlderAction()
        {
            var h = new Harness(Round(1, "roi"));
            h.PhaseWithTbd();
            AdaptiveCompletedAction older = h.Complete();
            AdaptiveCompletedAction newer = h.Complete();
            h.Register(newer);
            Assert.IsFalse(h.Scheduler.RegisterCheckpoint(older, "older", (int)h.Now, "analysis-v1"));
        }

        [Test]
        public void ConfiguredObservationDelaysRemainDistinctAndActionFourUsesEndPadding()
        {
            double now = 0;
            var scheduler = new MultiRoomAdaptiveStudyScheduler("session", new[] { Round(1, "roi") }, () => now, 7, 5);
            scheduler.Start();
            AdaptiveCompletedAction action = null;
            for (int i = 0; i < 4; i++)
            {
                scheduler.ConfirmWaitingLocation("safe"); now = scheduler.Deadline; scheduler.Tick();
                Assert.IsTrue(scheduler.TryBeginAction("roi", now)); now++;
                Assert.IsTrue(scheduler.TryCompleteAction("roi", now, out action));
            }
            Assert.AreEqual(action.CompletedAt + 7, action.ObservationDeadline);
        }

        [Test]
        public void NewRoundRestartsFirstPhaseAndNeverSkipsAnUntestedRound()
        {
            var h = new Harness(Round(1, "a"), Round(2, "b"));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            AdaptiveStudyResult result = h.Register(fourth);
            result.TbdCount = 0;
            h.Scheduler.ApplyResult(result);
            Assert.AreEqual(2, h.Scheduler.CurrentRound.RoundId);
            Assert.AreEqual(1, h.Scheduler.PhaseIndex);
            Assert.AreEqual(30, h.Scheduler.IntervalSeconds);
            Assert.AreEqual(h.Now + 300, h.Scheduler.Deadline);
            for (int i = 0; i < 3; i++) Assert.IsNull(h.Complete().CheckpointType);
            Assert.AreEqual(8, h.Complete().GlobalActionId);
            Assert.AreEqual(AdaptiveStudyState.AwaitingAnalysis, h.Scheduler.State);
        }

        [Test]
        public void IntervalExhaustionRetainsUnresolvedAndStillStartsLaterRounds()
        {
            var h = new Harness(Round(1, "a"), Round(2, "b"));
            for (int i = 0; i < 3; i++) h.PhaseWithTbd();
            for (int i = 0; i < 4; i++) h.Scheduler.ApplyResult(h.Register(h.Complete()));
            Assert.AreEqual(2, h.Scheduler.CurrentRound.RoundId);
            Assert.AreEqual(1, h.Scheduler.PhaseIndex);
            Assert.AreEqual(30, h.Scheduler.IntervalSeconds);
            CollectionAssert.AreEqual(new[] { 1 }, h.Scheduler.ExhaustedRoundIds);
        }

        [Test]
        public void ValidZeroTbdResolvesOnlyCoveredRoi()
        {
            var h = new Harness(Round(1, "a", "b"));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            AdaptiveStudyResult result = h.Register(fourth);
            result.TbdCount = 0;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            CollectionAssert.AreEqual(new[] { "b" }, h.Scheduler.UnresolvedSpaceIds);
            Assert.AreEqual("b", h.Scheduler.CurrentSpaceId);
            Assert.AreEqual(0, h.Scheduler.CompletedForSpace("b"));
            Assert.AreNotEqual(AdaptiveStudyState.Complete, h.Scheduler.State);
        }

        [TestCase("no_eligible_traffic")]
        [TestCase("insufficient_action_history")]
        [TestCase("missing_required_windows")]
        [TestCase("timing_invalid")]
        [TestCase("analysis_error")]
        public void InvalidQualityCannotResolveOrAdvancePhase(string quality)
        {
            var h = new Harness(Round(1, "roi"));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            AdaptiveStudyResult result = h.Register(fourth);
            result.TbdCount = 0; result.Quality = quality;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            h.Now += 1000; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.AwaitingAnalysis, h.Scheduler.State);
            Assert.AreEqual(1, h.Scheduler.PhaseIndex);
            Assert.AreEqual(quality, h.Scheduler.AnalysisBlockReason);
        }

        [Test]
        public void EmptyDevicesAndFailedJobsAreNeverSuccessfulResolution()
        {
            var h = new Harness(Round(1, "roi"));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            AdaptiveStudyResult result = h.Register(fourth);
            result.TbdCount = 0; result.ObservedDeviceCount = 0;
            h.Scheduler.ApplyResult(result);
            Assert.AreEqual("no_eligible_traffic", h.Scheduler.AnalysisBlockReason);
            result.ObservedDeviceCount = 1; result.Succeeded = false;
            h.Scheduler.ApplyResult(result);
            Assert.AreEqual("analysis_error", h.Scheduler.AnalysisBlockReason);
            Assert.AreEqual(AdaptiveStudyState.AwaitingAnalysis, h.Scheduler.State);
        }

        [TestCase("session")]
        [TestCase("round")]
        [TestCase("space")]
        [TestCase("phase")]
        [TestCase("checkpoint")]
        [TestCase("endpoint")]
        [TestCase("version")]
        public void UnrelatedOrStaleResultCannotResolve(string changedField)
        {
            var h = new Harness(Round(1, "roi"));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            AdaptiveStudyResult result = h.Register(fourth);
            result.TbdCount = 0;
            switch (changedField)
            {
                case "session": result.SessionId = "other"; break;
                case "round": result.RoundId++; break;
                case "space": result.SpaceId = "untested"; break;
                case "phase": result.PhaseIndex++; break;
                case "checkpoint": result.CheckpointId = "old"; break;
                case "endpoint": result.SampleEndIndex--; break;
                case "version": result.AnalysisVersion = "old"; break;
            }
            Assert.IsFalse(h.Scheduler.ApplyResult(result));
            Assert.AreEqual(AdaptiveStudyState.AwaitingAnalysis, h.Scheduler.State);
        }

        [Test]
        public void PendingResultCannotAdvanceAndOlderActionResultIsStaleAfterNextActionStarts()
        {
            var h = new Harness(Round(1, "roi"));
            h.PhaseWithTbd();
            AdaptiveStudyResult previous = h.Register(h.Complete());
            h.Ready();
            Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            previous.TbdCount = 0;
            Assert.IsFalse(h.Scheduler.ApplyResult(previous));
            h.Now++;
            Assert.IsTrue(h.Scheduler.TryCompleteAction("roi", h.Now, out _));
            Assert.IsFalse(h.Scheduler.ApplyResult(previous));
            Assert.AreEqual(2, h.Scheduler.CompletedForSpace("roi"));
        }

        [Test]
        public void WrongEarlyStaleAndTransitScansNeverAdvanceRepetitions()
        {
            var h = new Harness(Round(1, "roi"));
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now));
            h.Ready();
            Assert.IsFalse(h.Scheduler.TryBeginAction("safe", h.Now));
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now - 2));
            Assert.IsNull(h.Scheduler.ActiveSpaceId);
            Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            h.Now += 2;
            Assert.IsFalse(h.Scheduler.TryCompleteAction("wrong", h.Now, out _));
            Assert.IsFalse(h.Scheduler.TryCompleteAction("roi", h.Now - 2, out _));
            Assert.AreEqual(0, h.Scheduler.CompletedForSpace("roi"));
            Assert.AreEqual(1, h.Scheduler.RepetitionIndex);
            Assert.IsTrue(h.Scheduler.TryCompleteAction("roi", h.Now, out _));
            Assert.AreEqual(1, h.Scheduler.CompletedForSpace("roi"));
            Assert.IsNull(h.Scheduler.ActiveSpaceId);
        }

        [Test]
        public void MistakeRetriesSameRepetitionAfterQuietIntervalWithoutCompressingTime()
        {
            var h = new Harness(Round(1, "roi"));
            AdaptiveCompletedAction first = h.Complete();
            h.Ready(); h.Scheduler.TryBeginAction("roi", h.Now);
            h.Now += 5; double mistake = h.Now;
            h.Scheduler.InvalidateAction("mistake");
            Assert.AreEqual(1, h.Scheduler.CompletedForSpace("roi"));
            Assert.AreEqual(2, h.Scheduler.RepetitionIndex);
            Assert.IsNull(h.Scheduler.ActiveSpaceId);
            Assert.AreEqual(mistake + 30, h.Scheduler.Deadline);
            AdaptiveCompletedAction retry = h.Complete();
            Assert.AreEqual(2, retry.RepetitionIndex);
            Assert.AreEqual(retry.StartedAt - first.CompletedAt, retry.ActualPerRoiInterval);
            Assert.Greater(retry.ActualPerRoiInterval.Value, 30);
        }

        [Test]
        public void InvalidFirstAttemptRestoresCleanBaselineAndCannotAcceptEarlierAttemptResult()
        {
            var h = new Harness(Round(1, "roi"));
            h.Ready(); h.Scheduler.TryBeginAction("roi", h.Now);
            h.Now += 2; h.Scheduler.InvalidateAction("mistake");
            Assert.AreEqual(h.Now + 90, h.Scheduler.Deadline);
            Assert.AreEqual(1, h.Scheduler.RepetitionIndex);
            h.PhaseWithTbd();
            AdaptiveCompletedAction first = h.Complete();
            h.Ready(); h.Scheduler.TryBeginAction("roi", h.Now);
            h.Now += 2; h.Scheduler.InvalidateAction("mistake");
            AdaptiveStudyResult prior = h.Register(first);
            prior.TbdCount = 0;
            Assert.IsFalse(h.Scheduler.ApplyResult(prior));
            Assert.AreEqual(1, h.Scheduler.CompletedForSpace("roi"));
            Assert.AreEqual(AdaptiveStudyState.Idle, h.Scheduler.State);
        }

        [Test]
        public void WrongDoorwayWhileReadyRequiresReturnConfirmationAndFreshBaseline()
        {
            var h = new Harness(Round(1, "roi"));
            h.Ready();
            h.Scheduler.InvalidateAction("wrong_registered_tag");
            Assert.AreEqual(AdaptiveStudyState.Idle, h.Scheduler.State);
            Assert.IsFalse(h.Scheduler.WaitingConfirmed);
            Assert.IsNull(h.Scheduler.ActiveSpaceId);
            Assert.AreEqual(0, h.Scheduler.CompletedActions.Count);
            Assert.AreEqual(h.Now + 90, h.Scheduler.Deadline);
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now));
            h.Scheduler.ConfirmWaitingLocation("safe");
            h.Now += 89; h.Scheduler.Tick();
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now));
            h.Now++; Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
        }

        [Test]
        public void WrongDoorwayAfterPriorValidActionUsesExistingPhaseQuietInterval()
        {
            var h = new Harness(Round(1, "roi"));
            h.Complete(); h.Ready();
            h.Scheduler.InvalidateAction("unknown_tag");
            Assert.AreEqual(1, h.Scheduler.CompletedForSpace("roi"));
            Assert.AreEqual(2, h.Scheduler.RepetitionIndex);
            Assert.AreEqual(h.Now + 30, h.Scheduler.Deadline);
            Assert.IsFalse(h.Scheduler.WaitingConfirmed);
        }

        [Test]
        public void UncertainReturnRestartsCleanQuietWindowWhileNormalReturnKeepsCompletionDeadline()
        {
            var h = new Harness(Round(1, "roi"));
            h.Ready(); h.Scheduler.InvalidateAction("wrong_registered_tag");
            h.Now += 60;
            Assert.IsTrue(h.Scheduler.ConfirmWaitingLocation("safe", resetQuiet: true));
            Assert.AreEqual(h.Now + 90, h.Scheduler.Deadline, "Uncertain movement cannot count toward a clean baseline.");
            AdaptiveCompletedAction valid = h.Complete();
            h.Now += 20;
            Assert.IsTrue(h.Scheduler.ConfirmWaitingLocation("safe"));
            Assert.AreEqual(valid.CompletedAt + 30, h.Scheduler.Deadline, "Normal return does not add another interval.");
            Assert.AreEqual(10, h.Scheduler.RemainingSeconds);
        }

        [Test]
        public void PauseInterruptAndClockRegressionCannotAdvanceCounts()
        {
            var h = new Harness(Round(1, "roi"));
            h.Ready(); h.Scheduler.TryBeginAction("roi", h.Now);
            h.Scheduler.Interrupt("app_paused");
            h.Now += 1000;
            Assert.IsFalse(h.Scheduler.TryCompleteAction("roi", h.Now, out _));
            Assert.AreEqual(0, h.Scheduler.CompletedActions.Count);
            var other = new Harness(Round(1, "roi"));
            other.Ready(); other.Now--; other.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Interrupted, other.Scheduler.State);
            Assert.AreEqual("MONOTONIC_CLOCK_INVALID", other.Scheduler.ErrorCode);
        }

        [Test]
        public void WaitingConfirmationIsSelfReportAndDoesNotSelectAnyActionChannel()
        {
            var h = new Harness(Round(1, "roi"));
            h.Now = 300; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Cooldown, h.Scheduler.State);
            Assert.IsFalse(h.Scheduler.ConfirmWaitingLocation("roi"));
            Assert.IsTrue(h.Scheduler.ConfirmWaitingLocation("safe"));
            Assert.AreEqual(AdaptiveStudyState.Ready, h.Scheduler.State);
            Assert.IsNull(h.Scheduler.ActiveSpaceId);
        }

        [Test]
        public void FutureRoundTargetIsSafeAreaWithoutReindexingOrChangingManifestRole()
        {
            var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(2);
            state.Areas[0].IsRoi = state.Areas[1].IsRoi = true;
            state.Areas[0].Group = 1; state.Areas[1].Group = 2;
            state.Connections[0].DoorOrOpenBoundary = true;
            AdaptiveStudyRound[] rounds = MultiRoomAdaptiveStudyScheduler.BuildRounds(state);
            CollectionAssert.AreEqual(new[] { "space_02" }, rounds[0].SafeSpaceIds);
            CollectionAssert.AreEqual(new[] { "space_01" }, rounds[1].SafeSpaceIds);
            Assert.AreEqual(2, state.TargetCount);
            Assert.IsTrue(state.Areas.All(a => a.IsRoi && !a.IsTransit));
            Assert.IsNull(rounds[0].WaitingSpaceId);
            Assert.IsEmpty(rounds[0].Routes);
        }

        [Test]
        public void WaitingAndTransitRoutesCannotCrossAnotherActiveRoi()
        {
            var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(3);
            state.Areas[0].IsRoi = state.Areas[1].IsRoi = true;
            state.Areas[0].Group = state.Areas[1].Group = 1;
            state.Areas[2].IsTransit = true;
            state.Connections.First(c => c.Connects("space_03", "space_01")).DoorOrOpenBoundary = true;
            state.Connections.First(c => c.Connects("space_01", "space_02")).DoorOrOpenBoundary = true;
            Assert.Throws<ArgumentException>(() => MultiRoomAdaptiveStudyScheduler.BuildRounds(state));
            state.Connections.First(c => c.Connects("space_03", "space_02")).DoorOrOpenBoundary = true;
            AdaptiveStudyRound round = MultiRoomAdaptiveStudyScheduler.BuildRounds(state).Single();
            CollectionAssert.AreEqual(new[] { "space_03" }, round.SafeSpaceIds);
            Assert.IsEmpty(round.Routes);
            Assert.AreEqual(2, round.TargetSpaceIds.Count);
        }

        [Test]
        public void VisibilityAloneDoesNotProveSafeReturnRoute()
        {
            var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(2);
            state.Areas[0].IsRoi = true; state.Areas[0].Group = 1;
            state.Connections[0].VisibleFromEachOther = true;
            Assert.Throws<ArgumentException>(() => MultiRoomAdaptiveStudyScheduler.BuildRounds(state));
        }

        [Test]
        public void SingleRoiWithoutAnyWaitingLocationFailsClosed()
        {
            var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(1);
            state.Areas[0].IsRoi = true; state.Areas[0].Group = 1;
            Assert.Throws<ArgumentException>(() => MultiRoomAdaptiveStudyScheduler.BuildRounds(state));
        }

        [Test]
        public void NewPolicyInitialCooldownAndAcceptedExitNeedNoLocationConfirmation()
        {
            var h = new Harness(new AdaptiveStudyRound(1, new[] { "roi" }, new[] { "safe" }));
            Assert.AreEqual(300, h.Scheduler.Deadline);
            h.Now = 299.99; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Cooldown, h.Scheduler.State);
            h.Now = 300; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Ready, h.Scheduler.State);
            Assert.IsFalse(h.Scheduler.WaitingConfirmed);
            Assert.IsFalse(h.Scheduler.ConfirmWaitingLocation("safe"), "New policy must never invoke the historical self-report command.");
            Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            h.Now = 302.5;
            Assert.IsTrue(h.Scheduler.TryCompleteAction("roi", 302, out var action));
            Assert.IsNull(h.Scheduler.ActiveSpaceId);
            Assert.AreEqual(AdaptiveStudyState.Idle, h.Scheduler.State);
            Assert.AreEqual(302, action.CompletedAt, "Observed exit, not callback time, is the deadline anchor.");
            Assert.AreEqual(332, h.Scheduler.Deadline);
            h.Now = 331.99; h.Scheduler.Tick(); Assert.AreEqual(AdaptiveStudyState.Idle, h.Scheduler.State);
            h.Now = 332; h.Scheduler.Tick(); Assert.AreEqual(AdaptiveStudyState.Ready, h.Scheduler.State);
            Assert.AreEqual(2, h.Scheduler.RepetitionIndex);
        }

        [Test]
        public void NewPolicyInvalidAttemptRequiresExplicitResetButNeverLocationReport()
        {
            var h = new Harness(new AdaptiveStudyRound(1, new[] { "roi" }, new[] { "safe" }));
            h.Now = 300; h.Scheduler.Tick();
            h.Scheduler.InvalidateAction("wrong_registered_tag");
            h.Now = 500; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Idle, h.Scheduler.State);
            Assert.IsTrue(h.Scheduler.RetryRequired);
            Assert.IsFalse(h.Scheduler.ConfirmWaitingLocation("safe", true));
            Assert.IsTrue(h.Scheduler.RetryInvalidAction());
            Assert.AreEqual(590, h.Scheduler.Deadline);
            Assert.AreEqual(0, h.Scheduler.CompletedActions.Count);
            h.Now = 590; h.Scheduler.Tick(); Assert.AreEqual(AdaptiveStudyState.Ready, h.Scheduler.State);
            Assert.IsFalse(h.Scheduler.WaitingConfirmed);
        }

        [Test]
        public void NewPolicyWrongDuplicateAndStaleExitsDoNotCloseActiveAction()
        {
            var h = new Harness(new AdaptiveStudyRound(1, new[] { "roi" }, new[] { "safe" }));
            h.Now = 300; Assert.IsTrue(h.Scheduler.TryBeginAction("roi", 300));
            Assert.IsFalse(h.Scheduler.TryCompleteAction("roi", 300, out _));
            h.Now = 303;
            Assert.IsFalse(h.Scheduler.TryCompleteAction("safe", 303, out _));
            Assert.IsFalse(h.Scheduler.TryCompleteAction("roi", 301, out _));
            Assert.AreEqual(AdaptiveStudyState.Active, h.Scheduler.State);
            Assert.AreEqual(0, h.Scheduler.CompletedActions.Count);
            Assert.IsTrue(h.Scheduler.TryCompleteAction("roi", 303, out _));
            Assert.IsFalse(h.Scheduler.TryCompleteAction("roi", 303, out _));
            Assert.AreEqual(1, h.Scheduler.CompletedActions.Count);
        }

        [Test]
        public void FixedRoundSafeAreaDoesNotGainResolvedRoi()
        {
            var h = new Harness(new AdaptiveStudyRound(1, new[] { "a", "b" }, new[] { "safe", "future" }));
            AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++) fourth = h.Complete();
            var result = h.Register(fourth); result.TbdCount = 0;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            CollectionAssert.AreEqual(new[] { "a", "b" }, h.Scheduler.CurrentRound.TargetSpaceIds);
            CollectionAssert.AreEqual(new[] { "future", "safe" }, h.Scheduler.CurrentRound.SafeSpaceIds);
            CollectionAssert.AreEqual(new[] { "b" }, h.Scheduler.UnresolvedSpaceIds);
            Assert.AreEqual(fourth.CompletedAt + 90, h.Scheduler.Deadline);
        }

        [Test]
        public void SeparateSafeComponentsNeedNoCommonWaitingNode()
        {
            var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(4);
            state.Areas[0].IsRoi = state.Areas[1].IsRoi = true;
            state.Areas[0].Group = state.Areas[1].Group = 1;
            state.Connections.First(c => c.Connects("space_01", "space_03")).DoorOrOpenBoundary = true;
            state.Connections.First(c => c.Connects("space_02", "space_04")).DoorOrOpenBoundary = true;
            var round = MultiRoomAdaptiveStudyScheduler.BuildRounds(state).Single();
            CollectionAssert.AreEqual(new[] { "space_03", "space_04" }, round.SafeSpaceIds);
            Assert.IsNull(round.WaitingSpaceId);
        }

        [Test]
        public void InvalidOrDuplicateTopologyIsRejected()
        {
            var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(2);
            state.Areas[0].IsRoi = true; state.Areas[0].Group = 1;
            state.Connections[0].DoorOrOpenBoundary = true;
            state.Connections.Add(new PrototypeConnection("space_02", "space_01", true));
            Assert.Throws<ArgumentException>(() => MultiRoomAdaptiveStudyScheduler.BuildRounds(state));
            state.Connections.RemoveAt(1); state.Connections[0].ToId = "unconfigured";
            Assert.Throws<ArgumentException>(() => MultiRoomAdaptiveStudyScheduler.BuildRounds(state));
        }
    }
}
