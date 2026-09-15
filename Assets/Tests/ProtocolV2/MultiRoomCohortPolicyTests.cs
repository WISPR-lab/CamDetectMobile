using System;
using System.IO;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoom.ProtocolV2.Tests
{
    public sealed class MultiRoomCohortPolicyTests
    {
        private static JObject Fixture()
        {
            var envelope = JObject.Parse(File.ReadAllText(Path.Combine(Application.dataPath,
                "Tests/Fixtures/MultiRoomProtocolV2/completed_byte_analysis_response.json")));
            var body = envelope["body"];
            body["incremental_selection_policy"] = MultiRoomProtocolV2Validation.IncrementalSelectionPolicy;
            body["failure_code"] = JValue.CreateNull();
            var space = body["spaces"][0];
            space["incremental_selection_policy"] = body["incremental_selection_policy"].DeepClone();
            space["predecessor_analysis_id"] = JValue.CreateNull();
            space["predecessor_checkpoint_id"] = JValue.CreateNull();
            space["predecessor_candidate_state_sha256"] = JValue.CreateNull();
            space["cohort_checkpoint_id"] = body["checkpoint_id"].DeepClone();
            space["cohort_analysis_id"] = body["analysis_id"].DeepClone();
            space["candidate_state_sha256"] = new string('b', 64);
            space["fallback_reason"] = JValue.CreateNull();
            space["cohort_assessment_valid"] = true;
            space["cohort_device_count"] = 4; space["excluded_device_count"] = 2;
            space["analyzed_device_count"] = 6; space["carried_device_count"] = 0; space["skipped_device_count"] = 0;
            space["unassessed_device_count"] = 0; space["unresolved_device_count"] = 1;
            space["failure_code"] = JValue.CreateNull(); space["dependency_candidates"] = new JArray();
            space["data_quality"] = "valid";
            foreach (var device in (JArray)space["devices"])
            {
                device["assessed"] = true;
                bool eligible = (string)device["data_quality"] == "valid";
                device["eligible_candidate"] = eligible;
                device["exclusion_reason"] = eligible ? JValue.CreateNull() : new JValue("phase1_invalid");
            }
            return envelope;
        }

        private static JObject Parse(JObject envelope) => MultiRoomProtocolV2Responses.Parse(envelope.ToString(),
            "multiroom.session.results", (string)envelope["id"]).Body;

        [Test] public void CompletedCohortRetainsOriginalDiagnosticsAndSeparatesExcludedEvidence()
        {
            var envelope = Fixture(); envelope["body"]["diagnostics"]["eligible_data_bytes"] = 6000000000L;
            var body = Parse(envelope); var space = body["spaces"][0];
            Assert.AreEqual(6000000000L, (long)body["diagnostics"]["eligible_data_bytes"]);
            Assert.AreEqual(1, (int)space["unresolved_device_count"]);
            var invalid = MultiRoomAnalysisDevice.Parse(space["devices"][1], true, true);
            Assert.AreEqual(MultiRoomDeviceClassification.Excluded, invalid.Classification);
            Assert.AreEqual("phase1_invalid", invalid.ExclusionReason); Assert.IsFalse(invalid.EligibleCandidate);
            Assert.AreEqual("invalid_statistics", invalid.DataQuality);
            Assert.IsFalse((bool)space["devices"][1]["monitoring"]);
        }

        [Test] public void AllExcludedUsableAssessmentCanResolveWithoutInventingNegativeEvidence()
        {
            var envelope = Fixture(); var space = envelope["body"]["spaces"][0];
            space["cohort_device_count"] = 0; space["excluded_device_count"] = 6;
            space["unresolved_device_count"] = 0; space["tbd_count"] = 0; space["resolved"] = true;
            foreach (var device in (JArray)space["devices"])
            { device["eligible_candidate"] = false; device["exclusion_reason"] = "phase1_invalid"; device["data_quality"] = "invalid_statistics"; }
            var result = Parse(envelope)["spaces"][0];
            Assert.IsTrue((bool)result["resolved"]);
            Assert.AreEqual("TBD", (string)result["devices"][0]["monitoring"]);
            Assert.IsTrue(((JArray)result["devices"]).All(d => MultiRoomAnalysisDevice.Parse(d, true, true).Classification == MultiRoomDeviceClassification.Excluded));
        }

        [Test] public void EmptyOrFailedAssessmentCannotBecomeSuccessfulScreening()
        {
            var envelope = Fixture(); var space = envelope["body"]["spaces"][0];
            space["cohort_assessment_valid"] = false; space["resolved"] = true;
            space["tbd_count"] = 0; space["unresolved_device_count"] = 0;
            Assert.Throws<ArgumentException>(() => Parse(envelope));
        }

        [Test] public void NewDeviceExcludedWithoutIncreasingEligibleUnresolvedCount()
        {
            var envelope = Fixture(); var space = envelope["body"]["spaces"][0];
            var added = new JObject { ["device_id"] = "02:00:00:00:00:07", ["monitoring"] = JValue.CreateNull(),
                ["assessed"] = false, ["data_quality"] = "unassessed", ["eligible_candidate"] = false, ["exclusion_reason"] = "absent_from_phase1" };
            ((JArray)space["devices"]).Add(added); space["device_count"] = 7; space["excluded_device_count"] = 3;
            space["skipped_device_count"] = 1; space["unassessed_device_count"] = 1;
            var parsed = Parse(envelope)["spaces"][0];
            Assert.AreEqual(1, (int)parsed["unresolved_device_count"]);
            Assert.AreEqual(MultiRoomDeviceClassification.Excluded, MultiRoomAnalysisDevice.Parse(parsed["devices"][6], true, true).Classification);
        }

        [TestCase("queued")] [TestCase("running")] [TestCase("failed")]
        public void PendingAndFailureShapesRemainStrictlyReadable(string state)
        {
            var envelope = Fixture(); var body = envelope["body"];
            body["state"] = state; body["spaces"] = new JArray();
            if (state == "failed") body["failure_code"] = "CHECKPOINT_BASELINE_UNAVAILABLE";
            Assert.AreEqual(state, (string)Parse(envelope)["state"]);
        }

        [Test] public void FallbackScopePreservesEarlierCandidateIdentity()
        {
            var envelope = Fixture(); var space = envelope["body"]["spaces"][0];
            space["predecessor_checkpoint_id"] = "cp_four"; space["predecessor_analysis_id"] = "an_four";
            space["predecessor_candidate_state_sha256"] = new string('c', 64);
            space["fallback_reason"] = "intermediate_checkpoint_deferred";
            space["dependency_candidates"] = new JArray(new JObject { ["checkpoint_id"] = "cp_five", ["analysis_id"] = JValue.CreateNull(), ["reason"] = "checkpoint_deferred" });
            Assert.AreEqual("cp_four", (string)Parse(envelope)["spaces"][0]["predecessor_checkpoint_id"]);
        }

        [TestCase("cohort_checkpoint_id")] [TestCase("cohort_analysis_id")] [TestCase("candidate_state_sha256")]
        [TestCase("cohort_assessment_valid")] [TestCase("cohort_device_count")] [TestCase("excluded_device_count")]
        [TestCase("predecessor_checkpoint_id")] [TestCase("predecessor_candidate_state_sha256")]
        [TestCase("fallback_reason")] [TestCase("failure_code")] [TestCase("dependency_candidates")]
        public void NewPolicyRequiresCompleteScopeProvenance(string field)
        { var envelope = Fixture(); ((JObject)envelope["body"]["spaces"][0]).Remove(field); Assert.Throws<ArgumentException>(() => Parse(envelope)); }

        [TestCase("body")] [TestCase("space")] [TestCase("device")]
        public void UnknownFieldsStayRejected(string location)
        {
            var envelope = Fixture(); var body = envelope["body"];
            var value = location == "body" ? body : location == "space" ? body["spaces"][0] : body["spaces"][0]["devices"][0];
            value["unrecognized_cohort_flag"] = true; Assert.Throws<ArgumentException>(() => Parse(envelope));
        }

        [TestCase("cohort_device_count", "\"4\"")] [TestCase("excluded_device_count", "-1")]
        [TestCase("cohort_assessment_valid", "1")] [TestCase("candidate_state_sha256", "\"bad\"")]
        [TestCase("fallback_reason", "\"use_other_room\"")] [TestCase("failure_code", "\"unknown_failure\"")]
        [TestCase("dependency_candidates", "null")]
        public void MalformedScopeMetadataFailsClosed(string field, string json)
        { var envelope = Fixture(); envelope["body"]["spaces"][0][field] = JToken.Parse(json); Assert.Throws<ArgumentException>(() => Parse(envelope)); }

        [TestCase("eligible_candidate", "\"true\"")] [TestCase("exclusion_reason", "\"later_error\"")]
        public void MalformedDeviceEligibilityFailsClosed(string field, string json)
        { var envelope = Fixture(); envelope["body"]["spaces"][0]["devices"][1][field] = JToken.Parse(json); Assert.Throws<ArgumentException>(() => Parse(envelope)); }

        [Test] public void NewPolicyCannotBeReadAsHistoricalSelection()
        {
            var envelope = Fixture(); var body = envelope["body"];
            body["incremental_selection_policy"] = MultiRoomProtocolV2Validation.HistoricalIncrementalSelectionPolicy;
            body["spaces"][0]["incremental_selection_policy"] = MultiRoomProtocolV2Validation.HistoricalIncrementalSelectionPolicy;
            Assert.Throws<ArgumentException>(() => Parse(envelope));
        }

        [Test] public void V1AndV2SessionIdentitiesNeverSilentlyDowngrade()
        {
            var body = Parse(Fixture());
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Validation.RequireIncrementalSelectionPolicy(body,
                MultiRoomProtocolV2Validation.HistoricalIncrementalSelectionPolicy));
        }

        [Test] public void CohortRequestRequiresStatisticalAnalysisPolicyTwo()
        {
            var body = new JObject { ["schema_version"] = 2, ["session_id"] = "session", ["analysis_id"] = "analysis",
                ["checkpoint_id"] = "checkpoint", ["analysis_version"] = 1,
                ["incremental_selection_policy"] = MultiRoomProtocolV2Validation.IncrementalSelectionPolicy };
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Requests.FromBody("multiroom.session.analyze", body, null, "request", 1000));
        }

        [Test] public void IncompatibleMetricIdentityStillFailsClosed()
        { var envelope = Fixture(); envelope["body"]["network_metric"] = "packet_count"; Assert.Throws<ArgumentException>(() => Parse(envelope)); }

        [Test] public void EligibleTbdCannotDisappearFromTheRetirementCount()
        {
            var envelope = Fixture(); var space = envelope["body"]["spaces"][0];
            space["tbd_count"] = 0; space["unresolved_device_count"] = 0; space["resolved"] = true;
            Assert.Throws<ArgumentException>(() => Parse(envelope));
        }

        [Test] public void PendingBodyRequiresFailureDiscriminator()
        {
            var envelope = Fixture(); var body = (JObject)envelope["body"];
            body["state"] = "queued"; body["spaces"] = new JArray(); body.Remove("failure_code");
            Assert.Throws<ArgumentException>(() => Parse(envelope));
        }
    }
}
