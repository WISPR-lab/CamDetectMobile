using System;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace CamDetect.MultiRoom.ProtocolV2.Tests
{
    public sealed class MultiRoomCheckpointStateContractTests
    {
        private const string Operation = "multiroom.session.checkpoint_state";
        private static JObject Request() => new JObject
        {
            ["schema_version"] = 2, ["session_id"] = "session", ["checkpoint_id"] = "cp_0005",
            ["revision"] = 3, ["checkpoint_state"] = "deferred", ["round_id"] = "round_01",
            ["space_id"] = "space_01", ["valid_action_count"] = 5, ["sample_end_index"] = 900,
            ["incremental_selection_policy"] = MultiRoomProtocolV2Validation.IncrementalSelectionPolicy,
            ["reason"] = "CHECKPOINT_NOT_READY"
        };
        private static JObject Envelope(string state = "pending")
        {
            var body = Request(); body["dependency_state"] = state;
            body["predecessor_checkpoint_id"] = state == "ready" ? new JValue("cp_0004") : JValue.CreateNull();
            body["predecessor_analysis_id"] = state == "ready" ? new JValue("an_0004") : JValue.CreateNull();
            body["failure_code"] = state == "baseline_unavailable" ? new JValue("CHECKPOINT_BASELINE_UNAVAILABLE") : JValue.CreateNull();
            body["dependency_candidates"] = new JArray();
            return new JObject { ["id"] = "request", ["op"] = Operation, ["ok"] = true,
                ["status"] = 200, ["error"] = JValue.CreateNull(), ["body"] = body };
        }
        private static JObject Parse(JObject envelope) => MultiRoomProtocolV2Responses.Parse(envelope.ToString(), Operation, "request").Body;
        private static ProtocolRequest Serialize(JObject body) => MultiRoomProtocolV2Requests.FromBody(Operation, body, null, "request", 1000);

        [TestCase("not_submitted")] [TestCase("preparation_pending")] [TestCase("acknowledged")]
        [TestCase("deferred")] [TestCase("failed")]
        public void ExplicitCheckpointStateUsesRealSerializer(string state)
        {
            var body = Request(); body["checkpoint_state"] = state;
            if (state != "deferred" && state != "failed") body["reason"] = JValue.CreateNull();
            var serialized = JObject.Parse(Serialize(body).Json)["body"];
            Assert.IsTrue(JToken.DeepEquals(body, serialized)); Assert.AreEqual(5, (int)serialized["valid_action_count"]);
        }

        [TestCase("pending")] [TestCase("ready")] [TestCase("baseline_unavailable")]
        public void DependencyStateUsesStrictResponseParser(string state)
        { Assert.AreEqual(state, (string)Parse(Envelope(state))["dependency_state"]); }

        [TestCase("revision", "0")] [TestCase("revision", "4097")] [TestCase("revision", "1.0")]
        [TestCase("revision", "true")] [TestCase("valid_action_count", "3")] [TestCase("valid_action_count", "17")]
        [TestCase("sample_end_index", "-1")] [TestCase("sample_end_index", "2147483647")]
        [TestCase("checkpoint_state", "\"maybe_failed\"")] [TestCase("incremental_selection_policy", "\"roi_tbd_only_v1\"")]
        [TestCase("reason", "\"reason with spaces\"")]
        public void MalformedControlRequestRejected(string field, string json)
        { var body = Request(); body[field] = JToken.Parse(json); Assert.Throws<ArgumentException>(() => Serialize(body)); }

        [TestCase("schema_version")] [TestCase("session_id")] [TestCase("checkpoint_id")] [TestCase("revision")]
        [TestCase("checkpoint_state")] [TestCase("round_id")] [TestCase("space_id")] [TestCase("valid_action_count")]
        [TestCase("sample_end_index")] [TestCase("incremental_selection_policy")] [TestCase("reason")]
        public void ControlRequestRequiresAllScopedFields(string field)
        { var body = Request(); body.Remove(field); Assert.Throws<ArgumentException>(() => Serialize(body)); }

        [Test] public void UnknownControlFieldRejected()
        { var body = Request(); body["acknowledged_without_capture"] = true; Assert.Throws<ArgumentException>(() => Serialize(body)); }

        [Test] public void BoundedReasonAndNullReasonSupported()
        {
            var body = Request(); body["checkpoint_state"] = "preparation_pending";
            body["reason"] = JValue.CreateNull(); Assert.DoesNotThrow(() => Serialize(body));
            body["checkpoint_state"] = "deferred";
            body["reason"] = new string('a', 128); Assert.DoesNotThrow(() => Serialize(body));
            body["reason"] = new string('a', 129); Assert.Throws<ArgumentException>(() => Serialize(body));
        }

        [Test] public void TerminalAvailabilityRequiresItsOriginalFailureReason()
        { var body = Request(); body["reason"] = JValue.CreateNull(); Assert.Throws<ArgumentException>(() => Serialize(body)); }

        [Test] public void ProgressingAvailabilityCannotPretendItsFailureIsDefinitive()
        { var body = Request(); body["checkpoint_state"] = "preparation_pending"; Assert.Throws<ArgumentException>(() => Serialize(body)); }

        [TestCase("dependency_state")] [TestCase("predecessor_checkpoint_id")] [TestCase("predecessor_analysis_id")]
        [TestCase("failure_code")] [TestCase("dependency_candidates")]
        public void ControlResponseRequiresDependencyMetadata(string field)
        { var envelope = Envelope(); ((JObject)envelope["body"]).Remove(field); Assert.Throws<ArgumentException>(() => Parse(envelope)); }

        [Test] public void UnavailableDependencyCannotHideItsTerminalCode()
        { var envelope = Envelope("baseline_unavailable"); envelope["body"]["failure_code"] = JValue.CreateNull(); Assert.Throws<ArgumentException>(() => Parse(envelope)); }

        [Test] public void PendingDependencyCannotInventTerminalCode()
        { var envelope = Envelope(); envelope["body"]["failure_code"] = "CHECKPOINT_BASELINE_UNAVAILABLE"; Assert.Throws<ArgumentException>(() => Parse(envelope)); }

        [Test] public void SelectedPredecessorRequiresCheckpointAndCompletedAssessmentIdentity()
        { var envelope = Envelope("ready"); envelope["body"]["predecessor_analysis_id"] = JValue.CreateNull(); Assert.Throws<ArgumentException>(() => Parse(envelope)); }

        [Test] public void CandidateDiagnosticsHaveBoundedStrictShape()
        {
            var envelope = Envelope();
            var candidate = new JObject { ["checkpoint_id"] = "cp_0004", ["analysis_id"] = "an_0004", ["reason"] = "assessment_pending" };
            envelope["body"]["dependency_candidates"] = new JArray(Enumerable.Range(0, 16).Select(_ => candidate.DeepClone()));
            Assert.DoesNotThrow(() => Parse(envelope));
            ((JArray)envelope["body"]["dependency_candidates"]).Add(candidate.DeepClone());
            Assert.Throws<ArgumentException>(() => Parse(envelope));
            envelope["body"]["dependency_candidates"] = new JArray(candidate); candidate["raw_uid"] = "forbidden";
            Assert.Throws<ArgumentException>(() => Parse(envelope));
        }
    }
}
