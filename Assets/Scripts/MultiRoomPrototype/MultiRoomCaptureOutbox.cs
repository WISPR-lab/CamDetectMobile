using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public enum CapturePhase { Idle, CheckingServer, CheckingCapture, CreatingSession, StartingCapture, Active, StoppingCapture, Synchronizing, Verifying, Finalizing, Aborting, Completed, Aborted, Recovery, RecoveringServer, RecoveringSession, RecoveringCapture, Failed, Archiving, Archived }

    // Only these commands can cross the new runtime boundary. Authentication is
    // added by the transport at send time and is never part of the outbox.
    public sealed class CaptureWireRequest
    {
        public const float OrdinaryTimeoutSeconds = 10f;
        // Checkpoint preparation and preservation copy the cumulative capture.
        // Keep their longer wait bounded. Only negotiated active-study health
        // requests may use a separate budget tied to accepted clock evidence.
        public const float CheckpointTimeoutSeconds = 120f;
        private readonly float? healthTimeoutSeconds;
        public float TimeoutSeconds => healthTimeoutSeconds ?? (Operation == "multiroom.session.checkpoint" || Operation == "sniffer.preserve_capture"
            ? CheckpointTimeoutSeconds : OrdinaryTimeoutSeconds);
        public double WatchdogTimeoutSeconds => healthTimeoutSeconds ?? (TimeoutSeconds + 5);
        private static readonly string[] AllowedOperations = { "server_info", "sniffer.status", "sniffer.start_outcome", "sniffer.preserve_capture", "multiroom.session.create", "sniffer.start", "multiroom.session.upload_action", "multiroom.session.append_events", "multiroom.session.checkpoint", "multiroom.session.status", "sniffer.stop", "multiroom.session.finalize", "multiroom.session.abort" };
        public string Id { get; }
        public string Operation { get; }
        public string Json { get; }
        private readonly byte[] binary;
        public byte[] Binary => (byte[])binary.Clone();
        public CaptureWireRequest(string id, string operation, string json, byte[] bytes = null)
            : this(id, operation, json, bytes, false) { }
        private CaptureWireRequest(string id, string operation, string json, byte[] bytes, bool analyzedStudy, float? healthTimeout = null)
        {
            if (!AllowedOperations.Contains(operation) && !(analyzedStudy && MultiRoomAnalyzedProtocol.IsStudyOperation(operation))) throw new InvalidOperationException("CAPTURE_OPERATION_FORBIDDEN");
            if (healthTimeout.HasValue && (operation != "sniffer.status" || float.IsNaN(healthTimeout.Value) ||
                float.IsInfinity(healthTimeout.Value) || healthTimeout.Value < 1 || healthTimeout.Value > 120))
                throw new InvalidOperationException("CAPTURE_HEALTH_TIMEOUT_INVALID");
            healthTimeoutSeconds = healthTimeout;
            Id = id; Operation = operation; Json = json; binary = (byte[])(bytes ?? Array.Empty<byte>()).Clone();
            if (Encoding.UTF8.GetByteCount(json) > 48 * 1024 || binary.Length > 256 * 1024) throw new InvalidOperationException("CAPTURE_FRAME_BOUND");
        }
        public static CaptureWireRequest From(ProtocolRequest request) => new(request.Id, request.Operation, request.Json, request.Binary);
        internal static CaptureWireRequest ForStudy(ProtocolRequest request, string profile)
        {
            if (profile != MultiRoomProtocolV2Validation.StudyProfile) throw new InvalidOperationException("ANALYZED_STUDY_NOT_NEGOTIATED");
            return new CaptureWireRequest(request.Id, request.Operation, request.Json, request.Binary, true);
        }
        public static CaptureWireRequest Control(string operation, long utc, JObject body = null)
        {
            string id = Guid.NewGuid().ToString("N");
            return new CaptureWireRequest(id, operation, new JObject { ["id"] = id, ["op"] = operation, ["sent_unix_ms"] = utc, ["body"] = body?.DeepClone() ?? new JObject() }.ToString(Formatting.None));
        }
        // This factory is used only by active negotiated clock-health polling.
        // Startup, shutdown and ordinary control requests retain their budgets.
        internal static CaptureWireRequest HealthStatus(long utc, float remainingClockSeconds)
        {
            var request = Control("sniffer.status", utc);
            return new CaptureWireRequest(request.Id, request.Operation, request.Json, null, false, remainingClockSeconds);
        }
        public string WithToken(string token, string snifferInterface)
        {
            var envelope = JObject.Parse(Json);
            envelope["token"] = token ?? "";
            if (Operation == "sniffer.start")
            { envelope["body"]["interface"] = string.IsNullOrWhiteSpace(snifferInterface) ? null : snifferInterface; envelope["body"]["warmup_analysis"] = false; }
            return envelope.ToString(Formatting.None);
        }
    }
    public interface IMultiRoomCaptureTransport
    {
        // Null means no trustworthy response; even a timeout may have committed remotely.
        void Send(CaptureWireRequest request, Action<string> response);
        void Cancel();
        // Independent cleanup is never cancelled by Cancel().
        void SendCleanup(CaptureWireRequest request, Action<string> response);
    }
    public enum CaptureTransportFailure { ConnectionLost, Timeout }
    // Local failures are not server JSON replies and cannot establish whether a
    // submitted checkpoint committed. Preserve this distinction in the journal.
    public interface IMultiRoomCaptureFailureTransport : IMultiRoomCaptureObservedTransport
    {
        void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed, Action<CaptureTransportFailure> failed);
    }
    public interface IMultiRoomCaptureSessionService : IMultiRoomSessionService
    {
        MultiRoomCaptureSession Session { get; }
    }
    public interface ICaptureOutbox
    {
        CaptureRecoveryRecord Load();
        void Save(CaptureRecoveryRecord record);
        void Delete();
    }
    public interface IArchivableCaptureOutbox : ICaptureOutbox
    {
        // Success atomically detaches the active record; failure retains it.
        string Archive(CaptureRecoveryRecord record);
    }
    [Serializable] public sealed class CaptureArchiveMetadata
    {
        public int interruption_policy_version;
        public int pending_request_count, checkpoint_intent_count, buffered_sample_count, buffered_event_count;
        public string pending_payload_sha256, checkpoint_intents_sha256;
        public long archived_unix_ms;
        public string failure_reason, error_code;
        public JObject capture_source_receipt, capture_start_outcome;
    }
    [Serializable] public sealed class CapturePending
    {
        public string id, operation, json, binary_base64;
        public CaptureWireRequest Request(string studyProfile = null)
        {
            if (MultiRoomAnalyzedProtocol.IsStudyOperation(operation))
            {
                var envelope = JObject.Parse(json);
                return CaptureWireRequest.ForStudy(MultiRoomProtocolV2Requests.FromBody(operation, (JObject)envelope["body"], null, id, (long)envelope["sent_unix_ms"]), studyProfile);
            }
            return new CaptureWireRequest(id, operation, json, Convert.FromBase64String(binary_base64 ?? ""));
        }
        public static CapturePending From(CaptureWireRequest r) => new() { id = r.Id, operation = r.Operation, json = r.Json, binary_base64 = Convert.ToBase64String(r.Binary) };
    }
    [Serializable] public sealed class CaptureSample { public int index; public float[] values; }
    [Serializable] public sealed class CaptureReceipt { public string upload_id, binary_sha256; public int sample_start_index, sample_count; }
    // The logical request and upload barriers never change after selection. Retry
    // scheduling is local durable state, separate from the protocol request body.
    [Serializable] public sealed class CaptureCheckpointIntent
    {
        public CapturePending request;
        public string checkpoint_id, state = "grace";
        public int required_sample_end_index, attempt_count;
        public long required_event_sequence, selected_unix_ms, not_before_unix_ms;
        public long first_attempt_unix_ms, retry_deadline_unix_ms, next_attempt_unix_ms;
        public JObject diagnostics;
        // Availability is control evidence, never an acknowledgement of the
        // checkpoint artifact. Keep exact pending bytes across interruption.
        public CapturePending availability_pending;
        public int availability_revision;
        public string availability_acknowledged_state, availability_reason;
        public long availability_next_poll_unix_ms;
        public JObject availability_response;
    }
    [Serializable] public sealed class CaptureRecoveryRecord
    {
        public int outbox_version = 1, schema_version = 2;
        public string build_id, client_session_id, server_session_id, channel_map_hash, capture_id;
        public CreateManifest manifest;
        public bool capture_started, capture_start_attempted, capture_may_be_running, terminal_sent, checkpoint_tail_pending, checkpoint_completion_deferred;
        public long client_t0_unix_ms, sniffer_t0_unix_ms, next_event_sequence = 1, last_acknowledged_sequence;
        public int next_sample_index, completed_actions, retries, wrong_tags, unknown_tags;
        public int next_checkpoint_index = 1;
        public int acknowledged_checkpoints;
        // Older outboxes omitted this field and retain strict policy 1.
        public int study_timing_policy_version = 1;
        public CheckpointClockSync clock_sync;
        public CheckpointClockSync clock_observation;
        public JObject clock_diagnostics;
        public CaptureArchiveMetadata archive;
        public CaptureInterruptionRecord interruption;
        public List<CaptureHistoricalRequest> submitted_requests = new();
        public int round_index = 1, repetition_index = 1, action_index = 1, retry_index;
        public string terminal_intent, abort_reason;
        public long terminal_unix_ms;
        public List<CapturePending> pending = new();
        public List<CaptureSample> samples = new();
        public List<ProtocolEvent> events = new();
        public List<CaptureReceipt> receipts = new();
        public List<JObject> pending_analyses = new();
        // Origin evidence is retained even if the phase advances before its
        // completed bins can enter the checkpoint lane. Never replay on restart.
        public List<JObject> study_checkpoint_origins = new();
        public List<CaptureCheckpointIntent> checkpoint_intents = new();
    }
    public sealed class AtomicCaptureOutbox : IArchivableCaptureOutbox, ICaptureInterruptionJournal
    {
        public const int MaximumBytes = 8 * 1024 * 1024;
        public const int MaximumPendingRequests = 128;
        private readonly string path;
        public AtomicCaptureOutbox(string path) { this.path = Path.GetFullPath(path); }
        public CaptureRecoveryRecord Load()
        {
            if (!File.Exists(path)) return null;
            if (new FileInfo(path).Length > MaximumBytes) throw new InvalidDataException("CAPTURE_OUTBOX_BOUND");
            string json = File.ReadAllText(path, Encoding.UTF8);
            var r = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(json);
            Validate(r);
            return r;
        }
        public void Save(CaptureRecoveryRecord record)
        {
            Validate(record);
            byte[] data = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(record));
            if (data.Length > MaximumBytes) throw new InvalidDataException("CAPTURE_OUTBOX_BOUND");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            { stream.Write(data, 0, data.Length); stream.Flush(true); }
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        public void Delete() { if (File.Exists(path)) File.Delete(path); }
        public string Archive(CaptureRecoveryRecord record)
        {
            if (record?.archive == null || record.archive.archived_unix_ms <= 0 || record.capture_may_be_running)
                throw new InvalidDataException("CAPTURE_ARCHIVE_NOT_VERIFIED");
            if (record.capture_started && (record.archive.capture_source_receipt is not JObject receipt ||
                (bool?)receipt["capture_preserved"] != true || (bool?)receipt["capture_stopped"] != true ||
                (bool?)receipt["ownership_verified"] != true || (string)receipt["session_id"] != record.server_session_id ||
                (long?)receipt["sniffer_t0_unix_ms"] != record.sniffer_t0_unix_ms))
                throw new InvalidDataException("CAPTURE_ARCHIVE_SOURCE_UNCONFIRMED");
            if (!record.capture_started && record.capture_start_attempted &&
                !MultiRoomCaptureSession.VerifiedNeverStarted(record, record.archive.capture_start_outcome))
                throw new InvalidDataException("CAPTURE_START_EVIDENCE_UNCONFIRMED");
            if (record.archive.interruption_policy_version == MultiRoomCaptureSession.InterruptionPolicyVersion &&
                (record.archive.pending_request_count != record.pending.Count || record.archive.checkpoint_intent_count != record.checkpoint_intents.Count ||
                 record.archive.pending_payload_sha256 != MultiRoomCaptureProtocol.Hash(JsonConvert.SerializeObject(record.pending)) ||
                 record.archive.checkpoint_intents_sha256 != MultiRoomCaptureProtocol.Hash(JsonConvert.SerializeObject(record.checkpoint_intents))))
                throw new InvalidDataException("CAPTURE_ARCHIVE_PAYLOAD_IDENTITY");
            string archivedPath = path + ".archive-" + MultiRoomCaptureProtocol.Hash(record.client_session_id).Substring(0, 16) + "-" + Guid.NewGuid().ToString("N") + ".json";
            if (record.interruption != null)
            { record.interruption.archived = true; record.interruption.archive_path = archivedPath; }
            // Commit the complete original outbox before the same-directory rename.
            // A crash leaves either the recoverable active file or its intact archive.
            Save(record);
            File.Move(path, archivedPath);
            return archivedPath;
        }
        public void SaveInterruptedHistory(string archivePath, CaptureInterruptionRecord interruption)
        {
            string full = Path.GetFullPath(archivePath ?? "");
            if (Path.GetDirectoryName(full) != Path.GetDirectoryName(path) ||
                !Path.GetFileName(full).StartsWith(Path.GetFileName(path) + ".archive-", StringComparison.Ordinal) ||
                !File.Exists(full) || interruption == null || !interruption.archived)
                throw new InvalidDataException("INTERRUPTION_ARCHIVE_IDENTITY");
            string journal = full + ".interruption.json", temporary = journal + ".tmp";
            byte[] bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(interruption));
            if (bytes.Length > MaximumBytes) throw new InvalidDataException("INTERRUPTION_HISTORY_BOUND");
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
            if (File.Exists(journal)) File.Replace(temporary, journal, null); else File.Move(temporary, journal);
        }
        public string[] ArchivedPaths() => Directory.Exists(Path.GetDirectoryName(path))
            ? Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".archive-*.json")
                .Where(p => !p.EndsWith(".interruption.json", StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal).ToArray()
            : Array.Empty<string>();
        private static void Validate(CaptureRecoveryRecord r)
        {
            if (r == null || r.outbox_version != 1 || r.schema_version != 2 || r.manifest == null || r.pending == null || r.samples == null || r.events == null || r.receipts == null)
                throw new InvalidDataException("CAPTURE_OUTBOX_SCHEMA");
            if (r.interruption != null && (r.interruption.interruption_policy_version != MultiRoomCaptureSession.InterruptionPolicyVersion ||
                r.interruption.original == null || r.interruption.secondary == null || r.interruption.secondary.Count > 16 ||
                r.interruption.submitted_requests == null || r.interruption.submitted_requests.Count > 128))
                throw new InvalidDataException("INTERRUPTION_RECORD_SCHEMA");
            if (r.study_timing_policy_version != 1 && r.study_timing_policy_version != 2)
                throw new InvalidDataException("CAPTURE_OUTBOX_TIMING_POLICY");
            if (r.submitted_requests == null || r.submitted_requests.Count > 64)
                throw new InvalidDataException("CAPTURE_SUBMITTED_REQUEST_BOUND");
            var manifest = MultiRoomProtocolV2Validation.ValidateBody("multiroom.session.create", JObject.FromObject(r.manifest));
            if (r.client_session_id != r.manifest.client_session_id || r.channel_map_hash != MultiRoomProtocolV2Validation.ChannelMapHash((JArray)manifest["channel_map"]))
                throw new InvalidDataException("CAPTURE_OUTBOX_MAP");
            if (r.pending.Count > MaximumPendingRequests || r.samples.Count > 4096 || r.events.Count > 256 || r.receipts.Count > 4096 || r.pending_analyses == null || r.pending_analyses.Count > 320 || r.checkpoint_intents == null || r.checkpoint_intents.Count > 320)
                throw new InvalidDataException("CAPTURE_OUTBOX_BOUND");
            foreach (var analysis in r.pending_analyses)
                if (r.manifest.study == null || analysis?["analysis_id"]?.Type != JTokenType.String || analysis["eligible_space_ids"] is not JArray eligible || eligible.Count == 0 ||
                    eligible.Any(id => !r.manifest.channel_map.Any(c => c.space_id == (string)id))) throw new InvalidDataException("CAPTURE_OUTBOX_ANALYSIS_SCOPE");
            if (r.study_checkpoint_origins == null || r.study_checkpoint_origins.Count > 320)
                throw new InvalidDataException("CAPTURE_OUTBOX_CHECKPOINT_ORIGIN_BOUND");
            foreach (var origin in r.study_checkpoint_origins)
                if (r.manifest.study == null || (string)origin?["session_id"] != r.server_session_id ||
                    origin["context"] is not JObject || (int?)origin["sample_end_index"] < 0 ||
                    !JToken.DeepEquals(origin["network_metric"], manifest["network_metric"]))
                    throw new InvalidDataException("CAPTURE_OUTBOX_CHECKPOINT_ORIGIN_SCOPE");
            foreach (var intent in r.checkpoint_intents)
            {
                if (intent?.request == null || intent.request.operation != "multiroom.session.checkpoint" ||
                    !new[] { "grace", "in_flight", "backoff", "deferred", "acknowledged" }.Contains(intent.state) ||
                    intent.attempt_count < 0 || intent.required_sample_end_index < 0 || intent.required_event_sequence < 0 ||
                    intent.selected_unix_ms <= 0 || intent.not_before_unix_ms < intent.selected_unix_ms ||
                    intent.retry_deadline_unix_ms < intent.first_attempt_unix_ms ||
                    intent.diagnostics != null && intent.diagnostics.ToString(Formatting.None).Length > 2048)
                    throw new InvalidDataException("CAPTURE_OUTBOX_CHECKPOINT_INTENT");
                var body = JObject.Parse(intent.request.json)["body"];
                if ((string)body["checkpoint_id"] != intent.checkpoint_id || (int?)body["sample_end_index"] != intent.required_sample_end_index ||
                    (string)body["session_id"] != r.server_session_id || !JToken.DeepEquals(body["network_metric"], manifest["network_metric"]))
                    throw new InvalidDataException("CAPTURE_OUTBOX_CHECKPOINT_SCOPE");
                if (intent.availability_revision < 0 || intent.availability_revision > 4096 ||
                    intent.availability_pending != null && intent.availability_pending.operation != "multiroom.session.checkpoint_state" ||
                    intent.availability_response != null && intent.availability_response.ToString(Formatting.None).Length > 16384)
                    throw new InvalidDataException("CAPTURE_OUTBOX_CHECKPOINT_AVAILABILITY");
                if (intent.availability_pending != null)
                {
                    var control = JObject.Parse(intent.availability_pending.json)["body"];
                    var eligible = (body["study_context"]?["eligible_spaces"] as JArray)?.SingleOrDefault();
                    if (eligible == null || (string)control["checkpoint_id"] != intent.checkpoint_id ||
                        (string)control["session_id"] != r.server_session_id || (int?)control["revision"] != intent.availability_revision ||
                        !JToken.DeepEquals(control["round_id"], body["study_context"]["round_id"]) ||
                        !JToken.DeepEquals(control["space_id"], eligible["space_id"]) ||
                        !JToken.DeepEquals(control["valid_action_count"], eligible["valid_action_count"]) ||
                        (int?)control["sample_end_index"] != intent.required_sample_end_index)
                        throw new InvalidDataException("CAPTURE_OUTBOX_CHECKPOINT_AVAILABILITY_SCOPE");
                }
            }
            if (r.checkpoint_intents.Select(x => x.checkpoint_id).Distinct(StringComparer.Ordinal).Count() != r.checkpoint_intents.Count)
                throw new InvalidDataException("CAPTURE_OUTBOX_CHECKPOINT_DUPLICATE");
            foreach (var pending in r.pending.Concat(r.checkpoint_intents.Select(x => x.request))
                .Concat(r.checkpoint_intents.Where(x => x.availability_pending != null).Select(x => x.availability_pending)))
            {
                var packet = pending.Request((string)r.manifest.study?["profile"]);
                var envelope = JObject.Parse(packet.Json);
                if (packet.Operation != "multiroom.session.upload_action" && packet.Operation != "multiroom.session.append_events" && packet.Operation != "multiroom.session.checkpoint" && !(r.manifest.study != null && MultiRoomAnalyzedProtocol.IsStudyOperation(packet.Operation))) throw new InvalidDataException("CAPTURE_OUTBOX_OPERATION");
                if (envelope["token"] != null || (string)envelope["id"] != packet.Id || (string)envelope["op"] != packet.Operation) throw new InvalidDataException("CAPTURE_OUTBOX_ENVELOPE");
                MultiRoomProtocolV2Requests.FromBody(packet.Operation, (JObject)envelope["body"], null, packet.Id, (long)envelope["sent_unix_ms"], packet.Binary, manifest);
            }
        }
    }
    public static class MultiRoomCaptureProtocol
    {
        private static readonly string[] RequiredCheckpointOperations = {
            "multiroom.session.create", "multiroom.session.upload_action", "multiroom.session.append_events",
            "multiroom.session.checkpoint", "multiroom.session.status", "multiroom.session.finalize", "multiroom.session.abort" };
        public static bool SupportsCheckpoints(JObject body) => body["capabilities"] is JArray capabilities &&
            RequiredCheckpointOperations.All(operation => capabilities.Any(c => (string)c == operation));
        public static bool SupportsCheckpoints(string body)
        { try { return SupportsCheckpoints(JObject.Parse(body)); } catch (Exception) { return false; } }
        public static bool SupportsV2(string body)
        {
            try { return MultiRoomProtocolV2Capabilities.ParseServerInfo(new JObject { ["id"] = "capability", ["op"] = "server_info", ["ok"] = true, ["status"] = 200, ["error"] = null, ["body"] = JObject.Parse(body) }.ToString()).Supported; }
            catch (Exception) { return false; }
        }
        public static bool SupportsCaptureWithoutAnalysis(string body)
        {
            try { var flag = JObject.Parse(body)["sniffer_start_without_analysis"]; return flag?.Type == JTokenType.Boolean && (bool)flag; }
            catch (Exception) { return false; }
        }
        public static bool IsCaptureOnly(string body)
        { try { var flag = JObject.Parse(body)["capture_only"]; return flag?.Type == JTokenType.Boolean && (bool)flag; } catch (Exception) { return false; } }
        public static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));
        public static string Hash(byte[] bytes)
        { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
        public static string StableId(string prefix, string text) => prefix + Hash(text).Substring(0, 48);
    }
}
