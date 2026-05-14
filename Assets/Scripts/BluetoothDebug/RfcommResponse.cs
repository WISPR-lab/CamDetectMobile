using System;
using System.Text.RegularExpressions;

namespace CamDetect.BluetoothDebug
{
    [Serializable]
    public class RfcommResponse
    {
        public string Id;
        public string Operation;
        public bool Ok;
        public int Status;
        public string Error;
        public string RawJson;
        public string BodyRawJson;

        [Serializable]
        private class ResponseTopLevel
        {
            public string id;
            public string op;
            public bool ok;
            public int status;
            public string error;
        }

        public static RfcommResponse ParseTopLevel(string rawJson)
        {
            RfcommResponse response = new RfcommResponse
            {
                RawJson = rawJson ?? string.Empty,
                BodyRawJson = ExtractRawJsonMember(rawJson, "body")
            };

            try
            {
                ResponseTopLevel dto = UnityEngine.JsonUtility.FromJson<ResponseTopLevel>(rawJson);
                if (dto != null)
                {
                    response.Id = dto.id;
                    response.Operation = dto.op;
                    response.Ok = dto.ok;
                    response.Status = dto.status;
                    response.Error = dto.error;
                }
            }
            catch
            {
                TryGetStringField(rawJson, "id", out response.Id);
                TryGetStringField(rawJson, "op", out response.Operation);
                response.Ok = Regex.IsMatch(rawJson ?? string.Empty, "\"ok\"\\s*:\\s*true");
                TryGetIntField(rawJson, "status", out response.Status);
                TryGetStringField(rawJson, "error", out response.Error);
            }

            return response;
        }

        public static RfcommResponse Parse(string rawJson)
        {
            return ParseTopLevel(rawJson);
        }

        public static bool TryGetStringField(string rawJson, string fieldName, out string value)
        {
            value = null;
            if (string.IsNullOrEmpty(rawJson) || string.IsNullOrEmpty(fieldName))
            {
                return false;
            }

            Match match = Regex.Match(rawJson, "\"" + Regex.Escape(fieldName) + "\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"");
            if (!match.Success)
            {
                return false;
            }

            value = UnescapeSimpleJson(match.Groups[1].Value);
            return true;
        }

        public static bool TryGetLongField(string rawJson, string fieldName, out long value)
        {
            value = 0;
            if (string.IsNullOrEmpty(rawJson) || string.IsNullOrEmpty(fieldName))
            {
                return false;
            }

            Match match = Regex.Match(rawJson, "\"" + Regex.Escape(fieldName) + "\"\\s*:\\s*(-?\\d+)");
            return match.Success && long.TryParse(match.Groups[1].Value, out value);
        }

        public static bool TryGetIntField(string rawJson, string fieldName, out int value)
        {
            value = 0;
            if (!TryGetLongField(rawJson, fieldName, out long longValue))
            {
                return false;
            }

            value = (int)longValue;
            return true;
        }

        public static bool TryGetBoolField(string rawJson, string fieldName, out bool value)
        {
            value = false;
            if (string.IsNullOrEmpty(rawJson) || string.IsNullOrEmpty(fieldName))
            {
                return false;
            }

            Match match = Regex.Match(rawJson, "\"" + Regex.Escape(fieldName) + "\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
            return match.Success && bool.TryParse(match.Groups[1].Value, out value);
        }

        public static string ExtractRawJsonMember(string rawJson, string fieldName)
        {
            if (string.IsNullOrEmpty(rawJson) || string.IsNullOrEmpty(fieldName))
            {
                return string.Empty;
            }

            Match match = Regex.Match(rawJson, "\"" + Regex.Escape(fieldName) + "\"\\s*:");
            if (!match.Success)
            {
                return string.Empty;
            }

            int index = match.Index + match.Length;
            while (index < rawJson.Length && char.IsWhiteSpace(rawJson[index]))
            {
                index++;
            }

            if (index >= rawJson.Length)
            {
                return string.Empty;
            }

            char first = rawJson[index];
            if (first == '{' || first == '[')
            {
                return ExtractBalanced(rawJson, index, first, first == '{' ? '}' : ']');
            }

            if (first == '"')
            {
                return ExtractJsonStringLiteral(rawJson, index);
            }

            int end = index;
            while (end < rawJson.Length && rawJson[end] != ',' && rawJson[end] != '}')
            {
                end++;
            }

            return rawJson.Substring(index, end - index).Trim();
        }

        private static string ExtractBalanced(string rawJson, int start, char open, char close)
        {
            int depth = 0;
            bool inString = false;
            bool escape = false;

            for (int i = start; i < rawJson.Length; i++)
            {
                char c = rawJson[i];
                if (inString)
                {
                    if (escape)
                    {
                        escape = false;
                    }
                    else if (c == '\\')
                    {
                        escape = true;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }

                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }
                else if (c == open)
                {
                    depth++;
                }
                else if (c == close)
                {
                    depth--;
                    if (depth == 0)
                    {
                        return rawJson.Substring(start, i - start + 1);
                    }
                }
            }

            return rawJson.Substring(start);
        }

        private static string ExtractJsonStringLiteral(string rawJson, int start)
        {
            bool escape = false;
            for (int i = start + 1; i < rawJson.Length; i++)
            {
                char c = rawJson[i];
                if (escape)
                {
                    escape = false;
                    continue;
                }

                if (c == '\\')
                {
                    escape = true;
                    continue;
                }

                if (c == '"')
                {
                    return rawJson.Substring(start, i - start + 1);
                }
            }

            return rawJson.Substring(start);
        }

        private static string UnescapeSimpleJson(string value)
        {
            return (value ?? string.Empty)
                .Replace("\\\"", "\"")
                .Replace("\\\\", "\\")
                .Replace("\\n", "\n")
                .Replace("\\r", "\r")
                .Replace("\\t", "\t");
        }
    }
}
