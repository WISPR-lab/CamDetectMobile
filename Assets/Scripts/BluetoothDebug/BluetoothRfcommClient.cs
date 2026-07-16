using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace CamDetect.BluetoothDebug
{
    public class BluetoothRfcommClient : MonoBehaviour
    {
        private const string PluginClassName = "com.wispr.camdetect.bluetooth.CamDetectRfcommClient";

        public event Action<string> OnStatus;
        public event Action<string> OnError;
        public event Action<string> OnMessage;
        public event Action<string> OnConnected;
        public event Action<string> OnDisconnected;
        public event Action<string> OnFrameSent;
        public event Action<string> OnFrameSendError;

        public bool LastKnownConnected { get; private set; }
        public string LastError { get; private set; }

        private readonly Queue<Action> mainThreadQueue = new Queue<Action>();
        private readonly object queueLock = new object();
        private readonly Dictionary<string, PendingRequest> pendingRequests = new Dictionary<string, PendingRequest>();
        private readonly object pendingLock = new object();

#if UNITY_ANDROID && !UNITY_EDITOR
        private AndroidJavaClass pluginClass;
#endif
        private bool mockConnected;

        private class PendingRequest
        {
            public string Id;
            public string Operation;
            public Action<RfcommResponse> Callback;
            public float Deadline;
        }

        public void Initialize(GameObject callbackTarget)
        {
            GameObject target = callbackTarget ? callbackTarget : gameObject;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                pluginClass = new AndroidJavaClass(PluginClassName);
                pluginClass.CallStatic("initialize", target.name);
            }
            catch (Exception ex)
            {
                ReportException("Initialize", ex);
            }
#else
            EnqueueStatus("Bluetooth RFCOMM debug client initialized in mock mode. Android device builds use the native plugin.");
#endif
        }

        public bool HasBluetoothSupport()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsurePlugin();
                return pluginClass.CallStatic<bool>("hasBluetoothSupport");
            }
            catch (Exception ex)
            {
                ReportException("HasBluetoothSupport", ex);
                return false;
            }
#else
            EnqueueStatus("Bluetooth Classic RFCOMM is Android-only. Returning mock support in Editor.");
            return true;
#endif
        }

        public bool HasRequiredPermissions()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsurePlugin();
                return pluginClass.CallStatic<bool>("hasRequiredPermissions");
            }
            catch (Exception ex)
            {
                ReportException("HasRequiredPermissions", ex);
                return false;
            }
#else
            return true;
#endif
        }

        public void RequestRequiredPermissions()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsurePlugin();
                pluginClass.CallStatic("requestRequiredPermissions");
            }
            catch (Exception ex)
            {
                ReportException("RequestRequiredPermissions", ex);
            }
#else
            EnqueueStatus("Bluetooth permission request skipped: RFCOMM is Android-only outside the Editor mock.");
#endif
        }

        public void Connect(string macAddress, string uuid)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                LastKnownConnected = false;
                EnsurePlugin();
                pluginClass.CallStatic("connect", macAddress, uuid);
            }
            catch (Exception ex)
            {
                ReportException("Connect", ex);
            }
#else
            mockConnected = true;
            LastKnownConnected = true;
            EnqueueStatus("Mock RFCOMM connected. Build to Android to connect to the Raspberry Pi.");
            EnqueueConnected("MOCK CONNECTED");
#endif
        }

        public void Disconnect()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsurePlugin();
                pluginClass.CallStatic("disconnect");
            }
            catch (Exception ex)
            {
                ReportException("Disconnect", ex);
            }
#else
            mockConnected = false;
            LastKnownConnected = false;
            EnqueueStatus("Mock RFCOMM disconnected.");
            EnqueueDisconnected("MOCK DISCONNECTED");
#endif
        }

        public bool IsConnected()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsurePlugin();
                bool javaConnected = pluginClass.CallStatic<bool>("isConnected");
                LastKnownConnected = javaConnected;
                return javaConnected;
            }
            catch (Exception ex)
            {
                ReportException("IsConnected", ex);
                return LastKnownConnected;
            }
