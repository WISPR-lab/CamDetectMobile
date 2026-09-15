using System;
using System.IO;
using System.Linq;
using System.Text;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoom.ProtocolV2Tests
{
    public sealed class MultiRoomProtocolV2Tests
    {
        private static string FixturePath => Path.Combine(Application.dataPath, "Tests/Fixtures/MultiRoomProtocolV2");
        private static JObject Fixture(string name) => MultiRoomProtocolV2Validation.ParseObject(File.ReadAllText(Path.Combine(FixturePath, name)));
        private static JObject Body(string name) => (JObject)Fixture(name)["body"];
        private static CreateManifest Manifest() => Body("create_request.json").ToObject<CreateManifest>();
        private static float[][] Samples() => new[] { new[] { 0f, 0f }, new[] { 1f, 0f }, new[] { 1f, 0f }, new[] { 0f, 0f }, new[] { 0f, 1f }, new[] { 0f, 0f } };

        private static CreateManifest WaitingPolicyManifest(bool legacy = false)
        {
            var manifest = Manifest();
            manifest.schedule = new Schedule { round_count = 2, repetitions_per_target = 4 };
            manifest.study = new JObject { ["profile"] = "adaptive_round_phase_v1", ["initial_interval_seconds"] = 30,
                ["actions_per_phase"] = 4, ["max_interval_seconds"] = 300, ["cooldown_seconds"] = 300,
                ["end_padding_seconds"] = 10, ["post_action_delay_seconds"] = 10,
                ["rounds"] = new JArray(new JObject { ["round_id"] = "round_01", ["target_space_ids"] = new JArray("space_01") },
                    new JObject { ["round_id"] = "round_02", ["target_space_ids"] = new JArray("space_02") }) };
            var rounds = (JArray)manifest.study["rounds"];
            if (legacy)
                foreach (var round in rounds)
                {
                    round["waiting_space_id"] = "space_03";
                    round["return_routes"] = new JObject { [(string)round["target_space_ids"][0]] = new JArray("space_03", (string)round["target_space_ids"][0]) };
                }
            else
            {
                manifest.study["waiting_policy_version"] = 2;
                manifest.study["connections"] = new JArray(new JObject { ["from_space_id"] = "space_01", ["to_space_id"] = "space_02",
                    ["door_or_open_boundary"] = true, ["required_pass_through"] = false, ["visible_from_each_other"] = true });
                rounds[0]["safe_space_ids"] = new JArray("space_02", "space_03");
                rounds[1]["safe_space_ids"] = new JArray("space_01", "space_03");
            }
            return manifest;
        }

        [Test]
        public void WaitingPolicyTwoSerializesRealCreateRequestWithoutAssignedWaitingNode()
        {
            var manifest = WaitingPolicyManifest();
            string hashBefore = MultiRoomProtocolV2Validation.ChannelMapHash(JArray.FromObject(manifest.channel_map));
            var request = MultiRoomProtocolV2Requests.Create(manifest, null, "synthetic_waiting_policy_create", 0);
            var body = JObject.Parse(request.Json)["body"];
            Assert.AreEqual(2, (int)body["study"]["waiting_policy_version"]);
            Assert.IsNull(body["study"]["rounds"][0]["waiting_space_id"]);
            Assert.IsNull(body["study"]["rounds"][0]["return_routes"]);
            Assert.AreEqual(hashBefore, MultiRoomProtocolV2Validation.ChannelMapHash((JArray)body["channel_map"]));
            string evidence = Path.Combine(Application.dataPath, "../Logs/WaitingPolicyReview");
            Directory.CreateDirectory(evidence);
            File.WriteAllText(Path.Combine(evidence, "client-create-request.json"), request.Json);
        }

        [Test]
        public void LegacyWaitingContractRemainsByteIdenticalOnReplay()
        {
            var manifest = WaitingPolicyManifest(true);
            var request = MultiRoomProtocolV2Requests.Create(manifest, null, "historical", 0);
            var body = (JObject)JObject.Parse(request.Json)["body"];
            var replay = MultiRoomProtocolV2Requests.FromBody("multiroom.session.create", body, null, "historical", 0);
            Assert.AreEqual(request.Json, replay.Json);
            Assert.IsNull(body["study"]["waiting_policy_version"]);
            Assert.AreEqual("space_03", (string)body["study"]["rounds"][0]["waiting_space_id"]);
        }

        [TestCase("waiting_space_id")]
        [TestCase("return_routes")]
        [TestCase("arbitrary_field")]
        public void NewPolicyDoesNotAcceptHistoricalOrUnknownRoundFields(string field)
        {
            var manifest = WaitingPolicyManifest(); manifest.study["rounds"][0][field] = "space_03";
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Requests.Create(manifest, null, "create", 0));
        }

        [TestCase("missing_version")]
        [TestCase("version_one")]
        [TestCase("future_version")]
        [TestCase("missing_connections")]
        [TestCase("all_targets_safe")]
        [TestCase("missing_safe_node")]
        [TestCase("visibility_only")]
        [TestCase("duplicate_edge")]
        [TestCase("unknown_endpoint")]
        [TestCase("non_boolean_relation")]
        public void NewPolicyRejectsUnnegotiatedVersionsAndInvalidRoundTopology(string change)
        {
            var manifest = WaitingPolicyManifest(); var study = manifest.study;
            switch (change)
            {
                case "missing_version": study.Remove("waiting_policy_version"); break;
                case "version_one": study["waiting_policy_version"] = 1; break;
                case "future_version": study["waiting_policy_version"] = 3; break;
                case "missing_connections": study.Remove("connections"); break;
                case "all_targets_safe": ((JArray)study["rounds"][0]["safe_space_ids"]).Add("space_01"); break;
                case "missing_safe_node": ((JArray)study["rounds"][0]["safe_space_ids"]).RemoveAt(1); break;
                case "visibility_only": study["connections"][0]["door_or_open_boundary"] = false; break;
                case "duplicate_edge": ((JArray)study["connections"]).Add(study["connections"][0].DeepClone()); break;
                case "unknown_endpoint": study["connections"][0]["to_space_id"] = "unknown"; break;
                case "non_boolean_relation": study["connections"][0]["door_or_open_boundary"] = "true"; break;
            }
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Requests.Create(manifest, null, "create", 0));
        }

        [Test] public void CapabilityAdvertisementAcceptsV2()
        { var caps = MultiRoomProtocolV2Capabilities.ParseServerInfo(Fixture("server_info.json").ToString()); Assert.IsTrue(caps.Supported); Assert.AreEqual(20, caps.MaxSpaces); }
        [Test] public void CheckpointRequestIsAdditiveVersionedAndHasNoBinary()
        {
            var cp = new CheckpointDescription { session_id = "mr2_fixture", checkpoint_id = "cp_0001", checkpoint_type = "phase_end", sample_end_index = 119,
                checkpoint_unix_ms = 120000, round_index = 1, repetition_index = 1, action_index = 4,
                channel_map_hash = MultiRoomProtocolV2Validation.ChannelMapHash(JArray.FromObject(Manifest().channel_map)),
                clock_sync = new CheckpointClockSync { client_send_unix_ms = 5000, client_receive_unix_ms = 5020, round_trip_ms = 20, server_unix_ms = 5010, client_sample_zero_elapsed_ms = 5020 } };
            var packet = MultiRoomProtocolV2Requests.Checkpoint(cp, "test-token", "checkpoint-request", 120000);
            Assert.AreEqual("multiroom.session.checkpoint", packet.Operation); Assert.AreEqual(0, packet.ByteCount);
            var envelope = JObject.Parse(packet.Json); Assert.AreEqual(119, (int)envelope["body"]["sample_end_index"]);
            Assert.AreEqual("test-token", (string)envelope["token"]); Assert.IsNull(envelope["body"]["token"]);
        }
        [Test] public void CheckpointStatusExtensionPreservesOldStatusAndEnforcesBound()
        {
            var envelope = Fixture("status_response.json"); var body = (JObject)envelope["body"];
            body["checkpoints"] = new JArray(new JObject { ["checkpoint_id"] = "cp_0001", ["checkpoint_type"] = "phase_end", ["sample_end_index"] = 5, ["target_count"] = 2 });
            body["checkpoint_count"] = 1; body["checkpoints_truncated"] = false;
            var response = MultiRoomProtocolV2Responses.Parse(envelope.ToString(), "multiroom.session.status"); Assert.AreEqual(1, ((JArray)response.Body["checkpoints"]).Count);
            for (int i = 0; i < 100; i++) ((JArray)body["checkpoints"]).Add(body["checkpoints"][0].DeepClone());
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Responses.Parse(envelope.ToString(), "multiroom.session.status"));
        }
        [Test] public void MissingOptionalCapabilitiesCannotFallBackToScalar()
        {
            var info = Fixture("server_info.json"); ((JObject)info["body"]).Remove("multiroom_protocol_versions");
            var caps = MultiRoomProtocolV2Capabilities.ParseServerInfo(info.ToString()); Assert.IsFalse(caps.Supported);
            Assert.Throws<ArgumentException>(() => caps.RequireV2());
        }
        [TestCase("multiroom_action_dtype", "float64_le")][TestCase("multiroom_action_layout", "channel_major")]
        public void WrongEncodingIsUnsupported(string key, string value)
        { var info = Fixture("server_info.json"); info["body"][key] = value; Assert.IsFalse(MultiRoomProtocolV2Capabilities.ParseServerInfo(info.ToString()).Supported); }
        [Test] public void MissingOperationCapabilityIsUnsupported()
        { var info = Fixture("server_info.json"); ((JArray)info["body"]["capabilities"]).RemoveAt(0); Assert.IsFalse(MultiRoomProtocolV2Capabilities.ParseServerInfo(info.ToString()).Supported); }
        [Test] public void CreateEmitsVersionTwoStableIdsSeparateNamesAndTopLevelToken()
        {
            var manifest = Manifest(); var request = MultiRoomProtocolV2Requests.Create(manifest, "fixture_token", "create", 0);
            var json = JObject.Parse(request.Json); Assert.AreEqual(2, (int)json["body"]["schema_version"]);
            Assert.AreEqual("space_01", (string)json["body"]["spaces"][0]["space_id"]);
            Assert.AreEqual("space1", (string)json["body"]["spaces"][0]["display_name"]);
            Assert.AreEqual("fixture_token", (string)json["token"]); Assert.IsNull(json["body"]["token"]);
            manifest.spaces[0].display_name = "renamed";
            Assert.AreEqual("space1", (string)JObject.Parse(request.Json)["body"]["spaces"][0]["display_name"]);
        }
        [Test] public void TransitChannelIsRejected()
        { var manifest = Manifest(); manifest.channel_map[0].space_id = "space_03"; Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Requests.Create(manifest, null, "create", 0)); }
        [Test] public void ChannelIndexesMustBeContiguous()
        { var manifest = Manifest(); manifest.channel_map[1].channel_index = 2; Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Requests.Create(manifest, null, "create", 0)); }
        [Test] public void DuplicateStableIdsAreRejected()
        { var manifest = Manifest(); manifest.spaces[1].space_id = "space_01"; Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Requests.Create(manifest, null, "create", 0)); }
        [Test] public void MatrixEncodingMatchesSharedPythonGoldenBytesAndHash()
        {
            byte[] bytes = MultiRoomActionMatrixCodec.EncodeFloat32LittleEndian(Samples(), 2);
            CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(FixturePath, "action.f32")), bytes);
            Assert.AreEqual((string)Body("upload_response.json")["binary_sha256"], MultiRoomActionMatrixCodec.Sha256(bytes));
            CollectionAssert.AreEqual(new byte[] { 0, 0, 128, 63 }, bytes.Skip(8).Take(4));
            var decoded = MultiRoomActionMatrixCodec.DecodeFloat32LittleEndian(bytes, 6, 2);
            for (int i = 0; i < 6; i++) CollectionAssert.AreEqual(Samples()[i], decoded[i]);
        }
        [Test] public void MatrixEncodingOwnsItsMemory()
        { var samples = Samples(); byte[] first = MultiRoomActionMatrixCodec.EncodeFloat32LittleEndian(samples, 2); samples[1][0] = 0; Assert.AreEqual(1f, MultiRoomActionMatrixCodec.DecodeFloat32LittleEndian(first, 6, 2)[1][0]); }
        [Test] public void CodecRejectsInconsistentRowLength()
        { Assert.Throws<ArgumentException>(() => MultiRoomActionMatrixCodec.EncodeFloat32LittleEndian(new[] { new[] { 0f } }, 2)); }
        [TestCase(float.NaN)][TestCase(float.PositiveInfinity)][TestCase(float.NegativeInfinity)][TestCase(0.5f)][TestCase(-1f)]
        public void CodecRejectsNonbinaryOrNonfiniteValues(float value)
        { Assert.Throws<ArgumentException>(() => MultiRoomActionMatrixCodec.EncodeFloat32LittleEndian(new[] { new[] { value, 0f } }, 2)); }
        [Test] public void CodecRejectsSimultaneousChannels()
        { Assert.Throws<ArgumentException>(() => MultiRoomActionMatrixCodec.EncodeFloat32LittleEndian(new[] { new[] { 1f, 1f } }, 2)); }
        [Test] public void UploadBuilderDerivesShapeByteCountAndMapHash()
        {
            var description = Body("upload_request.json").ToObject<UploadDescription>();
            var request = MultiRoomProtocolV2Requests.UploadAction(description, Samples(), Manifest(), null, "upload", 0);
            var body = JObject.Parse(request.Json)["body"];
            Assert.AreEqual(6, (int)body["sample_count"]); Assert.AreEqual(2, (int)body["channel_count"]);
            Assert.AreEqual(48, request.ByteCount); Assert.AreEqual((string)Body("create_response.json")["channel_map_hash"], (string)body["channel_map_hash"]);
            byte[] copy = request.Binary; copy[0] = 255; Assert.AreEqual(0, request.Binary[0]);
        }
        [Test] public void EventBuilderRetainsStableReferencesWithoutUidFields()
        {
            var e = Body("events_request.json")["events"].ToObject<ProtocolEvent[]>();
            var request = MultiRoomProtocolV2Requests.AppendEvents("mr2_fixture", "batch", e, Manifest(), null, "events", 0);
            Assert.AreEqual("space_01", (string)JObject.Parse(request.Json)["body"]["events"][0]["expected_space_id"]);
            StringAssert.DoesNotContain("raw_uid", request.Json);
        }
        [TestCase("raw_uid")][TestCase("nfc_uid")][TestCase("TAG_UID")]
        public void NestedUidFieldsAreRejected(string field)
        {
            var e = Body("events_request.json")["events"].ToObject<ProtocolEvent[]>(); e[0].details = new JObject { ["nested"] = new JObject { [field] = "data" } };
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Requests.AppendEvents("mr2_fixture", "batch", e, Manifest(), null, "events", 0));
        }
        [Test] public void StatusParserPreservesSampleRangesAndDoesNotExposeMutableState()
        {
            var response = MultiRoomProtocolV2Responses.Parse(Fixture("status_response.json").ToString(), "multiroom.session.status");
            Assert.AreEqual(6, (int)response.Body["sample_ranges"][0]["sample_count"]);
            response.Body["sample_ranges"][0]["sample_count"] = 9;
            Assert.AreEqual(6, (int)response.Body["sample_ranges"][0]["sample_count"]);
        }
        [Test] public void FinalizeAndAbortBuildersAreVersioned()
        {
            var final = MultiRoomProtocolV2Requests.Finalize("mr2_fixture", "final", 0, "completed", new FinalizationSummary(), null, "request", 0);
            var abort = MultiRoomProtocolV2Requests.Abort("mr2_fixture", "abort", 0, "connection_lost", new JObject(), null, "request", 0);
            Assert.AreEqual("multiroom.session.finalize", final.Operation); Assert.AreEqual("multiroom.session.abort", abort.Operation);
            Assert.AreEqual(2, (int)JObject.Parse(final.Json)["body"]["schema_version"]); Assert.AreEqual(2, (int)JObject.Parse(abort.Json)["body"]["schema_version"]);
        }
        [Test] public void ConflictResponseIsAnErrorNotSuccess()
        { var response = MultiRoomProtocolV2Responses.Parse(Fixture("conflict_response.json").ToString(), "multiroom.session.upload_action"); Assert.IsFalse(response.Ok); Assert.AreEqual(409, response.Status); Assert.AreEqual("upload_id conflict", response.Error); }
        [TestCase("create_response.json")][TestCase("upload_response.json")][TestCase("events_response.json")][TestCase("status_response.json")][TestCase("finalize_response.json")][TestCase("abort_response.json")]
        public void GoldenResponsesParseStrictly(string name)
        { var e = Fixture(name); Assert.IsTrue(MultiRoomProtocolV2Responses.Parse(e.ToString(), (string)e["op"], (string)e["id"]).Ok); }
        [TestCase("create_request.json")][TestCase("upload_request.json")][TestCase("events_request.json")][TestCase("status_request.json")][TestCase("finalize_request.json")][TestCase("abort_request.json")][TestCase("duplicate_id_conflict.json")]
        public void GoldenRequestsRoundTripThroughBuilders(string name)
        {
            var e = Fixture(name); byte[] binary = (string)e["op"] == "multiroom.session.upload_action" ? File.ReadAllBytes(Path.Combine(FixturePath, "action.f32")) : null;
            var request = MultiRoomProtocolV2Requests.FromBody((string)e["op"], (JObject)e["body"], (string)e["token"], (string)e["id"], (long)e["sent_unix_ms"], binary, Body("create_request.json"));
            Assert.IsTrue(JToken.DeepEquals(e, JObject.Parse(request.Json)));
        }
        [Test] public void GoldenManifestVerifiesEveryByteLengthAndHash()
        {
            foreach (var file in (JArray)Fixture("manifest.json")["files"])
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(FixturePath, (string)file["filename"]));
                Assert.AreEqual((long)file["byte_length"], bytes.LongLength); Assert.AreEqual((string)file["sha256"], MultiRoomActionMatrixCodec.Sha256(bytes));
            }
        }
        [TestCase("invalid_nonbinary.f32")][TestCase("invalid_two_active.f32")]
        public void InvalidGoldenBinaryIsRejected(string name)
        { Assert.Throws<ArgumentException>(() => MultiRoomActionMatrixCodec.DecodeFloat32LittleEndian(File.ReadAllBytes(Path.Combine(FixturePath, name)), 6, 2)); }
        [Test] public void InvalidGoldenChannelCountIsRejected()
        { Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Validation.ValidateBody("multiroom.session.upload_action", Body("invalid_channel_count.json"), Body("create_request.json"))); }
        [Test] public void MissingCriticalResponseFieldIsRejected()
        { var e = Fixture("create_response.json"); ((JObject)e["body"]).Remove("channel_map_hash"); Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Responses.Parse(e.ToString(), "multiroom.session.create")); }
        [Test] public void WrongCorrelationAndSchemaAreRejected()
        { var e = Fixture("create_response.json"); Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Responses.Parse(e.ToString(), "multiroom.session.create", "wrong")); e["body"]["schema_version"] = 1; Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Responses.Parse(e.ToString(), "multiroom.session.create")); }
        [Test] public void DuplicateJsonPropertiesAreRejected()
        { Assert.Catch(() => MultiRoomProtocolV2Validation.ParseObject("{\"x\":1,\"x\":2}")); }
        [Test] public void RuntimeV2AccessIsLimitedToCaptureAndNegotiatedStudyAndLegacyScenesStayPreserved()
        {
            string protocol = Path.Combine(Application.dataPath, "Scripts/MultiRoomStudy/ProtocolV2");
            foreach (string file in Directory.GetFiles(protocol, "*.cs"))
            {
                string source = File.ReadAllText(file);
                foreach (string forbidden in new[] { "UnityEngine.UI", "MonoBehaviour", "AndroidJavaObject", "BluetoothRfcommClient", "File.Write", "UnityWebRequest" }) StringAssert.DoesNotContain(forbidden, source);
            }
            string protocolRoot = Path.GetFullPath(protocol) + Path.DirectorySeparatorChar;
            foreach (string file in Directory.GetFiles(Path.Combine(Application.dataPath, "Scripts"), "*.cs", SearchOption.AllDirectories).Where(f => !Path.GetFullPath(f).StartsWith(protocolRoot, StringComparison.OrdinalIgnoreCase)))
            {
                // Interruption is part of the same capture session boundary; it inspects historical operation receipts.
                if (new[] { "MultiRoomCaptureSession.cs", "MultiRoomCaptureOutbox.cs", "MultiRoomCaptureInterruption.cs", "MultiRoomAnalyzedSession.cs", "MultiRoomCheckpointAvailability.cs" }.Contains(Path.GetFileName(file))) continue;
                string source = File.ReadAllText(file);
                StringAssert.DoesNotContain("MultiRoomProtocolV2Requests", source, file); StringAssert.DoesNotContain("multiroom.session.", source, file);
            }
            string asmdef = File.ReadAllText(Path.Combine(protocol, "CamDetect.MultiRoom.ProtocolV2.asmdef"));
            Assert.IsFalse((bool)JObject.Parse(asmdef)["autoReferenced"]); Assert.IsTrue((bool)JObject.Parse(asmdef)["noEngineReferences"]);
            string prototype = File.ReadAllText(Path.Combine(Application.dataPath, "Scenes/MultiRoomPrototype.unity"));
            StringAssert.Contains("lockRuntimeModeToMock: 1", prototype);
            Assert.AreEqual("76a8cb787906a102b70d32c2418446b290e5063ad1ee2784d8e4be2ddb51ea09", MultiRoomActionMatrixCodec.Sha256(File.ReadAllBytes(Path.Combine(Application.dataPath, "Scenes/RpiIntegration.unity"))));
        }
    }
}
