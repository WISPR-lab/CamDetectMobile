using Newtonsoft.Json.Linq;
using static CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation;

namespace CamDetect.MultiRoom.ProtocolV2
{
    public enum MultiRoomDeviceClassification { Monitoring, NotMonitoring, Tbd, Unassessed, Excluded }

    // A single wire interpretation shared by validation and presentation. The
    // aggregate monitoring value is authoritative; classifier details are evidence.
    public sealed class MultiRoomAnalysisDevice
    {
        public string DeviceId { get; }
        public MultiRoomDeviceClassification Classification { get; }
        public string DataQuality { get; }
        public bool EligibleCandidate { get; }
        public string ExclusionReason { get; }
        public bool HasValidEvidence => DataQuality == "valid";

        private MultiRoomAnalysisDevice(string id, MultiRoomDeviceClassification classification, string quality, bool eligible, string exclusionReason)
        { DeviceId = id; Classification = classification; DataQuality = quality; EligibleCandidate = eligible; ExclusionReason = exclusionReason; }

        public static MultiRoomAnalysisDevice Parse(JToken value) => Parse(value, false);

        public static MultiRoomAnalysisDevice Parse(JToken value, bool requireAssessed) => Parse(value, requireAssessed, false);

        public static MultiRoomAnalysisDevice Parse(JToken value, bool requireAssessed, bool requireCohort)
        {
            Obj(value, "device_id monitoring" + (requireAssessed ? " assessed data_quality" : "") +
                (requireCohort ? " eligible_candidate exclusion_reason" : ""),
                "clfspike_monitoring carried_forward" + (requireAssessed ? "" : " assessed data_quality"));
            string id = Str(value["device_id"]);
            var status = value["monitoring"];
            if (value["assessed"] != null) Require(value["assessed"].Type == JTokenType.Boolean, "Invalid assessment flag");
            bool assessed = (bool?)value["assessed"] ?? true;
            Require(assessed ? status?.Type == JTokenType.Boolean ||
                (status?.Type == JTokenType.String && (string)status == "TBD") : status?.Type == JTokenType.Null,
                "Invalid device classification");
            var classification = !assessed ? MultiRoomDeviceClassification.Unassessed : status.Type == JTokenType.Boolean ?
                (bool)status ? MultiRoomDeviceClassification.Monitoring : MultiRoomDeviceClassification.NotMonitoring :
                MultiRoomDeviceClassification.Tbd;
            string quality = value["data_quality"] == null ? "valid" : Str(value["data_quality"]);
            Require(assessed ? quality != "unassessed" : quality == "unassessed", "Assessment quality mismatch");
            Require(quality == "valid" || quality == "invalid_statistics" || quality == "analysis_error" ||
                quality == "no_eligible_traffic" || quality == "insufficient_action_history" ||
                quality == "missing_required_windows" || quality == "timing_invalid" || quality == "unassessed", "Invalid device evidence quality");
            if (value["carried_forward"] != null)
                Require(value["carried_forward"].Type == JTokenType.Boolean, "Invalid carried-forward flag");
            var classifier = value["clfspike_monitoring"];
            if (!Null(classifier))
                Require(classifier.Type == JTokenType.Boolean || (classifier.Type == JTokenType.String &&
                    ((string)classifier == "Monitoring" || (string)classifier == "Not Monitoring" || (string)classifier == "TBD")),
                    "Invalid classifier evidence");
            bool eligible = true; string exclusionReason = null;
            if (requireCohort)
            {
                Require(value["eligible_candidate"].Type == JTokenType.Boolean, "Invalid candidate eligibility");
                eligible = (bool)value["eligible_candidate"];
                if (eligible)
                    Require(Null(value["exclusion_reason"]) && assessed, "Eligible candidate cannot be excluded or unassessed");
                else
                {
                    exclusionReason = Str(value["exclusion_reason"]);
                    Require(exclusionReason == "phase1_invalid" || exclusionReason == "absent_from_phase1", "Invalid cohort exclusion reason");
                    classification = MultiRoomDeviceClassification.Excluded;
                }
            }
            return new MultiRoomAnalysisDevice(id, classification, quality, eligible, exclusionReason);
        }
    }
}
