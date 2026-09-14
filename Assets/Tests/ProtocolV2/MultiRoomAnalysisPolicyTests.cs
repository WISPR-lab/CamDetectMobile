using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using CamDetect.MultiRoom.ProtocolV2;

namespace CamDetect.MultiRoom.ProtocolV2.Tests
{
    public sealed class MultiRoomAnalysisPolicyTests
    {
        private static JObject Body(int version = 2) => new JObject {
            ["schema_version"]=2, ["session_id"]="session", ["analysis_id"]="analysis", ["checkpoint_id"]="cp_0001",
            ["analysis_version"]=version, ["analysis_profile"]="adaptive_round_phase_v1", ["state"]="completed",
            ["round_id"]="round_1", ["phase_index"]=1, ["sample_end_index"]=419,
            ["implemented_classifiers"]=new JArray("ClfSpike"), ["placeholder_classifiers"]=new JArray("ClfSeq"),
            ["spaces"]=new JArray(new JObject { ["session_id"]="session", ["space_id"]="a", ["round_id"]="round_1",
                ["phase_index"]=1, ["checkpoint_id"]="cp_0001", ["sample_end_index"]=419, ["analysis_version"]=version,
                ["data_quality"]="invalid_statistics", ["resolved"]=false, ["tbd_count"]=0, ["devices"]=new JArray(),
                ["device_count"]=130, ["devices_truncated"]=true, ["rejection_reasons"]=new JArray("required_statistics_invalid") }),
            ["diagnostics"]=new JObject { ["capture_frames"]=500, ["eligible_data_frames"]=400,
                ["parsed_device_series"]=130, ["rejection_reasons"]=new JArray("required_statistics_invalid") }
        };
        private static ProtocolResponse Parse(JObject body) => MultiRoomProtocolV2Responses.Parse(new JObject {
            ["id"]="request", ["op"]="multiroom.session.results", ["ok"]=true, ["status"]=200,
            ["error"]=JValue.CreateNull(), ["body"]=body }.ToString(Formatting.None), "multiroom.session.results", "request");
        [Test] public void PolicyTwoInvalidStatisticsCannotResolveDespiteZeroLegacyTbd()
        { var b=Body(); Assert.IsTrue(Parse(b).Ok); b["spaces"][0]["resolved"]=true; Assert.Throws<ArgumentException>(()=>Parse(b)); }
        [TestCase("implemented_classifiers")]
        [TestCase("placeholder_classifiers")]
        public void PolicyTwoRequiresExplicitClassifierDisclosure(string missing)
        { var b=Body(); b.Remove(missing); Assert.Throws<ArgumentException>(()=>Parse(b)); }
        [Test] public void PlaceholderCannotBeAdvertisedAsImplemented()
        { var b=Body(); ((JArray)b["implemented_classifiers"]).Add("ClfSeq"); Assert.Throws<ArgumentException>(()=>Parse(b)); }
        [Test] public void HistoricalResponseDoesNotRequireNewFields()
        { var b=Body(1); b.Remove("implemented_classifiers");b.Remove("placeholder_classifiers"); b["spaces"][0]["data_quality"]="valid"; Assert.IsTrue(Parse(b).Ok); }
        [Test]
        public void WaitingPolicyIsIndependentOfStatisticalPolicyAndStrictlyVersioned()
        {
            var b = Body(); b["waiting_policy_version"] = 2; b["waiting_policy_sha256"] = new string('a', 64);
            b["spaces"][0]["waiting_policy_version"] = 2; b["spaces"][0]["waiting_policy_sha256"] = new string('a', 64);
            Assert.IsTrue(Parse(b).Ok);
            Assert.AreEqual(2, (int)Parse(b).Body["analysis_version"]);
            b["waiting_policy_version"] = 1;
            Assert.Throws<ArgumentException>(() => Parse(b));
            b["waiting_policy_version"] = 3;
            Assert.Throws<ArgumentException>(() => Parse(b));
        }
        [TestCase(1)] [TestCase(2)]
        public void HistoricalRequestsRemainSerializableWithoutUpgradingIds(int version)
        {
            var b=new JObject { ["schema_version"]=2,["session_id"]="session",["analysis_id"]="an_cp_0001_v"+version,["checkpoint_id"]="cp_0001",["analysis_version"]=version };
            var request=MultiRoomProtocolV2Requests.FromBody("multiroom.session.analyze",b,null,"request",1000);
            Assert.IsTrue(JToken.DeepEquals(b,JObject.Parse(request.Json)["body"]));
        }
    }
}
