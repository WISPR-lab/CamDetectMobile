using System;
using System.Collections.Generic;
using System.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public enum AdaptiveStudyState { NotStarted, Cooldown, Ready, Active, Idle, AwaitingAnalysis, Complete, Interrupted, ObservationTail }

    /// <summary>Round roles are detached from the immutable session-wide channel map.</summary>
    public sealed class AdaptiveStudyRound
    {
        public int RoundId { get; }
        public IReadOnlyList<string> TargetSpaceIds { get; }
        public IReadOnlyList<string> SafeSpaceIds { get; }
        public int WaitingPolicyVersion { get; }
        // Historical policy only; new sessions never select a waiting node or route.
        public string WaitingSpaceId { get; }
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Routes { get; }

        public AdaptiveStudyRound(int roundId, IEnumerable<string> targets, string waitingSpaceId,
            IDictionary<string, string[]> routes)
        {
            var ordered = targets?.OrderBy(id => id, StringComparer.Ordinal).ToArray();
            if (roundId < 1 || ordered == null || ordered.Length == 0 || ordered.Any(string.IsNullOrEmpty) ||
                ordered.Distinct(StringComparer.Ordinal).Count() != ordered.Length ||
                string.IsNullOrEmpty(waitingSpaceId) || ordered.Contains(waitingSpaceId) || routes == null)
                throw new ArgumentException("ADAPTIVE_ROUND_INVALID");
            var detached = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (string target in ordered)
            {
                if (!routes.TryGetValue(target, out string[] route) || route == null || route.Length < 2 ||
                    route[0] != waitingSpaceId || route[route.Length - 1] != target ||
                    route.Take(route.Length - 1).Any(ordered.Contains) ||
                    route.Any(string.IsNullOrEmpty) || route.Distinct().Count() != route.Length)
                    throw new ArgumentException("NO_SAFE_WAITING_ROUTE");
                detached[target] = Array.AsReadOnly((string[])route.Clone());
            }
            RoundId = roundId;
            TargetSpaceIds = Array.AsReadOnly(ordered);
            WaitingSpaceId = waitingSpaceId;
            WaitingPolicyVersion = 1;
            SafeSpaceIds = Array.AsReadOnly(new[] { waitingSpaceId });
            Routes = new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<string>>(detached);
        }

        public AdaptiveStudyRound(int roundId, IEnumerable<string> targets, IEnumerable<string> safeSpaceIds)
        {
            var ordered = targets?.OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var safe = safeSpaceIds?.OrderBy(id => id, StringComparer.Ordinal).ToArray();
            if (roundId < 1 || ordered == null || ordered.Length == 0 || safe == null || safe.Length == 0 ||
                ordered.Any(string.IsNullOrEmpty) || safe.Any(string.IsNullOrEmpty) ||
                ordered.Distinct().Count() != ordered.Length || safe.Distinct().Count() != safe.Length || ordered.Intersect(safe).Any())
                throw new ArgumentException("ADAPTIVE_ROUND_INVALID");
            RoundId = roundId;
            TargetSpaceIds = Array.AsReadOnly(ordered);
            SafeSpaceIds = Array.AsReadOnly(safe);
            WaitingPolicyVersion = 2;
            Routes = new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<string>>(
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal));
        }
    }

    public sealed class AdaptiveCompletedAction
    {
        public int RoundId { get; internal set; }
        public int PhaseIndex { get; internal set; }
        public string SpaceId { get; internal set; }
        public int RepetitionIndex { get; internal set; }
        public int GlobalActionId { get; internal set; }
        public double StartedAt { get; internal set; }
        public double CompletedAt { get; internal set; }
        public double IntervalSeconds { get; internal set; }
        // Start of this valid action minus completion of the previous valid action
        // for this ROI; null for its first action. Failed attempts remain in events.
        public double? ActualPerRoiInterval { get; internal set; }
        public string CheckpointType { get; internal set; }
        public double ObservationDeadline { get; internal set; }
        internal bool CheckpointRegistered;
        internal int ActivityGeneration;
    }

    public sealed class AdaptiveStudyResult
    {
        public string SessionId, SpaceId, CheckpointId, AnalysisVersion, Quality;
        public int RoundId, PhaseIndex, SampleEndIndex, ObservedDeviceCount, TbdCount;
        public bool Succeeded;
        public int? UnresolvedDeviceCount;
        public bool? Resolved;
        public bool? CohortAssessmentValid;
        public int? CohortDeviceCount;
    }

    /// <summary>Participant progress for one immutable target channel. Background
    /// work is counted independently and never grants permission for an action.</summary>
    public sealed class AdaptiveRoiProgress
    {
        public string SpaceId { get; internal set; }
        public int RoundId { get; internal set; }
        public int PhaseIndex { get; internal set; } = 1;
        public int IntervalSeconds { get; internal set; } = MultiRoomAdaptiveStudyScheduler.DefaultIntervalSeconds;
        public int CompletedInPhase { get; internal set; }
        public int RepetitionIndex => Math.Min(MultiRoomAdaptiveStudyScheduler.ActionsPerPhase, CompletedInPhase + 1);
        public double NextEligibleAt { get; internal set; }
        public double PhaseActivatedAt { get; internal set; }
        public double CooldownAnchor { get; internal set; }
        public string CooldownAnchorReason { get; internal set; }
        public double? ObservationDeadline { get; internal set; }
        public double? LastPhaseBoundaryAt { get; internal set; }
        public double? PhaseBoundaryAt => ObservationDeadline ?? LastPhaseBoundaryAt;
        public double? LastResultReceivedAt { get; internal set; }
        public AdaptiveStudyResult LastAcceptedDecision { get; internal set; }
        public int PendingAnalysisJobs { get; internal set; }
        public bool Retired { get; internal set; }
        // Scheduling disposition and latest evidence are separate: a late
        // unresolved result cannot rewind a round that has already finished.
        public bool Resolved => AnalysisQuality == "valid" && LastAcceptedDecision != null &&
            LastAcceptedDecision.Succeeded && (LastAcceptedDecision.CohortAssessmentValid == true ||
                LastAcceptedDecision.CohortAssessmentValid == null && LastAcceptedDecision.ObservedDeviceCount > 0) &&
            LastAcceptedDecision.TbdCount == 0 && (LastAcceptedDecision.UnresolvedDeviceCount ?? LastAcceptedDecision.TbdCount) == 0 &&
            LastAcceptedDecision.Resolved != false;
        public bool RetirementPending { get; internal set; }
        public bool Exhausted { get; internal set; }
        public bool RetryRequired { get; internal set; }
        public string AnalysisQuality { get; internal set; }
        public AdaptiveStudyState State { get; internal set; } = AdaptiveStudyState.NotStarted;
        internal bool WaitingConfirmed;
        internal double? PreviousCompletion;
    }

    /// <summary>Availability evidence, never a classifier result or a TBD count.</summary>
    public sealed class AdaptiveStudyContinuation
    {
        public string SessionId { get; internal set; }
        public string SpaceId { get; internal set; }
        public string CheckpointId { get; internal set; }
        public int RoundId { get; internal set; }
        public int PhaseIndex { get; internal set; }
        public int SampleEndIndex { get; internal set; }
        public string Decision => "continuation_without_result";
        public string Reason => "checkpoint_deferred";
    }

    /// <summary>
    /// Pure monotonic scheduler for the negotiated analyzed study. The capture-only
    /// smoke schedule and TimerManager do not use this class. Transport, sampling,
    /// checkpoint upload barriers and classifier execution belong to their services.
    /// </summary>
    public sealed class MultiRoomAdaptiveStudyScheduler
    {
        public const int DefaultIntervalSeconds = 30;
        public const int ActionsPerPhase = 4;
        public const int MaximumIntervalSeconds = 300;
        public const int CooldownSeconds = 300;
        public const int FirstRoiBaselineSeconds = 90;
        public const string Profile = "adaptive_round_phase_v1";
        public const string CooldownTimingPolicy = "per_roi_tail_boundary_nonblocking_v1";
        public const double MaximumScanAgeSeconds = 1;

        private sealed class ExpectedResult
        {
            public string CheckpointId, AnalysisVersion, SpaceId;
            public int RoundId, SampleEndIndex, PhaseIndex, RepetitionIndex;
            public bool Applied, Deferred;
        }

        private readonly string sessionId;
        private readonly AdaptiveStudyRound[] rounds;
        private readonly Func<double> clock;
        private readonly double endPadding, postActionDelay;
        private readonly Dictionary<string, AdaptiveRoiProgress> progress = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ExpectedResult> results = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> activityGenerations = new(StringComparer.Ordinal);
        private readonly List<AdaptiveCompletedAction> completed = new();
        private readonly List<int> exhausted = new();
        private readonly List<AdaptiveStudyContinuation> continuations = new();
        private int roundPosition;
        private double lastClock = double.NegativeInfinity, actionStartedAt;
        private double? lastGlobalCompletion;
        private string selectedSpaceId;

        public AdaptiveStudyState State { get; private set; } = AdaptiveStudyState.NotStarted;
        public AdaptiveStudyRound CurrentRound => rounds[roundPosition];
        private AdaptiveRoiProgress Selected => selectedSpaceId != null ? progress[selectedSpaceId] : null;
        public int PhaseIndex => Selected?.PhaseIndex ?? 1;
        public int IntervalSeconds => Selected?.IntervalSeconds ?? DefaultIntervalSeconds;
        public double Deadline { get; private set; }
        // Retained presentation accessors now project the selected ROI. The
        // cooldown starts at its scheduled observation boundary, never a result.
        public double? EligibleCooldownAnchor => null;
        public double? CooldownAnchor => Selected?.CooldownAnchor;
        public string CooldownAnchorReason => Selected?.CooldownAnchorReason;
        public double? LastResultReceivedAt { get; private set; }
        public double? DecisionAvailableAt { get; private set; }
        public double PhaseActivatedAt => Selected?.PhaseActivatedAt ?? 0;
        public bool WaitingConfirmed => Selected?.WaitingConfirmed == true;
        public bool RetryRequired => Selected?.RetryRequired == true;
        public bool UsesAssumedIdleCompliance => CurrentRound.WaitingPolicyVersion == 2;
        public string ActiveSpaceId { get; private set; }
        public string ErrorCode { get; private set; }
        // Historical name used by presentation; this is quality information only.
        public string AnalysisBlockReason => Selected?.AnalysisQuality != "valid" ? Selected?.AnalysisQuality : null;
        public string WaitingReason { get; private set; }
        public int GlobalActionId => completed.Count + 1;
        public IReadOnlyList<AdaptiveCompletedAction> CompletedActions => completed.AsReadOnly();
        public IReadOnlyList<int> ExhaustedRoundIds => exhausted.AsReadOnly();
        public IReadOnlyList<AdaptiveStudyContinuation> ContinuationsWithoutResult => continuations.AsReadOnly();
        public IReadOnlyList<AdaptiveRoiProgress> RoiProgress => rounds.SelectMany(r => r.TargetSpaceIds).Select(id => progress[id]).ToArray();
        public AdaptiveRoiProgress GetProgress(string spaceId) => spaceId != null && progress.TryGetValue(spaceId, out var roi) ? roi : null;
        public int GetPhaseIndex(string spaceId) => GetProgress(spaceId)?.PhaseIndex ?? 1;
        public int GetIntervalSeconds(string spaceId) => GetProgress(spaceId)?.IntervalSeconds ?? DefaultIntervalSeconds;
        public IReadOnlyList<string> UnresolvedSpaceIds => CurrentRound.TargetSpaceIds.Where(id => !progress[id].Resolved).ToArray();
        public string CurrentSpaceId => ActiveSpaceId ?? (Selected != null && !Selected.Retired && !Selected.Exhausted ? selectedSpaceId : null);
        public int RepetitionIndex => CurrentSpaceId == null ? 0 : GetProgress(CurrentSpaceId).RepetitionIndex;
        public double RemainingSeconds => Math.Max(0, Deadline - ReadClock());
        // This controls scheduler exhaustion only. Legacy classifier metadata
        // ReachMaxInterval means interval >= 300, which is false for 30..240.
        public bool IntervalPolicyExhausted => IntervalSeconds * 2 > MaximumIntervalSeconds;
        public IReadOnlyList<AdaptiveCompletedAction> DueCheckpoints
        {
            get
            {
                double now = ReadClock();
                if (State == AdaptiveStudyState.Interrupted) return Array.Empty<AdaptiveCompletedAction>();
                return completed.Where(a => a.CheckpointType != null && !a.CheckpointRegistered && now >= a.ObservationDeadline).ToArray();
            }
        }

        public MultiRoomAdaptiveStudyScheduler(string sessionId, IEnumerable<AdaptiveStudyRound> rounds, Func<double> clock,
            double endPadding = StudyCheckpointTiming.PhaseEndDelaySeconds,
            double postActionDelay = StudyCheckpointTiming.PostActionDelaySeconds)
        {
            this.rounds = rounds?.OrderBy(r => r.RoundId).ToArray();
            if (string.IsNullOrEmpty(sessionId) || this.rounds == null || this.rounds.Length == 0 || clock == null ||
                this.rounds.Select(r => r.RoundId).Distinct().Count() != this.rounds.Length ||
                this.rounds.SelectMany(r => r.TargetSpaceIds).Distinct().Count() != this.rounds.Sum(r => r.TargetSpaceIds.Count) ||
                !Finite(endPadding) || !Finite(postActionDelay) || endPadding < 0 || postActionDelay < 0)
                throw new ArgumentException("ADAPTIVE_SCHEDULE_INVALID");
            this.sessionId = sessionId;
            this.clock = clock;
            this.endPadding = endPadding;
            this.postActionDelay = postActionDelay;
            foreach (var round in this.rounds)
                foreach (string id in round.TargetSpaceIds) progress[id] = new AdaptiveRoiProgress { SpaceId = id, RoundId = round.RoundId };
        }

        public int CompletedForSpace(string spaceId) => GetProgress(spaceId)?.CompletedInPhase ?? 0;

        public void Start()
        {
            if (State != AdaptiveStudyState.NotStarted) throw new InvalidOperationException("STUDY_ALREADY_STARTED");
            double now = ReadClock();
            if (State == AdaptiveStudyState.Interrupted) return;
            BeginRound(now);
        }

        public void Tick()
        {
            double now = ReadClock();
            if (State == AdaptiveStudyState.NotStarted || State == AdaptiveStudyState.Complete ||
                State == AdaptiveStudyState.Interrupted) return;
            AdvancePhaseBoundaries(now);
            if (ActiveSpaceId != null) return;
            SelectParticipantStep(now);
        }

        /// <summary>This is participant self-report, never inferred from a doorway tap.</summary>
        public bool ConfirmWaitingLocation(string spaceId, bool resetQuiet = false)
        {
            if (UsesAssumedIdleCompliance) return false;
            Tick();
            if (State == AdaptiveStudyState.NotStarted || State == AdaptiveStudyState.Complete ||
                State == AdaptiveStudyState.Interrupted || State == AdaptiveStudyState.Active || Selected == null || spaceId != CurrentRound.WaitingSpaceId)
                return false;
            if (resetQuiet)
            {
                bool untested = !Selected.PreviousCompletion.HasValue;
                Selected.NextEligibleAt = Math.Max(Deadline, ReadClock() + (untested ? FirstRoiBaselineSeconds : IntervalSeconds));
                WaitingReason = untested ? "first_roi_clean_baseline" : "invalid_action_quiet_interval";
                State = AdaptiveStudyState.Idle;
            }
            Selected.WaitingConfirmed = true;
            Tick();
            return true;
        }

        /// <summary>Explicit error reset, not an observed exit or a location report.
        /// Its monotonic invocation time anchors the existing first-ROI/phase wait.
        /// The recorder retains invalid activity through this reset boundary.</summary>
        public bool RetryInvalidAction()
        {
            if (!UsesAssumedIdleCompliance || !RetryRequired || State != AdaptiveStudyState.Idle) return false;
            double now = ReadClock();
            if (State == AdaptiveStudyState.Interrupted) return false;
            bool untested = Selected != null && !Selected.PreviousCompletion.HasValue;
            Selected.NextEligibleAt = Deadline = Math.Max(Deadline, now + (untested ? FirstRoiBaselineSeconds : IntervalSeconds));
            WaitingReason = untested ? "first_roi_clean_baseline" : "invalid_action_quiet_interval";
            Selected.RetryRequired = false;
            lastGlobalCompletion = now;
            RefreshQuietDeadlines();
            if (Selected.RetirementPending)
            {
                // A mistake invalidated the active attempt after its older
                // evidence resolved the ROI. The explicit reset closes that
                // uncertainty; do not request a new repetition solely to retire.
                // Leave selection until the coordinator records its reset event.
                Selected.Retired = true;
                Selected.RetirementPending = false;
                Selected.State = AdaptiveStudyState.Complete;
            }
            return true;
        }

        public bool TryBeginAction(string spaceId, double observedAtSeconds)
        {
            Tick();
            double now = ReadClock();
            if (State != AdaptiveStudyState.Ready || spaceId != CurrentSpaceId ||
                !FreshScan(observedAtSeconds, now) || observedAtSeconds < Deadline) return false;
            ActiveSpaceId = spaceId;
            activityGenerations[spaceId] = activityGenerations.TryGetValue(spaceId, out int generation) ? generation + 1 : 1;
            actionStartedAt = observedAtSeconds;
            Selected.WaitingConfirmed = false;
            Selected.State = AdaptiveStudyState.Active;
            State = AdaptiveStudyState.Active;
            return true;
        }

        public bool TryCompleteAction(string spaceId, double observedAtSeconds, out AdaptiveCompletedAction action)
        {
            action = null;
            double now = ReadClock();
            if (State != AdaptiveStudyState.Active || spaceId != ActiveSpaceId ||
                !FreshScan(observedAtSeconds, now) || observedAtSeconds <= actionStartedAt) return false;
            int repetition = CompletedForSpace(spaceId) + 1;
            var roi = progress[spaceId];
            string type = repetition == ActionsPerPhase ? "phase_end" : PhaseIndex > 1 ? "post_action" : null;
            action = new AdaptiveCompletedAction
            {
                RoundId = CurrentRound.RoundId, PhaseIndex = PhaseIndex, SpaceId = spaceId,
                RepetitionIndex = repetition, GlobalActionId = GlobalActionId,
                StartedAt = actionStartedAt, CompletedAt = observedAtSeconds, IntervalSeconds = IntervalSeconds,
                ActualPerRoiInterval = roi.PreviousCompletion.HasValue ? actionStartedAt - roi.PreviousCompletion.Value : (double?)null,
                CheckpointType = type,
                ActivityGeneration = activityGenerations[spaceId],
                ObservationDeadline = observedAtSeconds + (type == "phase_end" ? endPadding : postActionDelay)
            };
            completed.Add(action);
            roi.CompletedInPhase = repetition;
            roi.PreviousCompletion = lastGlobalCompletion = observedAtSeconds;
            ActiveSpaceId = null;
            roi.NextEligibleAt = observedAtSeconds + roi.IntervalSeconds;
            roi.WaitingConfirmed = false;
            roi.State = AdaptiveStudyState.Idle;
            if (repetition == ActionsPerPhase)
            { roi.NextEligibleAt = action.ObservationDeadline; roi.ObservationDeadline = action.ObservationDeadline; roi.State = AdaptiveStudyState.ObservationTail; }
            if (roi.RetirementPending) { roi.Retired = true; roi.RetirementPending = false; roi.State = AdaptiveStudyState.Complete; }
            // Keep repeated actions anchored to this ROI's accepted exit.
            // Only an untested ROI needs the separate clean-baseline wait.
            RefreshQuietDeadlines();
            State = roi.State;
            SelectParticipantStep(now);
            return true;
        }

        public bool RegisterCheckpoint(AdaptiveCompletedAction action, string checkpointId, int sampleEndIndex, string analysisVersion)
        {
            double now = ReadClock();
            if (State == AdaptiveStudyState.Interrupted || action == null || !completed.Contains(action) ||
                action.CheckpointType == null ||
                action.CheckpointRegistered || now < action.ObservationDeadline || string.IsNullOrEmpty(checkpointId) ||
                sampleEndIndex < 0 || string.IsNullOrEmpty(analysisVersion)) return false;
            string key = ResultKey(checkpointId, action.SpaceId);
            if (results.ContainsKey(key)) return false;
            action.CheckpointRegistered = true;
            results[key] = new ExpectedResult
            {
                CheckpointId = checkpointId, SampleEndIndex = sampleEndIndex, AnalysisVersion = analysisVersion,
                RoundId = action.RoundId, SpaceId = action.SpaceId, PhaseIndex = action.PhaseIndex, RepetitionIndex = action.RepetitionIndex
            };
            progress[action.SpaceId].PendingAnalysisJobs++;
            return true;
        }

        public bool MarkCheckpointDeferred(string checkpointId)
        {
            if (string.IsNullOrEmpty(checkpointId) || State == AdaptiveStudyState.Interrupted)
                return false;
            bool changed = false;
            foreach (var pair in results.Where(p => p.Value.CheckpointId == checkpointId))
            {
                var expected = pair.Value;
                if (expected.Applied || expected.Deferred) continue;
                expected.Deferred = true; changed = true;
                continuations.Add(new AdaptiveStudyContinuation { SessionId = sessionId, SpaceId = expected.SpaceId,
                    CheckpointId = expected.CheckpointId, RoundId = expected.RoundId, PhaseIndex = expected.PhaseIndex,
                    SampleEndIndex = expected.SampleEndIndex });
            }
            if (changed) Tick();
            return changed;
        }

        public bool ApplyResult(AdaptiveStudyResult result)
        {
            if (result == null || State == AdaptiveStudyState.Interrupted ||
                result.SessionId != sessionId || string.IsNullOrEmpty(result.SpaceId) ||
                !results.TryGetValue(ResultKey(result.CheckpointId, result.SpaceId), out ExpectedResult expected) ||
                result.CheckpointId != expected.CheckpointId || result.SampleEndIndex != expected.SampleEndIndex ||
                result.AnalysisVersion != expected.AnalysisVersion || result.RoundId != expected.RoundId ||
                result.PhaseIndex != expected.PhaseIndex || expected.Applied)
                return false;
            var roi = progress[result.SpaceId];
            if (roi.LastAcceptedDecision != null && result.SampleEndIndex <= roi.LastAcceptedDecision.SampleEndIndex)
            { expected.Applied = true; roi.PendingAnalysisJobs--; return false; }
            double now = ReadClock();
            if (State == AdaptiveStudyState.Interrupted) return false;
            expected.Applied = true;
            roi.PendingAnalysisJobs--;
            roi.LastResultReceivedAt = LastResultReceivedAt = now;
            // An accepted newer invalid/unassessed outcome also supersedes an
            // older conflicting claim. Its numerical TBD count is never used as
            // a substitute for complete valid evidence.
            roi.LastAcceptedDecision = CopyResult(result);
            // Only a newer accepted outcome can replace a pending retirement.
            // Registering new work or entering a new action cannot revoke it.
            roi.RetirementPending = false;
            int unresolved = result.UnresolvedDeviceCount ?? result.TbdCount;
            bool assessmentValid = result.CohortAssessmentValid == true ||
                result.CohortAssessmentValid == null && result.ObservedDeviceCount > 0;
            bool validEvidence = result.Succeeded && result.Quality == "valid" && assessmentValid && result.TbdCount >= 0 &&
                result.TbdCount <= result.ObservedDeviceCount && unresolved >= result.TbdCount && unresolved <= result.ObservedDeviceCount &&
                (expected.PhaseIndex != 1 || expected.RepetitionIndex >= ActionsPerPhase);
            bool resolving = validEvidence && result.TbdCount == 0 && unresolved == 0 && result.Resolved != false;
            if (!resolving && roi.Retired && !roi.Exhausted && roi.RoundId == CurrentRound.RoundId && State != AdaptiveStudyState.Complete)
            {
                // New unresolved evidence can restore only remaining actions in
                // the current round. Preserve counters, anchors, bounds and any
                // other ROI's active action. Past graph rounds never rewind.
                roi.Retired = false;
                roi.State = roi.ObservationDeadline.HasValue ? AdaptiveStudyState.ObservationTail :
                    roi.CompletedInPhase > 0 ? AdaptiveStudyState.Idle : AdaptiveStudyState.Cooldown;
            }
            if (!validEvidence)
            {
                roi.AnalysisQuality = !result.Succeeded || string.IsNullOrEmpty(result.Quality) ? "analysis_error" : result.Quality != "valid" ? result.Quality :
                    result.ObservedDeviceCount <= 0 ? "no_eligible_traffic" : "insufficient_action_history";
                Tick();
                return true;
            }
            roi.AnalysisQuality = "valid";
            DecisionAvailableAt = now;
            if (resolving)
            {
                if (ActiveSpaceId == result.SpaceId || roi.RetryRequired) roi.RetirementPending = true;
                else { roi.Retired = true; roi.State = AdaptiveStudyState.Complete; }
            }
            Tick();
            return true;
        }

        /// <summary>Retry the same repetition after a full quiet interval; invalid time remains in the recording.</summary>
        public void InvalidateAction(string reason)
        {
            double now = ReadClock();
            if (State != AdaptiveStudyState.Active && State != AdaptiveStudyState.Ready) return;
            var roi = Selected;
            string affectedSpace = roi.SpaceId;
            // The attempt stays invalid, but a completed older immutable prefix
            // remains usable. Its own recorded invalid-window metadata controls
            // evidence validity; newer activity is not blanket result staleness.
            if (State == AdaptiveStudyState.Ready)
                activityGenerations[affectedSpace] = activityGenerations.TryGetValue(affectedSpace, out int generation) ? generation + 1 : 1;
            ActiveSpaceId = null;
            Deadline = roi.NextEligibleAt = now + IntervalSeconds;
            WaitingReason = "invalid_action_quiet_interval";
            if (!roi.PreviousCompletion.HasValue)
            {
                Deadline = roi.NextEligibleAt = Math.Max(Deadline, now + FirstRoiBaselineSeconds);
                WaitingReason = "first_roi_clean_baseline";
            }
            roi.WaitingConfirmed = false;
            roi.RetryRequired = UsesAssumedIdleCompliance;
            roi.State = AdaptiveStudyState.Idle;
            lastGlobalCompletion = now;
            RefreshQuietDeadlines();
            State = AdaptiveStudyState.Idle;
        }

        public void Interrupt(string reason)
        {
            // Capture's normal drain/stop changes its transport phase after the
            // participant schedule has completed. Preserve that terminal fact;
            // capture faults retain their separate interruption/archive policy.
            if (State == AdaptiveStudyState.Complete) return;
            ActiveSpaceId = null;
            if (Selected != null) Selected.WaitingConfirmed = false;
            ErrorCode = string.IsNullOrEmpty(reason) ? "STUDY_INTERRUPTED" : reason;
            State = AdaptiveStudyState.Interrupted;
        }

        private void BeginRound(double now)
        {
            foreach (string id in CurrentRound.TargetSpaceIds)
            {
                var roi = progress[id];
                roi.PhaseActivatedAt = roi.CooldownAnchor = now;
                roi.CooldownAnchorReason = "round_transition";
                roi.NextEligibleAt = now + CooldownSeconds;
                roi.State = AdaptiveStudyState.Cooldown;
            }
            selectedSpaceId = CurrentRound.TargetSpaceIds.First();
            Deadline = now + CooldownSeconds;
            WaitingReason = "initial_round_cooldown";
            State = AdaptiveStudyState.Cooldown;
        }

        private void AdvancePhaseBoundaries(double now)
        {
            foreach (string id in CurrentRound.TargetSpaceIds)
            {
                var roi = progress[id];
                if (roi.Retired || roi.Exhausted || !roi.ObservationDeadline.HasValue || now < roi.ObservationDeadline.Value) continue;
                double boundary = roi.ObservationDeadline.Value;
                roi.ObservationDeadline = null;
                roi.LastPhaseBoundaryAt = boundary;
                if (roi.IntervalSeconds * 2 > MaximumIntervalSeconds)
                { roi.Exhausted = true; roi.State = AdaptiveStudyState.Complete; continue; }
                roi.PhaseIndex++;
                roi.IntervalSeconds *= 2;
                roi.CompletedInPhase = 0;
                roi.CooldownAnchor = roi.PhaseActivatedAt = boundary;
                roi.CooldownAnchorReason = "phase_observation_boundary";
                roi.NextEligibleAt = boundary + CooldownSeconds;
                roi.State = AdaptiveStudyState.Cooldown;
                roi.WaitingConfirmed = false;
                roi.RetryRequired = false;
            }
            RefreshQuietDeadlines();
        }

        private void RefreshQuietDeadlines()
        {
            if (!lastGlobalCompletion.HasValue) return;
            foreach (string id in CurrentRound.TargetSpaceIds)
            {
                var roi = progress[id];
                if (roi.Retired || roi.Exhausted || roi.ObservationDeadline.HasValue) continue;
                double quietDeadline = roi.PreviousCompletion.HasValue
                    ? roi.PreviousCompletion.Value + roi.IntervalSeconds
                    : lastGlobalCompletion.Value + FirstRoiBaselineSeconds;
                roi.NextEligibleAt = Math.Max(roi.NextEligibleAt, quietDeadline);
            }
        }

        private void SelectParticipantStep(double now)
        {
            if (ActiveSpaceId != null || State == AdaptiveStudyState.Interrupted) return;
            var next = CurrentRound.TargetSpaceIds.Select(id => progress[id]).Where(r => !r.Retired && !r.Exhausted)
                .OrderBy(r => r.PhaseIndex).ThenBy(r => r.SpaceId, StringComparer.Ordinal).FirstOrDefault();
            if (next == null)
            {
                if (CurrentRound.TargetSpaceIds.Any(id => progress[id].Exhausted && !progress[id].Retired) && !exhausted.Contains(CurrentRound.RoundId))
                    exhausted.Add(CurrentRound.RoundId);
                if (roundPosition + 1 < rounds.Length) { roundPosition++; BeginRound(now); return; }
                // The end-of-study drain must be able to select every required
                // immutable checkpoint after its observation tail, even if its
                // ROI was retired while an action was active.
                double finalTail = completed.Where(a => a.CheckpointType != null).Select(a => a.ObservationDeadline).DefaultIfEmpty(now).Max();
                Deadline = finalTail;
                State = now < finalTail ? AdaptiveStudyState.ObservationTail : AdaptiveStudyState.Complete;
                WaitingReason = "final_observation_tail";
                return;
            }
            selectedSpaceId = next.SpaceId;
            if (next.ObservationDeadline.HasValue)
            {
                Deadline = next.ObservationDeadline.Value;
                State = next.State = AdaptiveStudyState.ObservationTail;
                WaitingReason = "phase_observation_tail";
                return;
            }
            Deadline = next.NextEligibleAt;
            if (now >= Deadline && (UsesAssumedIdleCompliance ? !next.RetryRequired : next.WaitingConfirmed))
                State = next.State = AdaptiveStudyState.Ready;
            else State = next.State = next.RetryRequired || next.CompletedInPhase > 0 ? AdaptiveStudyState.Idle : AdaptiveStudyState.Cooldown;
            WaitingReason = next.RetryRequired ? "invalid_action_quiet_interval" :
                !next.PreviousCompletion.HasValue && lastGlobalCompletion.HasValue && Deadline >= lastGlobalCompletion.Value + FirstRoiBaselineSeconds &&
                    Deadline > next.CooldownAnchor + CooldownSeconds ? "first_roi_clean_baseline" :
                next.CompletedInPhase > 0 ? "phase_idle_interval" : next.PhaseIndex == 1 ? "initial_round_cooldown" : "inter_phase_cooldown";
        }

        private static string ResultKey(string checkpointId, string spaceId) => checkpointId + "\0" + spaceId;
        private static AdaptiveStudyResult CopyResult(AdaptiveStudyResult r) => new AdaptiveStudyResult {
            SessionId = r.SessionId, SpaceId = r.SpaceId, CheckpointId = r.CheckpointId, AnalysisVersion = r.AnalysisVersion,
            Quality = r.Quality, RoundId = r.RoundId, PhaseIndex = r.PhaseIndex, SampleEndIndex = r.SampleEndIndex,
            ObservedDeviceCount = r.ObservedDeviceCount, TbdCount = r.TbdCount, Succeeded = r.Succeeded,
            UnresolvedDeviceCount = r.UnresolvedDeviceCount, Resolved = r.Resolved,
            CohortAssessmentValid = r.CohortAssessmentValid, CohortDeviceCount = r.CohortDeviceCount
        };

        private double ReadClock()
        {
            double now = clock();
            if (!Finite(now) || now < lastClock)
            {
                Interrupt("MONOTONIC_CLOCK_INVALID");
                return lastClock;
            }
            lastClock = now;
            return now;
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static bool FreshScan(double observedAt, double now) => Finite(observedAt) && observedAt <= now && now - observedAt <= MaximumScanAgeSeconds;

        /// <summary>
        /// Graph coloring supplies fixed round target sets. The safe area is every
        /// configured node outside that set, with no common waiting-node requirement.
        /// Each ROI must have walkable access from some represented safe node without
        /// crossing another ROI. No participant route or exact occupancy is inferred.
        /// Visibility alone is a conflict edge, not evidence of a traversable doorway.
        /// </summary>
        public static AdaptiveStudyRound[] BuildRounds(MultiRoomPrototypeState state)
        {
            if (state == null || state.TargetCount == 0 || state.TargetAreas.Any(a => a.Group < 1))
                throw new ArgumentException("GRAPH_ROUNDS_REQUIRED");
            var ids = new HashSet<string>(state.Areas.Select(a => a.Id), StringComparer.Ordinal);
            if (ids.Count != state.Areas.Count || ids.Any(string.IsNullOrEmpty) || state.Connections.Any(c =>
                c == null || c.FromId == c.ToId || !ids.Contains(c.FromId) || !ids.Contains(c.ToId)) ||
                state.Connections.Select(c => string.CompareOrdinal(c.FromId, c.ToId) < 0 ? c.FromId + ":" + c.ToId : c.ToId + ":" + c.FromId).Distinct().Count() != state.Connections.Count)
                throw new ArgumentException("GRAPH_CONNECTIONS_INVALID");
            var result = new List<AdaptiveStudyRound>();
            foreach (var group in state.TargetAreas.GroupBy(a => a.Group).OrderBy(g => g.Key))
            {
                string[] targets = group.Select(a => a.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
                string[] safe = ids.Except(targets).OrderBy(id => id, StringComparer.Ordinal).ToArray();
                if (safe.Length == 0) throw new ArgumentException("NO_REPRESENTED_SAFE_AREA round=" + group.Key);
                foreach (string target in targets)
                    if (!safe.Any(start => FindRoute(state, start, target, targets) != null))
                        throw new ArgumentException("NO_SAFE_AREA_ACCESS space=" + target);
                result.Add(new AdaptiveStudyRound(group.Key, targets, safe));
            }
            return result.ToArray();
        }

        private static string[] FindRoute(MultiRoomPrototypeState state, string waiting, string target, string[] activeTargets)
        {
            var queue = new Queue<string[]>();
            var seen = new HashSet<string>(StringComparer.Ordinal) { waiting };
            queue.Enqueue(new[] { waiting });
            while (queue.Count > 0)
            {
                string[] path = queue.Dequeue();
                string end = path[path.Length - 1];
                foreach (string next in state.Connections.Where(c => c.DoorOrOpenBoundary &&
                    (c.FromId == end || c.ToId == end)).Select(c => c.FromId == end ? c.ToId : c.FromId).OrderBy(id => id, StringComparer.Ordinal))
                {
                    if (next != target && activeTargets.Contains(next) || !seen.Add(next)) continue;
                    string[] route = path.Concat(new[] { next }).ToArray();
                    if (next == target) return route;
                    queue.Enqueue(route);
                }
            }
            return null;
        }
    }
}
