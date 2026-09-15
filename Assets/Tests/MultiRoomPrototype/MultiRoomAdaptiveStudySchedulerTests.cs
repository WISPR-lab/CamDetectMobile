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
            { Scheduler = new MultiRoomAdaptiveStudyScheduler("session", rounds, () => Now); Scheduler.Start(); }
            public void Ready()
            {
                Scheduler.Tick();
                for (int i = 0; Scheduler.State != AdaptiveStudyState.Ready && i < 4; i++)
                {
                    Scheduler.ConfirmWaitingLocation(Scheduler.CurrentRound.WaitingSpaceId);
                    Now = Math.Max(Now, Scheduler.Deadline);
                    Scheduler.Tick();
                }
                Assert.AreEqual(AdaptiveStudyState.Ready, Scheduler.State);
            }
            public AdaptiveCompletedAction Complete(double callbackLag = 0)
            {
                Ready(); string space = Scheduler.CurrentSpaceId;
                Assert.IsTrue(Scheduler.TryBeginAction(space, Now)); Now += 2;
                double observedExit = Now; Now += callbackLag;
                Assert.IsTrue(Scheduler.TryCompleteAction(space, observedExit, out var action));
                return action;
            }
            public AdaptiveCompletedAction Four()
            {
                AdaptiveCompletedAction action = null;
                for (int i = 0; i < 4; i++) action = Complete();
                return action;
            }
            public void Boundary(AdaptiveCompletedAction fourth)
            { Now = Math.Max(Now, fourth.ObservationDeadline); Scheduler.Tick(); }
            public AdaptiveStudyResult Register(AdaptiveCompletedAction action)
            {
                Now = Math.Max(Now, action.ObservationDeadline);
                string checkpoint = "cp_" + (++CheckpointOrdinal).ToString("0000");
                int end = (int)Math.Floor(action.ObservationDeadline) - 1;
                Assert.IsTrue(Scheduler.RegisterCheckpoint(action, checkpoint, end, "analysis-v2"));
                return new AdaptiveStudyResult { SessionId = "session", RoundId = action.RoundId,
                    PhaseIndex = action.PhaseIndex, SpaceId = action.SpaceId, CheckpointId = checkpoint,
                    SampleEndIndex = end, AnalysisVersion = "analysis-v2", Succeeded = true,
                    Quality = "valid", ObservedDeviceCount = 3, TbdCount = 1 };
            }
        }

        private static AdaptiveStudyRound Round(int id, params string[] targets) =>
            new AdaptiveStudyRound(id, targets, new[] { "safe" });

        [TestCase(0)] [TestCase(5)]
        public void CompletedAllExcludedAssessmentRetiresTheAssessedCohort(int archivedEvidenceCount)
        {
            var h = new Harness(Round(1, "roi")); var result = h.Register(h.Four());
            result.ObservedDeviceCount = archivedEvidenceCount; result.TbdCount = 0;
            result.UnresolvedDeviceCount = 0; result.Resolved = true;
            result.CohortAssessmentValid = true; result.CohortDeviceCount = 0;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            Assert.IsTrue(h.Scheduler.GetProgress("roi").Retired);
            Assert.IsTrue(h.Scheduler.GetProgress("roi").Resolved);
            Assert.AreEqual(4, h.Scheduler.CompletedActions.Count);
        }

        [Test]
        public void TechnicalEmptyAssessmentCannotRetireByZeroCandidateCounts()
        {
            var h = new Harness(Round(1, "roi")); var result = h.Register(h.Four());
            result.ObservedDeviceCount = 0; result.TbdCount = 0;
            result.UnresolvedDeviceCount = 0; result.Resolved = false;
            result.CohortAssessmentValid = false; result.CohortDeviceCount = 0;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Resolved);
            Assert.AreEqual(AdaptiveStudyState.Cooldown, h.Scheduler.State);
        }

        [TestCase(0)]
        [TestCase(.99)]
        public void FourthObservedExitEntersNextPhaseAtTailBoundaryWithThreeHundredSeconds(double callbackLag)
        {
            var h = new Harness(Round(1, "roi"));
            for (int i = 0; i < 3; i++) h.Complete();
            var fourth = h.Complete(callbackLag);
            Assert.AreEqual(AdaptiveStudyState.ObservationTail, h.Scheduler.State);
            Assert.AreEqual(fourth.CompletedAt + 10, h.Scheduler.Deadline);
            Assert.AreEqual(1, h.Scheduler.PhaseIndex);
            Assert.AreEqual(4, h.Scheduler.RepetitionIndex, "The completed fourth repetition remains displayed during its observation tail.");
            Assert.AreEqual(4, h.Scheduler.GetProgress("roi").RepetitionIndex);
            h.Now = fourth.CompletedAt + 9.999; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.ObservationTail, h.Scheduler.State);
            Assert.AreEqual(4, h.Scheduler.RepetitionIndex);
            Assert.AreEqual(4, h.Scheduler.GetProgress("roi").RepetitionIndex);
            Assert.IsEmpty(h.Scheduler.DueCheckpoints);
            h.Now = fourth.CompletedAt + 10; h.Scheduler.Tick();
            Assert.AreEqual(2, h.Scheduler.PhaseIndex);
            Assert.AreEqual(1, h.Scheduler.RepetitionIndex);
            Assert.AreEqual(1, h.Scheduler.GetProgress("roi").RepetitionIndex);
            Assert.AreEqual(60, h.Scheduler.IntervalSeconds);
            Assert.AreEqual(AdaptiveStudyState.Cooldown, h.Scheduler.State);
            Assert.AreEqual(300, h.Scheduler.RemainingSeconds);
            Assert.AreEqual(fourth.CompletedAt + 310, h.Scheduler.Deadline);
            Assert.AreEqual(fourth.ObservationDeadline, h.Scheduler.GetProgress("roi").PhaseActivatedAt);
            Assert.AreEqual("phase_observation_boundary", h.Scheduler.CooldownAnchorReason);
            CollectionAssert.AreEqual(new[] { fourth }, h.Scheduler.DueCheckpoints);
            Assert.IsNull(h.Scheduler.DecisionAvailableAt);
        }

        [Test]
        public void NoResultOrCheckpointAcknowledgementIsNeededAtNextActionDeadline()
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four();
            h.Now = fourth.CompletedAt + 310; h.Scheduler.Tick();
            Assert.AreEqual(2, h.Scheduler.PhaseIndex);
            Assert.AreEqual(AdaptiveStudyState.Ready, h.Scheduler.State);
            Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            CollectionAssert.AreEqual(new[] { fourth }, h.Scheduler.DueCheckpoints);
            Assert.AreEqual(0, h.Scheduler.GetProgress("roi").PendingAnalysisJobs);
            Assert.IsNull(h.Scheduler.GetProgress("roi").LastAcceptedDecision);
        }

        [Test]
        public void LatePhaseOneTbdAtFortyKeepsTwoSeventyAndRepeatedCallbacksCannotMoveDeadline()
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four();
            var result = h.Register(fourth); h.Boundary(fourth);
            h.Now = fourth.CompletedAt + 40;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            Assert.AreEqual(2, h.Scheduler.PhaseIndex);
            Assert.AreEqual(270, h.Scheduler.RemainingSeconds);
            Assert.AreEqual(fourth.ObservationDeadline, h.Scheduler.CooldownAnchor);
            Assert.AreEqual(h.Now, h.Scheduler.LastResultReceivedAt);
            Assert.AreEqual(fourth.ObservationDeadline, h.Scheduler.PhaseActivatedAt);
            for (int i = 0; i < 5; i++) h.Scheduler.Tick();
            Assert.IsFalse(h.Scheduler.ApplyResult(result));
            Assert.AreEqual(270, h.Scheduler.RemainingSeconds);
            Assert.AreEqual(1, h.Scheduler.GetProgress("roi").LastAcceptedDecision.PhaseIndex);
        }

        [TestCase(2, 60)]
        [TestCase(3, 120)]
        [TestCase(4, 240)]
        public void LaterPhaseOrdinaryIntervalsAndEveryTailContinueWithoutResults(int phase, int interval)
        {
            var h = new Harness(Round(1, "roi"));
            for (int p = 1; p < phase; p++) h.Boundary(h.Four());
            for (int repetition = 1; repetition <= 3; repetition++)
            {
                var action = h.Complete();
                Assert.AreEqual(phase, action.PhaseIndex);
                Assert.AreEqual(repetition, action.RepetitionIndex);
                Assert.AreEqual("post_action", action.CheckpointType);
                Assert.AreEqual(action.CompletedAt + 10, action.ObservationDeadline);
                Assert.AreEqual(action.CompletedAt + interval, h.Scheduler.Deadline);
                h.Now = action.ObservationDeadline; h.Scheduler.Tick();
                CollectionAssert.Contains(h.Scheduler.DueCheckpoints, action);
                Assert.AreEqual(action.CompletedAt + interval, h.Scheduler.Deadline);
            }
            var fourth = h.Complete();
            Assert.AreEqual("phase_end", fourth.CheckpointType);
            h.Boundary(fourth);
            Assert.AreEqual(phase == 4 ? AdaptiveStudyState.Complete : AdaptiveStudyState.Cooldown, h.Scheduler.State);
            if (phase < 4) Assert.AreEqual(300, h.Scheduler.RemainingSeconds);
            else Assert.IsTrue(h.Scheduler.GetProgress("roi").Exhausted);
        }

        [Test]
        public void MultiRoiTraversalUsesLowestPhaseThenStableTargetOrderWithIndependentCounts()
        {
            var h = new Harness(Round(1, "b", "a"));
            var fourthA = h.Four(); h.Boundary(fourthA);
            Assert.AreEqual(2, h.Scheduler.GetPhaseIndex("a"));
            Assert.AreEqual(1, h.Scheduler.GetPhaseIndex("b"));
            Assert.AreEqual("b", h.Scheduler.CurrentSpaceId);
            Assert.AreEqual(0, h.Scheduler.CompletedForSpace("b"));
            Assert.AreEqual(fourthA.CompletedAt + 90, h.Scheduler.Deadline);
            Assert.AreEqual("first_roi_clean_baseline", h.Scheduler.WaitingReason);
            var fourthB = h.Four(); h.Boundary(fourthB);
            Assert.AreEqual("a", h.Scheduler.CurrentSpaceId);
            Assert.AreEqual(2, h.Scheduler.GetPhaseIndex("a"));
            Assert.AreEqual(2, h.Scheduler.GetPhaseIndex("b"));
            CollectionAssert.AreEqual(Enumerable.Repeat("a", 4).Concat(Enumerable.Repeat("b", 4)),
                h.Scheduler.CompletedActions.Select(a => a.SpaceId));
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 1, 2, 3, 4 }, h.Scheduler.CompletedActions.Select(a => a.RepetitionIndex));
            Assert.AreEqual(fourthA.ObservationDeadline, h.Scheduler.GetProgress("a").CooldownAnchor);
            Assert.AreEqual(Math.Max(fourthA.ObservationDeadline + 300, fourthB.CompletedAt + 60), h.Scheduler.Deadline);
        }

        [Test]
        public void AnotherRoiActionAddsCleanIntervalLowerBoundWithoutResettingFixedCooldownAnchor()
        {
            var h = new Harness(Round(1, "a", "b"));
            var a = h.Four(); h.Boundary(a);
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("b", h.Now));
            h.Now += 600;
            Assert.IsTrue(h.Scheduler.TryCompleteAction("b", h.Now, out var b));
            Assert.AreEqual(a.ObservationDeadline, h.Scheduler.GetProgress("a").CooldownAnchor);
            Assert.AreEqual(b.CompletedAt + 60, h.Scheduler.GetProgress("a").NextEligibleAt);
            Assert.Greater(h.Scheduler.GetProgress("a").NextEligibleAt, a.ObservationDeadline + 300);
            Assert.AreEqual(b.CompletedAt + 30, h.Scheduler.Deadline);
            Assert.AreEqual("b", h.Scheduler.CurrentSpaceId);
        }

        [Test]
        public void OldPhaseCheckpointCanRegisterAfterNewActionAndNewerRequestDoesNotStarveItsDecision()
        {
            var h = new Harness(Round(1, "roi")); var old = h.Four(); h.Boundary(old);
            var newerAction = h.Complete();
            var newer = h.Register(newerAction);
            var older = h.Register(old);
            Assert.AreEqual(2, h.Scheduler.GetProgress("roi").PendingAnalysisJobs);
            older.TbdCount = 0;
            Assert.IsTrue(h.Scheduler.ApplyResult(older));
            Assert.IsTrue(h.Scheduler.GetProgress("roi").Retired);
            Assert.AreEqual(old.PhaseIndex, h.Scheduler.GetProgress("roi").LastAcceptedDecision.PhaseIndex);
            Assert.AreEqual(1, h.Scheduler.GetProgress("roi").PendingAnalysisJobs);
            Assert.AreEqual(2, newer.PhaseIndex);
            Assert.AreEqual(5, h.Scheduler.CompletedActions.Count);
        }

        [Test]
        public void NewerAcceptedDecisionRejectsOlderConflictingReplyButRequestsAloneDoNot()
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four();
            var old = h.Register(fourth); h.Boundary(fourth);
            var current = h.Register(h.Complete());
            Assert.IsTrue(h.Scheduler.ApplyResult(current));
            old.TbdCount = 0;
            Assert.IsFalse(h.Scheduler.ApplyResult(old));
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            Assert.AreEqual(current.CheckpointId, h.Scheduler.GetProgress("roi").LastAcceptedDecision.CheckpointId);
            current.TbdCount = 0;
            Assert.AreEqual(1, h.Scheduler.GetProgress("roi").LastAcceptedDecision.TbdCount, "Accepted provenance is detached from caller mutation.");
        }

        [Test]
        public void NewerAcceptedInvalidEvidenceSupersedesOlderResolvingReply()
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four();
            var old = h.Register(fourth); h.Boundary(fourth);
            var newer = h.Register(h.Complete()); newer.Quality = "invalid_statistics";
            Assert.IsTrue(h.Scheduler.ApplyResult(newer));
            old.TbdCount = 0;
            Assert.IsFalse(h.Scheduler.ApplyResult(old));
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            Assert.AreEqual(newer.CheckpointId, h.Scheduler.GetProgress("roi").LastAcceptedDecision.CheckpointId);
            Assert.AreEqual(0, h.Scheduler.GetProgress("roi").PendingAnalysisJobs);
        }

        [TestCase("session")]
        [TestCase("round")]
        [TestCase("space")]
        [TestCase("phase")]
        [TestCase("checkpoint")]
        [TestCase("endpoint")]
        [TestCase("version")]
        public void ImmutableJobScopeStillRejectsForeignResponses(string changed)
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four();
            var result = h.Register(fourth); h.Boundary(fourth);
            switch (changed)
            {
                case "session": result.SessionId = "other"; break;
                case "round": result.RoundId++; break;
                case "space": result.SpaceId = "safe"; break;
                case "phase": result.PhaseIndex++; break;
                case "checkpoint": result.CheckpointId = "other"; break;
                case "endpoint": result.SampleEndIndex++; break;
                case "version": result.AnalysisVersion = "other"; break;
            }
            Assert.IsFalse(h.Scheduler.ApplyResult(result));
            Assert.AreEqual(2, h.Scheduler.PhaseIndex);
            Assert.IsNull(h.Scheduler.GetProgress("roi").LastAcceptedDecision);
            Assert.AreEqual(300, h.Scheduler.RemainingSeconds);
        }

        [Test]
        public void SameRoiResolvingResultDuringActiveActionRetiresOnlyAfterRealExitAndFinalTail()
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four(); var result = h.Register(fourth);
            h.Boundary(fourth); h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            double actualEntry = h.Now; result.TbdCount = 0; result.UnresolvedDeviceCount = 0; result.Resolved = true;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            Assert.AreEqual(AdaptiveStudyState.Active, h.Scheduler.State);
            Assert.AreEqual("roi", h.Scheduler.ActiveSpaceId);
            Assert.IsTrue(h.Scheduler.GetProgress("roi").RetirementPending);
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            h.Now += 8;
            Assert.IsTrue(h.Scheduler.TryCompleteAction("roi", h.Now, out var completed));
            Assert.AreEqual(actualEntry, completed.StartedAt);
            Assert.AreEqual(8, completed.CompletedAt - completed.StartedAt);
            Assert.IsTrue(h.Scheduler.GetProgress("roi").Retired);
            Assert.IsFalse(h.Scheduler.GetProgress("roi").RetirementPending);
            Assert.AreEqual(AdaptiveStudyState.ObservationTail, h.Scheduler.State);
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now));
            h.Now = completed.ObservationDeadline; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Complete, h.Scheduler.State);
            CollectionAssert.Contains(h.Scheduler.DueCheckpoints, completed);
        }

        [TestCase("invalid_statistics")]
        [TestCase("unassessed_devices")]
        [TestCase("valid")]
        public void NewerAcceptedUnresolvedOutcomeCancelsPendingRetirementBeforeRealExit(string quality)
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four();
            var older = h.Register(fourth); h.Boundary(fourth);
            var newer = h.Register(h.Complete());
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            older.TbdCount = 0; Assert.IsTrue(h.Scheduler.ApplyResult(older));
            Assert.IsTrue(h.Scheduler.GetProgress("roi").RetirementPending);
            newer.Quality = quality; newer.UnresolvedDeviceCount = 1; newer.Resolved = false;
            Assert.IsTrue(h.Scheduler.ApplyResult(newer));
            Assert.IsFalse(h.Scheduler.GetProgress("roi").RetirementPending);
            Assert.AreEqual(AdaptiveStudyState.Active, h.Scheduler.State);
            h.Now += 2;
            Assert.IsTrue(h.Scheduler.TryCompleteAction("roi", h.Now, out _));
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            Assert.AreEqual(2, h.Scheduler.CompletedForSpace("roi"));
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
        }

        [Test]
        public void NewRequestAloneCannotCancelPendingRetirement()
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four();
            var older = h.Register(fourth); h.Boundary(fourth);
            var newerAction = h.Complete();
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            older.TbdCount = 0; Assert.IsTrue(h.Scheduler.ApplyResult(older));
            h.Register(newerAction);
            Assert.IsTrue(h.Scheduler.GetProgress("roi").RetirementPending);
            Assert.AreEqual(AdaptiveStudyState.Active, h.Scheduler.State);
            h.Now += 2; Assert.IsTrue(h.Scheduler.TryCompleteAction("roi", h.Now, out _));
            Assert.IsTrue(h.Scheduler.GetProgress("roi").Retired);
        }

        [Test]
        public void MistakeAfterPendingRetirementRequiresResetThenRetiresWithoutAnotherRepetition()
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four();
            var result = h.Register(fourth); h.Boundary(fourth);
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            result.TbdCount = 0; Assert.IsTrue(h.Scheduler.ApplyResult(result));
            h.Now += 3; h.Scheduler.InvalidateAction("mistake");
            Assert.IsTrue(h.Scheduler.RetryRequired);
            Assert.IsTrue(h.Scheduler.GetProgress("roi").RetirementPending);
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            h.Now += 90; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Idle, h.Scheduler.State);
            Assert.IsTrue(h.Scheduler.RetryInvalidAction());
            Assert.IsTrue(h.Scheduler.GetProgress("roi").Retired);
            Assert.IsFalse(h.Scheduler.GetProgress("roi").RetirementPending);
            Assert.AreEqual(AdaptiveStudyState.Idle, h.Scheduler.State, "Let coordinator close uncertainty before its next scheduler Tick.");
            h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Complete, h.Scheduler.State);
            Assert.AreEqual(4, h.Scheduler.CompletedActions.Count);
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now));
        }

        [Test]
        public void NormalCaptureStoppingCannotRewriteCompletedParticipantSchedule()
        {
            var h = new Harness(Round(1, "roi")); var result = h.Register(h.Four());
            result.TbdCount = 0; Assert.IsTrue(h.Scheduler.ApplyResult(result));
            Assert.AreEqual(AdaptiveStudyState.Complete, h.Scheduler.State);
            h.Scheduler.Interrupt("normal_capture_stopping");
            Assert.AreEqual(AdaptiveStudyState.Complete, h.Scheduler.State);
            Assert.IsNull(h.Scheduler.ErrorCode);
        }

        [Test]
        public void NewerResolvingOutcomeDuringMistakeStillRequiresExplicitReset()
        {
            var h = new Harness(Round(1, "roi")); var older = h.Register(h.Four());
            h.Scheduler.Tick(); var newer = h.Register(h.Complete());
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            older.TbdCount = 0; Assert.IsTrue(h.Scheduler.ApplyResult(older));
            h.Now += 3; h.Scheduler.InvalidateAction("mistake");
            newer.TbdCount = 0; Assert.IsTrue(h.Scheduler.ApplyResult(newer));
            Assert.IsTrue(h.Scheduler.RetryRequired);
            Assert.IsTrue(h.Scheduler.GetProgress("roi").RetirementPending);
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            Assert.AreEqual(AdaptiveStudyState.Idle, h.Scheduler.State);
            Assert.IsTrue(h.Scheduler.RetryInvalidAction()); h.Scheduler.Tick();
            Assert.IsTrue(h.Scheduler.GetProgress("roi").Retired);
            Assert.AreEqual(5, h.Scheduler.CompletedActions.Count);
        }

        [Test]
        public void NewUnassessedEvidenceRestoresOnlyRemainingCurrentRoundActionsWithoutPreemptingOtherRoi()
        {
            var h = new Harness(Round(1, "a", "b")); var firstA = h.Four();
            var older = h.Register(firstA); h.Boundary(firstA);
            h.Boundary(h.Four());
            var newer = h.Register(h.Complete());
            older.TbdCount = 0; Assert.IsTrue(h.Scheduler.ApplyResult(older));
            Assert.IsTrue(h.Scheduler.GetProgress("a").Retired);
            Assert.IsTrue(h.Scheduler.GetProgress("a").Resolved);
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("b", h.Now));
            var a = h.Scheduler.GetProgress("a");
            double anchor = a.CooldownAnchor, deadline = a.NextEligibleAt;
            newer.Quality = "unassessed_devices"; newer.TbdCount = 0; newer.UnresolvedDeviceCount = 1; newer.Resolved = false;
            Assert.IsTrue(h.Scheduler.ApplyResult(newer));
            Assert.IsFalse(a.Retired); Assert.IsFalse(a.Resolved);
            Assert.AreEqual("b", h.Scheduler.ActiveSpaceId);
            Assert.AreEqual(AdaptiveStudyState.Active, h.Scheduler.State);
            Assert.AreEqual(2, a.PhaseIndex); Assert.AreEqual(1, a.CompletedInPhase);
            Assert.AreEqual(anchor, a.CooldownAnchor); Assert.AreEqual(deadline, a.NextEligibleAt);
            CollectionAssert.Contains(h.Scheduler.UnresolvedSpaceIds, "a");
        }

        [Test]
        public void NewUnassessedEvidenceAfterRoundChangeReportsUnresolvedWithoutRewindingGraph()
        {
            var h = new Harness(Round(1, "a"), Round(2, "b")); var fourth = h.Four();
            var older = h.Register(fourth); h.Boundary(fourth);
            var newer = h.Register(h.Complete());
            older.TbdCount = 0; Assert.IsTrue(h.Scheduler.ApplyResult(older));
            Assert.AreEqual(2, h.Scheduler.CurrentRound.RoundId);
            double nextRoundDeadline = h.Scheduler.Deadline;
            newer.Quality = "unassessed_devices"; newer.TbdCount = 0; newer.UnresolvedDeviceCount = 1; newer.Resolved = false;
            Assert.IsTrue(h.Scheduler.ApplyResult(newer));
            Assert.IsTrue(h.Scheduler.GetProgress("a").Retired, "Future actions remain removed after the round transition.");
            Assert.IsFalse(h.Scheduler.GetProgress("a").Resolved, "Latest evidence remains unresolved despite prior scheduling retirement.");
            Assert.AreEqual(2, h.Scheduler.CurrentRound.RoundId);
            Assert.AreEqual("b", h.Scheduler.CurrentSpaceId);
            Assert.AreEqual(nextRoundDeadline, h.Scheduler.Deadline);
            Assert.AreEqual(2, h.Scheduler.GetPhaseIndex("a"));
            Assert.AreEqual(1, h.Scheduler.CompletedForSpace("a"));
        }

        [Test]
        public void ResolvingOtherRoiDoesNotChangeActiveActionOrUntestedRound()
        {
            var h = new Harness(Round(1, "a", "b"), Round(2, "c")); var fourth = h.Four();
            var result = h.Register(fourth); h.Boundary(fourth); h.Ready();
            Assert.IsTrue(h.Scheduler.TryBeginAction("b", h.Now));
            result.TbdCount = 0;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            Assert.AreEqual(AdaptiveStudyState.Active, h.Scheduler.State);
            Assert.AreEqual("b", h.Scheduler.ActiveSpaceId);
            Assert.IsTrue(h.Scheduler.GetProgress("a").Retired);
            Assert.IsFalse(h.Scheduler.GetProgress("b").Retired);
            Assert.AreEqual(1, h.Scheduler.GetProgress("b").PhaseIndex);
            Assert.AreEqual(0, h.Scheduler.GetProgress("c").CompletedInPhase);
            h.Now += 2; Assert.IsTrue(h.Scheduler.TryCompleteAction("b", h.Now, out _));
            Assert.AreEqual(2, h.Scheduler.RepetitionIndex);
            Assert.AreEqual("b", h.Scheduler.CurrentSpaceId);
        }

        [TestCase("invalid_statistics")]
        [TestCase("no_eligible_traffic")]
        [TestCase("timing_invalid")]
        [TestCase("unassessed_devices")]
        [TestCase("insufficient_action_history")]
        public void InvalidCompletedEvidenceContinuesUnresolvedWithoutResultBarrier(string quality)
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four(); var result = h.Register(fourth);
            result.Quality = quality; result.TbdCount = 0; result.Resolved = false;
            h.Now = fourth.CompletedAt + 40;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            Assert.AreEqual(2, h.Scheduler.PhaseIndex);
            Assert.AreEqual(270, h.Scheduler.RemainingSeconds);
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            Assert.AreEqual(quality, h.Scheduler.GetProgress("roi").AnalysisQuality);
            h.Now = fourth.CompletedAt + 310; h.Scheduler.Tick();
            Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
        }

        [TestCase("empty")]
        [TestCase("failed")]
        [TestCase("unassessed")]
        [TestCase("server_unresolved")]
        public void NumericZeroTbdCannotRetireWithoutCompleteValidEvidence(string evidence)
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four(); var result = h.Register(fourth);
            result.TbdCount = 0;
            if (evidence == "empty") result.ObservedDeviceCount = 0;
            if (evidence == "failed") result.Succeeded = false;
            if (evidence == "unassessed") result.UnresolvedDeviceCount = 1;
            if (evidence == "server_unresolved") result.Resolved = false;
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            Assert.AreEqual(2, h.Scheduler.PhaseIndex);
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
        }

        [Test]
        public void DeferredCheckpointIsAvailabilityEvidenceAndCannotChangeTimersOrInventResults()
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four(); var result = h.Register(fourth);
            h.Boundary(fourth); double deadline = h.Scheduler.Deadline;
            h.Now += 32;
            Assert.IsTrue(h.Scheduler.MarkCheckpointDeferred(result.CheckpointId));
            Assert.IsFalse(h.Scheduler.MarkCheckpointDeferred(result.CheckpointId));
            Assert.AreEqual(deadline, h.Scheduler.Deadline);
            Assert.IsNull(h.Scheduler.GetProgress("roi").LastAcceptedDecision);
            Assert.IsFalse(h.Scheduler.GetProgress("roi").Retired);
            var continuation = h.Scheduler.ContinuationsWithoutResult.Single();
            Assert.AreEqual("checkpoint_deferred", continuation.Reason);
            Assert.AreEqual(1, continuation.PhaseIndex);
            Assert.AreEqual(result.CheckpointId, continuation.CheckpointId);
            h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
        }

        [Test]
        public void FourPhaseMaximumExhaustsEachRoiIndependentlyWithoutAnyResults()
        {
            var h = new Harness(Round(1, "a", "b"));
            for (int phase = 1; phase <= 4; phase++)
                foreach (string roi in new[] { "a", "b" })
                {
                    var fourth = h.Four();
                    Assert.AreEqual(roi, fourth.SpaceId);
                    Assert.AreEqual(phase, fourth.PhaseIndex);
                    h.Boundary(fourth);
                    if (phase == 4 && roi == "a")
                    {
                        Assert.IsTrue(h.Scheduler.GetProgress("a").Exhausted);
                        Assert.IsFalse(h.Scheduler.GetProgress("b").Exhausted);
                        Assert.AreEqual("b", h.Scheduler.CurrentSpaceId);
                    }
                }
            Assert.AreEqual(AdaptiveStudyState.Complete, h.Scheduler.State);
            Assert.AreEqual(32, h.Scheduler.CompletedActions.Count);
            CollectionAssert.AreEqual(new[] { 30.0, 60.0, 120.0, 240.0 }, h.Scheduler.CompletedActions.Select(a => a.IntervalSeconds).Distinct());
            Assert.AreEqual(26, h.Scheduler.DueCheckpoints.Count);
            Assert.IsTrue(h.Scheduler.RoiProgress.All(r => r.Exhausted && !r.Retired));
            CollectionAssert.AreEqual(new[] { "a", "b" }, h.Scheduler.UnresolvedSpaceIds);
            CollectionAssert.AreEqual(new[] { 1 }, h.Scheduler.ExhaustedRoundIds);
        }

        [Test]
        public void RoundTransitionUsesActualGraphChangeAndRetainsOldRoundJobs()
        {
            var h = new Harness(new AdaptiveStudyRound(1, new[] { "a" }, new[] { "b" }),
                new AdaptiveStudyRound(2, new[] { "b" }, new[] { "a" }));
            var fourth = h.Four(); var pending = h.Register(fourth);
            for (int phase = 1; phase <= 4; phase++)
            { h.Boundary(fourth); if (phase < 4) fourth = h.Four(); }
            Assert.AreEqual(2, h.Scheduler.CurrentRound.RoundId);
            Assert.AreEqual(300, h.Scheduler.RemainingSeconds);
            Assert.AreEqual(fourth.ObservationDeadline, h.Scheduler.GetProgress("b").CooldownAnchor);
            double nextRoundDeadline = h.Scheduler.Deadline;
            pending.TbdCount = 0;
            Assert.IsTrue(h.Scheduler.ApplyResult(pending), "An older-round registered result remains attributable without changing the current graph.");
            Assert.IsTrue(h.Scheduler.GetProgress("a").Retired);
            Assert.AreEqual("b", h.Scheduler.CurrentSpaceId);
            Assert.AreEqual(nextRoundDeadline, h.Scheduler.Deadline);
            Assert.AreEqual(0, h.Scheduler.GetProgress("b").CompletedInPhase);
        }

        [Test]
        public void InvalidAttemptRetriesSameRepetitionAndRetainsCleanBaselineAndObservedClockRules()
        {
            var h = new Harness(Round(1, "roi")); h.Ready();
            Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now)); h.Now += 5;
            h.Scheduler.InvalidateAction("mistake");
            Assert.AreEqual(0, h.Scheduler.CompletedActions.Count);
            Assert.IsTrue(h.Scheduler.RetryRequired);
            Assert.IsNull(h.Scheduler.ActiveSpaceId);
            h.Now += 100; h.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Idle, h.Scheduler.State);
            Assert.IsTrue(h.Scheduler.RetryInvalidAction());
            Assert.AreEqual(h.Now + 90, h.Scheduler.Deadline);
            var accepted = h.Complete(.99);
            Assert.AreEqual(1, accepted.RepetitionIndex);
            Assert.AreEqual(accepted.CompletedAt + 30, h.Scheduler.Deadline);
            h.Ready(); Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now - 2));
            Assert.IsFalse(h.Scheduler.TryBeginAction("roi", h.Now + .01));
        }

        [Test]
        public void NewActionDoesNotInvalidateOldCompletePrefixButTerminalInterruptionRejectsAllJobs()
        {
            var h = new Harness(Round(1, "roi")); var fourth = h.Four(); var result = h.Register(fourth);
            h.Boundary(fourth); h.Ready(); Assert.IsTrue(h.Scheduler.TryBeginAction("roi", h.Now));
            Assert.IsTrue(h.Scheduler.ApplyResult(result));
            Assert.AreEqual(AdaptiveStudyState.Active, h.Scheduler.State);
            h.Scheduler.Interrupt("app_paused");
            h.Now += 1; Assert.IsFalse(h.Scheduler.TryCompleteAction("roi", h.Now, out _));
            Assert.IsFalse(h.Scheduler.ApplyResult(result));
            Assert.IsEmpty(h.Scheduler.DueCheckpoints);
            Assert.AreEqual(4, h.Scheduler.CompletedActions.Count);
            var other = new Harness(Round(1, "roi")); other.Ready(); other.Now--;
            other.Scheduler.Tick();
            Assert.AreEqual(AdaptiveStudyState.Interrupted, other.Scheduler.State);
            Assert.AreEqual("MONOTONIC_CLOCK_INVALID", other.Scheduler.ErrorCode);
        }

        [Test]
        public void HistoricalWaitingPolicyStillRequiresExplicitLocationReport()
        {
            var round = new AdaptiveStudyRound(1, new[] { "roi" }, "safe",
                new Dictionary<string, string[]> { ["roi"] = new[] { "safe", "roi" } });
            var h = new Harness(round); h.Now = 300; h.Scheduler.Tick();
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