#else
            LastKnownConnected = mockConnected;
            return mockConnected;
#endif
        }

        public void SendFrame(string json, byte[] binary = null)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsurePlugin();
                if (binary == null || binary.Length == 0)
                {
                    pluginClass.CallStatic("sendFrameJsonOnly", json);
                }
                else
                {
                    string base64 = Convert.ToBase64String(binary);
                    pluginClass.CallStatic("sendFrameBase64", json, base64);
                }
            }
            catch (Exception ex)
            {
                ReportException("SendFrame", ex);
            }
#else
            if (!mockConnected)
            {
                EnqueueError("Mock RFCOMM is not connected.");
                return;
            }

            EnqueueStatus("Mock sent RFCOMM frame jsonChars=" + (json == null ? 0 : json.Length) + " binaryBytes=" + (binary == null ? 0 : binary.Length));
            EnqueueMessage(BuildMockResponse(json, binary));
#endif
        }

        public string SendRequest(string op, string json, byte[] binary, Action<RfcommResponse> onDone, float timeoutSeconds = 60f)
        {
            string id = null;
            RfcommResponse.TryGetStringField(json, "id", out id);
            if (string.IsNullOrEmpty(id))
            {
                id = Guid.NewGuid().ToString("N");
                EnqueueError("SendRequest could not find request id in JSON for op=" + op + ". Callback correlation may fail.");
            }

            if (!IsConnected())
            {
                onDone?.Invoke(new RfcommResponse
                {
                    Id = id,
                    Operation = op,
                    Ok = false,
                    Status = 0,
                    Error = "Not connected before send.",
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                });
                return null;
            }

            if (onDone != null)
            {
                lock (pendingLock)
                {
                    pendingRequests[id] = new PendingRequest
                    {
                        Id = id,
                        Operation = op,
                        Callback = onDone,
                        Deadline = Time.realtimeSinceStartup + Mathf.Max(1f, timeoutSeconds)
                    };
                }
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsurePlugin();
                if (binary == null || binary.Length == 0)
                {
                    pluginClass.CallStatic("sendRequestJsonOnly", id, op, json);
                }
                else
                {
                    pluginClass.CallStatic("sendRequestBase64", id, op, json, Convert.ToBase64String(binary));
                }
            }
            catch (Exception ex)
            {
                RemovePendingRequest(id);
                string error = "Java send call failed: " + ex.GetType().Name + ": " + ex.Message;
                ReportException("SendRequest", ex);
                onDone?.Invoke(new RfcommResponse
                {
                    Id = id,
                    Operation = op,
                    Ok = false,
                    Status = 0,
                    Error = error,
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                });
                return null;
            }
#else
            SendFrame(json, binary);
#endif
            return id;
        }

        public string SendRequest(RfcommDebugProtocol.RequestFrame request, Action<RfcommResponse> onDone, float timeoutSeconds = 30f)
        {
            if (string.IsNullOrEmpty(request.Id))
            {
                EnqueueError("SendRequest rejected request with empty id op=" + request.Operation);
                onDone?.Invoke(new RfcommResponse
                {
                    Id = request.Id,
                    Operation = request.Operation,
                    Ok = false,
                    Status = 0,
                    Error = "Request id is empty.",
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                });
                return null;
            }

            int jsonLength = string.IsNullOrEmpty(request.Json) ? 0 : request.Json.Length;
            int jsonByteLength = string.IsNullOrEmpty(request.Json) ? 0 : Encoding.UTF8.GetByteCount(request.Json);
            int binaryLength = request.Binary == null ? 0 : request.Binary.Length;
            EnqueueStatus("RFCOMM SendRequest op=" + request.Operation
                + " id=" + request.Id
                + " jsonChars=" + jsonLength
                + " jsonUtf8Bytes=" + jsonByteLength
                + " binaryBytes=" + binaryLength);

            if (!IsConnected())
            {
                RfcommResponse response = new RfcommResponse
                {
                    Id = request.Id,
                    Operation = request.Operation,
                    Ok = false,
                    Status = 0,
                    Error = "Not connected before send.",
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                };
                EnqueueError("Not connected before send op=" + request.Operation + " id=" + request.Id);
                onDone?.Invoke(response);
                return null;
            }

            if (onDone != null)
            {
                lock (pendingLock)
                {
                    pendingRequests[request.Id] = new PendingRequest
                    {
                        Id = request.Id,
                        Operation = request.Operation,
                        Callback = onDone,
                        Deadline = Time.realtimeSinceStartup + Mathf.Max(1f, timeoutSeconds)
                    };
                }
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsurePlugin();
                if (request.Binary == null || request.Binary.Length == 0)
                {
                    pluginClass.CallStatic("sendRequestJsonOnly", request.Id, request.Operation, request.Json);
                }
                else
                {
                    string base64 = Convert.ToBase64String(request.Binary);
                    pluginClass.CallStatic("sendRequestBase64", request.Id, request.Operation, request.Json, base64);
                }
            }
            catch (Exception ex)
            {
                RemovePendingRequest(request.Id);
                string error = "Java send call failed: " + ex.GetType().Name + ": " + ex.Message;
                ReportException("SendRequest", ex);
                onDone?.Invoke(new RfcommResponse
                {
                    Id = request.Id,
                    Operation = request.Operation,
                    Ok = false,
                    Status = 0,
                    Error = error,
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                });
                return null;
            }
#else
            if (!mockConnected)
            {
                RemovePendingRequest(request.Id);
                onDone?.Invoke(new RfcommResponse
                {
                    Id = request.Id,
                    Operation = request.Operation,
                    Ok = false,
                    Status = 0,
                    Error = "Mock RFCOMM is not connected.",
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                });
                return null;
            }

            EnqueueFrameSent("id=" + request.Id + " op=" + request.Operation + " jsonBytes=" + jsonLength + " binaryBytes=" + binaryLength);
            EnqueueMessage(BuildMockResponse(request.Json, request.Binary));
#endif
            return request.Id;
        }

        public string GetDebugState()
        {
            string javaState = "unavailable";
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsurePlugin();
                javaState = pluginClass.CallStatic<string>("getDebugState");
            }
            catch (Exception ex)
            {
                javaState = "error: " + ex.GetType().Name + ": " + ex.Message;
                ReportException("GetDebugState", ex);
            }
