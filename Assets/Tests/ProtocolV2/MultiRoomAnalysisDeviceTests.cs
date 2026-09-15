using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace CamDetect.MultiRoom.ProtocolV2.Tests
{
    public sealed class MultiRoomAnalysisDeviceTests
    {
        private static JObject Device(string json) => new JObject { ["device_id"] = "device_pseudonym", ["monitoring"] = JToken.Parse(json) };
        [TestCase("true", MultiRoomDeviceClassification.Monitoring)]
        [TestCase("false", MultiRoomDeviceClassification.NotMonitoring)]
        [TestCase("\"TBD\"", MultiRoomDeviceClassification.Tbd)]
        public void OnlyCanonicalAggregateStatusesAreClassifications(string json, MultiRoomDeviceClassification expected)
        { Assert.AreEqual(expected, MultiRoomAnalysisDevice.Parse(Device(json)).Classification); }

        [TestCase("null")] [TestCase("0")] [TestCase("\"false\"")]
        [TestCase("\"Monitoring\"")] [TestCase("\"unknown\"")] [TestCase("\"tbd\"")]
        public void UnknownOrMalformedStatusIsNeverInventedAsTbd(string json)
        { Assert.Throws<ArgumentException>(() => MultiRoomAnalysisDevice.Parse(Device(json))); }

        [Test] public void InvalidNegativeEvidenceDoesNotBecomeTbdOrConclusive()
        {
            var source = Device("false"); source["data_quality"] = "invalid_statistics";
            source["clfspike_monitoring"] = "Not Monitoring";
            var parsed = MultiRoomAnalysisDevice.Parse(source);
            Assert.AreEqual(MultiRoomDeviceClassification.NotMonitoring, parsed.Classification);
            Assert.IsFalse(parsed.HasValidEvidence);
        }
        [Test] public void ClassifierEvidenceDoesNotOverrideAggregateDecision()
        { var source = Device("\"TBD\""); source["clfspike_monitoring"] = "Monitoring"; Assert.AreEqual(MultiRoomDeviceClassification.Tbd, MultiRoomAnalysisDevice.Parse(source).Classification); }
        [Test] public void UnknownDetailFieldRemainsRejected()
        { var source = Device("true"); source["future_field"] = true; Assert.Throws<ArgumentException>(() => MultiRoomAnalysisDevice.Parse(source)); }
    }
}
