using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    [Serializable] public sealed class CaptureInterruptionFailure
    {
        public long occurred_unix_ms;
        public string code, message, operation, request_id, checkpoint_id, confirmed_cause, suspected_interpretation;
        public int? response_status;
        public JObject diagnostics;
    }
    [Serializable] public sealed class CaptureHistoricalRequest
    {
        public CapturePending request;
        public string acknowledgement = "unknown", response_sha256;
        public long observed_unix_ms;
        public int? response_status;
        public JObject response;
    }
    [Serializable] public sealed class CaptureInterruptionRecord
    {
        public int interruption_policy_version = MultiRoomCaptureSession.InterruptionPolicyVersion;
        public string client_session_id, server_session_id, capture_id, build_id, profile, network_metric;
        public CaptureInterruptionFailure original;
        public List<CaptureInterruptionFailure> secondary = new();
        public List<CaptureHistoricalRequest> submitted_requests = new();
        public JObject scheduler, capture_receipt;
        public int completed_actions, sample_count, buffered_sample_count, buffered_event_count, pending_request_count, acknowledged_checkpoints;
        public long event_count, acknowledged_event_sequence;
        public List<CaptureReceipt> acknowledged_uploads = new();
        public List<JObject> partial_analysis_scopes = new();
        public bool capture_stopped, preservation_failed, archived;
        public string archive_path, remote_terminal_state = "unknown";
    }
    // Native response observations survive cancellation of the ordinary request coroutine.
    public interface IMultiRoomCaptureObservedTransport : IMultiRoomCaptureTransport
    {
        void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed);
    }
    public interface ICaptureInterruptionJournal
    {
        void SaveInterruptedHistory(string archivePath, CaptureInterruptionRecord interruption);
    }
    public sealed partial class MultiRoomCaptureSession
    {
        public const int InterruptionPolicyVersion = MultiRoomAnalyzedStudyBuildProfile.InterruptionPolicyVersion;
        private bool interrupted, interruptionCleanupPending, interruptionPersistenceFailed, interruptionWriteFailed;
        private CaptureInterruptionRecord lastInterruption;
        private JObject interruptionScheduler;
        private List<CaptureHistoricalRequest> submittedRequests = new();
        public bool Interrupted => interrupted || record?.interruption != null;
        public CaptureInterruptionRecord Interruption => record?.interruption ?? lastInterruption;
        public bool InterruptionPreservationFailed => interruptionPersistenceFailed || Interruption?.preservation_failed == true;
        public bool InterruptedCaptureStopped => Interrupted && Interruption?.capture_stopped == true;
        public void SetInterruptionSchedulerSnapshot(JObject snapshot)
        {
            if (Interrupted || snapshot == null) return;
            if (snapshot.ToString(Newtonsoft.Json.Formatting.None).Length <= 32768)
                interruptionScheduler = (JObject)snapshot.DeepClone();
        }
        private static bool InterruptionControl(string operation) => operation == "server_info" || operation == "sniffer.status" ||
            operation == "sniffer.stop" || operation == "sniffer.start_outcome" || operation == "sniffer.preserve_capture";
        private CaptureInterruptionFailure Failure(string code, string message = null, CaptureWireRequest request = null, JObject response = null)
        {
            var body = response?["body"] as JObject;
            var structuredError = response?["error"] as JObject;
            string specific = (string)body?["code"] ?? (string)structuredError?["code"];
            if (specific == null && response?["error"]?.Type == JTokenType.String)
            { var match = Regex.Match((string)response["error"], @"^([A-Z][A-Z0-9_]{2,95})(?::|\s|$)"); if (match.Success) specific = match.Groups[1].Value; }
            if (!string.IsNullOrEmpty(specific) && Regex.IsMatch(specific, "^[A-Za-z][A-Za-z0-9_]{1,95}$")) code = specific;
            string detail = response?["error"]?.Type == JTokenType.String ? (string)response["error"] :
                (string)structuredError?["message"] ?? (string)body?["message"] ?? message ?? code;
            string checkpoint = null;
            try { checkpoint = (string)JObject.Parse(request?.Json ?? "{}")?["body"]?["checkpoint_id"]; } catch { }
            var diagnostics = new JObject();
            foreach (string key in new[] { "code", "retryable", "retry_after_ms", "requested_end_exclusive_unix_ms", "latest_timestamped_frame_unix_ms", "coverage_deficit_ms", "complete_prefix_bytes", "capture_ended_unexpectedly", "ownership_verified" })
            {
                var value = body?[key];
                if (value is JValue && (value.Type != JTokenType.String || ((string)value).Length <= 128))
                    diagnostics[key] = value.Type == JTokenType.String ? SafeServerReason(value) : value.DeepClone();
            }
            return new CaptureInterruptionFailure { occurred_unix_ms = utc(), code = SafeServerReason(code), message = SafeServerReason(detail),
                operation = request?.Operation, request_id = request?.Id, checkpoint_id = checkpoint,
                response_status = response?["status"]?.Type == JTokenType.Integer ? (int?)response["status"] : null,
                confirmed_cause = response == null ? SafeServerReason(message ?? code) : "Server rejected " + request?.Operation,
                suspected_interpretation = "Not established", diagnostics = diagnostics };
        }
        private void AddInterruptionSecondary(string code, string message = null)
        {
            var evidence = Interruption;
            if (evidence == null || evidence.secondary.Count >= 16) return;
            if (evidence.secondary.Any(x => x.code == code && x.message == SafeServerReason(message ?? code))) return;
            evidence.secondary.Add(Failure(code, message));
        }
        private void LatchInterruption(CaptureInterruptionFailure failure, bool cleanup = true)
        {
            if (Phase == CapturePhase.Archived) return;
            bool first = !Interrupted;
            interrupted = true;
            Vectors.StopWithoutSampling(); // Never synthesize a late zero or rewrite a sealed row.
            scheduledCheckpoints.Clear();
            if (first && record?.capture_started == true)
            {
                // Retain already observed samples without re-entering the sampler,
                // changing existing samples, creating upload requests or requiring a write.
                while (consumedSamples < Vectors.Samples.Count)
                { var sample = Vectors.Samples[consumedSamples++]; record.samples.Add(new CaptureSample { index = record.next_sample_index++, values = sample.Vector.Select(v => (float)v).ToArray() }); }
            }
            if (record != null && record.interruption == null)
            {
                record.interruption = new CaptureInterruptionRecord { original = failure,
                    client_session_id = record.client_session_id, server_session_id = record.server_session_id, capture_id = record.capture_id,
                    build_id = record.build_id, profile = (string)record.manifest.study?["profile"],
                    network_metric = record.manifest.network_metric ?? "wifi_data_frame_count_legacy",
                    scheduler = interruptionScheduler == null ? new JObject { ["round_index"] = round, ["repetition_index"] = repetition, ["action_index"] = action, ["retry_index"] = retry } : (JObject)interruptionScheduler.DeepClone(),
                    completed_actions = record.completed_actions, sample_count = record.next_sample_index,
                    buffered_sample_count = record.samples.Count, buffered_event_count = record.events.Count,
                    event_count = record.next_event_sequence - 1, acknowledged_event_sequence = record.last_acknowledged_sequence,
                    pending_request_count = record.pending.Count + record.checkpoint_intents.Count(x => x.state != "acknowledged"),
                    acknowledged_checkpoints = record.acknowledged_checkpoints,
                    acknowledged_uploads = record.receipts.Select(x => new CaptureReceipt { upload_id = x.upload_id, binary_sha256 = x.binary_sha256, sample_start_index = x.sample_start_index, sample_count = x.sample_count }).ToList(),
                    partial_analysis_scopes = record.pending_analyses.Select(x => (JObject)x.DeepClone()).ToList(),
                    submitted_requests = submittedRequests, capture_stopped = stopConfirmed && !record.capture_may_be_running };
                record.submitted_requests = new List<CaptureHistoricalRequest>(); // Move, rather than duplicate, the durable ledger.
                if (string.IsNullOrEmpty(record.terminal_intent))
                { record.terminal_intent = "aborted"; record.abort_reason = "app_error"; record.terminal_unix_ms = failure.occurred_unix_ms; }
            }
            lastInterruption = record?.interruption ?? lastInterruption ?? new CaptureInterruptionRecord { original = failure };
            if (loadFailed || metadataUnreadable || interruptionWriteFailed)
            { interruptionPersistenceFailed = true; Interruption.preservation_failed = true; }
            if (!first && failure != Interruption.original) AddInterruptionSecondary(failure.code, failure.message);
            ErrorCode = Interruption.original.code;
            if (first) Diagnostic?.Invoke("interrupted code=" + Interruption.original.code + " reason=" + Interruption.original.message);
            generation++; inFlight = null; checkpointInFlight = null; transport.Cancel();
            TryPersistInterruption();
            if (!safetyBusy && cleanup)
            {
                interruptionCleanupPending = false;
                // The live session already verified its detector and owns a
                // capture ID. Queue its emergency stop before another health
                // round trip; reconnect/startup still verifies identity first.
                bool verifyIdentity = record == null || (!record.capture_started && !record.capture_start_attempted) ||
                    failure.code == "CONNECTION_LOST_CAPTURE_UNCONFIRMED" || failure.code == "REQUEST_TIMEOUT_CAPTURE_UNCONFIRMED";
                BeginSafeStop(verifyIdentity, resumeSynchronization: false);
            }
            else if (!safetyBusy) { interruptionCleanupPending = true; SetPhase(CapturePhase.Recovery); }
        }
        private bool TryPersistInterruption()
        {
            if (record == null || loadFailed || interruptionWriteFailed) return false;
            try { outbox.Save(record); return true; }
            catch
            {
                interruptionPersistenceFailed = interruptionWriteFailed = true;
                if (Interruption != null) Interruption.preservation_failed = true;
                AddInterruptionSecondary("INTERRUPTION_PRESERVATION_FAILED");
                return false;
            }
        }
        public bool RetryInterruptedPreservation()
        {
            if (!Interrupted || Phase == CapturePhase.Archived || safetyBusy || Phase == CapturePhase.Archiving) return false;
            if (record != null && !metadataUnreadable)
            {
                loadFailed = false; interruptionPersistenceFailed = interruptionWriteFailed = false; Interruption.preservation_failed = false;
                if (!TryPersistInterruption()) interruptionPersistenceFailed = true;
            }
            interruptionCleanupPending = false;
            BeginSafeStop(true, resumeSynchronization: false);
            return true;
        }
        private void InterruptedStopVerified()
        {
            if (Interruption != null) Interruption.capture_stopped = true;
            if (record != null) record.capture_may_be_running = false;
            TryPersistInterruption();
            SetPhase(CapturePhase.Recovery);
            if (!InterruptionPreservationFailed && !loadFailed && record != null)
                TryKeepUnfinishedAndStartNew();
        }
        private CaptureHistoricalRequest TrackSubmitted(CaptureWireRequest request)
        {
            var prior = submittedRequests.FirstOrDefault(x => x.request.id == request.Id);
            if (prior != null) return prior;
            var observation = new CaptureHistoricalRequest { request = CapturePending.From(request) };
            if (submittedRequests.Count >= 64) submittedRequests.RemoveAt(0);
            submittedRequests.Add(observation);
            if (record != null && !Interrupted)
            {
                record.submitted_requests = submittedRequests;
                // Initial read-only preflight has no experiment side effect. All
                // create/start/data requests and active health observations are
                // durable before native transmission.
                if ((request.Operation != "server_info" && request.Operation != "sniffer.status") || record.capture_started || record.capture_start_attempted)
                    Save();
            }
            return observation;
        }
        private static JToken HistoricalPayload(JToken value, int depth = 0, string field = null)
        {
            if (depth > 12) return JValue.CreateString("[depth bounded]");
            if (value is JObject obj)
            {
                var copy = new JObject();
                foreach (var property in obj.Properties().Take(128))
                {
                    if (Regex.IsMatch(property.Name, @"^(token|password|authorization|secret|raw_?uid|nfc_?uid|uid)$", RegexOptions.IgnoreCase))
                        copy[property.Name] = "[redacted]";
                    else copy[property.Name] = HistoricalPayload(property.Value, depth + 1, property.Name);
                }
                return copy;
            }
            if (value is JArray array) return new JArray(array.Take(1024).Select(x => HistoricalPayload(x, depth + 1, field)));
            if (value?.Type == JTokenType.String && (Regex.IsMatch(field ?? "", @"message|error|reason|detail|diagnostic", RegexOptions.IgnoreCase) ||
                Regex.IsMatch((string)value, @"(?:token|password|authorization|secret|(?:nfc[_ -]?)?uid)\s*[:=]", RegexOptions.IgnoreCase)))
                return JValue.CreateString(SafeServerReason(value));
            return value?.DeepClone();
        }
        private void ObserveHistoricalResponse(CaptureRecoveryRecord owner, CaptureHistoricalRequest submitted, string json)
        {
            if (submitted == null || string.IsNullOrWhiteSpace(json)) return;
            try
            {
                var envelope = JObject.Parse(json);
                if ((string)envelope["id"] != submitted.request.id || (string)envelope["op"] != submitted.request.operation) return;
                submitted.acknowledgement = (bool?)envelope["ok"] == true ? "acknowledged" : "rejected";
                submitted.response_status = (int?)envelope["status"];
                submitted.observed_unix_ms = utc(); submitted.response_sha256 = MultiRoomCaptureProtocol.Hash(json);
                // A detached historic response is evidence only: never call its normal continuation.
                var body = envelope["body"] as JObject;
                submitted.response = new JObject { ["session_id"] = body?["session_id"], ["checkpoint_id"] = body?["checkpoint_id"],
                    ["analysis_id"] = body?["analysis_id"], ["sample_end_index"] = body?["sample_end_index"],
                    ["upload_id"] = body?["upload_id"], ["binary_sha256"] = body?["binary_sha256"],
                    ["error"] = (bool?)envelope["ok"] == true ? null : SafeServerReason(envelope["error"]) };
                if (body != null && body.ToString(Newtonsoft.Json.Formatting.None).Length <= 65536)
                    submitted.response["scoped_body"] = HistoricalPayload(body);
                if (owner?.interruption == null) return;
                if (submitted.request.operation == "multiroom.session.create" && (bool?)envelope["ok"] == true && !string.IsNullOrEmpty((string)body?["session_id"]))
                    owner.interruption.server_session_id = (string)body["session_id"];
                if ((submitted.request.operation == "multiroom.session.finalize" || submitted.request.operation == "multiroom.session.abort") &&
                    (bool?)envelope["ok"] == true && body?["state"]?.Type == JTokenType.String)
                    owner.interruption.remote_terminal_state = (string)body["state"];
                if (submitted.request.operation == "sniffer.start" && (bool?)envelope["ok"] == true &&
                    (string)body?["status"] == "running" && (bool?)body?["ownership_verified"] == true &&
                    !string.IsNullOrEmpty((string)body?["capture_id"]) && (long?)body?["sniffer_t0_unix_ms"] > 0 && !owner.interruption.archived)
                {
                    // Resolve only this transmitted start's historic identity. This
                    // does not resume actions, dispatch work or change counters.
                    owner.capture_id = (string)body["capture_id"]; owner.sniffer_t0_unix_ms = (long)body["sniffer_t0_unix_ms"];
                    owner.capture_started = true; owner.interruption.capture_id = owner.capture_id;
                }
                if (!owner.interruption.submitted_requests.Any(x => x.request.id == submitted.request.id)) owner.interruption.submitted_requests.Add(submitted);
                if (owner.interruption.archived && outbox is ICaptureInterruptionJournal journal)
                    journal.SaveInterruptedHistory(owner.interruption.archive_path, owner.interruption);
                else if (ReferenceEquals(owner, record)) TryPersistInterruption();
            }
            catch { AddInterruptionSecondary("HISTORICAL_ACK_PRESERVATION_FAILED"); }
        }
    }
}
