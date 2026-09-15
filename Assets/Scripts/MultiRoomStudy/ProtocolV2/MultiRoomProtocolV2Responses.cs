using System.Linq;
using Newtonsoft.Json.Linq;
using static CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation;

namespace CamDetect.MultiRoom.ProtocolV2
{
    public static partial class MultiRoomProtocolV2Responses
    {
        // A generic 400/409, timeout, malformed body or unrelated operation must
        // continue through the existing safety path, never the snapshot retry path.
        public static bool TryParseCheckpointNotReady(string json, string operation, string id, out JObject diagnostics)
        {
            diagnostics = null;
            if (operation != "multiroom.session.checkpoint") return false;
            try
            {
                var envelope = Envelope(json, operation, id);
                if ((bool)envelope["ok"] || (int)envelope["status"] != 409 || (string)envelope["error"] != "CHECKPOINT_NOT_READY") return false;
                var body = (JObject)envelope["body"];
                Obj(body, "code retryable retry_after_ms requested_end_exclusive_unix_ms latest_timestamped_frame_unix_ms latest_eligible_data_unix_ms snapshot_unix_ms complete_prefix_bytes coverage_deficit_ms");
                Require((string)body["code"] == "CHECKPOINT_NOT_READY" && body["retryable"]?.Type == JTokenType.Boolean && (bool)body["retryable"], "Invalid retry classification");
                Int(body["retry_after_ms"], 1, 5000);
                long end = Int(body["requested_end_exclusive_unix_ms"], 1, MaxTime);
                Int(body["snapshot_unix_ms"], end, MaxTime);
                Int(body["complete_prefix_bytes"], 0, MaxTime);
                if (!Null(body["latest_timestamped_frame_unix_ms"])) Int(body["latest_timestamped_frame_unix_ms"], 0, end - 1);
                if (!Null(body["latest_eligible_data_unix_ms"]))
                {
                    Require(!Null(body["latest_timestamped_frame_unix_ms"]), "Data evidence requires frame evidence");
                    Int(body["latest_eligible_data_unix_ms"], 0, (long)body["latest_timestamped_frame_unix_ms"]);
                }
                if (Null(body["latest_timestamped_frame_unix_ms"])) Require(Null(body["coverage_deficit_ms"]), "Unknown frame coverage requires unknown deficit");
                else Int(body["coverage_deficit_ms"], 1, MaxTime);
                diagnostics = (JObject)body.DeepClone();
                return true;
            }
            catch (System.ArgumentException) { return false; }
            catch (Newtonsoft.Json.JsonException) { return false; }
            catch (System.InvalidCastException) { return false; }
            catch (System.OverflowException) { return false; }
        }
        internal static JObject Envelope(string json, string expectedOperation, string expectedId = null)
        {
            var e = ParseObject(json); Obj(e, "id op ok status error body");
            Require(Null(e["id"]) || e["id"].Type == JTokenType.String, "Invalid response ID");
            Require((string)e["op"] == expectedOperation && (expectedId == null || (string)e["id"] == expectedId), "Response correlation mismatch");
            Require(e["ok"].Type == JTokenType.Boolean && e["body"] is JObject, "Invalid envelope");
            long status = Int(e["status"], 100, 599);
            if ((bool)e["ok"]) Require(status == 200 && Null(e["error"]), "Invalid success envelope");
            else { Require(status >= 400, "Invalid error status"); Str(e["error"], 4096); }
            return e;
        }
        public static ProtocolResponse Parse(string json, string expectedOperation, string expectedId = null)
        {
            Require(Operations.Contains(expectedOperation), "Unsupported response operation");
            JObject e = Envelope(json, expectedOperation, expectedId);
            if (!(bool)e["ok"]) return new ProtocolResponse(e);
            var b = (JObject)e["body"]; Int(b["schema_version"], 2, 2); Id(b["session_id"]);
            switch (expectedOperation)
            {
                case "multiroom.session.analyze":
                case "multiroom.session.results": ValidateAnalysis(b); break;
                case "multiroom.session.checkpoint_state": ValidateCheckpointStateResponse(b); break;
                case "multiroom.session.create":
                    Obj(b, "schema_version session_id state channel_count channel_map_hash created_unix_ms", NetworkIdentityFields);
                    ValidateNetworkIdentity(b);
                    Require((string)b["state"] == "created", "Invalid create state");
                    Int(b["channel_count"], 1, 20); Hash(b["channel_map_hash"]); Int(b["created_unix_ms"], 0, MaxTime); break;
                case "multiroom.session.upload_action":
                    Obj(b, "schema_version session_id upload_id sample_start_index sample_count channel_count binary_sha256 stored idempotent_replay");
                    Id(b["upload_id"]); long start = Int(b["sample_start_index"]), count = Int(b["sample_count"], 1);
                    Require(start + count <= MaxInt, "Sample range overflow"); Int(b["channel_count"], 1, 20); Hash(b["binary_sha256"]);
                    Require(b["stored"].Type == JTokenType.Boolean && (bool)b["stored"], "Upload not stored"); Replay(b); break;
                case "multiroom.session.append_events":
                    Obj(b, "schema_version session_id batch_id accepted_count duplicate_count last_sequence idempotent_replay");
                    Id(b["batch_id"]); long accepted = Int(b["accepted_count"], 0, 256), duplicate = Int(b["duplicate_count"], 0, 256);
                    Require(accepted + duplicate >= 1 && accepted + duplicate <= 256, "Invalid event counts");
                    Int(b["last_sequence"], 1); Replay(b); break;
                case "multiroom.session.status": ValidateStatus(b); break;
                case "multiroom.session.checkpoint":
                    Obj(b, "schema_version session_id checkpoint_id checkpoint_type sample_end_index channel_map_hash target_count manifest_path manifest_sha256 network_artifact_path network_artifact_sha256 capture_artifact_path capture_artifact_sha256 created_unix_ms stored", NetworkIdentityFields);
                    ValidateNetworkIdentity(b);
                    Id(b["checkpoint_id"]); Int(b["sample_end_index"]); Hash(b["channel_map_hash"]); Int(b["target_count"], 1, 20);
                    Require(new[] { "phase_end", "post_action" }.Contains(Str(b["checkpoint_type"])), "Invalid checkpoint type");
                    foreach (string artifact in new[] { "manifest", "network_artifact", "capture_artifact" })
                    { Str(b[artifact + "_path"], 1024); Hash(b[artifact + "_sha256"]); }
                    Int(b["created_unix_ms"], 0, MaxTime); Require(b["stored"]?.Type == JTokenType.Boolean && (bool)b["stored"], "Checkpoint not stored"); break;
                default:
                    string key = expectedOperation.EndsWith("finalize") ? "finalization_id" : "abort_id";
                    Obj(b, "schema_version session_id state server_end_unix_ms idempotent_replay " + key);
                    Id(b[key]); Require((string)b["state"] == (key == "abort_id" ? "aborted" : "finalized"), "Invalid terminal state");
                    Int(b["server_end_unix_ms"], 0, MaxTime); Replay(b); break;
            }
            return new ProtocolResponse(e);
        }
        private static void Replay(JObject b) { Require(b["idempotent_replay"]?.Type == JTokenType.Boolean, "Invalid replay flag"); }
        private static void ValidateStatus(JObject b)
        {
            Obj(b, "schema_version session_id state space_count channel_count channel_map_hash upload_count event_count sample_ranges missing_sample_ranges last_event_sequence finalization abort", "checkpoints checkpoint_count checkpoints_truncated");
            if (b["checkpoints"] != null)
            {
                Require(b["checkpoints"] is JArray cps && cps.Count <= 100, "Checkpoint status bound");
                foreach (var cp in (JArray)b["checkpoints"])
                {
                    Obj(cp, "checkpoint_id checkpoint_type sample_end_index target_count"); Id(cp["checkpoint_id"]);
                    Require(new[] { "phase_end", "post_action" }.Contains(Str(cp["checkpoint_type"])), "Invalid checkpoint type");
                    Int(cp["sample_end_index"]); Int(cp["target_count"], 1, 20);
                }
            }
            if (b["checkpoint_count"] != null) Int(b["checkpoint_count"]);
            if (b["checkpoints_truncated"] != null) Require(b["checkpoints_truncated"].Type == JTokenType.Boolean, "Invalid checkpoint truncation flag");
            string state = Str(b["state"]); Require(new[] { "created", "finalized", "aborted" }.Contains(state), "Invalid lifecycle state");
            long spaces = Int(b["space_count"], 1, 20); Int(b["channel_count"], 1, spaces); Hash(b["channel_map_hash"]);
            long uploads = Int(b["upload_count"], 0, 10000); long events = Int(b["event_count"], 0, 100000), last = Int(b["last_event_sequence"]);
            Require((events == 0 && last == 0) || (events > 0 && last >= events), "Invalid event sequence/count");
            Require(b["sample_ranges"] is JArray ranges && ranges.Count == uploads && b["missing_sample_ranges"] is JArray, "Invalid sample ranges");
            var gaps = new JArray(); var ids = new System.Collections.Generic.HashSet<string>(); long end = 0;
            foreach (var range in (JArray)b["sample_ranges"])
            {
                Obj(range, "upload_id sample_start_index sample_count binary_sha256"); Id(range["upload_id"]);
                Require(ids.Add((string)range["upload_id"]), "Duplicate range ID"); Hash(range["binary_sha256"]);
                long start = Int(range["sample_start_index"], end), count = Int(range["sample_count"], 1);
                Require(start + count <= MaxInt, "Range overflow");
                if (start > end) gaps.Add(new JObject { ["sample_start_index"] = end, ["sample_count"] = start - end }); end = start + count;
            }
            Require(JToken.DeepEquals(gaps, b["missing_sample_ranges"]), "Gap summary mismatch");
            foreach (string key in new[] { "finalization", "abort" })
            {
                bool expected = state == (key == "abort" ? "aborted" : "finalized");
                Require(expected != Null(b[key]), "Terminal record mismatch");
                if (expected)
                {
                    Require(b[key] is JObject, "Invalid terminal record");
                    ValidateBody("multiroom.session." + (key == "abort" ? "abort" : "finalize"), (JObject)b[key]);
                    Require((string)b[key]["session_id"] == (string)b["session_id"], "Terminal session mismatch");
                }
            }
        }
    }
}
