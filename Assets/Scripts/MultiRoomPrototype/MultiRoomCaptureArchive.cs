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
                        { ArchiveFailed("CAPTURE_START_EVIDENCE_UNCONFIRMED"); return; }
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
        private void ArchiveStoppedRecord(JObject receipt, string originalError, Action archived)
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
                capture_source_receipt = receipt == null ? null : (JObject)receipt.DeepClone() };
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
