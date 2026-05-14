using System;
using System.Collections.Generic;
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

        private readonly Queue<Action> mainThreadQueue = new Queue<Action>();
        private readonly object queueLock = new object();

#if UNITY_ANDROID && !UNITY_EDITOR
        private AndroidJavaClass pluginClass;
#endif
        private bool mockConnected;

        public void Initialize(GameObject callbackTarget)
        {
            GameObject target = callbackTarget ? callbackTarget : gameObject;
#if UNITY_ANDROID && !UNITY_EDITOR
            pluginClass = new AndroidJavaClass(PluginClassName);
            pluginClass.CallStatic("initialize", target.name);
#else
            EnqueueStatus("Bluetooth RFCOMM debug client initialized in mock mode. Android device builds use the native plugin.");
#endif
        }

        public bool HasBluetoothSupport()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsurePlugin();
            return pluginClass.CallStatic<bool>("hasBluetoothSupport");
#else
            EnqueueStatus("Bluetooth Classic RFCOMM is Android-only. Returning mock support in Editor.");
            return true;
#endif
        }

        public bool HasRequiredPermissions()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsurePlugin();
            return pluginClass.CallStatic<bool>("hasRequiredPermissions");
#else
            return true;
#endif
        }

        public void RequestRequiredPermissions()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsurePlugin();
            pluginClass.CallStatic("requestRequiredPermissions");
#else
            EnqueueStatus("Bluetooth permission request skipped: RFCOMM is Android-only outside the Editor mock.");
#endif
        }

        public void Connect(string macAddress, string uuid)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsurePlugin();
            pluginClass.CallStatic("connect", macAddress, uuid);
#else
            mockConnected = true;
            EnqueueStatus("Mock RFCOMM connected. Build to Android to connect to the Raspberry Pi.");
#endif
        }

        public void Disconnect()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsurePlugin();
            pluginClass.CallStatic("disconnect");
#else
            mockConnected = false;
            EnqueueStatus("Mock RFCOMM disconnected.");
#endif
        }

        public bool IsConnected()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsurePlugin();
            return pluginClass.CallStatic<bool>("isConnected");
#else
            return mockConnected;
#endif
        }

        public void SendFrame(string json, byte[] binary = null)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsurePlugin();
            pluginClass.CallStatic("sendFrame", json, binary ?? Array.Empty<byte>());
#else
            if (!mockConnected)
            {
                EnqueueError("Mock RFCOMM is not connected.");
                return;
            }

            EnqueueStatus("Mock sent RFCOMM frame.");
            EnqueueMessage(BuildMockResponse(json, binary));
#endif
        }

        public void OnBtStatus(string message)
        {
            EnqueueStatus(message);
        }

        public void OnBtError(string message)
        {
            EnqueueError(message);
        }

        public void OnBtMessage(string responseJson)
        {
            EnqueueMessage(responseJson);
        }

        private void Update()
        {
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

        private void Enqueue(Action action)
        {
            lock (queueLock)
            {
                mainThreadQueue.Enqueue(action);
            }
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

        private static string UnescapeSimpleJson(string value)
        {
            return value.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", "\n").Replace("\\r", "\r").Replace("\\t", "\t");
        }
    }
}
