using System;
using System.Collections.Generic;
using System.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public enum AdaptiveStudyState { NotStarted, Cooldown, Ready, Active, Idle, AwaitingAnalysis, Complete, Interrupted }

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
        public const double MaximumScanAgeSeconds = 1;

        private sealed class ExpectedResult
        {
            public string CheckpointId, AnalysisVersion;
            public int SampleEndIndex, PhaseIndex, RepetitionIndex, ActivityGeneration;
            public bool Valid, Applied, Deferred, InvalidResult;
            public double SelectedAt;
        }

        private readonly string sessionId;
        private readonly AdaptiveStudyRound[] rounds;
        private readonly Func<double> clock;
        private readonly double endPadding, postActionDelay;
        private readonly Dictionary<string, int> counts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ExpectedResult> results = new(StringComparer.Ordinal);
        private readonly HashSet<string> resolved = new(StringComparer.Ordinal);
        private readonly Dictionary<string, double> previousCompletion = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> activityGenerations = new(StringComparer.Ordinal);
        private readonly List<AdaptiveCompletedAction> completed = new();
        private readonly List<int> exhausted = new();
        private readonly List<AdaptiveStudyContinuation> continuations = new();
        private int roundPosition;
        private double lastClock = double.NegativeInfinity, actionStartedAt;

        public AdaptiveStudyState State { get; private set; } = AdaptiveStudyState.NotStarted;
        public AdaptiveStudyRound CurrentRound => rounds[roundPosition];
        public int PhaseIndex { get; private set; } = 1;
        public int IntervalSeconds { get; private set; } = DefaultIntervalSeconds;
        public double Deadline { get; private set; }
        public bool WaitingConfirmed { get; private set; }
        public bool RetryRequired { get; private set; }
        public bool UsesAssumedIdleCompliance => CurrentRound.WaitingPolicyVersion == 2;
        public string ActiveSpaceId { get; private set; }
        public string ErrorCode { get; private set; }
        public string AnalysisBlockReason { get; private set; }
        public string WaitingReason { get; private set; }
        public int GlobalActionId => completed.Count + 1;
        public IReadOnlyList<AdaptiveCompletedAction> CompletedActions => completed.AsReadOnly();
        public IReadOnlyList<int> ExhaustedRoundIds => exhausted.AsReadOnly();
        public IReadOnlyList<AdaptiveStudyContinuation> ContinuationsWithoutResult => continuations.AsReadOnly();
        public IReadOnlyList<string> UnresolvedSpaceIds => CurrentRound.TargetSpaceIds.Where(id => !resolved.Contains(id)).ToArray();
        public string CurrentSpaceId => ActiveSpaceId ?? CurrentRound.TargetSpaceIds.FirstOrDefault(id =>
            !resolved.Contains(id) && CompletedForSpace(id) < ActionsPerPhase);
        public int RepetitionIndex => CurrentSpaceId == null ? 0 : CompletedForSpace(CurrentSpaceId) + 1;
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
                return completed.Where(a => a.RoundId == CurrentRound.RoundId && a.PhaseIndex == PhaseIndex &&
                    a.CheckpointType != null && !a.CheckpointRegistered && now >= a.ObservationDeadline).ToArray();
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
        }

        public int CompletedForSpace(string spaceId) => spaceId != null && counts.TryGetValue(spaceId, out int count) ? count : 0;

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
                State == AdaptiveStudyState.Interrupted || State == AdaptiveStudyState.Active) return;
            if (TryAdvance(now)) return;
            if (CurrentSpaceId == null)
            {
                State = AdaptiveStudyState.AwaitingAnalysis;
                return;
            }
            if (now >= Deadline && (UsesAssumedIdleCompliance ? !RetryRequired : WaitingConfirmed)) State = AdaptiveStudyState.Ready;
        }

        /// <summary>This is participant self-report, never inferred from a doorway tap.</summary>
        public bool ConfirmWaitingLocation(string spaceId, bool resetQuiet = false)
        {
            if (UsesAssumedIdleCompliance) return false;
            Tick();
            if (State == AdaptiveStudyState.NotStarted || State == AdaptiveStudyState.Complete ||
                State == AdaptiveStudyState.Interrupted || State == AdaptiveStudyState.Active || spaceId != CurrentRound.WaitingSpaceId)
                return false;
            if (resetQuiet)
            {
                bool untested = CurrentSpaceId != null && !previousCompletion.ContainsKey(CurrentSpaceId);
                Deadline = Math.Max(Deadline, ReadClock() + (untested ? FirstRoiBaselineSeconds : IntervalSeconds));
                WaitingReason = untested ? "first_roi_clean_baseline" : "invalid_action_quiet_interval";
                State = AdaptiveStudyState.Idle;
            }
            WaitingConfirmed = true;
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
            bool untested = CurrentSpaceId != null && !previousCompletion.ContainsKey(CurrentSpaceId);
            Deadline = Math.Max(Deadline, now + (untested ? FirstRoiBaselineSeconds : IntervalSeconds));
            WaitingReason = untested ? "first_roi_clean_baseline" : "invalid_action_quiet_interval";
            RetryRequired = false;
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
            WaitingConfirmed = false;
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
            string type = repetition == ActionsPerPhase ? "phase_end" : PhaseIndex > 1 ? "post_action" : null;
            action = new AdaptiveCompletedAction
            {
                RoundId = CurrentRound.RoundId, PhaseIndex = PhaseIndex, SpaceId = spaceId,
                RepetitionIndex = repetition, GlobalActionId = GlobalActionId,
                StartedAt = actionStartedAt, CompletedAt = observedAtSeconds, IntervalSeconds = IntervalSeconds,
                ActualPerRoiInterval = previousCompletion.TryGetValue(spaceId, out double previous) ? actionStartedAt - previous : (double?)null,
                CheckpointType = type,
                ActivityGeneration = activityGenerations[spaceId],
                ObservationDeadline = observedAtSeconds + (type == "phase_end" ? endPadding : postActionDelay)
            };
            completed.Add(action);
            counts[spaceId] = repetition;
            previousCompletion[spaceId] = observedAtSeconds;
            ActiveSpaceId = null;
            Deadline = observedAtSeconds + IntervalSeconds;
            WaitingReason = "phase_idle_interval";
            if (CurrentSpaceId != null && !previousCompletion.ContainsKey(CurrentSpaceId))
            {
                Deadline = Math.Max(Deadline, observedAtSeconds + FirstRoiBaselineSeconds);
                WaitingReason = "first_roi_clean_baseline";
            }
            WaitingConfirmed = false;
            State = CurrentSpaceId == null ? AdaptiveStudyState.AwaitingAnalysis : AdaptiveStudyState.Idle;
            return true;
        }

        public bool RegisterCheckpoint(AdaptiveCompletedAction action, string checkpointId, int sampleEndIndex, string analysisVersion)
        {
            double now = ReadClock();
            if (State == AdaptiveStudyState.Interrupted || action == null || !completed.Contains(action) ||
                action.RoundId != CurrentRound.RoundId || action.PhaseIndex != PhaseIndex || action.CheckpointType == null ||
                action.CheckpointRegistered || now < action.ObservationDeadline || string.IsNullOrEmpty(checkpointId) ||
                sampleEndIndex < 0 || string.IsNullOrEmpty(analysisVersion)) return false;
            if (results.TryGetValue(action.SpaceId, out ExpectedResult previous) &&
                (previous.RepetitionIndex >= action.RepetitionIndex || previous.SampleEndIndex >= sampleEndIndex)) return false;
            action.CheckpointRegistered = true;
            results[action.SpaceId] = new ExpectedResult
            {
                CheckpointId = checkpointId, SampleEndIndex = sampleEndIndex, AnalysisVersion = analysisVersion,
                PhaseIndex = action.PhaseIndex, RepetitionIndex = action.RepetitionIndex,
                ActivityGeneration = action.ActivityGeneration, SelectedAt = now
            };
            return true;
        }

        public bool MarkCheckpointDeferred(string checkpointId)
        {
            if (string.IsNullOrEmpty(checkpointId) || State == AdaptiveStudyState.Interrupted || State == AdaptiveStudyState.Complete)
                return false;
            bool changed = false;
            foreach (var pair in results.Where(p => p.Value.CheckpointId == checkpointId))
            {
                var expected = pair.Value;
                // Do not let availability fallback bypass a rejected statistical
                // result, a newer action, or a checkpoint from an earlier phase.
                if (expected.Applied || expected.InvalidResult || expected.Deferred || expected.PhaseIndex != PhaseIndex ||
                    expected.RepetitionIndex != CompletedForSpace(pair.Key) || ActiveSpaceId == pair.Key ||
                    !activityGenerations.TryGetValue(pair.Key, out int generation) || generation != expected.ActivityGeneration) continue;
                expected.Deferred = true; changed = true;
            }
            if (changed) Tick();
            return changed;
        }

        public bool ApplyResult(AdaptiveStudyResult result)
        {
            if (result == null || State == AdaptiveStudyState.Interrupted || State == AdaptiveStudyState.Complete ||
                result.SessionId != sessionId || result.RoundId != CurrentRound.RoundId || result.PhaseIndex != PhaseIndex ||
                string.IsNullOrEmpty(result.SpaceId) || !results.TryGetValue(result.SpaceId, out ExpectedResult expected) ||
                result.CheckpointId != expected.CheckpointId || result.SampleEndIndex != expected.SampleEndIndex ||
                result.AnalysisVersion != expected.AnalysisVersion || expected.PhaseIndex != PhaseIndex ||
                expected.RepetitionIndex != CompletedForSpace(result.SpaceId) || ActiveSpaceId == result.SpaceId || expected.Applied)
                return false;
            if (!activityGenerations.TryGetValue(result.SpaceId, out int activityGeneration) ||
                activityGeneration != expected.ActivityGeneration) return false;
            if (!result.Succeeded || result.Quality != "valid" || result.ObservedDeviceCount <= 0 || result.TbdCount < 0 ||
                result.TbdCount > result.ObservedDeviceCount || (PhaseIndex == 1 && expected.RepetitionIndex < ActionsPerPhase))
            {
                expected.InvalidResult = true;
                expected.Deferred = false;
                AnalysisBlockReason = !result.Succeeded || string.IsNullOrEmpty(result.Quality) ? "analysis_error" : result.Quality != "valid" ? result.Quality :
                    result.ObservedDeviceCount <= 0 ? "no_eligible_traffic" : "insufficient_action_history";
                return true;
            }
            expected.Applied = expected.Valid = true;
            expected.Deferred = expected.InvalidResult = false;
            AnalysisBlockReason = null;
            if (result.TbdCount == 0) resolved.Add(result.SpaceId);
            Tick();
            return true;
        }

        /// <summary>Retry the same repetition after a full quiet interval; invalid time remains in the recording.</summary>
        public void InvalidateAction(string reason)
        {
            double now = ReadClock();
            if (State != AdaptiveStudyState.Active && State != AdaptiveStudyState.Ready) return;
            string affectedSpace = CurrentSpaceId;
            results.Remove(affectedSpace);
            // A wrong doorway scan while armed establishes uncertainty even
            // before a valid target entry. Do not accept results predating it.
            if (State == AdaptiveStudyState.Ready)
                activityGenerations[affectedSpace] = activityGenerations.TryGetValue(affectedSpace, out int generation) ? generation + 1 : 1;
            ActiveSpaceId = null;
            Deadline = now + IntervalSeconds;
            WaitingReason = "invalid_action_quiet_interval";
            if (CurrentSpaceId != null && !previousCompletion.ContainsKey(CurrentSpaceId))
            {
                Deadline = Math.Max(Deadline, now + FirstRoiBaselineSeconds);
                WaitingReason = "first_roi_clean_baseline";
            }
            WaitingConfirmed = false;
            RetryRequired = UsesAssumedIdleCompliance;
            State = AdaptiveStudyState.Idle;
        }

        public void Interrupt(string reason)
        {
            if (State == AdaptiveStudyState.Complete) return;
            ActiveSpaceId = null;
            WaitingConfirmed = false;
            ErrorCode = string.IsNullOrEmpty(reason) ? "STUDY_INTERRUPTED" : reason;
            State = AdaptiveStudyState.Interrupted;
        }

        private bool TryAdvance(double now)
        {
            bool allResolved = CurrentRound.TargetSpaceIds.All(resolved.Contains);
            bool phaseReady = CurrentRound.TargetSpaceIds.Where(id => !resolved.Contains(id)).All(id =>
                CompletedForSpace(id) == ActionsPerPhase && results.TryGetValue(id, out ExpectedResult result) &&
                (result.Valid || result.Deferred && !result.InvalidResult) && result.PhaseIndex == PhaseIndex && result.RepetitionIndex == ActionsPerPhase);
            if (!allResolved && !phaseReady) return false;
            var deferred = CurrentRound.TargetSpaceIds.Where(id => !resolved.Contains(id) && results.TryGetValue(id, out var result) && result.Deferred).ToArray();
            // Retry processing does not become additional instructed quiet time.
            // For an unavailable phase decision, the existing 300-second cooldown
            // starts at the frozen selection barrier, not at retry expiration.
            double transitionAnchor = deferred.Length == 0 ? now : CurrentRound.TargetSpaceIds
                .Where(results.ContainsKey).Max(id => results[id].SelectedAt);
            foreach (string id in deferred)
                continuations.Add(new AdaptiveStudyContinuation { SessionId = sessionId, SpaceId = id,
                    CheckpointId = results[id].CheckpointId, RoundId = CurrentRound.RoundId,
                    PhaseIndex = PhaseIndex, SampleEndIndex = results[id].SampleEndIndex });
            if (allResolved || IntervalPolicyExhausted)
            {
                if (!allResolved) exhausted.Add(CurrentRound.RoundId);
                if (roundPosition + 1 == rounds.Length)
                {
                    State = AdaptiveStudyState.Complete;
                    return true;
                }
                roundPosition++;
                BeginRound(transitionAnchor);
                return true;
            }
            PhaseIndex++;
            IntervalSeconds *= 2;
            counts.Clear();
            results.Clear();
            AnalysisBlockReason = null;
            Deadline = transitionAnchor + CooldownSeconds;
            WaitingReason = "inter_phase_cooldown";
            WaitingConfirmed = false;
            RetryRequired = false;
            State = AdaptiveStudyState.Cooldown;
            return true;
        }

        private void BeginRound(double now)
        {
            PhaseIndex = 1;
            IntervalSeconds = DefaultIntervalSeconds;
            counts.Clear();
            results.Clear();
            resolved.Clear();
            AnalysisBlockReason = null;
            Deadline = now + CooldownSeconds;
            WaitingReason = "initial_round_cooldown";
            WaitingConfirmed = false;
            RetryRequired = false;
            State = AdaptiveStudyState.Cooldown;
        }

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
