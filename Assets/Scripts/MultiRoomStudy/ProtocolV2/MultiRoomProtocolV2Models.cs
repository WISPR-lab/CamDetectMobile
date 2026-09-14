using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;

namespace CamDetect.MultiRoom.ProtocolV2
{
    [Serializable] public sealed class CheckpointClockSync
    {
        public long client_send_unix_ms, client_receive_unix_ms, round_trip_ms, server_unix_ms, client_sample_zero_elapsed_ms;
    }
    [Serializable] public sealed class CheckpointDescription
    {
        public int schema_version = 2;
        public string session_id, checkpoint_id, checkpoint_type, channel_map_hash;
        // Inclusive last COMPLETED 1-Hz bin; sample count = end + 1.
        public int sample_end_index, round_index, repetition_index, action_index;
        public long checkpoint_unix_ms;
        public CheckpointClockSync clock_sync;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string network_metric;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? timing_policy_version;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public CheckpointClockSync clock_observation;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public JObject study_context;
    }
    [Serializable] public sealed class Space { public string space_id; public string display_name; public string role; }
    [Serializable] public sealed class Channel { public int channel_index; public string space_id; }
    [Serializable] public sealed class Schedule { public int round_count = 1; public int repetitions_per_target = 1; }
    [Serializable] public sealed class CreateManifest
    {
        public int schema_version = 2;
        public string client_session_id;
        public string app_version;
        public string method = "nfc_tag";
        public Space[] spaces;
        public Channel[] channel_map;
        public Schedule schedule = new Schedule();
        public long client_created_unix_ms;
        public string notes;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public JObject study;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string network_metric;
    }
    [Serializable] public sealed class UploadMetadata
    {
        public int round_index = 1, repetition_index = 1, first_action_index = 1, last_action_index = 1;
        public string method = "nfc_tag";
    }
    [Serializable] public sealed class UploadDescription
    {
        public string session_id, upload_id;
        public int sample_start_index;
        public int dt_ms = 1000;
        public long client_t0_unix_ms;
        public long? sniffer_t0_unix_ms;
        public UploadMetadata metadata = new UploadMetadata();
    }
    [Serializable] public sealed class ProtocolEvent
    {
        public string event_id, event_type, method = "nfc_tag", expected_space_id, detected_space_id, result;
        public long sequence, client_unix_ms, client_monotonic_ms;
        public int round_index, repetition_index, action_index, retry_count;
        public JObject details = new JObject();
    }
    [Serializable] public sealed class FinalizationSummary
    { public int completed_action_count, retry_count, wrong_tag_count, unknown_tag_count; }

    public sealed class ProtocolRequest
    {
        private readonly byte[] binary;
        public string Id { get; }
        public string Operation { get; }
        public string Json { get; }
        public byte[] Binary => (byte[])binary.Clone();
        public int ByteCount => binary.Length;
        internal ProtocolRequest(string id, string op, string json, byte[] bytes)
        { Id = id; Operation = op; Json = json; binary = (byte[])bytes.Clone(); }
    }

    public sealed class ProtocolResponse
    {
        private readonly JObject body;
        public string Id { get; }
        public string Operation { get; }
        public bool Ok { get; }
        public int Status { get; }
        public string Error { get; }
        public JObject Body => (JObject)body.DeepClone();
        internal ProtocolResponse(JObject envelope)
        {
            Id = (string)envelope["id"]; Operation = (string)envelope["op"];
            Ok = (bool)envelope["ok"]; Status = (int)envelope["status"];
            Error = (string)envelope["error"]; body = (JObject)envelope["body"].DeepClone();
        }
    }
}
