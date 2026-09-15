using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoom.ProtocolV2
{
    public static partial class MultiRoomProtocolV2Validation
    {
        public const long MaxInt = 2147483647, MaxTime = 9007199254740991;
        public const string ByteVolumeMetric = "wifi_data_frame_bytes_v1";
        public const string ByteVolumeUnits = "bytes_per_bin";
        public const string ByteVolumeLengthDefinition = "original_80211_frame_length_including_reported_fcs";
        internal const string NetworkIdentityFields = "network_metric network_units network_length_definition";
        internal static void ValidateNetworkMetric(JObject body)
        {
            if (body["network_metric"] != null)
                Require(Str(body["network_metric"]) == ByteVolumeMetric, "Unsupported network metric; count fallback is prohibited");
        }
        internal static void ValidateNetworkIdentity(JObject body)
        {
            ValidateNetworkMetric(body);
            if (body["network_metric"] == null)
                Require(body["network_units"] == null && body["network_length_definition"] == null, "Network identity requires an explicit metric");
            else
                Require((string)body["network_units"] == ByteVolumeUnits && (string)body["network_length_definition"] == ByteVolumeLengthDefinition,
                    "Network feature definition mismatch");
        }
        public static void RequireNetworkMetric(JObject body, string expectedMetric)
        {
            ValidateNetworkIdentity(body);
            Require((string)body["network_metric"] == expectedMetric, "Network metric differs from the frozen session");
        }
        public static readonly string[] Operations = { "multiroom.session.create", "multiroom.session.upload_action", "multiroom.session.append_events", "multiroom.session.status", "multiroom.session.finalize", "multiroom.session.abort", "multiroom.session.checkpoint", "multiroom.session.checkpoint_state", "multiroom.session.analyze", "multiroom.session.results" };
        private static readonly string[] Methods = { "nfc_tag", "qr_code", "ar_button" };
        private static readonly string[] EventTypes = "connection_ready connection_lost registration_completed action_window_opened action_started action_finished wrong_registered_tag unknown_tag duplicate_scan_ignored mistake_reported action_reset transit_started transit_finished device_test_stopped session_started capture_started capture_stopped session_completed".Split(' ');
        internal static void Require(bool valid, string message) { if (!valid) throw new ArgumentException(message); }
        public static JObject ParseObject(string json)
        {
            Require(json != null && Encoding.UTF8.GetByteCount(json) <= 4 * 1024 * 1024, "JSON too large");
            using var reader = new StrictReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 16 };
            var result = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            Require(!reader.Read(), "Trailing JSON content"); return result;
        }
        private sealed class StrictReader : JsonTextReader
        {
            public StrictReader(TextReader reader) : base(reader) { }
            public override bool Read() { bool more = base.Read(); if (TokenType == JsonToken.Comment) throw new ArgumentException("JSON comments are not allowed"); return more; }
        }
        internal static void Obj(JToken token, string required, string optional = "")
        {
            Require(token is JObject, "Expected object");
            var keys = ((JObject)token).Properties().Select(p => p.Name).ToArray();
            var req = required.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var allowed = req.Concat(optional.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            Require(req.All(keys.Contains) && keys.All(allowed.Contains), "Missing or unknown fields");
        }
        internal static long Int(JToken value, long min = 0, long max = MaxInt)
        {
            Require(value?.Type == JTokenType.Integer, "Expected integer");
            long number = value.Value<long>(); Require(number >= min && number <= max, "Integer out of range"); return number;
        }
        internal static string Str(JToken value, int max = 64, bool blank = false)
        {
            Require(value?.Type == JTokenType.String, "Expected string"); string text = value.Value<string>();
            int count = 0;
            for (int i = 0; i < text.Length; i++, count++)
            {
                if (char.IsHighSurrogate(text[i])) { Require(i + 1 < text.Length && char.IsLowSurrogate(text[++i]), "Invalid Unicode"); }
                else Require(!char.IsLowSurrogate(text[i]), "Invalid Unicode");
            }
            Require(count <= max && (blank || !string.IsNullOrWhiteSpace(text)), "Invalid string length"); return text;
        }
        internal static void Id(JToken token) { Require(Regex.IsMatch(Str(token), @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z"), "Invalid identifier"); }
        internal static void Hash(JToken token) { Require(Regex.IsMatch(Str(token), @"\A[0-9a-f]{64}\z"), "Invalid hash"); }
        internal static bool Null(JToken value) => value == null || value.Type == JTokenType.Null;
        internal static void Details(JToken value)
        { Require(value is JObject, "Expected details object"); SafeJson(value, 0, true); Require(Encoding.UTF8.GetByteCount(value.ToString(Formatting.None)) <= 4096, "Details too large"); }
        private static void SafeJson(JToken value, int depth = 0, bool detail = false)
        {
            Require(depth <= (detail ? 8 : 16), "JSON nesting too deep");
            if (value is JObject obj)
            {
                if (detail) Require(obj.Count <= 64, "Too many detail fields");
                foreach (var p in obj.Properties())
                {
                    Str(new JValue(p.Name));
                    Require(!new[] { "raw_uid", "nfc_uid", "tag_uid", "uid", "uidhex", "rawuid", "tag_fingerprint" }.Contains(p.Name.ToLowerInvariant()), "Prohibited UID field");
                    SafeJson(p.Value, depth + 1, detail);
                }
            }
            else if (value is JArray array)
            { if (detail) Require(array.Count <= 64, "Too many detail values"); foreach (var item in array) SafeJson(item, depth + 1, detail); }
            else if (value.Type == JTokenType.String) Str(value, 1024, true);
            else if (value.Type == JTokenType.Integer) Int(value, -MaxTime, MaxTime);
            else if (value.Type == JTokenType.Float) Require(!double.IsNaN((double)value) && !double.IsInfinity((double)value), "Nonfinite JSON number");
            else Require(value.Type == JTokenType.Boolean || value.Type == JTokenType.Null, "Invalid JSON value");
        }
        public static string ChannelMapHash(JArray channels)
        {
            var canonical = new JArray(channels.Select(c => new JObject { ["channel_index"] = c["channel_index"].DeepClone(), ["space_id"] = c["space_id"].DeepClone() }));
            return MultiRoomActionMatrixCodec.Sha256(Encoding.UTF8.GetBytes(canonical.ToString(Formatting.None)));
        }
        public static JObject ValidateBody(string op, JObject body, JObject manifest = null)
        {
            Require(Operations.Contains(op), "Unsupported v2 operation"); Require(body != null, "Body required");
            SafeJson(body); Require(Encoding.UTF8.GetByteCount(body.ToString(Formatting.None)) <= 1024 * 1024, "Body too large");
            var b = (JObject)body.DeepClone(); Int(b["schema_version"], 2, 2);
            string name = op.Substring("multiroom.session.".Length);
            if (name == "create")
            {
                Obj(b, "schema_version app_version method spaces channel_map schedule client_created_unix_ms", "client_session_id notes study network_metric");
                ValidateNetworkMetric(b);
                if (b["client_session_id"] == null) b["client_session_id"] = JValue.CreateNull();
                if (b["notes"] == null) b["notes"] = JValue.CreateNull();
                if (!Null(b["client_session_id"])) Id(b["client_session_id"]);
                if (!Null(b["notes"])) Str(b["notes"], 1024, true);
                Str(b["app_version"]); Require(Methods.Contains(Str(b["method"])), "Invalid method"); Int(b["client_created_unix_ms"], 0, MaxTime);
                Require(b["spaces"] is JArray spaces && spaces.Count >= 1 && spaces.Count <= 20, "Invalid spaces");
                var ids = new HashSet<string>(); var targets = new HashSet<string>();
                foreach (var space in (JArray)b["spaces"])
                {
                    Obj(space, "space_id display_name role"); Id(space["space_id"]); Str(space["display_name"], 128);
                    Require(ids.Add((string)space["space_id"]), "Duplicate space ID");
                    string role = Str(space["role"]); Require(new[] { "target", "transit", "safe" }.Contains(role), "Invalid role");
                    if (role == "target") targets.Add((string)space["space_id"]);
                }
                Require(b["channel_map"] is JArray map && map.Count >= 1 && map.Count <= 20, "Invalid map");
                var mapped = new HashSet<string>(); int index = 0;
                foreach (var channel in (JArray)b["channel_map"])
                {
                    Obj(channel, "channel_index space_id"); Int(channel["channel_index"], index, index); index++; Id(channel["space_id"]);
                    Require(mapped.Add((string)channel["space_id"]), "Duplicate channel");
                }
                Require(targets.SetEquals(mapped), "Channels must cover targets only");
                Obj(b["schedule"], "round_count repetitions_per_target"); Int(b["schedule"]["round_count"], 1, 20); Int(b["schedule"]["repetitions_per_target"], 1, 4);
                if (b["study"] != null) ValidateStudy(b);
                return b;
            }
            Id(b["session_id"]);
            if (name == "status") { Obj(b, "schema_version session_id"); return b; }
            if (name == "checkpoint_state") { ValidateCheckpointState(b, manifest); return b; }
            if (name == "analyze" || name == "results")
            {
                Obj(b, "schema_version session_id analysis_id analysis_version" + (name == "analyze" ? " checkpoint_id" : ""), "network_metric incremental_selection_policy");
                ValidateNetworkMetric(b);
                ValidateIncrementalSelectionPolicy(b);
                if (manifest != null) RequireIncrementalSelectionPolicy(b, (string)manifest["study"]?["incremental_selection_policy"]);
                // Version 1 remains readable/replayable; new sessions negotiate version 2.
                Id(b["analysis_id"]); Int(b["analysis_version"], 1, CurrentAnalysisVersion);
                if ((string)b["incremental_selection_policy"] == IncrementalSelectionPolicy)
                    Int(b["analysis_version"], CurrentAnalysisVersion, CurrentAnalysisVersion);
                if (name == "analyze") Id(b["checkpoint_id"]);
                return b;
            }
            if (name == "checkpoint")
            {
                Obj(b, "schema_version session_id checkpoint_id checkpoint_type sample_end_index checkpoint_unix_ms round_index repetition_index action_index channel_map_hash", "clock_sync study_context timing_policy_version clock_observation network_metric");
                ValidateNetworkMetric(b);
                Id(b["checkpoint_id"]); Hash(b["channel_map_hash"]);
                Require(new[] { "phase_end", "post_action" }.Contains(Str(b["checkpoint_type"])), "Invalid checkpoint type");
                Int(b["sample_end_index"], 0, MaxInt - 1); Int(b["checkpoint_unix_ms"], 0, MaxTime);
                Int(b["round_index"], 1, 20); Int(b["repetition_index"], 1, 4); Int(b["action_index"], 1);
                if (!Null(b["clock_sync"]))
                {
                    var sync = b["clock_sync"]; Obj(sync, "client_send_unix_ms client_receive_unix_ms round_trip_ms server_unix_ms client_sample_zero_elapsed_ms");
                    foreach (var p in ((JObject)sync).Properties()) Int(p.Value, 0, MaxTime);
                }
                if (b["study_context"] != null) ValidateStudyContext((JObject)b["study_context"], (int)b["sample_end_index"]);
                if (b["timing_policy_version"] != null || b["clock_observation"] != null)
                {
                    Int(b["timing_policy_version"], CheckpointTimingVersion, CheckpointTimingVersion);
                    Require(!Null(b["clock_sync"]) && b["study_context"] is JObject, "Timing observations require a study checkpoint and original anchor");
                    var observation = b["clock_observation"];
                    Obj(observation, "client_send_unix_ms client_receive_unix_ms round_trip_ms server_unix_ms client_sample_zero_elapsed_ms");
                    foreach (var p in ((JObject)observation).Properties()) Int(p.Value, 0, MaxTime);
                }
                return b;
            }
            if (name == "upload_action" || name == "append_events") Require(manifest != null, "Frozen manifest required");
            if (name == "upload_action")
            {
                Obj(b, "schema_version session_id upload_id sample_start_index sample_count channel_count dtype layout dt_ms client_t0_unix_ms channel_map_hash metadata", "sniffer_t0_unix_ms");
                Id(b["upload_id"]); long start = Int(b["sample_start_index"]), count = Int(b["sample_count"], 1);
                Require(start + count <= MaxInt, "Sample range overflow"); Int(b["channel_count"], ((JArray)manifest["channel_map"]).Count, ((JArray)manifest["channel_map"]).Count);
                Require((string)b["dtype"] == "float32_le" && (string)b["layout"] == "sample_major", "Invalid encoding");
                Require((string)b["channel_map_hash"] == ChannelMapHash((JArray)manifest["channel_map"]), "Map hash mismatch");
                Int(b["dt_ms"], 1, 60000); Int(b["client_t0_unix_ms"], 0, MaxTime);
                if (b["sniffer_t0_unix_ms"] == null) b["sniffer_t0_unix_ms"] = JValue.CreateNull();
                if (!Null(b["sniffer_t0_unix_ms"])) Int(b["sniffer_t0_unix_ms"], 0, MaxTime);
                var m = b["metadata"]; Obj(m, "round_index repetition_index first_action_index last_action_index method");
                Int(m["round_index"], 1, (long)manifest["schedule"]["round_count"]); Int(m["repetition_index"], 1, (long)manifest["schedule"]["repetitions_per_target"]);
                Int(m["last_action_index"], Int(m["first_action_index"], 1)); Require((string)m["method"] == (string)manifest["method"], "Method mismatch");
            }
            else if (name == "append_events")
            {
                Obj(b, "schema_version session_id batch_id events"); Id(b["batch_id"]);
                Require(b["events"] is JArray events && events.Count >= 1 && events.Count <= 256, "Invalid event batch");
                var ids = new HashSet<string>(); long last = 0;
                var spaces = new HashSet<string>(((JArray)manifest["spaces"]).Select(s => (string)s["space_id"]));
                foreach (var e in (JArray)b["events"])
                {
                    Obj(e, "event_id sequence event_type client_unix_ms client_monotonic_ms method expected_space_id detected_space_id round_index repetition_index action_index retry_count result details");
                    Id(e["event_id"]); Require(ids.Add((string)e["event_id"]), "Duplicate event ID"); last = Int(e["sequence"], last + 1);
                    Require(EventTypes.Contains(Str(e["event_type"])) && (string)e["method"] == (string)manifest["method"], "Invalid event type/method");
                    Int(e["client_unix_ms"], 0, MaxTime); Int(e["client_monotonic_ms"], 0, MaxTime);
                    foreach (string key in new[] { "expected_space_id", "detected_space_id" })
                        if (!Null(e[key])) { Id(e[key]); Require(spaces.Contains((string)e[key]), "Unknown space reference"); }
                    Int(e["round_index"], 0, 20); Int(e["repetition_index"], 0, 4); Int(e["action_index"]); Int(e["retry_count"]); Str(e["result"]); Details(e["details"]);
                }
            }
            else
            {
                if (name == "finalize")
                {
                    Obj(b, "schema_version session_id finalization_id client_end_unix_ms outcome summary"); Id(b["finalization_id"]);
                    Require(new[] { "completed", "stopped" }.Contains(Str(b["outcome"])), "Invalid outcome");
                    Obj(b["summary"], "completed_action_count retry_count wrong_tag_count unknown_tag_count");
                    foreach (var p in ((JObject)b["summary"]).Properties()) Int(p.Value);
                }
                else
                {
                    Obj(b, "schema_version session_id abort_id client_end_unix_ms reason details"); Id(b["abort_id"]);
                    Require("participant_stopped connection_lost app_error setup_cancelled capture_error operator_aborted".Split(' ').Contains(Str(b["reason"])), "Invalid abort reason"); Details(b["details"]);
                }
                Int(b["client_end_unix_ms"], 0, MaxTime);
            }
            return b;
        }
    }
}
