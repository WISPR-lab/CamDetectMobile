using System;
using System.Collections.Generic;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    public abstract partial class MultiRoomFlowControllerCore
    {
        private AdaptiveStudyRound[] adaptiveRounds;
        private readonly Dictionary<string, JArray> validStudyWindows = new();
        private JArray invalidStudyWindows = new();
        private int studyRoundStart, studyPhaseStart, studyRound, studyPhase, activeStudyStart = -1;
        private int uncertainStudyStart = -1;
        private int recordedStudyContinuations;
        private string lastStudyViewKey, studyQuality = "No analysis yet";
        public MultiRoomAdaptiveStudyScheduler AdaptiveStudy { get; private set; }
        public bool IsNfcAnalyzedStudy => RuntimeMode == MultiRoomRuntimeMode.Production && productionStage == MultiRoomProductionStage.NfcAnalyzedStudy;
        public bool UsesCaptureSession => IsNfcCaptureValidation || IsNfcAnalyzedStudy;
        public bool AnalyzedStudyEnabled => IsNfcAnalyzedStudy;
        public string AnalysisProfile => MultiRoomProtocolV2Validation.StudyProfile;
        public bool AnalyzedStudySupported => (productionConnectionService as IMultiRoomPreflightDiagnostics)?.Evidence.AnalyzedStudySupported == true;
        public bool CanStartAnalyzedStudy => IsNfcAnalyzedStudy && CanStartNfcTest && AnalyzedStudySupported && CaptureV2Supported && CaptureCheckpointsSupported &&
            CaptureWithoutAnalysisSupported && !CaptureOnly && CaptureSession != null && !CaptureSession.HasRecovery && !CaptureSession.Interrupted;
        public string StudyQuality => studyQuality;
        public bool StudyRetryRequired => AdaptiveStudy?.RetryRequired == true;
        // Once its immutable intent exists, checkpoint processing runs alongside
        // the schedule. Only an as-yet unselected required cutoff gates entry.
        private bool StudyCheckpointBarrierPending => AdaptiveStudy.DueCheckpoints.Count > 0;
        private Func<double> adaptiveClock;
        private Func<long> adaptiveUtc;
        private double StudyNow => adaptiveClock?.Invoke() ?? Time.realtimeSinceStartupAsDouble;
        private long StudyUtc => adaptiveUtc?.Invoke() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
#if UNITY_EDITOR
        public void ConfigureAdaptiveClockForTests(Func<double> clock, Func<long> utc = null) { adaptiveClock = clock; adaptiveUtc = utc; }
        public void TickAdaptiveForTests() => TickAnalyzedStudy();
#endif

        public void ConfigureAnalyzedStudy(MonoBehaviour service)
        {
            if (RuntimeMode != MultiRoomRuntimeMode.Production) throw new InvalidOperationException("STUDY_REQUIRES_PRODUCTION");
            productionStage = MultiRoomProductionStage.NfcAnalyzedStudy; productionSessionService = service;
            if (initialized) { sessionService = CreateSessionService(); BindCaptureService(); }
        }
        private void BindAnalyzedCapture()
        {
            captureSession.StudyAnalysisReceived -= HandleStudyAnalysis;
            captureSession.StudyAnalysisReceived += HandleStudyAnalysis;
            captureSession.CheckpointDeferred -= HandleStudyCheckpointDeferred;
            captureSession.CheckpointDeferred += HandleStudyCheckpointDeferred;
        }
        private static string RoundKey(int roundId) => "round_" + roundId.ToString("D2");
        private bool StartAnalyzedStudy(out string error)
        {
            SyncNfcRegistry();
            if (!CanStartAnalyzedStudy) { error = "Analyzed study support unavailable on detector. Run negotiated analyzed-study preflight and register the target tags."; return false; }
            if (!state.TryBuildGroups(out error)) return false;
            try
            {
                adaptiveRounds = MultiRoomAdaptiveStudyScheduler.BuildRounds(state).ToArray();
                var rounds = new JArray(adaptiveRounds.Select(r => new JObject {
                    ["round_id"] = RoundKey(r.RoundId), ["target_space_ids"] = new JArray(r.TargetSpaceIds), ["safe_space_ids"] = new JArray(r.SafeSpaceIds) }));
                var study = new JObject { ["profile"] = AnalysisProfile, ["initial_interval_seconds"] = 30, ["actions_per_phase"] = 4,
                    ["max_interval_seconds"] = 300, ["cooldown_seconds"] = 300, ["end_padding_seconds"] = (int)endPadding,
                    ["post_action_delay_seconds"] = (int)postActionAlgoDelay, ["rounds"] = rounds,
                    ["waiting_policy_version"] = MultiRoomProtocolV2Validation.CurrentWaitingPolicyVersion,
                    ["connections"] = new JArray(state.Connections.Where(c => c.IsConnected).Select(c => new JObject {
                        ["from_space_id"] = c.FromId, ["to_space_id"] = c.ToId, ["door_or_open_boundary"] = c.DoorOrOpenBoundary,
                        ["required_pass_through"] = c.RequiredPassThrough, ["visible_from_each_other"] = c.VisibleFromEachOther })) };
                if (endPadding < 10 || postActionAlgoDelay < 10 || endPadding != (int)endPadding || postActionAlgoDelay != (int)postActionAlgoDelay)
                    throw new InvalidOperationException("STUDY_OBSERVATION_DELAY_INVALID");
                CancelNfcOperation(); AdaptiveStudy = null; studyRound = studyPhase = 0; activeStudyStart = uncertainStudyStart = -1;
                recordedStudyContinuations = 0;
                validStudyWindows.Clear(); invalidStudyWindows = new JArray(); deviceAction = 0; deviceRunning = false; studyQuality = "No analysis yet";
                ClearStudyResults();
                if (!captureSession.TryStart(state, 4, MultiRoomBuildIdentity.Current.build_id, MultiRoomBuildIdentity.Current.git_commit, study))
                    throw new InvalidOperationException("STUDY_START_UNAVAILABLE");
                error = ""; DeviceChanged?.Invoke(); return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
        private void HandleAnalyzedCaptureState()
        {
            if (captureSession.IsActive && AdaptiveStudy == null && adaptiveRounds != null)
            {
                AdaptiveStudy = new MultiRoomAdaptiveStudyScheduler(captureSession.ServerSessionId, adaptiveRounds, () => StudyNow, endPadding, postActionAlgoDelay);
                AdaptiveStudy.Start(); SyncStudyPhase(); UpdateInterruptionSchedulerSnapshot();
            }
            if (!captureSession.IsActive)
            {
                deviceRunning = false; state.ActionActive = false;
                if (captureSession.Phase == CapturePhase.Completed || captureSession.Phase == CapturePhase.Aborted)
                    state.Screen = string.IsNullOrWhiteSpace(captureSession.ServerSessionId) ? PrototypeScreen.Readiness : PrototypeScreen.Complete;
                else { state.Screen = PrototypeScreen.Readiness; AdaptiveStudy?.Interrupt(captureSession.ErrorCode); nfc?.Cancel(); }
            }
            DeviceChanged?.Invoke();
        }
        private void SyncStudyPhase()
        {
            if (AdaptiveStudy == null) return;
            if (studyRound != AdaptiveStudy.CurrentRound.RoundId)
            {
                studyRound = AdaptiveStudy.CurrentRound.RoundId; studyRoundStart = captureSession.NextSampleIndex;
                validStudyWindows.Clear(); invalidStudyWindows = new JArray();
            }
            if (studyPhase != AdaptiveStudy.PhaseIndex || studyPhaseStart < studyRoundStart)
            { studyPhase = AdaptiveStudy.PhaseIndex; studyPhaseStart = captureSession.NextSampleIndex; }
        }
        private void StudyEventContext(string sid = null, double? actualInterval = null, string assumptionAnchor = null, long? resetUnixMs = null)
        {
            UpdateInterruptionSchedulerSnapshot();
            var schedule = AdaptiveStudy;
            captureSession.SetContext(schedule.CurrentRound.RoundId, Math.Max(1, schedule.RepetitionIndex), schedule.GlobalActionId, state.MistakeCount, sid ?? schedule.CurrentSpaceId);
            var context = new JObject { ["round_id"] = RoundKey(schedule.CurrentRound.RoundId), ["phase_index"] = schedule.PhaseIndex,
                ["interval_seconds"] = schedule.IntervalSeconds, ["global_action_id"] = schedule.GlobalActionId,
                ["waiting_policy_version"] = MultiRoomProtocolV2Validation.CurrentWaitingPolicyVersion,
                ["idle_compliance"] = "instructed_assumption", ["safe_space_ids"] = new JArray(schedule.CurrentRound.SafeSpaceIds),
                ["actual_per_roi_interval_seconds"] = actualInterval.HasValue ? new JValue(actualInterval.Value) : JValue.CreateNull() };
            if (assumptionAnchor != null) context["idle_assumption_anchor"] = assumptionAnchor;
            if (resetUnixMs.HasValue) context["reset_unix_ms"] = resetUnixMs.Value;
            captureSession.SetStudyEventContext(context);
        }
        // Kept only so a stale serialized listener cannot manufacture a location report.
        public void ConfirmStudyWaitingLocation() { }

        public void RetryStudyAction()
        {
            if (!IsNfcAnalyzedStudy || !captureSession.IsActive || AdaptiveStudy == null) return;
            if (AdaptiveStudy.RetryInvalidAction())
            {
                if (uncertainStudyStart >= 0)
                { AddInvalidStudyWindow(uncertainStudyStart, Math.Max(uncertainStudyStart + 1, captureSession.NextSampleIndex)); uncertainStudyStart = -1; }
                StudyEventContext(assumptionAnchor: "explicit_retry_reset", resetUnixMs: StudyUtc);
                captureSession.Observe("action_reset", "explicit_retry_reset_assumed_idle");
                TickAnalyzedStudy(); DeviceChanged?.Invoke();
            }
        }
        private void TickAnalyzedStudy()
        {
            if (AdaptiveStudy == null || captureSession.Interrupted || !captureSession.IsActive || captureSession.IsCompleting || !captureSession.EnsureStudyTimingUsable(true)) return;
            AdaptiveStudy.Tick(); RecordStudyContinuations(); SyncStudyPhase();
            UpdateInterruptionSchedulerSnapshot();
            foreach (var action in AdaptiveStudy.DueCheckpoints.ToArray())
            {
                if (uncertainStudyStart >= 0) break;
                if (!validStudyWindows.TryGetValue(action.SpaceId, out JArray windows)) continue;
                var context = new JObject { ["round_id"] = RoundKey(action.RoundId), ["phase_index"] = action.PhaseIndex,
                    ["waiting_policy_version"] = MultiRoomProtocolV2Validation.CurrentWaitingPolicyVersion,
                    ["interval_seconds"] = (int)action.IntervalSeconds, ["round_start_sample_index"] = studyRoundStart, ["phase_start_sample_index"] = studyPhaseStart,
                    ["invalid_windows"] = invalidStudyWindows.DeepClone(), ["eligible_spaces"] = new JArray(new JObject {
                        ["space_id"] = action.SpaceId, ["repetition_index"] = action.RepetitionIndex, ["global_action_id"] = action.GlobalActionId,
                        ["valid_action_count"] = windows.Count, ["valid_windows"] = windows.DeepClone() }) };
                if (captureSession.TryQueueStudyCheckpoint(context, action.CheckpointType, action.RoundId, action.RepetitionIndex, action.GlobalActionId, out string id, out int end))
                    if (!AdaptiveStudy.RegisterCheckpoint(action, id, end, MultiRoomProtocolV2Validation.CurrentAnalysisVersion.ToString())) { captureSession.Interrupt("study_checkpoint_provenance_invalid"); return; }
            }
            if (AdaptiveStudy.State == AdaptiveStudyState.Complete) { deviceRunning = false; captureSession.Finish(false); return; }
            if (AdaptiveStudy.State == AdaptiveStudyState.Interrupted) { captureSession.Interrupt("study_clock_invalid"); return; }
            bool ready = AdaptiveStudy.State == AdaptiveStudyState.Ready && !StudyCheckpointBarrierPending && captureSession.StudyTimingReady,
                active = AdaptiveStudy.State == AdaptiveStudyState.Active;
            deviceRunning = ready || active; state.ActionActive = active;
            string sid = AdaptiveStudy.CurrentSpaceId ?? AdaptiveStudy.CurrentRound.TargetSpaceIds.Last();
            state.SetDeviceValidationProgress(sid, Math.Max(1, AdaptiveStudy.RepetitionIndex), AdaptiveStudy.CompletedActions.Count,
                active ? PrototypeScreen.ActionActive : ready ? PrototypeScreen.ActionReady : PrototypeScreen.Readiness);
            if (ready) OpenExpectedNfcAction();
            string viewKey = AdaptiveStudy.State + ":" + sid + ":" + Math.Ceiling(AdaptiveStudy.RemainingSeconds) + ":" + captureSession.PendingCount + ":" + captureSession.StudyTimingReady + ":" + captureSession.CheckpointPreparationStatus;
            if (viewKey != lastStudyViewKey) { lastStudyViewKey = viewKey; DeviceChanged?.Invoke(); }
        }
        private bool HandleAnalyzedNfc(string result)
        {
            if (result == "tag_registered" || result == "tag_replaced") return false;
            if (result != "action_started" && result != "action_finished" && result != "wrong_registered_tag" && result != "unknown_tag" &&
                result != "nfc_failed" && result != "nfc_disabled" && result != "nfc_unavailable" && result != "reader_start_timeout" &&
                result != "action_window_opened" && result != "duplicate_scan_ignored") return false;
            if (AdaptiveStudy == null || !captureSession.IsActive) return true;
            string sid = nfc.Machine.ExpectedId;
            if (result == "action_started")
            {
                StudyEventContext(sid);
                if (!captureSession.TryApplyObservedNfcEdge(sid, nfc.LastScanUnixMs, out double observedAt, out int begin, out string reason))
                { RejectAnalyzedDoorwayTiming(reason, begin); return true; }
                activeStudyStart = begin;
                if (!AdaptiveStudy.TryBeginAction(sid, observedAt)) { RejectAnalyzedDoorwayTiming("invalid_action_entry", begin); return true; }
                state.ActionActive = true; state.Screen = PrototypeScreen.ActionActive;
                UpdateInterruptionSchedulerSnapshot();
            }
            else if (result == "action_finished")
            {
                StudyEventContext(sid);
                if (!captureSession.TryApplyObservedNfcEdge(null, nfc.LastScanUnixMs, out double observedAt, out int end, out string reason))
                { RejectAnalyzedDoorwayTiming(reason, end); return true; }
                if (!captureSession.IsActive) return true;
                if (activeStudyStart < 0 || end <= activeStudyStart) { RejectAnalyzedDoorwayTiming("insufficient_action_samples", activeStudyStart >= 0 ? activeStudyStart : end); return true; }
                if (!AdaptiveStudy.TryCompleteAction(sid, observedAt, out var completed)) { InvalidateAnalyzedAction("invalid_action_completion"); return true; }
                if (!validStudyWindows.ContainsKey(sid)) validStudyWindows[sid] = new JArray();
                validStudyWindows[sid].Add(new JObject { ["sample_start_index"] = activeStudyStart, ["sample_end_index"] = end });
                activeStudyStart = -1; UpdateInterruptionSchedulerSnapshot(); captureSession.ActionCompleted(); deviceAction = AdaptiveStudy.CompletedActions.Count;
                captureSession.SetStudyEventContext(new JObject { ["round_id"] = RoundKey(completed.RoundId), ["phase_index"] = completed.PhaseIndex,
                    ["interval_seconds"] = (int)completed.IntervalSeconds, ["global_action_id"] = completed.GlobalActionId,
                    ["waiting_policy_version"] = MultiRoomProtocolV2Validation.CurrentWaitingPolicyVersion,
                    ["idle_compliance"] = "instructed_assumption", ["safe_space_ids"] = new JArray(AdaptiveStudy.CurrentRound.SafeSpaceIds),
                    ["idle_assumption_anchor"] = "accepted_nfc_exit", ["accepted_exit_unix_ms"] = nfc.LastScanUnixMs,
                    ["actual_per_roi_interval_seconds"] = completed.ActualPerRoiInterval.HasValue ? new JValue(completed.ActualPerRoiInterval.Value) : JValue.CreateNull() });
                captureSession.Observe("action_reset", "valid_study_action_completed"); CancelNfcOperation();
            }
            else if (result == "wrong_registered_tag" || result == "unknown_tag") InvalidateAnalyzedAction(result);
            else if (result == "nfc_failed" || result == "nfc_disabled" || result == "nfc_unavailable" || result == "reader_start_timeout")
            { UpdateInterruptionSchedulerSnapshot(); AdaptiveStudy.Interrupt(result); captureSession.Interrupt(result); }
            else captureSession.Observe(result);
            TickAnalyzedStudy(); DeviceChanged?.Invoke(); return true;
        }
        private void InvalidateAnalyzedAction(string reason)
        {
            if (AdaptiveStudy == null || !captureSession.IsActive) return;
            if (reason == "retry_requested" && StudyRetryRequired) { RetryStudyAction(); return; }
            if (AdaptiveStudy.State != AdaptiveStudyState.Active && AdaptiveStudy.State != AdaptiveStudyState.Ready) return;
            StudyEventContext(); captureSession.SetActive(null); int end = captureSession.NextSampleIndex;
            if (activeStudyStart >= 0 && end > activeStudyStart) AddInvalidStudyWindow(activeStudyStart, end);
            int uncertainty = Math.Max(studyRoundStart, end - 1);
            uncertainStudyStart = uncertainStudyStart < 0 ? uncertainty : Math.Min(uncertainStudyStart, uncertainty);
            activeStudyStart = -1; AdaptiveStudy.InvalidateAction(reason);
            captureSession.Observe(reason == "mistake_reported" ? reason : "action_reset", reason);
            CancelNfcOperation(); state.ActionActive = false; TickAnalyzedStudy(); DeviceChanged?.Invoke();
        }
        private void RejectAnalyzedDoorwayTiming(string reason, int observedEdgeIndex)
        {
            if (captureSession.IsActive)
            {
                int start = Math.Max(studyRoundStart, observedEdgeIndex >= 0 ? Math.Min(observedEdgeIndex, captureSession.NextSampleIndex) : captureSession.NextSampleIndex - 1);
                if (activeStudyStart >= 0) start = Math.Min(start, activeStudyStart);
                uncertainStudyStart = uncertainStudyStart < 0 ? start : Math.Min(uncertainStudyStart, start);
            }
            // Immutable samples may remain zero after a rejected late entry.
            // Retain the uncertainty as validity metadata until an explicit
            // error reset; never interpret that zero as observed quiet.
            InvalidateAnalyzedAction(reason);
        }
        private void AddInvalidStudyWindow(int start, int end)
        {
            if (invalidStudyWindows.Count > 0 && start <= (int)invalidStudyWindows.Last["sample_end_index"])
                invalidStudyWindows.Last["sample_end_index"] = Math.Max(end, (int)invalidStudyWindows.Last["sample_end_index"]);
            else invalidStudyWindows.Add(new JObject { ["sample_start_index"] = start, ["sample_end_index"] = end });
        }
        private void HandleStudyAnalysis(JObject body)
        {
            if (AdaptiveStudy == null || !captureSession.IsActive || !captureSession.EnsureStudyTimingUsable()) return;
            foreach (var item in (JArray)body["spaces"])
            {
                if ((bool?)item["stale"] == true) continue;
                int roundId = adaptiveRounds.FirstOrDefault(r => RoundKey(r.RoundId) == (string)item["round_id"])?.RoundId ?? -1;
                var result = new AdaptiveStudyResult { SessionId = (string)item["session_id"], RoundId = roundId,
                    PhaseIndex = (int)item["phase_index"], SpaceId = (string)item["space_id"], CheckpointId = (string)item["checkpoint_id"],
                    SampleEndIndex = (int)item["sample_end_index"], AnalysisVersion = ((int)item["analysis_version"]).ToString(),
                    Quality = (string)item["data_quality"], Succeeded = (string)body["state"] == "completed",
                    ObservedDeviceCount = (int)item["device_count"], TbdCount = (int)item["tbd_count"] };
                if (AdaptiveStudy.ApplyResult(result))
                {
                    studyQuality = result.SpaceId + ": " + result.Quality +
                        (result.Quality == "valid" && result.Succeeded ? "; TBD " + result.TbdCount : "; unresolved");
                    RememberStudyResult(result, (JObject)item);
                }
            }
            TickAnalyzedStudy(); DeviceChanged?.Invoke();
        }
        private void HandleStudyCheckpointDeferred(string checkpointId)
        {
            if (AdaptiveStudy == null || !captureSession.IsActive || !captureSession.EnsureStudyTimingUsable()) return;
            if (AdaptiveStudy.MarkCheckpointDeferred(checkpointId))
                studyQuality = "Analysis data deferred; affected targets remain unresolved.";
            RecordStudyContinuations();
            TickAnalyzedStudy(); DeviceChanged?.Invoke();
        }
        private void RecordStudyContinuations()
        {
            foreach (var continuation in AdaptiveStudy.ContinuationsWithoutResult.Skip(recordedStudyContinuations).ToArray())
            {
                // Advance before publishing the observation: callbacks may ask
                // for a presentation refresh while its outbox is being saved.
                recordedStudyContinuations++;
                captureSession.ObserveStudyContinuation(continuation);
                RememberStudyContinuation(continuation);
            }
        }
        private bool AllowAnalyzedNavigation(PrototypeScreen destination)
        {
            if (captureSession?.Interrupted == true) return false;
            if (destination == PrototypeScreen.Complete && string.IsNullOrWhiteSpace(captureSession?.ServerSessionId)) return false;
            if (captureSession?.HasRecovery != true) return true;
            // Production navigation cannot bypass a monotonic wait or an analysis barrier.
            return destination == PrototypeScreen.ActionReady && AdaptiveStudy?.State == AdaptiveStudyState.Ready && !StudyCheckpointBarrierPending &&
                captureSession.StudyTimingReady && captureSession.EnsureStudyTimingUsable();
        }
    }
}
