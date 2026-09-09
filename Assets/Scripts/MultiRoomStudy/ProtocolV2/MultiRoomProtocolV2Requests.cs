using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoom.ProtocolV2
{
    public static class MultiRoomProtocolV2Requests
    {
        public static ProtocolRequest FromBody(string operation, JObject body, string token, string requestId,
            long sentUnixMs, byte[] binary = null, JObject manifest = null)
        {
            MultiRoomProtocolV2Validation.Id(new JValue(requestId));
            MultiRoomProtocolV2Validation.Int(new JValue(sentUnixMs), 0, MultiRoomProtocolV2Validation.MaxTime);
            if (manifest != null) manifest = MultiRoomProtocolV2Validation.ValidateBody("multiroom.session.create", manifest);
            JObject normalized = MultiRoomProtocolV2Validation.ValidateBody(operation, body, manifest);
            byte[] bytes = binary == null ? Array.Empty<byte>() : (byte[])binary.Clone();
            if (operation == "multiroom.session.upload_action")
                MultiRoomActionMatrixCodec.DecodeFloat32LittleEndian(bytes, (int)normalized["sample_count"], (int)normalized["channel_count"]);
            else MultiRoomProtocolV2Validation.Require(bytes.Length == 0, "Unexpected binary");
            var envelope = new JObject { ["id"] = requestId, ["op"] = operation, ["sent_unix_ms"] = sentUnixMs,
                ["body"] = normalized };
            if (token != null) envelope["token"] = token;
            return new ProtocolRequest(requestId, operation, envelope.ToString(Formatting.None), bytes);
        }
        public static ProtocolRequest Create(CreateManifest manifest, string token, string requestId, long sentUnixMs) =>
            FromBody("multiroom.session.create", JObject.FromObject(manifest), token, requestId, sentUnixMs);
        public static ProtocolRequest UploadAction(UploadDescription upload, IReadOnlyList<float[]> samples,
            CreateManifest manifest, string token, string requestId, long sentUnixMs)
        {
            var frozen = MultiRoomProtocolV2Validation.ValidateBody("multiroom.session.create", JObject.FromObject(manifest));
            int count = ((JArray)frozen["channel_map"]).Count;
            byte[] binary = MultiRoomActionMatrixCodec.EncodeFloat32LittleEndian(samples, count);
            var body = JObject.FromObject(upload);
            body["schema_version"] = 2; body["sample_count"] = samples.Count; body["channel_count"] = count;
            body["dtype"] = "float32_le"; body["layout"] = "sample_major";
            body["channel_map_hash"] = MultiRoomProtocolV2Validation.ChannelMapHash((JArray)frozen["channel_map"]);
            return FromBody("multiroom.session.upload_action", body, token, requestId, sentUnixMs, binary, frozen);
        }
        public static ProtocolRequest AppendEvents(string sessionId, string batchId, ProtocolEvent[] events,
            CreateManifest manifest, string token, string requestId, long sentUnixMs)
        {
            var frozen = MultiRoomProtocolV2Validation.ValidateBody("multiroom.session.create", JObject.FromObject(manifest));
            var body = Base(sessionId); body["batch_id"] = batchId; body["events"] = JArray.FromObject(events);
            return FromBody("multiroom.session.append_events", body, token, requestId, sentUnixMs, manifest: frozen);
        }
        public static ProtocolRequest Status(string sessionId, string token, string requestId, long sentUnixMs) =>
            FromBody("multiroom.session.status", Base(sessionId), token, requestId, sentUnixMs);
        public static ProtocolRequest Checkpoint(CheckpointDescription checkpoint, string token, string requestId, long sentUnixMs) =>
            FromBody("multiroom.session.checkpoint", JObject.FromObject(checkpoint), token, requestId, sentUnixMs);
        public static ProtocolRequest Finalize(string sessionId, string finalizationId, long endUnixMs, string outcome,
            FinalizationSummary summary, string token, string requestId, long sentUnixMs)
        {
            var body = Base(sessionId); body["finalization_id"] = finalizationId; body["client_end_unix_ms"] = endUnixMs;
            body["outcome"] = outcome; body["summary"] = JObject.FromObject(summary);
            return FromBody("multiroom.session.finalize", body, token, requestId, sentUnixMs);
        }
        public static ProtocolRequest Abort(string sessionId, string abortId, long endUnixMs, string reason,
            JObject details, string token, string requestId, long sentUnixMs)
        {
            var body = Base(sessionId); body["abort_id"] = abortId; body["client_end_unix_ms"] = endUnixMs;
            body["reason"] = reason; body["details"] = details?.DeepClone();
            return FromBody("multiroom.session.abort", body, token, requestId, sentUnixMs);
        }
        private static JObject Base(string sessionId) => new JObject { ["schema_version"] = 2, ["session_id"] = sessionId };
    }
}