#else
            javaState = mockConnected.ToString();
#endif

            return "LastKnownConnected=" + LastKnownConnected
                + " JavaIsConnected=" + javaState
                + " LastError=" + (string.IsNullOrEmpty(LastError) ? "(none)" : LastError)
                + " Platform=" + Application.platform
                + " IsEditor=" + Application.isEditor;
        }

        public void OnBtStatus(string message)
        {
            EnqueueStatus(message);
        }

        public void OnBtError(string message)
        {
            LastError = message;
            EnqueueError(message);
        }

        public void OnBtMessage(string responseJson)
        {
            DispatchResponse(responseJson);
            EnqueueMessage(responseJson);
        }

        public void OnBtConnected(string message)
        {
            LastKnownConnected = true;
            EnqueueStatus(message);
            EnqueueConnected(message);
        }

        public void OnBtDisconnected(string message)
        {
            LastKnownConnected = false;
            EnqueueStatus(message);
            EnqueueDisconnected(message);
            CancelAllPendingRequests("Disconnected before response");
        }

        public void OnBtFrameSent(string message)
        {
            EnqueueStatus("FRAME SENT CALLBACK: " + message);
            EnqueueFrameSent(message);
        }

        public void OnBtFrameSendError(string message)
        {
            EnqueueError("FRAME SEND ERROR CALLBACK: " + message);
            EnqueueFrameSendError(message);

            string id;
            RfcommResponse.TryGetStringField(JsonishMessage(message), "id", out id);
            if (string.IsNullOrEmpty(id))
            {
                id = ExtractKeyValue(message, "id");
            }

            PendingRequest pending = RemovePendingRequest(id);
            if (pending != null)
            {
                pending.Callback?.Invoke(new RfcommResponse
                {
                    Id = pending.Id,
                    Operation = pending.Operation,
                    Ok = false,
                    Status = 0,
                    Error = "FRAME SEND ERROR: " + message,
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                });
            }
        }

        private void Update()
        {
            CheckRequestTimeouts();
            while (true)
            {
                Action action;
                lock (queueLock)
                {
                    if (mainThreadQueue.Count == 0)
                    {
                        return;
                    }

                    action = mainThreadQueue.Dequeue();
                }

                action?.Invoke();
            }
        }

        private void OnDestroy()
        {
            Disconnect();
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pluginClass != null)
            {
                pluginClass.Dispose();
                pluginClass = null;
            }
