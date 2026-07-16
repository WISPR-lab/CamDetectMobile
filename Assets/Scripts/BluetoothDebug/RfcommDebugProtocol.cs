using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CamDetect.BluetoothDebug
{
    public static class RfcommDebugProtocol
    {
        public const string DefaultServiceUuid = "8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21";

        public struct RequestFrame
        {
            public string Id;
            public string Operation;
            public string Json;
            public byte[] Binary;
            public string LocalSha256;
        }

        public static RequestFrame ServerInfo(string token)
        {
            return Build("server_info", token, "{}");
        }

        public static RequestFrame Health(string token)
        {
            return Build("health", token, "{}");
        }

        public static RequestFrame Ping(string token)
        {
            return Build("ping", token, "{}");
        }

        public static RequestFrame Echo(string text, string token)
        {
            return Build("echo", token, "{\"text\":\"" + EscapeJson(text) + "\"}");
        }

        public static RequestFrame BinarySha256(int byteCount, string token)
        {
            byte[] payload = GenerateDeterministicBytes(byteCount);
            string digest = ComputeSha256Hex(payload);
            return Build("binary_sha256", token, "{\"byte_count\":" + payload.Length + ",\"sha256\":\"" + digest + "\"}", payload, digest);
        }

        public static RequestFrame Close(string token)
        {
            return Build("close", token, "{}");
        }

        public static RequestFrame SnifferStatus(string token)
        {
            return Build("sniffer.status", token, "{}");
        }

        public static RequestFrame SnifferStart(string interfaceName, string token)
        {
            string interfaceJson = string.IsNullOrWhiteSpace(interfaceName)
                ? "null"
                : "\"" + EscapeJson(interfaceName.Trim()) + "\"";
            return Build("sniffer.start", token, "{\"interface\":" + interfaceJson + "}");
        }

        public static RequestFrame SnifferStop(string token)
        {
            return Build("sniffer.stop", token, "{}");
        }

        public static RequestFrame SessionCreate(string clientSessionId, string notes, string token)
        {
            string sessionIdJson = string.IsNullOrWhiteSpace(clientSessionId)
                ? "null"
                : "\"" + EscapeJson(clientSessionId.Trim()) + "\"";
            string notesJson = string.IsNullOrWhiteSpace(notes)
                ? "null"
                : "\"" + EscapeJson(notes) + "\"";

            return Build("session.create", token, "{\"schema_version\":1,\"client_session_id\":" + sessionIdJson + ",\"notes\":" + notesJson + "}");
        }

        public static RequestFrame SessionUploadAction(string sessionId, string filename, string metadataJsonObjectString, byte[] actionBytes, string token)
        {
            string metadataJson = string.IsNullOrWhiteSpace(metadataJsonObjectString) ? "{}" : metadataJsonObjectString;
            return Build(
                "session.upload_action",
                token,
                "{\"session_id\":\"" + EscapeJson(sessionId) + "\",\"filename\":\"" + EscapeJson(filename) + "\",\"metadata\":" + metadataJson + "}",
                actionBytes ?? Array.Empty<byte>());
        }

        public static RequestFrame SessionAnalyze(string sessionId, string token)
        {
            return Build("session.analyze", token, "{\"session_id\":\"" + EscapeJson(sessionId) + "\"}");
        }

        public static RequestFrame SessionResults(string sessionId, string token, bool compact = false)
        {
            string compactJson = compact ? ",\"compact\":true" : string.Empty;
            return Build("session.results", token, "{\"session_id\":\"" + EscapeJson(sessionId) + "\"" + compactJson + "}");
        }

        public static RequestFrame SessionDebugFiles(string sessionId, string token)
        {
            return Build("session.debug_files", token, "{\"session_id\":\"" + EscapeJson(sessionId) + "\"}");
        }

        public static byte[] GenerateDeterministicBytes(int byteCount)
        {
            int safeCount = Math.Max(0, byteCount);
            byte[] bytes = new byte[safeCount];
            uint state = 0xC0DEC0DEu;
            for (int i = 0; i < bytes.Length; i++)
            {
                state = unchecked(state * 1664525u + 1013904223u);
                bytes[i] = (byte)((state >> 24) ^ (uint)(i & 0xFF));
            }

            return bytes;
        }

        public static string ComputeSha256Hex(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes ?? Array.Empty<byte>());
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    builder.Append(hash[i].ToString("x2"));
                }

                return builder.ToString();
            }
        }

        public static bool TryExtractSha256Digest(string responseJson, out string digest)
        {
            digest = null;
            if (string.IsNullOrEmpty(responseJson))
            {
                return false;
            }

            Match match = Regex.Match(responseJson, "\"(?:sha256|digest|binary_sha256)\"\\s*:\\s*\"([a-fA-F0-9]{64})\"");
            if (!match.Success)
            {
                return false;
            }

            digest = match.Groups[1].Value.ToLowerInvariant();
            return true;
        }

        public static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (c < 32)
                        {
                            builder.Append("\\u");
                            builder.Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            builder.Append(c);
                        }
                        break;
                }
            }

            return builder.ToString();
        }

        private static RequestFrame Build(string op, string token, string bodyJson, byte[] binary = null, string localSha256 = null)
        {
            string id = Guid.NewGuid().ToString("N");
            long sentUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string trimmedToken = string.IsNullOrWhiteSpace(token) ? string.Empty : token.Trim();
            string tokenJson = string.IsNullOrEmpty(trimmedToken) ? string.Empty : ",\"token\":\"" + EscapeJson(trimmedToken) + "\"";

            return new RequestFrame
            {
                Id = id,
                Operation = op,
                Json = "{\"id\":\"" + id + "\",\"op\":\"" + op + "\",\"sent_unix_ms\":" + sentUnixMs + tokenJson + ",\"body\":" + bodyJson + "}",
                Binary = binary,
                LocalSha256 = localSha256
            };
        }
    }
}
