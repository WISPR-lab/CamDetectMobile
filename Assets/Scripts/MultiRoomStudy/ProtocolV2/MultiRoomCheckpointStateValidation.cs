using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoom.ProtocolV2
{
    public static partial class MultiRoomProtocolV2Validation
    {
        internal const string CheckpointStateFields = "schema_version session_id checkpoint_id revision checkpoint_state round_id space_id valid_action_count sample_end_index incremental_selection_policy reason";

        internal static void ValidateCheckpointState(JObject body, JObject manifest = null, bool response = false)
        {
            if (!response) Obj(body, CheckpointStateFields);
            Int(body["schema_version"], 2, 2); Id(body["session_id"]); Id(body["checkpoint_id"]);
            Int(body["revision"], 1, 4096); Id(body["round_id"]); Id(body["space_id"]);
            Int(body["valid_action_count"], 4, 16); Int(body["sample_end_index"], 0, MaxInt - 1);
            Require(new[] { "not_submitted", "preparation_pending", "acknowledged", "deferred", "failed" }.Contains(Str(body["checkpoint_state"])), "Invalid checkpoint control state");
            RequireIncrementalSelectionPolicy(body, IncrementalSelectionPolicy);
            if (!Null(body["reason"])) ReasonToken(body["reason"]);
            bool terminal = (string)body["checkpoint_state"] == "deferred" || (string)body["checkpoint_state"] == "failed";
            Require(terminal ? !Null(body["reason"]) : Null(body["reason"]), "Checkpoint state reason mismatch");
            if (manifest == null) return;
            RequireIncrementalSelectionPolicy((JObject)manifest["study"], IncrementalSelectionPolicy);
            Require(((JArray)manifest["channel_map"]).Any(c => (string)c["space_id"] == (string)body["space_id"]), "Checkpoint state requires a target channel");
            Require(((JArray)manifest["study"]["rounds"]).Any(r => (string)r["round_id"] == (string)body["round_id"] &&
                ((JArray)r["target_space_ids"]).Any(s => (string)s == (string)body["space_id"])), "Checkpoint state target/round mismatch");
        }

        internal static void ReasonToken(JToken value)
        { Require(Regex.IsMatch(Str(value, 128), @"\A[A-Za-z0-9][A-Za-z0-9_.:-]{0,127}\z"), "Invalid dependency reason"); }

        internal static void ValidateDependencyCandidates(JToken token)
        {
            Require(token is JArray candidates && candidates.Count <= 16, "Dependency candidate bound");
            foreach (var candidate in (JArray)token)
            {
                Obj(candidate, "checkpoint_id analysis_id reason"); Id(candidate["checkpoint_id"]);
                if (!Null(candidate["analysis_id"])) Id(candidate["analysis_id"]);
                ReasonToken(candidate["reason"]);
            }
        }
    }

    public static partial class MultiRoomProtocolV2Responses
    {
        private static void ValidateCheckpointStateResponse(JObject body)
        {
            MultiRoomProtocolV2Validation.Obj(body, MultiRoomProtocolV2Validation.CheckpointStateFields +
                " dependency_state predecessor_checkpoint_id predecessor_analysis_id failure_code dependency_candidates");
            MultiRoomProtocolV2Validation.ValidateCheckpointState(body, response: true);
            string dependency = MultiRoomProtocolV2Validation.Str(body["dependency_state"]);
            MultiRoomProtocolV2Validation.Require(new[] { "pending", "ready", "baseline_unavailable" }.Contains(dependency), "Invalid dependency state");
            foreach (string field in new[] { "predecessor_checkpoint_id", "predecessor_analysis_id" })
                if (!MultiRoomProtocolV2Validation.Null(body[field])) MultiRoomProtocolV2Validation.Id(body[field]);
            MultiRoomProtocolV2Validation.Require(MultiRoomProtocolV2Validation.Null(body["predecessor_checkpoint_id"]) ==
                MultiRoomProtocolV2Validation.Null(body["predecessor_analysis_id"]), "Incomplete predecessor identity");
            MultiRoomProtocolV2Validation.Require(dependency == "baseline_unavailable" ?
                (string)body["failure_code"] == "CHECKPOINT_BASELINE_UNAVAILABLE" : MultiRoomProtocolV2Validation.Null(body["failure_code"]), "Invalid checkpoint dependency failure");
            MultiRoomProtocolV2Validation.ValidateDependencyCandidates(body["dependency_candidates"]);
        }
    }
}