#endif
        }

        private void EnqueueStatus(string message)
        {
            Enqueue(() => OnStatus?.Invoke(message ?? string.Empty));
        }

        private void EnqueueError(string message)
        {
            Enqueue(() => OnError?.Invoke(message ?? string.Empty));
        }

        private void EnqueueMessage(string message)
        {
            Enqueue(() => OnMessage?.Invoke(message ?? string.Empty));
        }

        private void EnqueueConnected(string message)
        {
            Enqueue(() => OnConnected?.Invoke(message ?? string.Empty));
        }

        private void EnqueueDisconnected(string message)
        {
            Enqueue(() => OnDisconnected?.Invoke(message ?? string.Empty));
        }

        private void EnqueueFrameSent(string message)
        {
            Enqueue(() => OnFrameSent?.Invoke(message ?? string.Empty));
        }

        private void EnqueueFrameSendError(string message)
        {
            Enqueue(() => OnFrameSendError?.Invoke(message ?? string.Empty));
        }

        private void Enqueue(Action action)
        {
            lock (queueLock)
            {
                mainThreadQueue.Enqueue(action);
            }
        }

        private void DispatchResponse(string responseJson)
        {
            RfcommResponse response = RfcommResponse.ParseTopLevel(responseJson);
            PendingRequest pending = null;
            if (!string.IsNullOrEmpty(response.Id))
            {
                lock (pendingLock)
                {
                    if (pendingRequests.TryGetValue(response.Id, out pending))
                    {
                        pendingRequests.Remove(response.Id);
                    }
                }
            }

            if (pending != null)
            {
                Enqueue(() => pending.Callback?.Invoke(response));
            }
            else
            {
                EnqueueStatus("Unmatched/late RFCOMM response id=" + (response.Id ?? "(none)")
                    + " op=" + (response.Operation ?? "(none)")
                    + " ok=" + response.Ok
                    + " status=" + response.Status
                    + " rawChars=" + (response.RawJson == null ? 0 : response.RawJson.Length)
                    + " bodyChars=" + (response.BodyRawJson == null ? 0 : response.BodyRawJson.Length)
                    + ". The pending request may have timed out before this response arrived.");
            }
        }

        private PendingRequest RemovePendingRequest(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            lock (pendingLock)
            {
                if (pendingRequests.TryGetValue(id, out PendingRequest pending))
                {
                    pendingRequests.Remove(id);
                    return pending;
                }
            }

            return null;
        }

        private void CancelAllPendingRequests(string error)
        {
            List<PendingRequest> pending;
            lock (pendingLock)
            {
                pending = new List<PendingRequest>(pendingRequests.Values);
                pendingRequests.Clear();
            }

            for (int i = 0; i < pending.Count; i++)
            {
                PendingRequest request = pending[i];
                request.Callback?.Invoke(new RfcommResponse
                {
                    Id = request.Id,
                    Operation = request.Operation,
                    Ok = false,
                    Status = 0,
                    Error = error,
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                });
            }
        }

        private void CheckRequestTimeouts()
        {
            List<PendingRequest> timedOut = null;
            float now = Time.realtimeSinceStartup;
            lock (pendingLock)
            {
                foreach (PendingRequest pending in pendingRequests.Values)
                {
                    if (now >= pending.Deadline)
                    {
                        if (timedOut == null)
                        {
                            timedOut = new List<PendingRequest>();
                        }

                        timedOut.Add(pending);
                    }
                }

                if (timedOut != null)
                {
                    for (int i = 0; i < timedOut.Count; i++)
                    {
                        pendingRequests.Remove(timedOut[i].Id);
                    }
                }
            }

            if (timedOut == null)
            {
                return;
            }

            for (int i = 0; i < timedOut.Count; i++)
            {
                PendingRequest pending = timedOut[i];
                RfcommResponse response = new RfcommResponse
                {
                    Id = pending.Id,
                    Operation = pending.Operation,
                    Ok = false,
                    Status = 0,
                    Error = "TIMEOUT op=" + pending.Operation + " id=" + pending.Id + ". If there is no FRAME SENT CALLBACK for this id, Android never confirmed the write. If there is FRAME SENT CALLBACK but RPi has no 'RFCOMM request id=" + pending.Id + "', the issue is between Android OutputStream and RPi read. If RPi has request+response logs but app has no response, the issue is Android readLoop or Unity OnBtMessage.",
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                };
                EnqueueError(response.Error);
                pending.Callback?.Invoke(response);
            }
        }

        private void ReportException(string methodName, Exception ex)
        {
            LastError = methodName + " failed: " + ex.GetType().Name + ": " + ex.Message;
            Debug.LogException(ex);
            EnqueueError(LastError);
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private void EnsurePlugin()
        {
            if (pluginClass == null)
            {
                pluginClass = new AndroidJavaClass(PluginClassName);
                pluginClass.CallStatic("initialize", gameObject.name);
            }
        }
#endif

        private static string BuildMockResponse(string requestJson, byte[] binary)
        {
            string id = ExtractJsonString(requestJson, "id");
            string op = ExtractJsonString(requestJson, "op");
            string body = "{}";

            if (op == "server_info")
            {
                body = "{\"name\":\"Unity Editor mock RFCOMM server\",\"transport\":\"mock\",\"binary_max\":4194304}";
            }
            else if (op == "ping")
            {
                body = "{\"message\":\"pong\"}";
            }
            else if (op == "echo")
            {
                body = "{\"echo\":\"" + EscapeJson(ExtractJsonString(requestJson, "text")) + "\"}";
            }
            else if (op == "binary_sha256")
            {
                byte[] payload = binary ?? Array.Empty<byte>();
                body = "{\"byte_count\":" + payload.Length + ",\"sha256\":\"" + RfcommDebugProtocol.ComputeSha256Hex(payload) + "\"}";
            }
            else if (op == "close")
            {
                body = "{\"message\":\"closing mock connection\"}";
            }

            return "{\"id\":\"" + EscapeJson(id) + "\",\"op\":\"" + EscapeJson(op) + "\",\"ok\":true,\"status\":200,\"error\":null,\"body\":" + body + "}";
        }

        private static string ExtractJsonString(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            Match match = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"");
            return match.Success ? UnescapeSimpleJson(match.Groups[1].Value) : string.Empty;
        }

        private static string EscapeJson(string value)
        {
            return RfcommDebugProtocol.EscapeJson(value);
        }

        private static string ExtractKeyValue(string message, string key)
        {
            if (string.IsNullOrEmpty(message) || string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            Match match = Regex.Match(message, "(^|\\s)" + Regex.Escape(key) + "=([^\\s]+)");
            return match.Success ? match.Groups[2].Value : string.Empty;
        }

        private static string JsonishMessage(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return "{}";
            }

            string id = ExtractKeyValue(message, "id");
            return "{\"id\":\"" + EscapeJson(id) + "\"}";
        }

        private static string UnescapeSimpleJson(string value)
        {
            return value.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", "\n").Replace("\\r", "\r").Replace("\\t", "\t");
        }
    }
}
