using System;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoom.ProtocolV2Tests
{
    // Shared by Unity tests and the offline cross-language fixture exporter.
    public static class ByteCheckpointWireFixture
    {
        public const long T0 = 1700000000000;
        public const string SessionId = "mr2_00000000000000000000000000000001";
        public static JArray Build()
        {
            var manifest = new CreateManifest { client_session_id = "byte_fixture", app_version = "byte-fixture-1",
                client_created_unix_ms = T0, network_metric = MultiRoomProtocolV2Validation.ByteVolumeMetric,
                spaces = new[] { new Space { space_id = "space_01", display_name = "Room 1", role = "target" },
                    new Space { space_id = "space_02", display_name = "Room 2", role = "target" },
                    new Space { space_id = "space_03", display_name = "Hall", role = "transit" } },
                channel_map = new[] { new Channel { channel_index = 0, space_id = "space_01" }, new Channel { channel_index = 1, space_id = "space_02" } },
                schedule = new Schedule { round_count = 2, repetitions_per_target = 4 } };
            var requests = new JArray();
            void Add(ProtocolRequest r) => requests.Add(new JObject { ["json"] = r.Json, ["binary_base64"] = Convert.ToBase64String(r.Binary) });
            Add(MultiRoomProtocolV2Requests.Create(manifest, null, "create_bytes", T0));
            var upload = new UploadDescription { session_id = SessionId, upload_id = "upload_0001", client_t0_unix_ms = T0, sniffer_t0_unix_ms = T0 };
            var samples = Enumerable.Range(0, 480).Select(i => new[] { i >= 30 && i < 130 && i % 30 < 10 ? 1f : 0f, 0f }).ToArray();
            Add(MultiRoomProtocolV2Requests.UploadAction(upload, samples, manifest, null, "upload_bytes_1", T0 + 480000));
            var events = new[] { new ProtocolEvent { event_id = "event_0001", sequence = 1, event_type = "action_finished",
                client_unix_ms = T0 + 470000, client_monotonic_ms = 470000, round_index = 1, repetition_index = 4,
                action_index = 4, expected_space_id = "space_01", detected_space_id = "space_01", result = "accepted" } };
            Add(MultiRoomProtocolV2Requests.AppendEvents(SessionId, "events_0001", events, manifest, null, "events_bytes", T0 + 480000));
            var checkpoint = new CheckpointDescription { session_id = SessionId, checkpoint_id = "cp_0001", checkpoint_type = "phase_end",
                sample_end_index = 479, checkpoint_unix_ms = T0 + 480000, round_index = 1, repetition_index = 4, action_index = 4,
                network_metric = manifest.network_metric, channel_map_hash = MultiRoomProtocolV2Validation.ChannelMapHash(JArray.FromObject(manifest.channel_map)),
                clock_sync = new CheckpointClockSync { client_send_unix_ms = T0, client_receive_unix_ms = T0, server_unix_ms = T0 } };
            Add(MultiRoomProtocolV2Requests.Checkpoint(checkpoint, null, "checkpoint_bytes_1", T0 + 480000));
            upload.upload_id = "upload_0002"; upload.sample_start_index = 480;
            Add(MultiRoomProtocolV2Requests.UploadAction(upload, new[] { new[] { 0f, 1f }, new[] { 0f, 1f }, new[] { 0f, 0f }, new[] { 0f, 0f } }, manifest, null, "upload_bytes_2", T0 + 484000));
            checkpoint.checkpoint_id = "cp_0002"; checkpoint.checkpoint_type = "post_action"; checkpoint.sample_end_index = 483;
            checkpoint.checkpoint_unix_ms = T0 + 484000; checkpoint.action_index = 5; checkpoint.round_index = 2; checkpoint.repetition_index = 1;
            Add(MultiRoomProtocolV2Requests.Checkpoint(checkpoint, null, "checkpoint_bytes_2", T0 + 484000));
            return requests;
        }
    }
}
