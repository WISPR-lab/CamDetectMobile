using System;
using System.Collections;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.BluetoothDebug
{
    public class BluetoothRfcommDebugController : MonoBehaviour
    {
        private const string PrefMac = "BluetoothRfcommDebug.MacAddress";
        private const string PrefUuid = "BluetoothRfcommDebug.ServiceUuid";
        private const string PrefToken = "BluetoothRfcommDebug.Token";
        private const string PrefBinarySize = "BluetoothRfcommDebug.BinarySize";

        [Header("Input Fields")]
        public InputField macAddressInput;
        public InputField serviceUuidInput;
        public InputField tokenInput;
        public InputField echoInput;
        public InputField binarySizeInput;

        [Header("Status")]
        public Text connectionStateText;
        public Text logText;
        public ScrollRect logScrollRect;

        [Header("Buttons")]
        public Button requestPermissionsButton;
        public Button connectButton;
        public Button serverInfoButton;
        public Button pingButton;
        public Button echoButton;
        public Button binarySha256Button;
        public Button disconnectButton;
        public Button clearLogButton;

        private BluetoothRfcommClient client;
        private string pendingBinarySha256;
        private string pendingBinaryRequestId;
        private Coroutine disconnectCoroutine;

        private void Awake()
        {
            client = GetComponent<BluetoothRfcommClient>();
            if (!client)
            {
                client = gameObject.AddComponent<BluetoothRfcommClient>();
            }

            client.OnStatus += HandleStatus;
            client.OnError += HandleError;
            client.OnMessage += HandleMessage;
            client.Initialize(gameObject);

            LoadPrefs();
            WireButtons();
            AppendLog("Debug scene ready. RFCOMM UUID: " + RfcommDebugProtocol.DefaultServiceUuid);
            RefreshConnectionState();
        }

        private void OnDestroy()
        {
            SavePrefs();
            if (client)
            {
                client.OnStatus -= HandleStatus;
                client.OnError -= HandleError;
                client.OnMessage -= HandleMessage;
            }
        }

        private void Update()
        {
            RefreshConnectionState();
        }

        private void LoadPrefs()
        {
            if (macAddressInput) macAddressInput.text = PlayerPrefs.GetString(PrefMac, string.Empty);
            if (serviceUuidInput) serviceUuidInput.text = PlayerPrefs.GetString(PrefUuid, RfcommDebugProtocol.DefaultServiceUuid);
            if (tokenInput) tokenInput.text = PlayerPrefs.GetString(PrefToken, string.Empty);
            if (echoInput && string.IsNullOrEmpty(echoInput.text)) echoInput.text = "hello from Unity";
            if (binarySizeInput) binarySizeInput.text = PlayerPrefs.GetInt(PrefBinarySize, 1024).ToString(CultureInfo.InvariantCulture);
        }

        private void SavePrefs()
        {
            if (macAddressInput) PlayerPrefs.SetString(PrefMac, macAddressInput.text.Trim());
            if (serviceUuidInput) PlayerPrefs.SetString(PrefUuid, serviceUuidInput.text.Trim());
            if (tokenInput) PlayerPrefs.SetString(PrefToken, tokenInput.text);
            if (binarySizeInput && int.TryParse(binarySizeInput.text, out int size)) PlayerPrefs.SetInt(PrefBinarySize, Mathf.Max(0, size));
            PlayerPrefs.Save();
        }

        private void WireButtons()
        {
            BindButton(requestPermissionsButton, "Request Permissions", RequestPermissions);
            BindButton(connectButton, "Connect", Connect);
            BindButton(serverInfoButton, "Server Info", SendServerInfo);
            BindButton(pingButton, "Ping", SendPing);
            BindButton(echoButton, "Echo", SendEcho);
            BindButton(binarySha256Button, "Binary SHA256 Test", SendBinarySha256);
            BindButton(disconnectButton, "Disconnect", Disconnect);
            BindButton(clearLogButton, "Clear Log", ClearLog);
        }

        private void BindButton(Button button, string label, UnityEngine.Events.UnityAction action)
        {
            if (!button)
            {
                AppendLog("ERROR: Missing button reference: " + label);
                return;
            }

            button.onClick.RemoveListener(action);
            button.onClick.AddListener(() =>
            {
                Debug.Log("[BluetoothRfcommDebug] Button clicked: " + label);
                action.Invoke();
            });
        }

        private void RequestPermissions()
        {
            AppendLog("Requesting Android Bluetooth permissions.");
            client.RequestRequiredPermissions();
        }

        private void Connect()
        {
            SavePrefs();

            string mac = macAddressInput ? macAddressInput.text.Trim() : string.Empty;
            string uuid = serviceUuidInput ? serviceUuidInput.text.Trim() : RfcommDebugProtocol.DefaultServiceUuid;

            if (string.IsNullOrEmpty(mac))
            {
                AppendLog("ERROR: Enter the paired Raspberry Pi Bluetooth MAC address first.");
                return;
            }

            AppendLog("Connecting to " + mac + " with UUID " + uuid);
            client.Connect(mac, uuid);
        }

        private void SendServerInfo()
        {
            AppendLog("Button: Server Info");
            SendRequest(RfcommDebugProtocol.ServerInfo(ReadToken()));
        }

        private void SendPing()
        {
            AppendLog("Button: Ping");
            SendRequest(RfcommDebugProtocol.Ping(ReadToken()));
        }

        private void SendEcho()
        {
            AppendLog("Button: Echo");
            string text = echoInput ? echoInput.text : string.Empty;
            SendRequest(RfcommDebugProtocol.Echo(text, ReadToken()));
        }

        private void SendBinarySha256()
        {
            AppendLog("Button: Binary SHA256 Test");
            int size = 1024;
            if (binarySizeInput && !int.TryParse(binarySizeInput.text, NumberStyles.Integer, CultureInfo.InvariantCulture, out size))
            {
                size = 1024;
            }

            size = Mathf.Clamp(size, 0, 4 * 1024 * 1024);
            if (binarySizeInput) binarySizeInput.text = size.ToString(CultureInfo.InvariantCulture);
            SavePrefs();

            RfcommDebugProtocol.RequestFrame request = RfcommDebugProtocol.BinarySha256(size, ReadToken());
            pendingBinarySha256 = request.LocalSha256;
            pendingBinaryRequestId = request.Id;
            AppendLog("Local binary SHA-256 for " + size + " bytes: " + pendingBinarySha256);
            SendRequest(request);
        }

        private void Disconnect()
        {
            AppendLog("Button: Disconnect");
            if (disconnectCoroutine != null)
            {
                StopCoroutine(disconnectCoroutine);
            }

            disconnectCoroutine = StartCoroutine(CloseThenDisconnectCoroutine());
        }

        private void ClearLog()
        {
            if (logText) logText.text = string.Empty;
            Debug.Log("[BluetoothRfcommDebug] Log cleared.");
        }

        private void SendRequest(RfcommDebugProtocol.RequestFrame request)
        {
            if (!client.IsConnected())
            {
                AppendLog("ERROR: Not connected.");
                return;
            }

            AppendLog("Sending " + request.Operation + " id=" + request.Id);
            client.SendFrame(request.Json, request.Binary);
        }

        private IEnumerator CloseThenDisconnectCoroutine()
        {
            if (client.IsConnected())
            {
                SendRequest(RfcommDebugProtocol.Close(ReadToken()));
                yield return new WaitForSeconds(0.25f);
            }

            client.Disconnect();
            disconnectCoroutine = null;
        }

        private string ReadToken()
        {
            return tokenInput ? tokenInput.text : string.Empty;
        }

        private void HandleStatus(string message)
        {
            AppendLog("STATUS: " + message);
        }

        private void HandleError(string message)
        {
            AppendLog("ERROR: " + message);
        }

        private void HandleMessage(string responseJson)
        {
            AppendLog("RESPONSE: " + responseJson);

            if (!string.IsNullOrEmpty(pendingBinarySha256)
                && (string.IsNullOrEmpty(pendingBinaryRequestId) || responseJson.Contains(pendingBinaryRequestId))
                && RfcommDebugProtocol.TryExtractSha256Digest(responseJson, out string serverDigest))
            {
                bool matches = string.Equals(pendingBinarySha256, serverDigest, StringComparison.OrdinalIgnoreCase);
                AppendLog(matches
                    ? "Binary SHA-256 MATCH: " + serverDigest
                    : "Binary SHA-256 MISMATCH. local=" + pendingBinarySha256 + " server=" + serverDigest);
                pendingBinarySha256 = null;
                pendingBinaryRequestId = null;
            }
        }

        private void RefreshConnectionState()
        {
            bool connected = client && client.IsConnected();
            if (connectionStateText)
            {
                connectionStateText.text = connected ? "Connected" : "Disconnected";
                connectionStateText.color = connected ? new Color(0.1f, 0.55f, 0.2f) : new Color(0.65f, 0.12f, 0.12f);
            }
        }

        private void AppendLog(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + message;
            if (logText)
            {
                logText.text += line + "\n";
                Canvas.ForceUpdateCanvases();
                if (logScrollRect)
                {
                    logScrollRect.verticalNormalizedPosition = 0f;
                }
            }

            Debug.Log("[BluetoothRfcommDebug] " + line);
        }
    }
}
