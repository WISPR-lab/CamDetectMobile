using System.Linq;
using Newtonsoft.Json.Linq;
using static CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation;

namespace CamDetect.MultiRoom.ProtocolV2
{
    public sealed class MultiRoomProtocolV2Capabilities
    {
        public bool Supported { get; }
        public int MaxSpaces { get; }
        private MultiRoomProtocolV2Capabilities(bool supported, int maxSpaces) { Supported = supported; MaxSpaces = maxSpaces; }
        public static MultiRoomProtocolV2Capabilities ParseServerInfo(string json)
        {
            var envelope = MultiRoomProtocolV2Responses.Envelope(json, "server_info");
            if (!(bool)envelope["ok"]) return new MultiRoomProtocolV2Capabilities(false, 0);
            var b = (JObject)envelope["body"];
            string[] fields = { "multiroom_protocol_versions", "capabilities", "multiroom_max_spaces", "multiroom_action_dtype", "multiroom_action_layout", "multiroom_analysis_supported" };
            if (fields.Any(f => b[f] == null)) return new MultiRoomProtocolV2Capabilities(false, 0);
            Require(b[fields[0]] is JArray && b[fields[1]] is JArray, "Invalid capabilities");
            foreach (var version in (JArray)b[fields[0]]) Int(version, 1, 100);
            foreach (var capability in (JArray)b[fields[1]]) Str(capability, 128);
            int max = (int)Int(b[fields[2]], 1, 20);
            Require(b[fields[5]].Type == JTokenType.Boolean, "Invalid analysis support flag");
            bool supported = ((JArray)b[fields[0]]).Any(v => (int)v == 2) &&
                Operations.Where(op => op != "multiroom.session.checkpoint" && op != "multiroom.session.checkpoint_state" &&
                    op != "multiroom.session.analyze" && op != "multiroom.session.results").All(op => ((JArray)b[fields[1]]).Any(c => (string)c == op)) &&
                Str(b[fields[3]]) == "float32_le" && Str(b[fields[4]]) == "sample_major";
            return new MultiRoomProtocolV2Capabilities(supported, max);
        }
        public void RequireV2() { Require(Supported, "Multi-room v2 unsupported; scalar fallback is prohibited"); }
    }
}
