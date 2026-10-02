using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public sealed partial class MultiRoomCaptureSession
    {
        private MultiRoomCaptureSession freshSession;
        private string archiveOriginalError, archiveFailureReason;
        public string LastArchivePath { get; private set; }
        public bool CanKeepUnfinishedAndStartNew => Phase == CapturePhase.Recovery && !loadFailed && record != null &&
            !InterruptionPreservationFailed && !CaptureMayBeRunning && !safetyBusy && inFlight == null && checkpointInFlight == null && outbox is IArchivableCaptureOutbox;

        // This explicit choice performs no synchronization or cleanup. The server
        // independently verifies owned shutdown and pins the old capture source.
        public bool TryKeepUnfinishedAndStartNew(Action archived = null)
        {
            if (!CanKeepUnfinishedAndStartNew) return false;
            archiveOriginalError ??= Interruption?.original?.code ?? record.archive?.error_code ?? ErrorCode;
            archiveFailureReason ??= Interruption?.original?.message ?? record.archive?.failure_reason ??
                (string)record.clock_diagnostics?["failure"] ?? record.abort_reason ?? "Original cause unavailable";
            string originalError = archiveOriginalError;
            generation++; inFlight = null; checkpointInFlight = null; transport.Cancel();
            SetPhase(CapturePhase.Archiving);
            try
            {
                Send(CaptureWireRequest.Control("server_info", utc()), info =>
                {
                    if ((string)info["service"] != "CamDetectRfcommDebug" ||
                        (string)info["uuid"] != "8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21" ||
                        (string)info["protocol"] != "uint32_be_json_len + uint32_be_binary_len + json + binary" ||
                        (record.capture_started && (!(info["capabilities"] is JArray capabilities) ||
                            !capabilities.Any(op => (string)op == "sniffer.preserve_capture"))))
                    { ArchiveFailed("CAPTURE_ARCHIVE_UNSUPPORTED"); return; }
                    Send(CaptureWireRequest.Control("sniffer.status", utc()), status =>
                    {
                        if (!IsCaptureStopped(status)) { ArchiveFailed("CAPTURE_ARCHIVE_STOP_UNCONFIRMED"); return; }
                        if (!record.capture_started && record.capture_start_attempted)
                        {
                            var start = NeverStartedRequest(record);
                            if (start == null || !(info["capabilities"] is JArray operations) ||
                                !operations.Any(op => (string)op == "sniffer.start_outcome"))
                            { ArchiveFailed("CAPTURE_START_EVIDENCE_UNCONFIRMED"); return; }
                            var query = new JObject { ["request_id"] = start.request.id, ["session_id"] = record.server_session_id };
                            Send(CaptureWireRequest.Control("sniffer.start_outcome", utc(), query), evidence =>
                            {
                                if (!VerifiedNeverStarted(record, evidence))
                                { ArchiveFailed("CAPTURE_START_EVIDENCE_UNCONFIRMED"); return; }
                                ArchiveStoppedRecord(null, originalError, archived, evidence);
                            });
                            return;
                        }
                        if (!record.capture_started) { ArchiveStoppedRecord(null, originalError, archived); return; }
                        string captureId = (string)status["capture_id"];
                        if (string.IsNullOrEmpty(captureId) || (!string.IsNullOrEmpty(record.capture_id) && record.capture_id != captureId))
                        { ArchiveFailed("CAPTURE_ARCHIVE_OWNER_UNCONFIRMED"); return; }
                        var body = new JObject { ["schema_version"] = 2, ["session_id"] = record.server_session_id,
                            ["sniffer_t0_unix_ms"] = record.sniffer_t0_unix_ms, ["capture_id"] = captureId };
                        Send(CaptureWireRequest.Control("sniffer.preserve_capture", utc(), body), receipt =>
                        {
                            if ((int?)receipt["schema_version"] != 2 || (string)receipt["session_id"] != record.server_session_id ||
                                (string)receipt["capture_id"] != captureId || (long?)receipt["sniffer_t0_unix_ms"] != record.sniffer_t0_unix_ms ||
                                (bool?)receipt["capture_preserved"] != true || (bool?)receipt["capture_stopped"] != true ||
                                (bool?)receipt["ownership_verified"] != true || (long?)receipt["capture_byte_count"] < 0 ||
                                receipt["capture_byte_count"]?.Type != JTokenType.Integer ||
                                string.IsNullOrWhiteSpace((string)receipt["capture_path"]) || !ArchiveHashValid((string)receipt["capture_sha256"]))
                            { ArchiveFailed("CAPTURE_ARCHIVE_SOURCE_UNCONFIRMED"); return; }
                            ArchiveStoppedRecord(receipt, originalError, archived);
                        });
                    });
                });
            }
            catch (Exception) { ArchiveFailed("CAPTURE_ARCHIVE_FAILED"); }
            return true;
        }

        private static bool ArchiveHashValid(string hash) => hash?.Length == 64 && hash.All(c => "0123456789abcdef".Contains(c));
        // A stopped status alone cannot distinguish a failed launch from a lost
        // successful acknowledgement. Only scoped server evidence may resolve it.
        private static CaptureHistoricalRequest NeverStartedRequest(CaptureRecoveryRecord candidate)
        {
            if (candidate == null || candidate.capture_started || !candidate.capture_start_attempted || candidate.capture_may_be_running ||
                !string.IsNullOrEmpty(candidate.capture_id) || string.IsNullOrEmpty(candidate.server_session_id) ||
                candidate.sniffer_t0_unix_ms != 0 || candidate.client_t0_unix_ms != 0 || candidate.terminal_sent ||
                candidate.completed_actions != 0 || candidate.next_sample_index != 0 || candidate.last_acknowledged_sequence != 0 ||
                candidate.next_event_sequence != 1 || candidate.acknowledged_checkpoints != 0 || candidate.samples.Count != 0 ||
                candidate.events.Count != 0 || candidate.pending.Count != 0 || candidate.receipts.Count != 0 ||
                candidate.checkpoint_intents.Count != 0 || candidate.pending_analyses.Count != 0 || candidate.study_checkpoint_origins.Count != 0)
                return null;
            var starts = (candidate.interruption?.submitted_requests ?? candidate.submitted_requests)
                .Where(item => item?.request?.operation == "sniffer.start").ToArray();
            if (starts.Length != 1 || starts[0].acknowledgement == "acknowledged" || starts[0].response_status == 200)
                return null;
            var start = starts[0];
            try
            {
                var sent = JObject.Parse(start.request.json);
                if (string.IsNullOrEmpty(start.request.id) || (string)sent["id"] != start.request.id ||
                    (string)sent["op"] != "sniffer.start" || sent["body"] is not JObject body ||
                    (!string.IsNullOrEmpty((string)body["session_id"]) && (string)body["session_id"] != candidate.server_session_id) ||
                    Convert.FromBase64String(start.request.binary_base64 ?? "").Length != 0)
                    return null;
            }
            catch { return null; }
            return start;
        }
        internal static bool VerifiedNeverStarted(CaptureRecoveryRecord candidate, JObject evidence)
        {
            var start = NeverStartedRequest(candidate);
            if (start == null || evidence == null || evidence["schema_version"]?.Type != JTokenType.Integer ||
                (int?)evidence["schema_version"] != 1 || (string)evidence["request_id"] != start.request.id ||
                (string)evidence["session_id"] != candidate.server_session_id || (string)evidence["outcome"] != "never_started")
                return false;
            string attempt = (string)evidence["capture_id"];
            if (attempt?.Length != 32 || !attempt.All(c => "0123456789abcdef".Contains(c))) return false;
            foreach (string key in new[] { "evidence_verified", "cleanup_confirmed" })
                if (evidence[key]?.Type != JTokenType.Boolean || (bool)evidence[key] != true) return false;
            foreach (string key in new[] { "recorder_started", "capture_source_present" })
                if (evidence[key]?.Type != JTokenType.Boolean || (bool)evidence[key] != false) return false;
            return true;
        }
        private void ArchiveStoppedRecord(JObject receipt, string originalError, Action archived, JObject startOutcome = null)
        {
            if (InterruptionPreservationFailed) { ArchiveFailed("INTERRUPTION_PRESERVATION_FAILED"); return; }
            record.capture_may_be_running = false; stopConfirmed = SafetyCaptureStopped = true;
            if (receipt != null) record.capture_id = (string)receipt["capture_id"];
            record.archive = new CaptureArchiveMetadata { interruption_policy_version = InterruptionPolicyVersion, archived_unix_ms = utc(), error_code = originalError,
                failure_reason = archiveFailureReason,
                pending_request_count = record.pending.Count, checkpoint_intent_count = record.checkpoint_intents.Count,
                buffered_sample_count = record.samples.Count, buffered_event_count = record.events.Count,
                pending_payload_sha256 = MultiRoomCaptureProtocol.Hash(Newtonsoft.Json.JsonConvert.SerializeObject(record.pending)),
                checkpoint_intents_sha256 = MultiRoomCaptureProtocol.Hash(Newtonsoft.Json.JsonConvert.SerializeObject(record.checkpoint_intents)),
                capture_source_receipt = receipt == null ? null : (JObject)receipt.DeepClone(),
                capture_start_outcome = startOutcome == null ? null : (JObject)startOutcome.DeepClone() };
            if (Interruption != null)
            { Interruption.capture_stopped = true; Interruption.capture_receipt = receipt == null ? null : (JObject)receipt.DeepClone(); }
            try
            {
                LastArchivePath = ((IArchivableCaptureOutbox)outbox).Archive(record);
                if (Interruption != null)
                { Interruption.archived = true; Interruption.archive_path = LastArchivePath; lastInterruption = Interruption; }
            }
            catch (Exception) { ArchiveFailed("OUTBOX_ARCHIVE_FAILED"); return; }
            // The old object stays inert forever. Even delayed normal/cleanup
            // responses cannot touch the new object's state or active outbox.
            generation++; safetyGeneration++; inFlight = null; checkpointInFlight = null; transport.Cancel();
            Vectors.StopWithoutSampling(); scheduledCheckpoints.Clear(); record = null;
            SetPhase(CapturePhase.Archived);
            archived?.Invoke();
        }
        private void ArchiveFailed(string reason)
        {
            generation++; inFlight = null; checkpointInFlight = null; transport.Cancel();
            if (Interrupted)
            {
                AddInterruptionSecondary(reason);
                Interruption.archived = false; Interruption.archive_path = null;
                Interruption.preservation_failed = true; interruptionPersistenceFailed = true;
                TryPersistInterruption();
            }
            else ErrorCode = reason;
            SetPhase(CapturePhase.Recovery);
        }
        public MultiRoomCaptureSession CreateFreshSession()
        {
            if (Phase != CapturePhase.Archived || record != null || safetyBusy || inFlight != null || checkpointInFlight != null)
                throw new InvalidOperationException("CAPTURE_ARCHIVE_REQUIRED");
            if (freshSession != null) return freshSession;
            var replacement = new MultiRoomCaptureSession(transport, outbox, clock, utc);
            if (replacement.HasRecovery) throw new InvalidOperationException("CAPTURE_ARCHIVE_REPLACEMENT_NOT_EMPTY");
            return freshSession = replacement;
        }
    }
}
