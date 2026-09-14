using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using static CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation;

namespace CamDetect.MultiRoom.ProtocolV2
{
    public static partial class MultiRoomProtocolV2Responses
    {
        private static void ValidateAnalysis(JObject b)
        {
            Obj(b, "schema_version session_id analysis_id checkpoint_id analysis_version state round_id phase_index sample_end_index spaces diagnostics", "analysis_profile implemented_classifiers placeholder_classifiers waiting_policy_version waiting_policy_sha256 " + NetworkIdentityFields);
            ValidateNetworkIdentity(b);
            if (b["waiting_policy_version"] != null)
            { Int(b["waiting_policy_version"], CurrentWaitingPolicyVersion, CurrentWaitingPolicyVersion); Hash(b["waiting_policy_sha256"]); }
            else Require(b["waiting_policy_sha256"] == null, "Waiting provenance requires an explicit policy version");
            if (b["analysis_profile"] != null) Require((string)b["analysis_profile"] == StudyProfile, "Invalid analysis profile");
            Id(b["analysis_id"]); Id(b["checkpoint_id"]); Id(b["round_id"]);
            long version = Int(b["analysis_version"], 1, CurrentAnalysisVersion);
            if (version == CurrentAnalysisVersion)
            {
                Require((string)b["analysis_profile"] == StudyProfile, "Analysis profile required");
                Require(JToken.DeepEquals(b["implemented_classifiers"], new JArray("ClfSpike")) &&
                    JToken.DeepEquals(b["placeholder_classifiers"], new JArray("ClfSeq")), "Invalid classifier disclosure");
            }
            Int(b["phase_index"], 1, 4); Int(b["sample_end_index"]);
            string state = Str(b["state"]);
            Require(new[] { "queued", "running", "completed", "failed" }.Contains(state), "Invalid analysis state");
            Require(b["spaces"] is JArray spaces && spaces.Count <= 20, "Analysis space bound");
            if (state == "queued" || state == "running") Require(((JArray)b["spaces"]).Count == 0, "Pending analysis cannot resolve spaces");
            var seen = new HashSet<string>();
            foreach (var space in (JArray)b["spaces"])
            {
                Obj(space, "session_id space_id round_id phase_index checkpoint_id sample_end_index analysis_version data_quality resolved tbd_count devices device_count devices_truncated", "rejection_reasons stale waiting_policy_version waiting_policy_sha256 " + NetworkIdentityFields);
                ValidateNetworkIdentity((JObject)space);
                if (space["stale"] != null) Require(space["stale"].Type == JTokenType.Boolean, "Invalid stale flag");
                if (space["rejection_reasons"] != null) Require(space["rejection_reasons"] is JArray rejected && rejected.Count <= 100, "Invalid rejection reasons");
                foreach (string key in new[] { "session_id", "round_id", "phase_index", "checkpoint_id", "sample_end_index", "analysis_version" })
                    Require(JToken.DeepEquals(space[key], b[key]), "Analysis result scope mismatch");
                foreach (string key in new[] { "waiting_policy_version", "waiting_policy_sha256", "network_metric", "network_units", "network_length_definition" })
                    Require(JToken.DeepEquals(space[key], b[key]), "Waiting policy result scope mismatch");
                Id(space["space_id"]); Require(seen.Add((string)space["space_id"]), "Duplicate result space");
                string quality = Str(space["data_quality"]);
                Require(new[] { "valid", "no_eligible_traffic", "insufficient_action_history", "missing_required_windows", "timing_invalid", "analysis_error" }.Contains(quality) ||
                    (version == CurrentAnalysisVersion && quality == "invalid_statistics"), "Invalid data quality");
                Int(space["tbd_count"]); Require(space["resolved"]?.Type == JTokenType.Boolean && space["devices"] is JArray, "Invalid classification summary");
                long deviceCount = Int(space["device_count"]); Require((int)space["tbd_count"] <= deviceCount && space["devices_truncated"]?.Type == JTokenType.Boolean &&
                    ((JArray)space["devices"]).Count <= deviceCount, "Invalid device counts");
                Require((bool)space["devices_truncated"] || ((JArray)space["devices"]).Count == deviceCount, "Missing device classifications");
                if ((bool)space["resolved"]) Require(state == "completed" && quality == "valid" && (int)space["tbd_count"] == 0 && deviceCount > 0, "Invalid resolved scope");
            }
            Obj(b["diagnostics"], "capture_frames eligible_data_frames parsed_device_series rejection_reasons", "filtered_data_frames rejected_data_lines");
            foreach (string key in new[] { "capture_frames", "eligible_data_frames", "parsed_device_series" }) Int(b["diagnostics"][key]);
            foreach (string key in new[] { "filtered_data_frames", "rejected_data_lines" }) if (b["diagnostics"][key] != null) Int(b["diagnostics"][key]);
            Require(b["diagnostics"]["rejection_reasons"] is JArray reasons && reasons.Count <= 100, "Invalid quality diagnostics");
        }
    }
}
