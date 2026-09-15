using System;
using System.IO;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoom.ProtocolV2.Tests
{
    public sealed class MultiRoomIncrementalPolicyTests
    {
        private static JObject Fixture()
        {
            var response = JObject.Parse(File.ReadAllText(Path.Combine(Application.dataPath,
                "Tests/Fixtures/MultiRoomProtocolV2/completed_byte_analysis_response.json")));
            var body = response["body"]; body["incremental_selection_policy"] = MultiRoomProtocolV2Validation.HistoricalIncrementalSelectionPolicy;
            foreach (var space in (JArray)body["spaces"])
            {
                space["incremental_selection_policy"] = body["incremental_selection_policy"];
                space["predecessor_analysis_id"] = JValue.CreateNull();
                space["analyzed_device_count"] = 6; space["carried_device_count"] = 0; space["skipped_device_count"] = 0;
                space["unassessed_device_count"] = 0; space["unresolved_device_count"] = 3;
                foreach (var device in (JArray)space["devices"]) device["assessed"] = true;
            }
            return response;
        }
        private static JObject Parse(JObject response) => MultiRoomProtocolV2Responses.Parse(response.ToString(),
            "multiroom.session.results", (string)response["id"]).Body;

        [Test] public void InitialPolicyEvidenceRetainsCountsAndByteDiagnostics()
        {
            var response = Fixture(); var parsed = Parse(response);
            Assert.AreEqual(3, (int)parsed["spaces"][0]["unresolved_device_count"]);
            Assert.AreEqual(1, (int)parsed["spaces"][0]["tbd_count"]);
            Assert.IsNull((string)parsed["spaces"][0]["predecessor_analysis_id"]);
            Assert.IsTrue(JToken.DeepEquals(response["body"]["diagnostics"], parsed["diagnostics"]));
        }
        [Test] public void NewlyObservedUnassessedIsNeitherTbdNorAConclusiveNegative()
        {
            var response = Fixture(); var space = response["body"]["spaces"][0];
            space["predecessor_analysis_id"] = "an_cp_0000_v2"; space["data_quality"] = "unassessed_devices";
            space["analyzed_device_count"] = 5; space["skipped_device_count"] = 1;
            space["unassessed_device_count"] = 1; space["unresolved_device_count"] = 4;
            var device = space["devices"][2]; device["assessed"] = false; device["monitoring"] = JValue.CreateNull();
            device["clfspike_monitoring"] = JValue.CreateNull(); device["data_quality"] = "unassessed";
            var parsed = Parse(response);
            Assert.AreEqual(MultiRoomDeviceClassification.Unassessed, MultiRoomAnalysisDevice.Parse(parsed["spaces"][0]["devices"][2]).Classification);
            Assert.AreEqual(1, (int)parsed["spaces"][0]["tbd_count"]); Assert.IsFalse((bool)parsed["spaces"][0]["resolved"]);
        }
        [TestCase("analyzed_device_count")] [TestCase("carried_device_count")] [TestCase("skipped_device_count")]
        [TestCase("unassessed_device_count")] [TestCase("unresolved_device_count")] [TestCase("predecessor_analysis_id")]
        public void PolicyScopeRequiresCompleteAccounting(string field)
        { var response = Fixture(); ((JObject)response["body"]["spaces"][0]).Remove(field); Assert.Throws<ArgumentException>(() => Parse(response)); }
        [TestCase("-1")] [TestCase("1.2")] [TestCase("\"1\"")] [TestCase("null")] [TestCase("2147483648")]
        public void InvalidCountsFailClosed(string json)
        { var response = Fixture(); response["body"]["spaces"][0]["unresolved_device_count"] = JToken.Parse(json); Assert.Catch(() => Parse(response)); }
        [TestCase("body")] [TestCase("space")]
        public void WrongSelectionIdentityFailsClosed(string location)
        { var response = Fixture(); (location == "body" ? response["body"] : response["body"]["spaces"][0])["incremental_selection_policy"] = "all_devices"; Assert.Throws<ArgumentException>(() => Parse(response)); }
        [Test] public void CountsCannotHideUnresolvedEvidenceBehindZeroTbd()
        {
            var response = Fixture(); var space = response["body"]["spaces"][0];
            space["data_quality"] = "valid"; space["tbd_count"] = 0; space["resolved"] = true;
            Assert.Throws<ArgumentException>(() => Parse(response));
        }
        [Test] public void WorkCountsMustCoverExactlyTheStoredDevices()
        { var response = Fixture(); response["body"]["spaces"][0]["carried_device_count"] = 1; Assert.Throws<ArgumentException>(() => Parse(response)); }
        [Test] public void AssessmentMetadataRequiresExplicitPolicy()
        { var response = Fixture(); ((JObject)response["body"]).Remove("incremental_selection_policy"); Assert.Throws<ArgumentException>(() => Parse(response)); }
        [Test] public void PolicyDevicesRequireAssessmentFlag()
        { var response = Fixture(); ((JObject)response["body"]["spaces"][0]["devices"][0]).Remove("assessed"); Assert.Throws<ArgumentException>(() => Parse(response)); }
        [Test] public void NullClassificationCannotStandInForAssessment()
        { var response = Fixture(); response["body"]["spaces"][0]["devices"][0]["monitoring"] = JValue.CreateNull(); Assert.Throws<ArgumentException>(() => Parse(response)); }
        [Test] public void UnknownSelectionFieldsRemainRejected()
        { var response = Fixture(); response["body"]["spaces"][0]["selection_guess"] = 1; Assert.Throws<ArgumentException>(() => Parse(response)); }
        [Test] public void SessionPolicyMustMatchEvenForQueuedResponses()
        {
            var response = Fixture(); response["body"]["state"] = "queued"; response["body"]["spaces"] = new JArray();
            var body = Parse(response);
            Assert.DoesNotThrow(() => MultiRoomProtocolV2Validation.RequireIncrementalSelectionPolicy(body, MultiRoomProtocolV2Validation.HistoricalIncrementalSelectionPolicy));
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Validation.RequireIncrementalSelectionPolicy(body, null));
        }
        [Test] public void RequestsPreservePolicyAndRejectUnknownSelection()
        {
            var body = new JObject { ["schema_version"] = 2, ["session_id"] = "session", ["analysis_id"] = "an_cp_1",
                ["checkpoint_id"] = "cp_1", ["analysis_version"] = 2, ["network_metric"] = MultiRoomProtocolV2Validation.ByteVolumeMetric,
                ["incremental_selection_policy"] = MultiRoomProtocolV2Validation.HistoricalIncrementalSelectionPolicy };
            var request = MultiRoomProtocolV2Requests.FromBody("multiroom.session.analyze", body, null, "request", 1000);
            Assert.AreEqual(MultiRoomProtocolV2Validation.HistoricalIncrementalSelectionPolicy, (string)JObject.Parse(request.Json)["body"]["incremental_selection_policy"]);
            body["incremental_selection_policy"] = "all_devices";
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Requests.FromBody("multiroom.session.analyze", body, null, "request", 1000));
        }
    }
}
