using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    // Shared defaults; each workflow keeps its own serialized timing configuration.
    public static class StudyCheckpointTiming
    {
        public const float PhaseEndDelaySeconds = 10f;
        public const float PostActionDelaySeconds = 10f;
    }
    // Graph groups determine target order only. The legacy initial phase is the
    // first four globally completed target actions, independent of group boundaries.
    public static class MultiRoomProductionStudySchedule
    {
        public const int DefaultActionsPerTarget = 4;
        public static string[] TargetOrder(MultiRoomPrototypeState state, int repetitions = DefaultActionsPerTarget) =>
            state.TargetAreas.OrderBy(a => a.Group).ThenBy(a => a.Id, StringComparer.Ordinal)
                .SelectMany(a => Enumerable.Repeat(a.Id, repetitions)).ToArray();
        public static string CheckpointType(int completedActionOrdinal) => completedActionOrdinal < 4 ? null :
            completedActionOrdinal == 4 ? "phase_end" : "post_action";
        public static int ExpectedCheckpointCount(int totalActions) => Math.Max(0, totalActions - 3);
    }
    /// <summary>Durable production uploads and one independent checkpoint lane, separate from Unity and NFC hardware.</summary>
    public sealed partial class MultiRoomCaptureSession
    {
        private readonly IMultiRoomCaptureTransport transport;
        private readonly ICaptureOutbox outbox;
        private readonly Func<double> clock;
        private readonly Func<long> utc;
        private CaptureRecoveryRecord record;
        private CaptureWireRequest inFlight;
        private double deadline, recordingStart;
        private int generation, consumedSamples;
        private int round = 1, repetition = 1, action = 1, retry;
        private string expected, detected, remoteState;
        private bool stopConfirmed, recovering, loadFailed, inspectionOnly;
        private sealed class ScheduledCheckpoint
        {
            public double due;
            public string type;
            public int round, repetition, action;
        }
        private readonly List<ScheduledCheckpoint> scheduledCheckpoints = new();
        private double phaseEndDelay = StudyCheckpointTiming.PhaseEndDelaySeconds;
        private double postActionDelay = StudyCheckpointTiming.PostActionDelaySeconds;
        public bool IsCompleting => IsActive && record?.terminal_intent == "completed";
        public const double RequestTimeoutSeconds = 15;
        public const double StudyFinalDrainSeconds = 45;
        private double? studyFinalDrainStarted;
        public const int MaximumSamples = 3600;
        public MultiRoomActionVectorRecorder Vectors { get; } = new();
        public CapturePhase Phase { get; private set; }
        public string ErrorCode { get; private set; } = "";
        public bool CaptureStartFailed { get; private set; }
        public bool HasRecovery => loadFailed || record != null;
        public bool IsActive => Phase == CapturePhase.Active && !Interrupted;
        public bool CaptureMayBeRunning => (loadFailed && !SafetyCaptureStopped) || record?.capture_may_be_running == true;
        public bool Syncing => inFlight != null || checkpointInFlight != null || record?.pending.Count > 0 || OutstandingCheckpointIntents;
        public int PendingCount => (record?.pending.Count ?? 0) + (record?.checkpoint_intents.Count(x => x.state != "acknowledged") ?? 0);
        public int AcknowledgedChunks => record?.receipts.Count ?? acknowledgedChunks;
        public string ServerSessionId => record?.server_session_id ?? completedSessionId;
        public int CompletedActions => record?.completed_actions ?? completedActions;
        public int CheckpointCount => record?.acknowledged_checkpoints ?? checkpointCount;
        public int UploadedActionSampleCount => record?.receipts.Sum(r => r.sample_count) ?? uploadedActionSampleCount;
        public long EventCount => record?.last_acknowledged_sequence ?? eventCount;
        public bool CaptureStopped => stopConfirmed && !CaptureMayBeRunning;
        public bool SessionFinalized => Phase == CapturePhase.Completed && !string.IsNullOrEmpty(ServerSessionId);
        public bool CheckpointPending => scheduledCheckpoints.Count > 0 ||
            record?.pending.Any(p => p.operation == "multiroom.session.checkpoint") == true || inFlight?.Operation == "multiroom.session.checkpoint" || RetryingCheckpointIntents;
        private string completedSessionId;
        private int completedActions, checkpointCount, uploadedActionSampleCount;
        private long eventCount;
        private int acknowledgedChunks;
        public event Action Changed;
        public event Action<string> Diagnostic;

        public MultiRoomCaptureSession(IMultiRoomCaptureTransport transport, ICaptureOutbox outbox, Func<double> clock, Func<long> utc)
        {
            this.transport = transport; this.outbox = outbox; this.clock = clock; this.utc = utc;
            try { record = outbox.Load(); Phase = record == null ? CapturePhase.Idle : CapturePhase.Recovery;
                recovering = inspectionOnly = record != null;
                if (record != null) { round = record.round_index; repetition = record.repetition_index; action = record.action_index; retry = record.retry_index;
                    submittedRequests = record.interruption?.submitted_requests ?? record.submitted_requests;
                    if (record.capture_may_be_running && !string.IsNullOrEmpty(record.server_session_id)) record.capture_start_attempted = true;
                    CaptureStartFailed = !record.capture_started && !string.IsNullOrEmpty(record.server_session_id) &&
                        (record.abort_reason == "capture_error" || record.interruption?.original?.operation == "sniffer.start" ||
                         record.interruption?.original?.code == "CAPTURE_START_FAILED");
                    string known = record.interruption?.original?.code ?? record.archive?.error_code ?? (CaptureStartFailed ? "CAPTURE_START_FAILED" : record.abort_reason ?? "PROCESS_INTERRUPTED");
                    var original = record.interruption?.original ?? Failure("ORIGINAL_CAUSE_UNAVAILABLE", "Original cause unavailable; last known error: " + known);
                    if (record.interruption == null && record.terminal_unix_ms > 0) original.occurred_unix_ms = record.terminal_unix_ms;
                    LatchInterruption(original, cleanup: false); } }
            catch (Exception) { loadFailed = metadataUnreadable = true; Phase = CapturePhase.Recovery;
                LatchInterruption(Failure("OUTBOX_UNREADABLE", "Original cause unavailable; last known error: OUTBOX_UNREADABLE"), cleanup: false); }
        }
        public bool TryStart(MultiRoomPrototypeState state, int repetitions, string buildId, string commit = "editor", JObject study = null)
        {
            if (HasRecovery || (Phase != CapturePhase.Idle && Phase != CapturePhase.Failed)) return false;
            var targets = state.TargetAreas.OrderBy(a => a.Id, StringComparer.Ordinal).ToArray();
            if (targets.Length == 0 || state.ActionActive || targets.Any(a => !a.IsRegistered) || state.Method != PrototypeActionMethod.NfcTag) return false;
            string clientId = Guid.NewGuid().ToString("N");
            var manifest = new CreateManifest
            {
                client_session_id = clientId, app_version = buildId, notes = "build=" + buildId + "; commit=" + commit, method = "nfc_tag", client_created_unix_ms = utc(),
                spaces = state.Areas.Select(a => new Space { space_id = a.Id, display_name = a.Name, role = a.IsTransit ? "transit" : targets.Any(t => t.Id == a.Id) ? "target" : "safe" }).ToArray(),
                channel_map = targets.Select((a, i) => new Channel { channel_index = i, space_id = a.Id }).ToArray(),
                schedule = new Schedule { round_count = Math.Max(1, state.RoundCount), repetitions_per_target = repetitions }, study = study == null ? null : (JObject)study.DeepClone(),
                network_metric = study == null ? null : MultiRoomProtocolV2Validation.ByteVolumeMetric
            };
            if (study != null)
                manifest.notes += "; cooldown_timing_policy=" + MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy;
            try
            {
                // Normalize and detach every participant-editable value before any request.
                var request = MultiRoomProtocolV2Requests.Create(manifest, null, Guid.NewGuid().ToString("N"), utc());
                manifest = JObject.Parse(request.Json)["body"].ToObject<CreateManifest>();
                record = new CaptureRecoveryRecord { build_id = buildId, client_session_id = clientId, manifest = manifest,
                    channel_map_hash = MultiRoomProtocolV2Validation.ChannelMapHash(JArray.FromObject(manifest.channel_map)) };
                studyAnalysisPresentation.Clear();
                studyFinalDrainStarted = null; completedPendingStudyAnalyses = 0; nextAnalysisPollIndex = 0; nextAnalysisPoll = 0;
                submittedRequests = record.submitted_requests;
                ErrorCode = ""; CaptureStartFailed = false; stopConfirmed = false; recovering = false; consumedSamples = 0;
                completedSessionId = null; completedActions = checkpointCount = uploadedActionSampleCount = acknowledgedChunks = 0; eventCount = 0;
                round = repetition = action = 1; retry = 0; expected = detected = null;
                SetPhase(CapturePhase.CheckingServer);
                return true;
            }
            catch (Exception) { record = null; FailBeforeCreate("MANIFEST_INVALID"); return false; }
        }
        public void SetContext(int roundIndex, int repetitionIndex, int actionIndex, int retryIndex, string expectedId, string detectedId = null)
        { if (Interrupted) return; round = Math.Max(1, roundIndex); repetition = Math.Max(1, repetitionIndex); action = Math.Max(1, actionIndex); retry = retryIndex; expected = expectedId; detected = detectedId;
            if (record != null) { record.round_index = round; record.repetition_index = repetition; record.action_index = action; record.retry_index = retry; } }
        public bool CanAbortRecovery => CanRecover && record?.terminal_sent != true;
        public bool CanRecover => !Interrupted && Phase == CapturePhase.Recovery && !loadFailed && record != null;
        public void SetActive(string spaceId) => Guard(() => SetActiveCore(spaceId));
        public void Observe(string type, string reason = null) => Guard(() => ObserveCore(type, reason));
        public void ActionCompleted() => Guard(ActionCompletedCore);
        public void ConfigureCheckpointTiming(double phaseEndSeconds, double postActionSeconds)
        {
            if (HasRecovery || double.IsNaN(phaseEndSeconds) || double.IsNaN(postActionSeconds) ||
                double.IsInfinity(phaseEndSeconds) || double.IsInfinity(postActionSeconds) || phaseEndSeconds < 0 || postActionSeconds < 0)
                throw new InvalidOperationException("CHECKPOINT_TIMING_INVALID");
            phaseEndDelay = phaseEndSeconds; postActionDelay = postActionSeconds;
        }
        public void Finish(bool stopped) => Guard(() => FinishCore(stopped));
        public void Interrupt(string reason)
        {
            if (Phase == CapturePhase.Archived) return;
            if (Interrupted) { AddInterruptionSecondary(reason); TryPersistInterruption(); return; }
            InterruptCore(reason);
        }
        private void Guard(Action operation)
        {
            if (Interrupted || loadFailed || Phase == CapturePhase.Archived || Phase == CapturePhase.Archiving) return;
            try { operation(); }
            catch (Exception) { PreserveFailure("OUTBOX_OR_CAPTURE_INVALID"); }
        }
        private void SetActiveCore(string spaceId)
        {
            if (!IsActive && spaceId != null) return;
            if (IsActive && !EnsureSamplingContinuity()) return;
            Vectors.SetActive(spaceId, clock());
            CollectSamples();
        }
        private void ObserveCore(string type, string reason = null, JObject doorwayTiming = null)
        {
            if (record == null || record.terminal_sent || string.IsNullOrEmpty(record.server_session_id)) return;
            // Lifecycle observations use the existing action_reset event plus a bounded reason.
            string[] types = { "connection_ready", "connection_lost", "registration_completed", "action_window_opened", "action_started", "action_finished", "wrong_registered_tag", "unknown_tag", "duplicate_scan_ignored", "mistake_reported", "action_reset", "transit_started", "transit_finished", "device_test_stopped", "session_started", "capture_started", "capture_stopped", "session_completed" };
            if (!types.Contains(type)) { reason = type; type = "action_reset"; }
            long sequence = record.next_event_sequence++;
            record.events.Add(new ProtocolEvent { event_id = MultiRoomCaptureProtocol.StableId("e_", record.client_session_id + ":" + sequence), sequence = sequence,
                event_type = type, client_unix_ms = utc(), client_monotonic_ms = Math.Max(0, (long)(clock() * 1000)), method = "nfc_tag",
                expected_space_id = KnownSpace(expected), detected_space_id = KnownSpace(detected), round_index = round, repetition_index = repetition,
                action_index = action, retry_count = retry, result = type,
                details = reason == null ? new JObject() : new JObject { ["reason"] = reason.Length > 64 ? reason.Substring(0, 64) : reason } });
            if (IsAnalyzedStudy && studyEventContext != null)
                record.events.Last().details["study"] = studyEventContext.DeepClone();
            if (doorwayTiming != null) record.events.Last().details["doorway_timing"] = doorwayTiming.DeepClone();
            if (type == "wrong_registered_tag") record.wrong_tags++;
            if (type == "unknown_tag") record.unknown_tags++;
            if (type == "mistake_reported") record.retries++;
            if (record.events.Count >= 32) QueueEvents();
            Save();
        }
        private string KnownSpace(string id) => id != null && record.manifest.spaces.Any(s => s.space_id == id) ? id : null;
        private void ActionCompletedCore()
        {
            if (!IsActive) return;
            if (!EnsureSamplingContinuity()) return;
            if (expected != null && !record.manifest.channel_map.Any(c => c.space_id == expected)) return;
            record.completed_actions++;
            string checkpointType = IsAnalyzedStudy ? null : MultiRoomProductionStudySchedule.CheckpointType(record.completed_actions);
            if (checkpointType != null)
            {
                if (checkpointType != "phase_end" && checkpointType != "post_action") throw new ArgumentException("CHECKPOINT_TYPE_INVALID");
                scheduledCheckpoints.Add(new ScheduledCheckpoint { type = checkpointType, round = round, repetition = repetition, action = action,
                    due = clock() + (checkpointType == "phase_end" ? phaseEndDelay : postActionDelay) });
                scheduledCheckpoints.Sort((first, second) => first.due != second.due ? first.due.CompareTo(second.due) : first.action.CompareTo(second.action));
                Diagnostic?.Invoke("checkpoint_scheduled type=" + checkpointType + " round=" + round + " action=" + action);
            }
            CollectSamples(); QueueAll(); Save(); Changed?.Invoke();
        }
        private void FinishCore(bool stopped)
        {
            if (!IsActive) return;
            if (!EnsureSamplingContinuity()) return;
            if (!stopped && IsAnalyzedStudy) studyFinalDrainStarted ??= clock();
            if (!stopped && CheckpointPending)
            {
                // Continue sampling the post-action tail and polling capture health until
                // the final checkpoint's action/event uploads and materialization are acknowledged.
                Vectors.SetActive(null, clock()); CollectSamples();
                record.terminal_intent = "completed"; record.checkpoint_tail_pending = true; Save(); Changed?.Invoke(); return;
            }
            CompleteNormalStop(stopped);
        }
        private void CompleteNormalStop(bool stopped)
        {
            scheduledCheckpoints.Clear();
            RetainOutstandingCheckpointsAtStop();
            record.checkpoint_tail_pending = false;
            Vectors.RecordFinalZero(clock()); CollectSamples();
            record.terminal_intent = stopped ? "stopped" : "completed";
            record.terminal_unix_ms = utc();
            ObserveCore(stopped ? "device_test_stopped" : "session_completed");
            QueueAll(); Save();
            // Independent cleanup cancels both request lanes and preempts builds.
            BeginSafeStop(false, true);
        }
        private void InterruptCore(string reason, bool resumeSynchronization = false)
        {
            if (record == null && !loadFailed) return;
            LatchInterruption(Failure(reason == "connection_lost" ? "CONNECTION_LOST_CAPTURE_UNCONFIRMED" : reason.ToUpperInvariant(), reason));
        }
        public bool Recover(bool abort)
        {
            if (Interrupted) return RetryInterruptedPreservation();
            if (Phase != CapturePhase.Recovery || loadFailed || record == null) return false;
            if (abort && record.terminal_sent) { ErrorCode = "RESUME_TERMINAL_RECONCILIATION"; Changed?.Invoke(); return false; }
            PrepareCheckpointRecovery(abort);
            if (abort) record.pending.RemoveAll(p => p.operation == "multiroom.session.checkpoint");
            if (abort && IsAnalyzedStudy) { record.pending.RemoveAll(p => MultiRoomAnalyzedProtocol.IsAnalysisOperation(p.operation)); record.pending_analyses.Clear(); }
            // Scheduled delays use this process's monotonic clock. A restarted process
            // cannot resume that sampling tail or claim normal completion without it.
            if (record.checkpoint_tail_pending && !record.terminal_sent && !OutstandingCheckpointIntents)
            { record.terminal_intent = "aborted"; record.abort_reason = "capture_error"; record.terminal_unix_ms = utc(); record.checkpoint_tail_pending = false; }
            else if (abort || string.IsNullOrEmpty(record.terminal_intent))
            { record.terminal_intent = "aborted"; record.abort_reason = "operator_aborted"; record.terminal_unix_ms = utc(); }
            inspectionOnly = false; recovering = true; stopConfirmed = false; remoteState = null;
            ErrorCode = CaptureStartFailed ? "CAPTURE_START_FAILED" : "";
            generation++; inFlight = null; checkpointInFlight = null; transport.Cancel();
            try { Save(); SetPhase(CapturePhase.RecoveringServer); return true; }
            catch (Exception) { SetPhase(CapturePhase.Recovery); return false; }
        }
        public void Tick()
        {
            if (safetyBusy) { if (clock() >= safetyDeadline) SafetyFailed(); return; }
            if (Interrupted)
            {
                if (Phase == CapturePhase.Archived) return;
                if (inFlight != null && clock() >= deadline) { ArchiveFailed("CAPTURE_PRESERVATION_TIMEOUT"); return; }
                if (interruptionCleanupPending) { interruptionCleanupPending = false; BeginSafeStop(true, resumeSynchronization: false); }
                return;
            }
            if (IsActive)
            {
                try { if (!EnsureSamplingContinuity() || !EnsureStudyTimingUsable(true)) return; Vectors.Tick(clock()); CollectSamples(); QueueDueCheckpoints(); } catch (Exception) { PreserveFailure("CHECKPOINT_OR_OUTBOX_INVALID"); return; }
                if (Vectors.Samples.Count >= (IsAnalyzedStudy ? 86400 : MaximumSamples) || clock() - recordingStart >= (IsAnalyzedStudy ? 86400 : 3600) || record.pending.Count >= 120)
                { Interrupt("memory_bound"); return; }
                if (IsAnalyzedStudy && studyFinalDrainStarted.HasValue && clock() - studyFinalDrainStarted.Value >= StudyFinalDrainSeconds)
                { Interrupt("study_final_drain_incomplete"); return; }
            }
            if (inFlight != null)
            {
                if (clock() >= deadline) LatchInterruption(Failure("CONNECTION_LOST_CAPTURE_UNCONFIRMED", "Request acknowledgement timed out", inFlight));
                else try { TickCheckpointIntents(); } catch (Exception) { PreserveFailure("CHECKPOINT_OR_OUTBOX_INVALID"); }
                return;
            }
            try { TickCheckpointIntents(); if (!safetyBusy) Pump(); }
            catch (Exception) { PreserveFailure("CAPTURE_VALIDATION_FAILED"); }
        }
        private void Pump()
        {
            if (Interrupted) return;
            switch (Phase)
            {
                case CapturePhase.CheckingServer:
                case CapturePhase.RecoveringServer:
                    Send(CaptureWireRequest.Control("server_info", utc()), body =>
                    {
                        if (IsAnalyzedStudy && recovering && !inspectionOnly && (OutstandingCheckpointIntents || record.pending.Any(p => MultiRoomAnalyzedProtocol.IsAnalysisOperation(p.operation))) && !MultiRoomAnalyzedProtocol.Supports(body, requireCurrentWaitingPolicy: (int?)record.manifest.study?["waiting_policy_version"] == MultiRoomProtocolV2Validation.CurrentWaitingPolicyVersion, requireByteVolume: record.manifest.network_metric != null))
                        { PreserveFailure("ANALYZED_STUDY_REQUIRED"); return; }
                        if (!recovering && IsAnalyzedStudy && MultiRoomAnalyzedProtocol.SelectTimingPolicy(body) == 0)
                        { FailBeforeCreate("STUDY_TIMING_POLICY_UNSUPPORTED"); return; }
                        if (!recovering && IsAnalyzedStudy && !MultiRoomAnalyzedProtocol.Supports(body))
                        { FailBeforeCreate("WAITING_POLICY_UNSUPPORTED"); return; }
                        if (!MultiRoomCaptureProtocol.SupportsV2(body.ToString()) || (!recovering && (!MultiRoomCaptureProtocol.SupportsCheckpoints(body) || !MultiRoomCaptureProtocol.SupportsCaptureWithoutAnalysis(body.ToString()) || (IsAnalyzedStudy ? !MultiRoomAnalyzedProtocol.Supports(body) : !MultiRoomCaptureProtocol.IsCaptureOnly(body.ToString())))) || (int?)body["multiroom_max_spaces"] < record.manifest.spaces.Length || (string)body["service"] != "CamDetectRfcommDebug" ||
                            (string)body["uuid"] != "8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21" ||
                            (string)body["protocol"] != "uint32_be_json_len + uint32_be_binary_len + json + binary")
                        { if (recovering) PreserveFailure("V2_UNSUPPORTED"); else FailBeforeCreate("V2_UNSUPPORTED"); return; }
                        if (!recovering && IsAnalyzedStudy)
                        {
                            record.study_timing_policy_version = MultiRoomAnalyzedProtocol.SelectTimingPolicy(body);
                            Diagnostic?.Invoke("study_timing_policy=" + record.study_timing_policy_version +
                                " maximum_observation_age_ms=" + MaximumStudyClockObservationAgeMs);
                            Save();
                        }
                        SetPhase(recovering ? string.IsNullOrEmpty(record.server_session_id) ? inspectionOnly ? CapturePhase.RecoveringCapture : CapturePhase.CreatingSession : CapturePhase.RecoveringSession : CapturePhase.CheckingCapture);
                    }); break;
                case CapturePhase.CheckingCapture:
                    Send(CaptureWireRequest.Control("sniffer.status", utc()), body =>
                    {
                        if (!IsCaptureStopped(body)) { FailBeforeCreate("CAPTURE_NOT_STOPPED"); return; }
                        Save(); SetPhase(CapturePhase.CreatingSession);
                    }); break;
                case CapturePhase.CreatingSession:
                    Save();
                    Send(CaptureWireRequest.From(MultiRoomProtocolV2Requests.Create(record.manifest, null, NewId(), utc())), body =>
                    {
                        if ((string)body["channel_map_hash"] != record.channel_map_hash || (int)body["channel_count"] != record.manifest.channel_map.Length ||
                            (string)body["network_metric"] != record.manifest.network_metric) throw new InvalidOperationException();
                        record.server_session_id = (string)body["session_id"];
                        if (string.IsNullOrWhiteSpace(record.server_session_id)) throw new InvalidOperationException("SERVER_SESSION_REQUIRED");
                        Save();
                        SetPhase(recovering ? CapturePhase.RecoveringSession : CapturePhase.StartingCapture);
                    }); break;
                case CapturePhase.StartingCapture:
                    record.capture_start_attempted = record.capture_may_be_running = true; Save();
                    Send(CaptureWireRequest.Control("sniffer.start", utc(), new JObject { ["session_id"] = record.server_session_id }), body =>
                    {
                        if (!IsCaptureHealthy(body) || body["sniffer_t0_unix_ms"]?.Type != JTokenType.Integer || (long)body["sniffer_t0_unix_ms"] <= 0)
                        { StartupCaptureFailure(); return; }
                        record.capture_started = true; record.sniffer_t0_unix_ms = (long)body["sniffer_t0_unix_ms"];
                        record.capture_id = (string)body["capture_id"];
                        record.client_t0_unix_ms = utc(); recordingStart = clock(); nextHealthCheck = clock() + HealthIntervalSeconds; consumedSamples = 0;
                        Vectors.Freeze(record.manifest.channel_map.Select(c => new PrototypeArea(c.space_id, c.space_id)), IsAnalyzedStudy ? recordingStart : clock());
                        CollectSamples(); ObserveCore("connection_ready"); ObserveCore("registration_completed"); ObserveCore("session_started"); ObserveCore("capture_started");
                        Save(); SetPhase(CapturePhase.Active);
                    }); break;
                case CapturePhase.Active:
                case CapturePhase.Synchronizing:
                    if (IsActive && clock() >= nextHealthCheck)
                        SendCaptureHealthObservation();
                    else if (SendCheckpointAvailability()) { }
                    else if (record.pending.Count > 0) SendPending();
                    else if (IsActive && IsAnalyzedStudy && clock() >= nextStudyClockRetry)
                        SendCaptureHealthObservation(timingRetry: true);
                    else if (IsCompleting && !CheckpointPending) CompleteNormalStop(false);
                    else if (IsActive && IsAnalyzedStudy && record.pending_analyses.Count > 0) PollStudyAnalysis();
                    else if (Phase == CapturePhase.Synchronizing)
                    {
                        // A recovered outbox may already be at its durable request bound.
                        // Drain it before materializing the retained sample/event buffers.
                        if (record.samples.Count > 0 || record.events.Count > 0) { QueueAll(); Save(); }
                        else if (OutstandingCheckpointIntents)
                        {
                            if (HasDeferredCheckpoints && !RetryingCheckpointIntents)
                            { ErrorCode = "CHECKPOINT_DEFERRED"; Save(); SetPhase(CapturePhase.Recovery); }
                        }
                        else if (record.checkpoint_completion_deferred)
                        { ErrorCode = "CHECKPOINT_ANALYSIS_INCOMPLETE"; Save(); SetPhase(CapturePhase.Recovery); }
                        else SetPhase(CapturePhase.Verifying);
                    }
                    break;
                case CapturePhase.StoppingCapture:
                    BeginSafeStop(false); break;
                case CapturePhase.RecoveringSession:
                case CapturePhase.Verifying:
                    bool recoveryQuery = Phase == CapturePhase.RecoveringSession;
                    Send(CaptureWireRequest.From(MultiRoomProtocolV2Requests.Status(record.server_session_id, null, NewId(), utc())), body =>
                    {
                        ValidateSession(body); remoteState = (string)body["state"];
                        if (recoveryQuery) { SetPhase(CapturePhase.RecoveringCapture); return; }
                        VerifyStoredData(body);
                        if (!stopConfirmed) throw new InvalidOperationException();
                        if (remoteState != "created") { VerifyTerminalAndClose(body); return; }
                        SetPhase(record.terminal_intent == "aborted" ? CapturePhase.Aborting : CapturePhase.Finalizing);
                    }); break;
                case CapturePhase.RecoveringCapture:
                    Send(CaptureWireRequest.Control("sniffer.status", utc()), body =>
                    {
                        string status = (string)body["status"];
                        if (status != "running" && status != "stopped" && status != "launching" && status != "starting" && status != "stopping" && status != "failed" && status != "unknown") throw new InvalidOperationException();
                        if ((bool?)body["capture_ended_unexpectedly"] == true) CaptureEndedUnexpectedly();
                        if (inspectionOnly) { record.capture_may_be_running = !IsCaptureStopped(body); Save(); inspectionOnly = false; SetPhase(CapturePhase.Recovery); return; }
                        if (!IsCaptureStopped(body)) { record.capture_may_be_running = true; Save(); BeginSafeStop(false); }
                        else { record.capture_may_be_running = false; stopConfirmed = true; Save(); SetPhase(CapturePhase.Synchronizing); }
                    }); break;
                case CapturePhase.Finalizing:
                case CapturePhase.Aborting:
                    var terminal = TerminalRequest();
                    record.terminal_sent = true; Save();
                    Send(terminal, body => { string key = terminal.Operation.EndsWith("abort") ? "abort_id" : "finalization_id";
                        if (record.pending.Count != 0 || !JToken.DeepEquals(body[key], JObject.Parse(terminal.Json)["body"][key])) throw new InvalidOperationException(); Close(); }); break;
            }
        }
        private void Send(CaptureWireRequest request, Action<JObject> completed, bool checkpointLane = false)
        {
            if (Interrupted && !InterruptionControl(request.Operation)) return;
            Diagnostic?.Invoke("send op=" + request.Operation + " request_id=" + request.Id + " phase=" + Phase);
            int currentGeneration = generation;
            var ownerRecord = record;
            var submitted = Interrupted ? null : TrackSubmitted(request);
            if (checkpointLane) { checkpointInFlight = request; checkpointRequestDeadline = clock() + request.WatchdogTimeoutSeconds; }
            else { inFlight = request; deadline = clock() + request.WatchdogTimeoutSeconds; }
            Action<string> receive = json =>
            {
                ObserveHistoricalResponse(ownerRecord, submitted, json);
                if (currentGeneration != generation || (checkpointLane ? checkpointInFlight : inFlight) != request) return;
                if (Interrupted && !InterruptionControl(request.Operation)) return;
                if (checkpointLane) checkpointInFlight = null; else inFlight = null;
                if (string.IsNullOrWhiteSpace(json))
                {
                    if (Interrupted) ArchiveFailed("CAPTURE_PRESERVATION_CONNECTION_LOST");
                    else LatchInterruption(Failure("CONNECTION_LOST_CAPTURE_UNCONFIRMED", "Request acknowledgement unavailable", request));
                    return;
                }
                try
                {
                    JObject envelope = JObject.Parse(json), body;
                    if ((string)envelope["id"] != request.Id || (string)envelope["op"] != request.Operation) throw new InvalidOperationException();
                    bool ok = envelope["ok"]?.Type == JTokenType.Boolean && (bool)envelope["ok"];
                    if (!ok)
                    {
                        if (HandleCheckpointNotReady(request, json)) return;
                        if (StopForInitialCheckpointFailure(request, envelope)) return;
                        string status = envelope["status"]?.Type == JTokenType.Integer ? envelope["status"].ToString() : "invalid";
                        Diagnostic?.Invoke("reject op=" + request.Operation + " request_id=" + request.Id +
                            " status=" + status + " reason=" + SafeServerReason(envelope["error"]));
                        if (Interrupted) { AddInterruptionSecondary("CAPTURE_PRESERVATION_REJECTED", SafeServerReason(envelope["error"])); ArchiveFailed("CAPTURE_PRESERVATION_REJECTED"); }
                        else { if (request.Operation == "sniffer.start") CaptureStartFailed = true;
                            LatchInterruption(Failure(request.Operation == "sniffer.start" ? "CAPTURE_START_FAILED" : "SERVER_REQUEST_FAILED", request: request, response: envelope)); }
                        return;
                    }
                    if (request.Operation.StartsWith("multiroom.session.", StringComparison.Ordinal))
                    {
                        body = MultiRoomProtocolV2Responses.Parse(json, request.Operation, request.Id).Body;
                        if (request.Operation != "multiroom.session.create" && (string)body["session_id"] != record.server_session_id) throw new InvalidOperationException();
                    }
                    else
                    {
                        if ((int?)envelope["status"] != 200 || envelope["error"]?.Type != JTokenType.Null || !(envelope["body"] is JObject)) throw new InvalidOperationException();
                        body = (JObject)envelope["body"];
                    }
                    Diagnostic?.Invoke("ack op=" + request.Operation + " request_id=" + request.Id);
                    completed(body);
                }
                catch (Exception exception)
                {
                    if (Phase == CapturePhase.Archiving) ArchiveFailed("CAPTURE_PRESERVATION_RESPONSE_INVALID");
                    else if (Interrupted) { AddInterruptionSecondary("RESPONSE_OR_OUTBOX_INVALID", exception.Message); TryPersistInterruption(); }
                    else LatchInterruption(Failure("RESPONSE_OR_OUTBOX_INVALID", exception.Message, request));
                }
                Changed?.Invoke();
            };
            if (transport is IMultiRoomCaptureFailureTransport failureAware)
                failureAware.SendObserved(request, receive, json => ObserveHistoricalResponse(ownerRecord, submitted, json), failure =>
                {
                    if (currentGeneration != generation || (checkpointLane ? checkpointInFlight : inFlight) != request) return;
                    if (checkpointLane) checkpointInFlight = null; else inFlight = null;
                    if (Interrupted) { ArchiveFailed("CAPTURE_PRESERVATION_CONNECTION_LOST"); return; }
                    LatchInterruption(Failure(failure == CaptureTransportFailure.Timeout ? "REQUEST_TIMEOUT_CAPTURE_UNCONFIRMED" : "CONNECTION_LOST_CAPTURE_UNCONFIRMED",
                        failure == CaptureTransportFailure.Timeout ? "Request acknowledgement timed out; remote commit is unknown" : "Request acknowledgement unavailable", request));
                });
            else if (transport is IMultiRoomCaptureObservedTransport observed)
                observed.SendObserved(request, receive, json => ObserveHistoricalResponse(ownerRecord, submitted, json));
            else transport.Send(request, receive);
        }
        private static string SafeServerReason(JToken error)
        {
            if (error?.Type != JTokenType.String) return "server_error";
            // Keep a useful bounded sentence, while removing structured secrets,
            // hardware identifiers and opaque IDs before any diagnostic output.
            string message = new string(((string)error).Take(4096).Select(c => c >= 32 && c <= 126 ? c : ' ').ToArray());
            message = Regex.Replace(message, @"\b((?:token|password|authorization|secret|(?:nfc[_ -]?)?uid|device[_ -]?id)[""']?\s*[:=]\s*)(?:""[^""]*""|'[^']*'|[^\s,;]+)", "$1[redacted]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            message = Regex.Replace(message, @"\bBearer\s+[^\s,;]+", "Bearer [redacted]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            message = Regex.Replace(message, @"\b(?:[0-9a-f]{2}[:-]){3,}[0-9a-f]{2}\b|\b[0-9a-f]{8,}\b|\b[A-Za-z0-9+/=\-]{24,}\b", "[redacted]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            message = Regex.Replace(message, @"\s+", " ").Trim();
            if (string.IsNullOrEmpty(message.Replace("[redacted]", "").Trim(' ', ':', '=', ',', ';')))
                return "server_error";
            return message.Length > 200 ? message.Substring(0, 200) : message;
        }
        private void SendPending()
        {
            if (Interrupted) return;
            CapturePending pending = record.pending.FirstOrDefault(p =>
                p.operation == "multiroom.session.upload_action" || p.operation == "multiroom.session.append_events") ?? record.pending[0];
            CaptureWireRequest request = pending.Request((string)record.manifest.study?["profile"]);
            Send(request, body =>
            {
                var sent = (JObject)JObject.Parse(request.Json)["body"];
                if (request.Operation == "multiroom.session.upload_action")
                {
                    foreach (string key in new[] { "upload_id", "sample_start_index", "sample_count", "channel_count" })
                        if (!JToken.DeepEquals(sent[key], body[key])) throw new InvalidOperationException();
                    string hash = MultiRoomCaptureProtocol.Hash(request.Binary);
                    if ((string)body["binary_sha256"] != hash) throw new InvalidOperationException();
                    record.receipts.Add(new CaptureReceipt { upload_id = (string)body["upload_id"], sample_start_index = (int)body["sample_start_index"], sample_count = (int)body["sample_count"], binary_sha256 = hash });
                }
                else if (request.Operation == "multiroom.session.append_events")
                {
                    var events = (JArray)sent["events"];
                    if ((string)body["batch_id"] != (string)sent["batch_id"] || (int)body["accepted_count"] + (int)body["duplicate_count"] != events.Count || (long)body["last_sequence"] != (long)events.Last["sequence"]) throw new InvalidOperationException();
                    record.last_acknowledged_sequence = (long)body["last_sequence"];
                }
                else if (MultiRoomAnalyzedProtocol.IsAnalysisOperation(request.Operation))
                {
                    ValidateAnalysisScope(sent, body);
                    if (StopForUnavailableAnalysisBaseline(body, request)) return;
                    record.pending_analyses.Single(x => (string)x["analysis_id"] == (string)body["analysis_id"])["state"] = body["state"].DeepClone();
                }
                else
                {
                    AcknowledgeCheckpoint(sent, body);
                }
                record.pending.Remove(pending); Save();
            });
        }
        private void CalibrateCheckpointClock(JObject body, double sentClock, long sentUtc, string requestId)
        {
            if (IsAnalyzedStudy) { ObserveStudyClock(body, sentClock, sentUtc, requestId); return; }
            // A cumulative session must retain one time axis across every checkpoint.
            // Later health polls still run; local wall-clock continuity is checked on every tick.
            if (record.clock_sync != null) return;
            long receivedUtc = utc(), rtt = (long)Math.Ceiling((clock() - sentClock) * 1000);
            long elapsed = (long)Math.Round((clock() - recordingStart) * 1000);
            if (body["server_unix_ms"]?.Type != JTokenType.Integer || rtt < 0 || rtt > 900 ||
                Math.Abs(receivedUtc - sentUtc - rtt) > 50 || Math.Abs(receivedUtc - record.client_t0_unix_ms - elapsed) > 50 ||
                record.client_t0_unix_ms + (long)body["server_unix_ms"] + (rtt + 1) / 2 - receivedUtc < record.sniffer_t0_unix_ms)
            { Diagnostic?.Invoke("checkpoint_clock_alignment=unavailable"); return; }
            record.clock_sync = new CheckpointClockSync { client_send_unix_ms = sentUtc, client_receive_unix_ms = receivedUtc,
                round_trip_ms = rtt, server_unix_ms = (long)body["server_unix_ms"], client_sample_zero_elapsed_ms = elapsed };
            Save();
        }
        private void QueueDueCheckpoints()
        {
            while (scheduledCheckpoints.Count > 0 && clock() >= scheduledCheckpoints[0].due)
            {
                if (record.clock_sync == null)
                { Diagnostic?.Invoke("checkpoint_rejected reason=clock_alignment_unavailable"); throw new InvalidOperationException("CHECKPOINT_CLOCK_ALIGNMENT_UNAVAILABLE"); }
                var cp = scheduledCheckpoints[0];
                int end = (int)Math.Floor(clock() - recordingStart) - 1;
                if (end < 0 || end >= record.next_sample_index) throw new InvalidOperationException("CHECKPOINT_SAMPLE_RANGE_INVALID");
                QueueAll(); // Only this fixed prefix is an acknowledgement dependency.
                var request = MultiRoomProtocolV2Requests.Checkpoint(new CheckpointDescription {
                    session_id = record.server_session_id, checkpoint_id = "cp_" + record.next_checkpoint_index.ToString("D4"),
                    checkpoint_type = cp.type, checkpoint_unix_ms = utc(), sample_end_index = end,
                    round_index = cp.round, repetition_index = cp.repetition, action_index = cp.action,
                    channel_map_hash = record.channel_map_hash, clock_sync = record.clock_sync }, null, NewId(), utc());
                Diagnostic?.Invoke("[MultiRoomCheckpoint] id=cp_" + record.next_checkpoint_index.ToString("D4") +
                    " type=" + cp.type + " action_ordinal=" + cp.action + " sample_end_index=" + end);
                AddCheckpointIntent(CaptureWireRequest.From(request));
                record.next_checkpoint_index++; scheduledCheckpoints.RemoveAt(0); Save();
            }
        }
        private void CollectSamples()
        {
            if (record == null || !record.capture_started) return;
            bool changed = consumedSamples < Vectors.Samples.Count;
            while (consumedSamples < Vectors.Samples.Count)
            {
                var sample = Vectors.Samples[consumedSamples++];
                record.samples.Add(new CaptureSample { index = record.next_sample_index++, values = sample.Vector.Select(v => (float)v).ToArray() });
            }
            if (IsAnalyzedStudy && IsActive)
            {
                // These rows are local mutable evidence, never an already queued
                // payload. An accepted observed edge can correct the last second.
                int tailStart = Math.Max(Vectors.SealedSampleCount, (int)Math.Floor(clock() - recordingStart) - 1);
                foreach (var pending in record.samples.Where(s => s.index >= tailStart))
                {
                    var values = Vectors.Samples[pending.index].Vector.Select(v => (float)v).ToArray();
                    if (!pending.values.SequenceEqual(values)) { pending.values = values; changed = true; }
                }
            }
            if (record.samples.Count >= 256) QueueSamples();
            if (changed) Save();
        }
        private void QueueAll() { QueueSamples(); QueueEvents(); }
        private void QueueSamples()
        {
            if (record == null || string.IsNullOrEmpty(record.server_session_id) || record.samples.Count == 0) return;
            while (record.samples.Count > 0 && record.pending.Count < AtomicCaptureOutbox.MaximumPendingRequests)
            {
                int publishable = IsAnalyzedStudy && IsActive ? Vectors.PublishableSampleCount(clock()) : int.MaxValue;
                var samples = record.samples.TakeWhile(s => s.index < publishable).Take(256).ToArray();
                if (samples.Length == 0) break;
                var description = new UploadDescription { session_id = record.server_session_id, sample_start_index = samples[0].index,
                    upload_id = MultiRoomCaptureProtocol.StableId("u_", record.client_session_id + ":" + samples[0].index + ":" + samples.Length + ":" + record.channel_map_hash),
                    client_t0_unix_ms = record.client_t0_unix_ms, sniffer_t0_unix_ms = record.sniffer_t0_unix_ms,
                    metadata = new UploadMetadata { round_index = Math.Max(1, round), repetition_index = Math.Max(1, repetition), first_action_index = Math.Max(1, action), last_action_index = Math.Max(1, action), method = "nfc_tag" } };
                var packet = MultiRoomProtocolV2Requests.UploadAction(description, samples.Select(s => s.values).ToArray(), record.manifest, null, NewId(), utc());
                record.pending.Add(CapturePending.From(CaptureWireRequest.From(packet))); record.samples.RemoveRange(0, samples.Length);
                if (IsAnalyzedStudy && IsActive) Vectors.SealSamples(samples.Last().index + 1);
            }
        }
        private void QueueEvents()
        {
            if (record == null || string.IsNullOrEmpty(record.server_session_id) || record.events.Count == 0) return;
            while (record.events.Count > 0 && record.pending.Count < AtomicCaptureOutbox.MaximumPendingRequests)
            {
                var events = record.events.Take(32).ToArray();
                string batch = MultiRoomCaptureProtocol.StableId("b_", record.client_session_id + ":" + events[0].sequence + ":" + events.Length);
                var packet = MultiRoomProtocolV2Requests.AppendEvents(record.server_session_id, batch, events, record.manifest, null, NewId(), utc());
                record.pending.Add(CapturePending.From(CaptureWireRequest.From(packet))); record.events.RemoveRange(0, events.Length);
            }
        }
        private void ValidateSession(JObject body)
        {
            if ((string)body["channel_map_hash"] != record.channel_map_hash || (int)body["channel_count"] != record.manifest.channel_map.Length) throw new InvalidOperationException();
        }
        private void VerifyStoredData(JObject body)
        {
            if (OutstandingCheckpointIntents || record.pending.Count != 0 || record.events.Count != 0 || record.samples.Count != 0 || (long)body["last_event_sequence"] != record.next_event_sequence - 1 || (long)body["event_count"] != record.next_event_sequence - 1) throw new InvalidOperationException();
            var ranges = (JArray)body["sample_ranges"];
            if (ranges.Count != record.receipts.Count || ((JArray)body["missing_sample_ranges"]).Count != 0) throw new InvalidOperationException();
            foreach (var r in record.receipts)
                if (!ranges.Any(s => (string)s["upload_id"] == r.upload_id && (int)s["sample_start_index"] == r.sample_start_index && (int)s["sample_count"] == r.sample_count && (string)s["binary_sha256"] == r.binary_sha256)) throw new InvalidOperationException();
            if (record.receipts.Sum(r => r.sample_count) != record.next_sample_index) throw new InvalidOperationException();
        }
        private CaptureWireRequest TerminalRequest()
        {
            if (record.terminal_intent == "aborted")
                return CaptureWireRequest.From(MultiRoomProtocolV2Requests.Abort(record.server_session_id, MultiRoomCaptureProtocol.StableId("a_", record.client_session_id), record.terminal_unix_ms,
                    record.abort_reason ?? "app_error", new JObject(), null, NewId(), utc()));
            return CaptureWireRequest.From(MultiRoomProtocolV2Requests.Finalize(record.server_session_id, MultiRoomCaptureProtocol.StableId("f_", record.client_session_id), record.terminal_unix_ms,
                record.terminal_intent, new FinalizationSummary { completed_action_count = record.completed_actions, retry_count = record.retries, wrong_tag_count = record.wrong_tags, unknown_tag_count = record.unknown_tags }, null, NewId(), utc()));
        }
        private void VerifyTerminalAndClose(JObject status)
        {
            var intended = JObject.Parse(TerminalRequest().Json)["body"];
            if (!JToken.DeepEquals(intended, status[record.terminal_intent == "aborted" ? "abort" : "finalization"])) throw new InvalidOperationException();
            Close();
        }
        private void Close()
        {
            if (string.IsNullOrWhiteSpace(record.server_session_id) || !stopConfirmed || OutstandingCheckpointIntents)
                throw new InvalidOperationException("CAPTURE_COMPLETION_REQUIRES_SERVER_SESSION_AND_STOP");
            bool aborted = record.terminal_intent == "aborted";
            acknowledgedChunks = record.receipts.Count;
            completedSessionId = record.server_session_id; completedActions = record.completed_actions;
            checkpointCount = record.acknowledged_checkpoints; uploadedActionSampleCount = record.receipts.Sum(r => r.sample_count);
            eventCount = record.last_acknowledged_sequence;
            completedPendingStudyAnalyses = record.pending_analyses.Count;
            outbox.Delete(); record = null; inFlight = null;
            SetPhase(aborted ? CapturePhase.Aborted : CapturePhase.Completed);
        }
        private void StartupCaptureFailure()
        {
            CaptureStartFailed = true; ErrorCode = "CAPTURE_START_FAILED";
            LatchInterruption(Failure("CAPTURE_START_FAILED", "Capture startup was not acknowledged as healthy"));
        }
        private void FailBeforeCreate(string error)
        { ErrorCode = error; record = null; SetPhase(CapturePhase.Failed); }
        private void PreserveFailure(string error)
        {
            if (Phase == CapturePhase.Archived) return;
            if (Phase == CapturePhase.Archiving) { ArchiveFailed(error); return; }
            if (record == null) { SetPhase(CapturePhase.Failed); return; }
            LatchInterruption(Failure(error));
        }
        private void Save()
        {
            if (record == null) return;
            try { outbox.Save(record); }
            catch (Exception)
            {
                loadFailed = true; interruptionPersistenceFailed = interruptionWriteFailed = true;
                LatchInterruption(Failure("OUTBOX_WRITE_FAILED", "Recorded evidence could not be written; capture cleanup is independent"));
                if (Interruption != null) Interruption.preservation_failed = true;
                throw;
            }
        }

        private void SetPhase(CapturePhase phase) { Phase = phase; Diagnostic?.Invoke("phase=" + phase + " pending=" + PendingCount + " capture_unconfirmed=" + CaptureMayBeRunning); Changed?.Invoke(); }
        private static string NewId() => Guid.NewGuid().ToString("N");
    }
}
