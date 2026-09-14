using System;
using System.IO;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoom.ProtocolV2Tests
{
    public sealed class ByteCheckpointProtocolTests
    {
        private static JObject Lag()
        {
            return new JObject { ["id"] = "cp_request", ["op"] = "multiroom.session.checkpoint", ["ok"] = false, ["status"] = 409,
                ["error"] = "CHECKPOINT_NOT_READY", ["body"] = new JObject { ["code"] = "CHECKPOINT_NOT_READY", ["retryable"] = true,
                    ["retry_after_ms"] = 1000, ["requested_end_exclusive_unix_ms"] = ByteCheckpointWireFixture.T0 + 480000,
                    ["latest_timestamped_frame_unix_ms"] = ByteCheckpointWireFixture.T0 + 479900,
                    ["latest_eligible_data_unix_ms"] = ByteCheckpointWireFixture.T0 + 479800,
                    ["snapshot_unix_ms"] = ByteCheckpointWireFixture.T0 + 480100, ["complete_prefix_bytes"] = 8192, ["coverage_deficit_ms"] = 100 } };
        }
        [Test] public void NarrowSnapshotLagParserAcceptsOnlyCorrelatedStructuredEvidence()
        {
            var error = Lag();
            Assert.IsTrue(MultiRoomProtocolV2Responses.TryParseCheckpointNotReady(error.ToString(), "multiroom.session.checkpoint", "cp_request", out var diagnostics));
            Assert.AreEqual(100, (int)diagnostics["coverage_deficit_ms"]);
            Assert.IsFalse(MultiRoomProtocolV2Responses.TryParseCheckpointNotReady(error.ToString(), "multiroom.session.checkpoint", "other", out _));
            Assert.IsFalse(MultiRoomProtocolV2Responses.TryParseCheckpointNotReady(error.ToString(), "multiroom.session.upload_action", "cp_request", out _));
        }
        [TestCase("generic")][TestCase("false")][TestCase("missing")][TestCase("future")][TestCase("unbounded")][TestCase("extra")][TestCase("status")]
        public void OtherFailuresNeverBecomeSnapshotLag(string mutation)
        {
            var e = Lag(); var b = (JObject)e["body"];
            switch (mutation)
            {
                case "generic": e["error"] = "Capture failed"; break;
                case "false": b["retryable"] = false; break;
                case "missing": b.Remove("snapshot_unix_ms"); break;
                case "future": b["latest_timestamped_frame_unix_ms"] = b["requested_end_exclusive_unix_ms"].DeepClone(); break;
                case "unbounded": b["retry_after_ms"] = 999999; break;
                case "extra": b["raw_uid"] = "prohibited"; break;
                case "status": e["status"] = 400; break;
            }
            Assert.IsFalse(MultiRoomProtocolV2Responses.TryParseCheckpointNotReady(e.ToString(), "multiroom.session.checkpoint", "cp_request", out _));
        }
        [Test] public void ByteRequestIdentityIsExplicitAndHistoricalRequestRemainsUnchanged()
        {
            var wire = ByteCheckpointWireFixture.Build();
            var create = JObject.Parse((string)wire[0]["json"]);
            Assert.AreEqual(MultiRoomProtocolV2Validation.ByteVolumeMetric, (string)create["body"]["network_metric"]);
            var legacy = (JObject)create["body"].DeepClone(); legacy.Remove("network_metric");
            var first = MultiRoomProtocolV2Requests.FromBody("multiroom.session.create", legacy, null, "legacy", 0);
            var replay = MultiRoomProtocolV2Requests.FromBody("multiroom.session.create", (JObject)JObject.Parse(first.Json)["body"], null, "legacy", 0);
            Assert.AreEqual(first.Json, replay.Json);
            Assert.IsNull(JObject.Parse(replay.Json)["body"]["network_metric"]);
            legacy["network_metric"] = "packet_count";
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Requests.FromBody("multiroom.session.create", legacy, null, "bad", 0));
        }
        [Test] public void ByteSessionCannotAcceptAnUnversionedCountReceipt()
        {
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Validation.RequireNetworkMetric(new JObject(), MultiRoomProtocolV2Validation.ByteVolumeMetric));
            Assert.DoesNotThrow(() => MultiRoomProtocolV2Validation.RequireNetworkMetric(new JObject(), null));
        }
        [Test] public void CrossLanguageFixtureUsesTheActualMobileSerializers()
        {
            var fixture = Path.Combine(Application.dataPath, "Tests/Fixtures/ByteCheckpoint/mobile-wire-inputs.json");
            Assert.IsTrue(File.Exists(fixture), "Export the actual protocol fixture before integration validation");
            Assert.IsTrue(JToken.DeepEquals(JArray.Parse(File.ReadAllText(fixture)), ByteCheckpointWireFixture.Build()));
        }
        [Test] public void RealServerMaterializationResponsesPassTheStrictMobileParser()
        {
            string path = Path.Combine(Application.dataPath, "Tests/Fixtures/ByteCheckpoint/server-responses.json");
            Assert.IsTrue(File.Exists(path), "Run the actual serialized request / packet fixture materialization first");
            var responses = JArray.Parse(File.ReadAllText(path));
            int lag = 0, stored = 0;
            foreach (JObject envelope in responses)
            {
                string op = (string)envelope["op"], id = (string)envelope["id"];
                if (!(bool)envelope["ok"])
                {
                    Assert.IsTrue(MultiRoomProtocolV2Responses.TryParseCheckpointNotReady(envelope.ToString(), op, id, out _)); lag++;
                }
                else
                {
                    var response = MultiRoomProtocolV2Responses.Parse(envelope.ToString(), op, id);
                    if (op == "multiroom.session.checkpoint")
                    {
                        MultiRoomProtocolV2Validation.RequireNetworkMetric(response.Body, MultiRoomProtocolV2Validation.ByteVolumeMetric);
                        stored++;
                    }
                }
            }
            Assert.GreaterOrEqual(lag, 1); Assert.GreaterOrEqual(stored, 3);
        }
    }
}
