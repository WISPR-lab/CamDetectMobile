using System;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public static class MultiRoomAnalyzedProtocol
    {
        public static bool IsAnalysisOperation(string op) => op == "multiroom.session.analyze" || op == "multiroom.session.results";
        public static bool Supports(JObject body, bool requireCurrentWaitingPolicy = true, bool requireByteVolume = true) => (bool?)body["analyzed_study"] == true && (bool?)body["capture_only"] == false &&
            (!requireCurrentWaitingPolicy || body["multiroom_waiting_policy_versions"] is JArray waitingVersions &&
                waitingVersions.Any(x => (int?)x == MultiRoomProtocolV2Validation.CurrentWaitingPolicyVersion)) &&
            (!requireByteVolume || body["multiroom_network_metrics"] is JArray metrics &&
                metrics.Any(x => (string)x == MultiRoomProtocolV2Validation.ByteVolumeMetric) &&
                body["multiroom_checkpoint_retry_versions"] is JArray retryVersions && retryVersions.Any(x => (int?)x == 1)) &&
            body["multiroom_study_profiles"] is JArray profiles && profiles.Any(x => (string)x == MultiRoomProtocolV2Validation.StudyProfile) &&
            body["multiroom_analysis_versions"] is JArray versions && versions.Any(x => (int?)x == MultiRoomProtocolV2Validation.CurrentAnalysisVersion) &&
            body["multiroom_checkpoint_timing_versions"] is JArray timingVersions && timingVersions.Any(x => (int?)x == StudyTimingVersion) &&
            body["capabilities"] is JArray ops && new[] { "multiroom.session.analyze", "multiroom.session.results" }.All(op => ops.Any(x => (string)x == op));
        public static bool Supports(string body) { try { return Supports(JObject.Parse(body)); } catch (Exception) { return false; } }
        private const int StudyTimingVersion = 1;
    }
    public sealed partial class MultiRoomCaptureSession
    {
        public bool IsAnalyzedStudy => (string)record?.manifest?.study?["profile"] == MultiRoomProtocolV2Validation.StudyProfile;
        public int NextSampleIndex => record?.next_sample_index ?? 0;
        public int CompletedSampleEndIndex => (int)Math.Floor(clock() - recordingStart) - 1;
        public event Action<JObject> StudyAnalysisReceived;
        public event Action<JObject> StudyCheckpointAcknowledged;
        private double nextAnalysisPoll;
        private JObject studyEventContext;
        public void SetStudyEventContext(JObject context) => studyEventContext = context == null ? null : (JObject)context.DeepClone();

        public void ObserveStudyContinuation(AdaptiveStudyContinuation continuation)
        {
            if (continuation == null || !IsAnalyzedStudy || continuation.SessionId != ServerSessionId)
                throw new InvalidOperationException("STUDY_CONTINUATION_SCOPE_MISMATCH");
            var previous = studyEventContext;
            try
            {
                studyEventContext = new JObject { ["round_id"] = "round_" + continuation.RoundId.ToString("D2"),
                    ["phase_index"] = continuation.PhaseIndex, ["space_id"] = continuation.SpaceId,
                    ["checkpoint_id"] = continuation.CheckpointId, ["sample_end_index"] = continuation.SampleEndIndex,
                    ["decision"] = continuation.Decision, ["checkpoint_deferred"] = true,
                    ["waiting_policy_version"] = record.manifest.study["waiting_policy_version"]?.DeepClone() };
                Observe("action_reset", continuation.Decision);
                Diagnostic?.Invoke("[MultiRoomCheckpoint] id=" + continuation.CheckpointId + " state=checkpoint_deferred decision=" + continuation.Decision);
            }
            finally { studyEventContext = previous; }
        }

        public bool TryQueueStudyCheckpoint(JObject context, string type, int roundIndex, int repetitionIndex, int globalActionId,
            out string checkpointId, out int sampleEndIndex)
        {
            checkpointId = null; sampleEndIndex = -1;
            if (!IsActive || !IsAnalyzedStudy || IsCompleting || record.clock_sync == null) return false;
            if (!JToken.DeepEquals(record.manifest.study["waiting_policy_version"], context?["waiting_policy_version"]))
                throw new InvalidOperationException("WAITING_POLICY_SCOPE_MISMATCH");
            if (!EnsureSamplingContinuity() || !EnsureStudyTimingUsable()) return false;
            CollectSamples();
            // A complete bin may still be held briefly for an observed NFC edge.
            // Freeze only publishable bins; upload/acknowledgement delay never
            // causes the chosen endpoint or its clock evidence to be reselected.
            int end = Math.Min(CompletedSampleEndIndex, Vectors.PublishableSampleCount(clock()) - 1);
            int tail = (int)record.manifest.study[type == "phase_end" ? "end_padding_seconds" : "post_action_delay_seconds"];
            // Finish ten complete post-action bins, not a partially observed last bin.
            foreach (var eligible in (JArray)context["eligible_spaces"])
                if (((JArray)eligible["valid_windows"]).Count == 0 || (int)eligible["valid_windows"].Last["sample_end_index"] + tail > end + 1) return false;
            QueueAll();
            string id = "cp_" + record.next_checkpoint_index.ToString("D4");
            var request = MultiRoomProtocolV2Requests.Checkpoint(new CheckpointDescription {
                session_id = record.server_session_id, checkpoint_id = id, checkpoint_type = type,
                sample_end_index = end, checkpoint_unix_ms = utc(), channel_map_hash = record.channel_map_hash,
                round_index = roundIndex, repetition_index = repetitionIndex, action_index = globalActionId,
                clock_sync = record.clock_sync, clock_observation = record.clock_observation,
                timing_policy_version = StudyTimingPolicyVersion, study_context = (JObject)context.DeepClone(),
                network_metric = record.manifest.network_metric
            }, null, NewId(), utc());
            AddCheckpointIntent(CaptureWireRequest.From(request));
            record.next_checkpoint_index++; Save(); checkpointId = id; sampleEndIndex = end;
            Diagnostic?.Invoke("[MultiRoomCheckpoint] id=" + id + " type=" + type + " round_id=" + (string)context["round_id"] +
                " phase=" + (int)context["phase_index"] + " sample_end_index=" + end + " network_metric=" + record.manifest.network_metric);
            Changed?.Invoke(); return true;
        }
        private void QueueStudyAnalysis(JObject checkpoint)
        {
            if (!IsAnalyzedStudy) throw new InvalidOperationException("ANALYZED_STUDY_NOT_NEGOTIATED");
            int version = (int?)checkpoint["timing_policy_version"] == StudyTimingPolicyVersion ? MultiRoomProtocolV2Validation.CurrentAnalysisVersion : 1;
            string id = "an_" + (string)checkpoint["checkpoint_id"] + "_v" + version;
            var body = new JObject { ["schema_version"] = 2, ["session_id"] = record.server_session_id,
                ["analysis_id"] = id, ["checkpoint_id"] = checkpoint["checkpoint_id"], ["analysis_version"] = version };
            if (record.manifest.network_metric != null) body["network_metric"] = record.manifest.network_metric;
            var request = MultiRoomProtocolV2Requests.FromBody("multiroom.session.analyze", body, null, NewId(), utc());
            record.pending.Add(CapturePending.From(CaptureWireRequest.ForStudy(request, (string)record.manifest.study["profile"])));
            record.pending_analyses.Add(new JObject { ["analysis_id"] = id, ["checkpoint_id"] = checkpoint["checkpoint_id"],
                ["sample_end_index"] = checkpoint["sample_end_index"], ["round_id"] = checkpoint["study_context"]["round_id"],
                ["phase_index"] = checkpoint["study_context"]["phase_index"], ["analysis_version"] = version,
                ["eligible_space_ids"] = new JArray(((JArray)checkpoint["study_context"]["eligible_spaces"]).Select(x => (string)x["space_id"])) });
            StudyCheckpointAcknowledged?.Invoke((JObject)checkpoint.DeepClone());
        }
        private void ValidateAnalysisScope(JObject sent, JObject body)
        {
            MultiRoomProtocolV2Validation.RequireNetworkMetric(body, record.manifest.network_metric);
            if (!IsAnalyzedStudy || (string)body["session_id"] != record.server_session_id ||
                (string)body["analysis_id"] != (string)sent["analysis_id"] || (int?)body["analysis_version"] != (int?)sent["analysis_version"])
                throw new InvalidOperationException("ANALYSIS_SCOPE_MISMATCH");
            if (!JToken.DeepEquals(record.manifest.study["waiting_policy_version"], body["waiting_policy_version"]))
                throw new InvalidOperationException("WAITING_POLICY_SCOPE_MISMATCH");
            var expected = record.pending_analyses.Single(x => (string)x["analysis_id"] == (string)body["analysis_id"]);
            if (record.manifest.study["waiting_policy_version"] != null)
            {
                if (expected["waiting_policy_sha256"] == null) expected["waiting_policy_sha256"] = body["waiting_policy_sha256"]?.DeepClone();
                if (body["waiting_policy_sha256"] == null || !JToken.DeepEquals(expected["waiting_policy_sha256"], body["waiting_policy_sha256"]))
                    throw new InvalidOperationException("WAITING_POLICY_SCOPE_MISMATCH");
            }
            foreach (string field in new[] { "checkpoint_id", "sample_end_index", "round_id", "phase_index" })
                if (!JToken.DeepEquals(body[field], expected[field])) throw new InvalidOperationException("ANALYSIS_SCOPE_MISMATCH");
            var eligible = ((JArray)expected["eligible_space_ids"]).Select(x => (string)x).ToArray();
            if (((JArray)body["spaces"]).Any(x => !eligible.Contains((string)x["space_id"]))) throw new InvalidOperationException("ANALYSIS_SCOPE_MISMATCH");
            if ((string)body["state"] == "completed" && !eligible.OrderBy(x => x).SequenceEqual(((JArray)body["spaces"]).Select(x => (string)x["space_id"]).OrderBy(x => x)))
                throw new InvalidOperationException("ANALYSIS_SCOPE_MISMATCH");
        }
        private void PollStudyAnalysis()
        {
            if (clock() < nextAnalysisPoll || !IsAnalyzedStudy || record.pending_analyses.Count == 0) return;
            nextAnalysisPoll = clock() + 2;
            var expected = record.pending_analyses[0];
            var body = new JObject { ["schema_version"] = 2, ["session_id"] = record.server_session_id,
                ["analysis_id"] = expected["analysis_id"], ["analysis_version"] = (int?)expected["analysis_version"] ?? 1 };
            if (record.manifest.network_metric != null) body["network_metric"] = record.manifest.network_metric;
            Send(CaptureWireRequest.ForStudy(MultiRoomProtocolV2Requests.FromBody("multiroom.session.results", body, null, NewId(), utc()),
                (string)record.manifest.study["profile"]), result => {
                ValidateAnalysisScope(body, result);
                if (!EnsureStudyTimingUsable()) return;
                string state = (string)result["state"];
                if (state == "queued" || state == "running") return;
                if (state != "completed" && state != "failed") throw new InvalidOperationException("ANALYSIS_STATE_INVALID");
                record.pending_analyses.RemoveAt(0); Save();
                StudyAnalysisReceived?.Invoke((JObject)result.DeepClone()); Changed?.Invoke();
            });
        }
    }
}
