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
            bool cohort = (string)b["incremental_selection_policy"] == IncrementalSelectionPolicy;
            Obj(b, "schema_version session_id analysis_id checkpoint_id analysis_version state round_id phase_index sample_end_index spaces diagnostics" +
                (cohort ? " failure_code" : ""), "analysis_profile implemented_classifiers placeholder_classifiers waiting_policy_version waiting_policy_sha256 incremental_selection_policy " + NetworkIdentityFields);
            ValidateNetworkIdentity(b);
            ValidateIncrementalSelectionPolicy(b);
            bool incremental = b["incremental_selection_policy"] != null;
            if (b["waiting_policy_version"] != null)
            { Int(b["waiting_policy_version"], CurrentWaitingPolicyVersion, CurrentWaitingPolicyVersion); Hash(b["waiting_policy_sha256"]); }
            else Require(b["waiting_policy_sha256"] == null, "Waiting provenance requires an explicit policy version");
            if (b["analysis_profile"] != null) Require((string)b["analysis_profile"] == StudyProfile, "Invalid analysis profile");
            Id(b["analysis_id"]); Id(b["checkpoint_id"]); Id(b["round_id"]);
            long version = Int(b["analysis_version"], 1, CurrentAnalysisVersion);
            Require(!incremental || version == CurrentAnalysisVersion, "Incremental policy requires current analysis version");
            if (version == CurrentAnalysisVersion)
            {
                Require((string)b["analysis_profile"] == StudyProfile, "Analysis profile required");
                Require(JToken.DeepEquals(b["implemented_classifiers"], new JArray("ClfSpike")) &&
                    JToken.DeepEquals(b["placeholder_classifiers"], new JArray("ClfSeq")), "Invalid classifier disclosure");
            }
            Int(b["phase_index"], 1, 4); Int(b["sample_end_index"]);
            string state = Str(b["state"]);
            Require(new[] { "queued", "running", "completed", "failed" }.Contains(state), "Invalid analysis state");
            if (cohort) ValidateAnalysisFailure(b["failure_code"], state);
            Require(b["spaces"] is JArray spaces && spaces.Count <= 20, "Analysis space bound");
            if (state == "queued" || state == "running") Require(((JArray)b["spaces"]).Count == 0, "Pending analysis cannot resolve spaces");
            var seen = new HashSet<string>();
            foreach (var space in (JArray)b["spaces"])
            {
                const string selectionCounts = "analyzed_device_count carried_device_count skipped_device_count unassessed_device_count unresolved_device_count";
                Obj(space, "session_id space_id round_id phase_index checkpoint_id sample_end_index analysis_version data_quality resolved tbd_count devices device_count devices_truncated" +
                    (incremental ? " incremental_selection_policy predecessor_analysis_id " + selectionCounts : "") +
                    (cohort ? " predecessor_checkpoint_id predecessor_candidate_state_sha256 cohort_checkpoint_id cohort_analysis_id candidate_state_sha256 fallback_reason cohort_assessment_valid cohort_device_count excluded_device_count failure_code dependency_candidates" : ""), "rejection_reasons stale waiting_policy_version waiting_policy_sha256 " + NetworkIdentityFields);
                ValidateNetworkIdentity((JObject)space);
                if (space["stale"] != null) Require(space["stale"].Type == JTokenType.Boolean, "Invalid stale flag");
                if (space["rejection_reasons"] != null) Require(space["rejection_reasons"] is JArray rejected && rejected.Count <= 100, "Invalid rejection reasons");
                foreach (string key in new[] { "session_id", "round_id", "phase_index", "checkpoint_id", "sample_end_index", "analysis_version" })
                    Require(JToken.DeepEquals(space[key], b[key]), "Analysis result scope mismatch");
                foreach (string key in new[] { "waiting_policy_version", "waiting_policy_sha256", "network_metric", "network_units", "network_length_definition", "incremental_selection_policy" })
                    Require(JToken.DeepEquals(space[key], b[key]), "Waiting policy result scope mismatch");
                Id(space["space_id"]); Require(seen.Add((string)space["space_id"]), "Duplicate result space");
                string quality = Str(space["data_quality"]);
                Require(new[] { "valid", "no_eligible_traffic", "insufficient_action_history", "missing_required_windows", "timing_invalid", "analysis_error" }.Contains(quality) ||
                    (version == CurrentAnalysisVersion && quality == "invalid_statistics") || (incremental && quality == "unassessed_devices"), "Invalid data quality");
                Int(space["tbd_count"]); Require(space["resolved"]?.Type == JTokenType.Boolean && space["devices"] is JArray, "Invalid classification summary");
                long deviceCount = Int(space["device_count"]); Require((int)space["tbd_count"] <= deviceCount && space["devices_truncated"]?.Type == JTokenType.Boolean &&
                    ((JArray)space["devices"]).Count <= deviceCount, "Invalid device counts");
                Require((bool)space["devices_truncated"] || ((JArray)space["devices"]).Count == deviceCount, "Missing device classifications");
                if (incremental)
                {
                    if (!Null(space["predecessor_analysis_id"])) Id(space["predecessor_analysis_id"]);
                    foreach (string field in selectionCounts.Split(' ')) Int(space[field], 0, deviceCount);
                    Require((long)space["analyzed_device_count"] + (long)space["carried_device_count"] + (long)space["skipped_device_count"] == deviceCount,
                        "Incremental device accounting mismatch");
                    Require((long)space["unassessed_device_count"] <= (long)space["skipped_device_count"] &&
                        (long)space["tbd_count"] + (cohort ? 0 : (long)space["unassessed_device_count"]) <= (long)space["unresolved_device_count"], "Invalid unresolved device accounting");
                    if ((bool)space["resolved"]) Require((long)space["unresolved_device_count"] == 0, "Unresolved evidence cannot retire a target");
                }
                if (cohort) ValidateCohortScope((JObject)space, b, state, deviceCount);
                foreach (var device in (JArray)space["devices"])
                {
                    if (!incremental) Require(device["assessed"] == null, "Assessment provenance requires incremental policy");
                    MultiRoomAnalysisDevice.Parse(device, incremental, cohort);
                }
                if ((bool)space["resolved"]) Require(state == "completed" && quality == "valid" && (int)space["tbd_count"] == 0 &&
                    (cohort ? (bool)space["cohort_assessment_valid"] : deviceCount > 0), "Invalid resolved scope");
            }
            Obj(b["diagnostics"], "capture_frames eligible_data_frames parsed_device_series rejection_reasons",
                "filtered_data_frames rejected_data_lines eligible_data_bytes " + NetworkIdentityFields);
            var diagnostics = (JObject)b["diagnostics"];
            // analyze_checkpoint emits this group only after loading byte-volume
            // signals. Pending jobs, early timing failures and historical count
            // results can omit it. Partial identities are never meaningful.
            var byteFields = ("eligible_data_bytes " + NetworkIdentityFields).Split(' ');
            if (byteFields.Any(field => diagnostics[field] != null))
            {
                Require(byteFields.All(field => diagnostics[field] != null), "Incomplete byte-volume diagnostics");
                // The emitter sums the entire scoped network prefix into a Python
                // integer. A byte total is not a 32-bit sample/frame count.
                Int(diagnostics["eligible_data_bytes"], 0, long.MaxValue);
                foreach (string field in NetworkIdentityFields.Split(' ')) Str(diagnostics[field]);
                ValidateNetworkIdentity(diagnostics);
                foreach (string field in NetworkIdentityFields.Split(' '))
                    Require(JToken.DeepEquals(diagnostics[field], b[field]), "Diagnostic network identity differs from the result");
                // ValidateAnalysisScope binds the enclosing result to the frozen
                // session metric before publishing it to the coordinator.
            }
            foreach (string key in new[] { "capture_frames", "eligible_data_frames", "parsed_device_series" }) Int(b["diagnostics"][key]);
            foreach (string key in new[] { "filtered_data_frames", "rejected_data_lines" }) if (b["diagnostics"][key] != null) Int(b["diagnostics"][key]);
            Require(b["diagnostics"]["rejection_reasons"] is JArray reasons && reasons.Count <= 100, "Invalid quality diagnostics");
        }

        private static void ValidateAnalysisFailure(JToken failure, string state)
        {
            Require(Null(failure) || (failure.Type == JTokenType.String && (string)failure == "CHECKPOINT_BASELINE_UNAVAILABLE" && state == "failed"),
                "Invalid analysis failure code");
        }

        private static void ValidateCohortScope(JObject space, JObject body, string state, long deviceCount)
        {
            Require(space["cohort_assessment_valid"].Type == JTokenType.Boolean, "Invalid cohort assessment flag");
            long cohortCount = Int(space["cohort_device_count"], 0, deviceCount), excluded = Int(space["excluded_device_count"], 0, deviceCount);
            Require(cohortCount + excluded == deviceCount && (long)space["unresolved_device_count"] <= cohortCount &&
                (long)space["unassessed_device_count"] <= excluded, "Invalid cohort device accounting");
            foreach (string key in new[] { "predecessor_checkpoint_id", "cohort_checkpoint_id", "cohort_analysis_id" })
                if (!Null(space[key])) Id(space[key]);
            foreach (string key in new[] { "predecessor_candidate_state_sha256", "candidate_state_sha256" })
                if (!Null(space[key])) Hash(space[key]);
            Require(Null(space["predecessor_checkpoint_id"]) == Null(space["predecessor_analysis_id"]) &&
                Null(space["predecessor_analysis_id"]) == Null(space["predecessor_candidate_state_sha256"]), "Incomplete predecessor provenance");
            Require(Null(space["cohort_checkpoint_id"]) == Null(space["cohort_analysis_id"]), "Incomplete cohort provenance");
            bool valid = (bool)space["cohort_assessment_valid"];
            Require(!valid || (!Null(space["cohort_checkpoint_id"]) && !Null(space["candidate_state_sha256"])), "Usable cohort requires immutable provenance");
            Require(!(bool)space["resolved"] || valid, "Failed assessment cannot retire an empty cohort");
            if (!Null(space["fallback_reason"]))
            {
                Require(new[] { "intermediate_checkpoint_deferred", "intermediate_checkpoint_failed", "intermediate_analysis_failed", "dependency_budget_exhausted", "predecessor_assessment_unusable" }.Contains(Str(space["fallback_reason"])), "Invalid fallback reason");
                Require(!Null(space["predecessor_checkpoint_id"]), "Fallback requires selected predecessor provenance");
            }
            ValidateAnalysisFailure(space["failure_code"], state);
            Require(JToken.DeepEquals(space["failure_code"], body["failure_code"]), "Analysis failure scope mismatch");
            ValidateDependencyCandidates(space["dependency_candidates"]);
            var devices = (JArray)space["devices"];
            long visibleEligible = devices.Count(d => d["eligible_candidate"]?.Type == JTokenType.Boolean && (bool)d["eligible_candidate"]);
            long visibleExcluded = devices.Count - visibleEligible;
            long visibleTbd = devices.Count(d => d["eligible_candidate"]?.Type == JTokenType.Boolean && (bool)d["eligible_candidate"] &&
                d["monitoring"]?.Type == JTokenType.String && (string)d["monitoring"] == "TBD");
            Require(visibleEligible <= cohortCount && visibleExcluded <= excluded && visibleTbd <= (long)space["tbd_count"], "Visible cohort count mismatch");
            if (!(bool)space["devices_truncated"])
                Require(visibleEligible == cohortCount && visibleExcluded == excluded && visibleTbd == (long)space["tbd_count"], "Incomplete cohort accounting");
        }
    }
}
