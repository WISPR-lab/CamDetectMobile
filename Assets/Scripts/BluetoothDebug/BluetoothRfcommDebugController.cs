using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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
        public int maxOnScreenLogLines = 200;
        public int maxOnScreenLogChars = 50000;

        [Header("Buttons")]
        public Button requestPermissionsButton;
        public Button connectButton;
        public Button serverInfoButton;
        public Button pingButton;
        public Button echoButton;
        public Button binarySha256Button;
        public Button disconnectButton;
        public Button clearLogButton;

        [Header("Bluetooth Config")]
        public CamDetectBluetoothConfig bluetoothConfig;

        [Header("Detection Smoke Test Fields")]
        public InputField sessionIdInput;
        public InputField notesInput;
        public InputField snifferInterfaceInput;
        public InputField sampleRateInput;
        public InputField uploadScheduleInput;
        public InputField firstActionDelayInput;
        public InputField actionIntervalInput;
        public InputField actionDurationInput;
        public Toggle autoAnalyzeAfterUploadToggle;
        public Toggle stopSnifferAfterRunToggle;

        [Header("Detection Smoke Test Status")]
        public Text currentSessionText;
        public Text requestStateText;
        public Text currentT0Text;
        public Text pairUploadProgressText;

        [Header("Detection Smoke Test Buttons")]
        public Button healthButton;
        public Button createSessionButton;
        public Button startSnifferButton;
        public Button uploadFakeActionButton;
        public Button runScheduledSmokeTestButton;
        public Button analyzeSessionButton;
        public Button getResultsButton;
        public Button stopSnifferButton;
        public Button debugFilesButton;

        private BluetoothRfcommClient client;
        private string pendingBinarySha256;
        private string pendingBinaryRequestId;
        private Coroutine disconnectCoroutine;
        private Coroutine scheduledSmokeTestCoroutine;
        private readonly StringBuilder logBuilder = new StringBuilder(8192);
        private int logLineCount;

        private string currentSessionId;
        private long snifferT0UnixMs;
        private double snifferStartRealtimeSec;
        private bool snifferRunning;
        private bool smokeTestRunning;
        private int uploadIndex;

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
            client.OnConnected += HandleConnected;
            client.OnDisconnected += HandleDisconnected;
            client.OnFrameSent += HandleFrameSent;
            client.OnFrameSendError += HandleFrameSendError;
            client.Initialize(gameObject);

            LoadPrefs();
            RepairLogLayout();
            WireButtons();
            AppendLog("Debug scene ready. RFCOMM UUID: " + RfcommDebugProtocol.DefaultServiceUuid);
            RefreshSmokeTestStateText();
            RefreshConnectionState();
        }

        private void Start()
        {
            TryAutoConnectFromConfig();
        }

        private void OnDestroy()
        {
            SavePrefs();
            if (client)
            {
                client.OnStatus -= HandleStatus;
                client.OnError -= HandleError;
                client.OnMessage -= HandleMessage;
                client.OnConnected -= HandleConnected;
                client.OnDisconnected -= HandleDisconnected;
                client.OnFrameSent -= HandleFrameSent;
                client.OnFrameSendError -= HandleFrameSendError;
            }
        }

        private void Update()
        {
            RefreshConnectionState();
        }

        private void LoadPrefs()
        {
            string configMac = bluetoothConfig ? bluetoothConfig.DefaultRpiBluetoothMac : string.Empty;
            string configUuid = bluetoothConfig && !string.IsNullOrWhiteSpace(bluetoothConfig.DefaultServiceUuid)
                ? bluetoothConfig.DefaultServiceUuid
                : RfcommDebugProtocol.DefaultServiceUuid;
            string configToken = bluetoothConfig ? bluetoothConfig.DefaultToken : "dev123";

            string savedMac = PlayerPrefs.GetString(PrefMac, string.Empty);
            if (macAddressInput) macAddressInput.text = string.IsNullOrWhiteSpace(savedMac) ? configMac : savedMac;
            if (serviceUuidInput) serviceUuidInput.text = PlayerPrefs.GetString(PrefUuid, configUuid);
            if (tokenInput) tokenInput.text = PlayerPrefs.GetString(PrefToken, configToken);
            if (echoInput && string.IsNullOrEmpty(echoInput.text)) echoInput.text = "hello from Unity";
            if (binarySizeInput) binarySizeInput.text = PlayerPrefs.GetInt(PrefBinarySize, 1024).ToString(CultureInfo.InvariantCulture);
            if (sampleRateInput && string.IsNullOrWhiteSpace(sampleRateInput.text)) sampleRateInput.text = "1.0";
            if (uploadScheduleInput && string.IsNullOrWhiteSpace(uploadScheduleInput.text)) uploadScheduleInput.text = "60,120,180";
            if (firstActionDelayInput && string.IsNullOrWhiteSpace(firstActionDelayInput.text)) firstActionDelayInput.text = "10";
            if (actionIntervalInput && string.IsNullOrWhiteSpace(actionIntervalInput.text)) actionIntervalInput.text = "20";
            if (actionDurationInput && string.IsNullOrWhiteSpace(actionDurationInput.text)) actionDurationInput.text = "5";
            if (stopSnifferAfterRunToggle) stopSnifferAfterRunToggle.isOn = true;

            AppendLog("Bluetooth MAC source: " + (string.IsNullOrWhiteSpace(savedMac) ? "config/default" : "PlayerPrefs override"));
            if (bluetoothConfig && bluetoothConfig.HideAdvancedConnectionFields)
            {
                if (serviceUuidInput) serviceUuidInput.gameObject.SetActive(false);
                if (tokenInput) tokenInput.gameObject.SetActive(false);
                AppendLog("Advanced connection fields hidden by Bluetooth config.");
            }
        }

        private void SavePrefs()
        {
            if (macAddressInput) PlayerPrefs.SetString(PrefMac, macAddressInput.text.Trim());
            if (serviceUuidInput) PlayerPrefs.SetString(PrefUuid, serviceUuidInput.text.Trim());
            if (tokenInput) PlayerPrefs.SetString(PrefToken, tokenInput.text.Trim());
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
            BindButton(healthButton, "Health", SendHealth);
            BindButton(createSessionButton, "Create Session", CreateSession);
            BindButton(startSnifferButton, "Start Sniffer", StartSniffer);
            BindButton(uploadFakeActionButton, "Upload Fake Action Pair Now", UploadFakeActionPairNow);
            BindButton(runScheduledSmokeTestButton, "Run Scheduled Smoke Test", RunScheduledSmokeTest);
            BindButton(analyzeSessionButton, "Analyze Session", AnalyzeSession);
            BindButton(getResultsButton, "Get Results", GetResults);
            BindButton(stopSnifferButton, "Stop Sniffer", StopSniffer);
            BindButton(debugFilesButton, "Debug Files", DebugFiles);
        }

        private void BindButton(Button button, string label, UnityEngine.Events.UnityAction action)
        {
            if (!button)
            {
                AppendLog("ERROR: Missing button reference: " + label);
                return;
            }

            button.interactable = true;
            if (button.targetGraphic)
            {
                button.targetGraphic.raycastTarget = true;
            }

            Text[] childTexts = button.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < childTexts.Length; i++)
            {
                childTexts[i].raycastTarget = false;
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
            AppendLog("Button: Request Permissions; state=" + client.GetDebugState());
            AppendLog("Requesting Android Bluetooth permissions.");
            client.RequestRequiredPermissions();
        }

        private void Connect()
        {
            AppendLog("Button: Connect; state=" + client.GetDebugState());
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
            AppendLog("Button: Server Info; state=" + client.GetDebugState());
            SendBluetoothRequest(RfcommDebugProtocol.ServerInfo(ReadToken()), null, 30f);
        }

        private void SendPing()
        {
            AppendLog("Button: Ping; state=" + client.GetDebugState());
            SendBluetoothRequest(RfcommDebugProtocol.Ping(ReadToken()), null, 30f);
        }

        private void SendEcho()
        {
            AppendLog("Button: Echo; state=" + client.GetDebugState());
            string text = echoInput ? echoInput.text : string.Empty;
            SendBluetoothRequest(RfcommDebugProtocol.Echo(text, ReadToken()), null, 30f);
        }

        private void SendBinarySha256()
        {
            AppendLog("Button: Binary SHA256 Test; state=" + client.GetDebugState());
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
            SendBluetoothRequest(request, null, 60f);
        }

        private void Disconnect()
        {
            AppendLog("Button: Disconnect; state=" + client.GetDebugState());
            if (disconnectCoroutine != null)
            {
                StopCoroutine(disconnectCoroutine);
            }

            disconnectCoroutine = StartCoroutine(CloseThenDisconnectCoroutine());
        }

        private void ClearLog()
        {
            logBuilder.Length = 0;
            logLineCount = 0;
            if (logText) logText.text = string.Empty;
            AppendLog("Log cleared. Button/UI event path works.");
        }

        private string SendBluetoothRequest(RfcommDebugProtocol.RequestFrame request, Action<RfcommResponse> onDone, float timeoutSeconds = 60f)
        {
            int jsonLength = string.IsNullOrEmpty(request.Json) ? 0 : request.Json.Length;
            int jsonByteLength = string.IsNullOrEmpty(request.Json) ? 0 : Encoding.UTF8.GetByteCount(request.Json);
            int binaryLength = request.Binary == null ? 0 : request.Binary.Length;
            string token = ReadToken();
            AppendLog("Request queued op=" + request.Operation + " id=" + request.Id
                + " jsonChars=" + jsonLength
                + " jsonUtf8Bytes=" + jsonByteLength
                + " binaryBytes=" + binaryLength
                + " tokenPresent=" + (!string.IsNullOrEmpty(token) ? "true" : "false")
                + " tokenLength=" + token.Length
                + " connectedState=" + client.GetDebugState());
            AppendLog("Request JSON preview=" + ShortJsonPreview(request.Json));
            SetRequestState("Sending op=" + request.Operation + " id=" + request.Id);

            if (!client.IsConnected())
            {
                AppendLog("ERROR: Not connected. " + client.GetDebugState());
                SetRequestState("Not connected for op=" + request.Operation);
                onDone?.Invoke(new RfcommResponse
                {
                    Id = request.Id,
                    Operation = request.Operation,
                    Ok = false,
                    Status = 0,
                    Error = "Not connected",
                    RawJson = string.Empty,
                    BodyRawJson = string.Empty
                });
                return null;
            }

            string requestId = client.SendRequest(request, response =>
            {
                AppendResponseSummary(response);
                SetRequestState("Response op=" + response.Operation + " id=" + response.Id + " ok=" + response.Ok + " status=" + response.Status);
                onDone?.Invoke(response);
            }, timeoutSeconds);
            AppendLog("Request handed to Java writer op=" + request.Operation + " id=" + request.Id + ". Waiting for FRAME SENT CALLBACK.");
            return requestId;
        }

        private IEnumerator CloseThenDisconnectCoroutine()
        {
            if (client.IsConnected())
            {
                SendBluetoothRequest(RfcommDebugProtocol.Close(ReadToken()), null, 5f);
                yield return new WaitForSeconds(0.25f);
            }

            client.Disconnect();
            disconnectCoroutine = null;
        }

        private string ReadToken()
        {
            string token = tokenInput ? tokenInput.text.Trim() : string.Empty;
            if (tokenInput)
            {
                PlayerPrefs.SetString(PrefToken, token);
                PlayerPrefs.Save();
            }

            return token;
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
            AppendLog("RESPONSE: " + BuildResponseLogSummary(responseJson));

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

        private void HandleConnected(string message)
        {
            AppendLog("CONNECTED CALLBACK: " + message);
        }

        private void HandleDisconnected(string message)
        {
            AppendLog("DISCONNECTED CALLBACK: " + message);
        }

        private void HandleFrameSent(string message)
        {
            AppendLog("FRAME SENT CALLBACK: " + message);
        }

        private void HandleFrameSendError(string message)
        {
            AppendLog("FRAME SEND ERROR CALLBACK: " + message);
        }

        private void CreateSession()
        {
            AppendLog("Button: Create Session; state=" + client.GetDebugState());
            StartCoroutine(CreateSessionCoroutine(null));
        }

        private IEnumerator CreateSessionCoroutine(Action<bool> done)
        {
            string token = ReadToken();
            if (string.IsNullOrEmpty(token))
            {
                AppendLog("WARNING: Token is empty. If RPi was started with --token, session.create will return 401.");
            }

            string requestedSessionId = sessionIdInput ? sessionIdInput.text.Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(requestedSessionId))
            {
                requestedSessionId = "bt-test-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                if (sessionIdInput) sessionIdInput.text = requestedSessionId;
            }

            string notes = notesInput ? notesInput.text : "Unity Bluetooth RFCOMM smoke test";
            RfcommResponse response = null;
            yield return SendAndWait(RfcommDebugProtocol.SessionCreate(requestedSessionId, notes, token), r => response = r, 60f);

            bool ok = response != null && response.Ok;
            if (ok && RfcommResponse.TryGetStringField(response.RawJson, "session_id", out string sessionId))
            {
                currentSessionId = sessionId;
                if (sessionIdInput) sessionIdInput.text = sessionId;
                AppendLog("Created RFCOMM session: " + currentSessionId);
            }
            else
            {
                AppendLog("ERROR: session.create failed: " + DescribeResponse(response));
            }

            RefreshSmokeTestStateText();
            done?.Invoke(ok);
        }

        private void StartSniffer()
        {
            AppendLog("Button: Start Sniffer; state=" + client.GetDebugState());
            StartCoroutine(StartSnifferCoroutine(null));
        }

        private IEnumerator StartSnifferCoroutine(Action<bool> done)
        {
            string iface = snifferInterfaceInput ? snifferInterfaceInput.text.Trim() : string.Empty;
            RfcommResponse response = null;
            yield return SendAndWait(RfcommDebugProtocol.SnifferStart(iface, ReadToken()), r => response = r, 60f);

            bool ok = response != null && response.Ok;
            if (ok && RfcommResponse.TryGetLongField(response.RawJson, "sniffer_t0_unix_ms", out long t0))
            {
                snifferT0UnixMs = t0;
                snifferStartRealtimeSec = Time.realtimeSinceStartupAsDouble;
                snifferRunning = true;
                AppendLog("Sniffer started. sniffer_t0_unix_ms=" + snifferT0UnixMs + " realtime=" + snifferStartRealtimeSec.ToString("0.###", CultureInfo.InvariantCulture));
            }
            else
            {
                AppendLog("ERROR: sniffer.start failed or missing sniffer_t0_unix_ms: " + DescribeResponse(response));
            }

            RefreshSmokeTestStateText();
            done?.Invoke(ok);
        }

        private void UploadFakeActionPairNow()
        {
            AppendLog("Button: Upload Fake Action Pair Now; state=" + client.GetDebugState());
            double elapsed = snifferRunning ? Time.realtimeSinceStartupAsDouble - snifferStartRealtimeSec : 0;
            StartCoroutine(UploadFakeActionPairCoroutine(elapsed, "manual-upload", null));
        }

        private IEnumerator UploadFakeActionPairCoroutine(double elapsedSeconds, string tag, Action<bool> done)
        {
            if (!EnsureSessionAndSnifferReady())
            {
                done?.Invoke(false);
                yield break;
            }

            float sampleRate = ReadFloat(sampleRateInput, 1f);
            double firstDelay = ReadDouble(firstActionDelayInput, 10.0);
            double interval = ReadDouble(actionIntervalInput, 20.0);
            double duration = ReadDouble(actionDurationInput, 5.0);
            double safeElapsed = Math.Max(0.0, elapsedSeconds);

            float[] samples = FakeActionSignalGenerator.BuildCumulativeActionSignal(safeElapsed, sampleRate, firstDelay, interval, duration);
            byte[] actionBytes = FakeActionSignalGenerator.FloatArrayToLittleEndianBytes(samples);
            string filename = "action_" + Math.Ceiling(safeElapsed).ToString("0", CultureInfo.InvariantCulture) + "s.bin";
            string metadata = FakeActionSignalGenerator.BuildMetadataJson(
                snifferT0UnixMs,
                sampleRate,
                filename,
                tag,
                safeElapsed,
                firstDelay,
                interval,
                duration);

            uploadIndex++;
            RefreshSmokeTestStateText();
            AppendLog("Uploading cumulative fake action uploadIndex=" + uploadIndex
                + " elapsed=" + safeElapsed.ToString("0.###", CultureInfo.InvariantCulture)
                + " samples=" + samples.Length
                + " bytes=" + actionBytes.Length
                + " t0=" + snifferT0UnixMs);

            RfcommResponse response = null;
            yield return SendAndWait(RfcommDebugProtocol.SessionUploadAction(currentSessionId, filename, metadata, actionBytes, ReadToken()), r => response = r, 120f);

            bool ok = response != null && response.Ok;
            if (ok)
            {
                RfcommResponse.TryGetStringField(response.RawJson, "pair_id", out string pairId);
                RfcommResponse.TryGetStringField(response.RawJson, "action_file", out string actionFile);
                RfcommResponse.TryGetStringField(response.RawJson, "network_file", out string networkFile);
                RfcommResponse.TryGetStringField(response.RawJson, "capture_snapshot_file", out string snapshotFile);
                AppendLog("Upload complete pair_id=" + (pairId ?? "(unknown)")
                    + " action_file=" + (actionFile ?? "(unknown)")
                    + " network_file=" + (networkFile ?? "(unknown)")
                    + " capture_snapshot_file=" + (snapshotFile ?? "(unknown)"));
            }
            else
            {
                AppendLog("ERROR: session.upload_action failed: " + DescribeResponse(response));
            }

            RefreshSmokeTestStateText();
            done?.Invoke(ok);
        }

        private void RunScheduledSmokeTest()
        {
            AppendLog("Button: Run Scheduled Smoke Test; state=" + client.GetDebugState());
            if (smokeTestRunning)
            {
                AppendLog("Smoke test already running.");
                return;
            }

            if (scheduledSmokeTestCoroutine != null)
            {
                StopCoroutine(scheduledSmokeTestCoroutine);
            }

            scheduledSmokeTestCoroutine = StartCoroutine(RunScheduledSmokeTestCoroutine());
        }

        private IEnumerator RunScheduledSmokeTestCoroutine()
        {
            smokeTestRunning = true;
            RefreshSmokeTestStateText();

            bool ok = true;
            if (string.IsNullOrEmpty(currentSessionId))
            {
                yield return CreateSessionCoroutine(result => ok = result);
                if (!ok)
                {
                    yield return FinishSmokeTest(false);
                    yield break;
                }
            }

            if (ok && !snifferRunning)
            {
                yield return StartSnifferCoroutine(result => ok = result);
                if (!ok)
                {
                    yield return FinishSmokeTest(false);
                    yield break;
                }
            }

            List<double> schedule = ParseScheduleSeconds();
            AppendLog("Scheduled smoke test upload seconds: " + FormatSchedule(schedule));
            for (int i = 0; ok && i < schedule.Count; i++)
            {
                double target = schedule[i];
                while (smokeTestRunning && snifferRunning && Time.realtimeSinceStartupAsDouble - snifferStartRealtimeSec < target)
                {
                    double elapsed = Time.realtimeSinceStartupAsDouble - snifferStartRealtimeSec;
                    if (pairUploadProgressText)
                    {
                        pairUploadProgressText.text = "Waiting for upload " + (i + 1) + "/" + schedule.Count
                            + " target=" + target.ToString("0.#", CultureInfo.InvariantCulture)
                            + " elapsed=" + elapsed.ToString("0.#", CultureInfo.InvariantCulture);
                    }
                    yield return null;
                }

                if (!smokeTestRunning || !snifferRunning)
                {
                    ok = false;
                    break;
                }

                double uploadElapsed = Math.Max(target, Time.realtimeSinceStartupAsDouble - snifferStartRealtimeSec);
                bool uploadOk = false;
                yield return UploadFakeActionPairCoroutine(uploadElapsed, "scheduled-" + (i + 1), result => uploadOk = result);
                ok = uploadOk;

                if (ok && autoAnalyzeAfterUploadToggle && autoAnalyzeAfterUploadToggle.isOn)
                {
                    bool analyzeOk = false;
                    yield return AnalyzeSessionCoroutine(result => analyzeOk = result);
                    ok = analyzeOk;
                }
            }

            if (ok && stopSnifferAfterRunToggle && stopSnifferAfterRunToggle.isOn)
            {
                yield return StopSnifferCoroutine(null);
            }

            yield return FinishSmokeTest(ok);
        }

        private IEnumerator FinishSmokeTest(bool ok)
        {
            smokeTestRunning = false;
            scheduledSmokeTestCoroutine = null;
            AppendLog(ok ? "Scheduled smoke test complete." : "Scheduled smoke test stopped or failed.");
            RefreshSmokeTestStateText();
            yield break;
        }

        private void AnalyzeSession()
        {
            AppendLog("Button: Analyze Session; state=" + client.GetDebugState());
            StartCoroutine(AnalyzeSessionCoroutine(null));
        }

        private IEnumerator AnalyzeSessionCoroutine(Action<bool> done)
        {
            if (!EnsureSessionReady())
            {
                done?.Invoke(false);
                yield break;
            }

            RfcommResponse response = null;
            yield return SendAndWait(RfcommDebugProtocol.SessionAnalyze(currentSessionId, ReadToken()), r => response = r, 300f);
            bool ok = response != null && response.Ok;
            AppendLog(ok ? "Analyze Session ok: " + Truncate(response.RawJson, 1000) : "ERROR: Analyze Session failed: " + DescribeResponse(response));
            done?.Invoke(ok);
        }

        private void GetResults()
        {
            AppendLog("Button: Get Results; state=" + client.GetDebugState());
            StartCoroutine(GetResultsCoroutine());
        }

        private IEnumerator GetResultsCoroutine()
        {
            if (!EnsureSessionReady())
            {
                yield break;
            }

            RfcommResponse response = null;
            yield return SendAndWait(RfcommDebugProtocol.SessionResults(currentSessionId, ReadToken()), r => response = r, 120f);
            if (response != null && response.Ok)
            {
                string summary = BuildResponseLogSummary(response.RawJson);
                Debug.Log("[BluetoothRfcommDebug] session.results received: " + summary);
                AppendLog("Results: " + summary);
            }
            else
            {
                AppendLog("ERROR: session.results failed: " + DescribeResponse(response));
            }
        }

        private void StopSniffer()
        {
            AppendLog("Button: Stop Sniffer; state=" + client.GetDebugState());
            StartCoroutine(StopSnifferCoroutine(null));
        }

        private IEnumerator StopSnifferCoroutine(Action<bool> done)
        {
            RfcommResponse response = null;
            yield return SendAndWait(RfcommDebugProtocol.SnifferStop(ReadToken()), r => response = r, 60f);
            bool ok = response != null && response.Ok;
            snifferRunning = false;
            AppendLog(ok ? "Sniffer stopped." : "ERROR: sniffer.stop failed: " + DescribeResponse(response));
            RefreshSmokeTestStateText();
            done?.Invoke(ok);
        }

        private void DebugFiles()
        {
            AppendLog("Button: Debug Files; state=" + client.GetDebugState());
            StartCoroutine(DebugFilesCoroutine());
        }

        private void SendHealth()
        {
            AppendLog("Button: Health; state=" + client.GetDebugState());
            SendBluetoothRequest(RfcommDebugProtocol.Health(ReadToken()), response =>
            {
                AppendLog(response != null && response.Ok
                    ? "Health ok: " + Truncate(response.RawJson, 1000)
                    : "ERROR: health failed: " + DescribeResponse(response));
            }, 30f);
        }

        private IEnumerator DebugFilesCoroutine()
        {
            if (!EnsureSessionReady())
            {
                yield break;
            }

            RfcommResponse response = null;
            yield return SendAndWait(RfcommDebugProtocol.SessionDebugFiles(currentSessionId, ReadToken()), r => response = r, 60f);
            AppendLog(response != null && response.Ok
                ? "Debug files: " + Truncate(response.RawJson, 4000)
                : "ERROR: session.debug_files failed: " + DescribeResponse(response));
        }

        private IEnumerator SendAndWait(RfcommDebugProtocol.RequestFrame request, Action<RfcommResponse> onDone, float timeoutSeconds)
        {
            bool completed = false;
            RfcommResponse captured = null;
            string requestId = SendBluetoothRequest(request, response =>
            {
                captured = response;
                completed = true;
            }, timeoutSeconds);

            if (string.IsNullOrEmpty(requestId))
            {
                onDone?.Invoke(captured);
                yield break;
            }

            while (!completed)
            {
                yield return null;
            }

            onDone?.Invoke(captured);
        }

        private bool EnsureSessionReady()
        {
            if (string.IsNullOrWhiteSpace(currentSessionId) && sessionIdInput)
            {
                currentSessionId = sessionIdInput.text.Trim();
            }

            if (!string.IsNullOrWhiteSpace(currentSessionId))
            {
                return true;
            }

            AppendLog("ERROR: No current session. Press Create Session first.");
            return false;
        }

        private bool EnsureSessionAndSnifferReady()
        {
            if (!EnsureSessionReady())
            {
                return false;
            }

            if (snifferT0UnixMs <= 0 || !snifferRunning)
            {
                AppendLog("ERROR: Sniffer is not running or missing sniffer_t0_unix_ms. Press Start Sniffer first.");
                return false;
            }

            return true;
        }

        private void RefreshSmokeTestStateText()
        {
            if (currentSessionText)
            {
                currentSessionText.text = "Session: " + (string.IsNullOrEmpty(currentSessionId) ? "(none)" : currentSessionId);
            }

            if (requestStateText && string.IsNullOrEmpty(requestStateText.text))
            {
                requestStateText.text = "Request: idle";
            }

            if (currentT0Text)
            {
                currentT0Text.text = "Sniffer t0: " + (snifferT0UnixMs > 0 ? snifferT0UnixMs.ToString(CultureInfo.InvariantCulture) : "(none)");
            }

            if (pairUploadProgressText)
            {
                pairUploadProgressText.text = "Uploads: " + uploadIndex + " running=" + smokeTestRunning + " sniffer=" + snifferRunning;
            }
        }

        private void TryAutoConnectFromConfig()
        {
            if (!bluetoothConfig || !bluetoothConfig.AutoConnectOnStart)
            {
                return;
            }

            string mac = macAddressInput ? macAddressInput.text.Trim() : bluetoothConfig.DefaultRpiBluetoothMac;
            string uuid = serviceUuidInput ? serviceUuidInput.text.Trim() : bluetoothConfig.DefaultServiceUuid;
            if (string.IsNullOrWhiteSpace(mac))
            {
                AppendLog("AutoConnectOnStart enabled but no default/override MAC is configured.");
                return;
            }

            AppendLog("AutoConnectOnStart using MAC=" + mac + " UUID=" + uuid);
            if (!client.HasRequiredPermissions())
            {
                AppendLog("AutoConnectOnStart requesting permissions before connect.");
                client.RequestRequiredPermissions();
            }

            client.Connect(mac, string.IsNullOrWhiteSpace(uuid) ? RfcommDebugProtocol.DefaultServiceUuid : uuid);
        }

        private List<double> ParseScheduleSeconds()
        {
            string text = uploadScheduleInput ? uploadScheduleInput.text : "60,120,180";
            List<double> values = new List<double>();
            string[] parts = text.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                if (double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value >= 0)
                {
                    values.Add(value);
                }
            }

            if (values.Count == 0)
            {
                values.Add(60);
                values.Add(120);
                values.Add(180);
            }

            values.Sort();
            return values;
        }

        private static string FormatSchedule(List<double> schedule)
        {
            if (schedule == null || schedule.Count == 0)
            {
                return string.Empty;
            }

            string[] parts = new string[schedule.Count];
            for (int i = 0; i < schedule.Count; i++)
            {
                parts[i] = schedule[i].ToString("0.###", CultureInfo.InvariantCulture);
            }

            return string.Join(",", parts);
        }

        private static float ReadFloat(InputField field, float fallback)
        {
            if (field && float.TryParse(field.text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && value > 0)
            {
                return value;
            }

            return fallback;
        }

        private static double ReadDouble(InputField field, double fallback)
        {
            if (field && double.TryParse(field.text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            {
                return value;
            }

            return fallback;
        }

        private void AppendResponseSummary(RfcommResponse response)
        {
            if (response == null)
            {
                AppendLog("Response callback: null response");
                return;
            }

            AppendLog("Response op=" + response.Operation
                + " id=" + response.Id
                + " ok=" + response.Ok
                + " status=" + response.Status
                + " error=" + (string.IsNullOrEmpty(response.Error) ? "null" : response.Error));
            if (response.Status == 401)
            {
                AppendAuthError401();
            }
        }

        private void AppendAuthError401()
        {
            AppendLog("AUTH ERROR 401: token missing or wrong.");
            AppendLog("RPi was probably started with --token dev123.");
            AppendLog("Enter dev123 in the token field, or restart the RPi gateway without --token for lab testing.");
        }

        private void SetRequestState(string message)
        {
            if (requestStateText)
            {
                requestStateText.text = "Request: " + message;
            }
        }

        private static string DescribeResponse(RfcommResponse response)
        {
            if (response == null)
            {
                return "null response";
            }

            return "ok=" + response.Ok
                + " status=" + response.Status
                + " error=" + (string.IsNullOrEmpty(response.Error) ? "null" : response.Error)
                + " raw=" + Truncate(response.RawJson, 1000);
        }

        private static string BuildResponseLogSummary(string rawJson)
        {
            if (string.IsNullOrEmpty(rawJson))
            {
                return "(empty)";
            }

            RfcommResponse response = RfcommResponse.ParseTopLevel(rawJson);
            string op = string.IsNullOrWhiteSpace(response.Operation) ? "(unknown)" : response.Operation;
            if (op != "session.results" && rawJson.Length <= 2000)
            {
                return rawJson;
            }

            string bodyJson = string.IsNullOrWhiteSpace(response.BodyRawJson) ? rawJson : response.BodyRawJson;
            RfcommResponse.TryGetStringField(bodyJson, "session_id", out string sessionId);
            RfcommResponse.TryGetStringField(bodyJson, "status", out string resultStatus);
            int deviceCount = Regex.Matches(bodyJson, "\"device_id\"\\s*:").Count;
            int monitoringCount = Regex.Matches(bodyJson, "\"monitoring\"\\s*:\\s*\"Monitoring\"", RegexOptions.IgnoreCase).Count;

            return "op=" + op
                + " ok=" + response.Ok
                + " status=" + response.Status
                + " session_id=" + (string.IsNullOrWhiteSpace(sessionId) ? "(unknown)" : sessionId)
                + " resultStatus=" + (string.IsNullOrWhiteSpace(resultStatus) ? "(unknown)" : resultStatus)
                + " rawChars=" + rawJson.Length
                + " bodyChars=" + bodyJson.Length
                + " deviceCount=" + deviceCount
                + " monitoringCount=" + monitoringCount
                + " preview=" + Truncate(rawJson, 800);
        }

        private static string Truncate(string value, int maxChars)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxChars)
            {
                return value ?? string.Empty;
            }

            return value.Substring(0, maxChars) + "...";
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
                RepairLogLayout();
                logBuilder.AppendLine(line);
                logLineCount++;
                TrimOnScreenLog();
                logText.text = logBuilder.ToString();
                ResizeLogContent();
                Canvas.ForceUpdateCanvases();
                if (logScrollRect)
                {
                    logScrollRect.verticalNormalizedPosition = 0f;
                }
            }

            Debug.Log("[BluetoothRfcommDebug] " + line);
        }

        private void TrimOnScreenLog()
        {
            int maxLines = Mathf.Max(20, maxOnScreenLogLines);
            int maxChars = Mathf.Clamp(maxOnScreenLogChars, 4096, 60000);

            while (logLineCount > maxLines && logBuilder.Length > 0)
            {
                RemoveOldestLogLine();
            }

            while (logBuilder.Length > maxChars && logBuilder.Length > 0)
            {
                if (!RemoveOldestLogLine())
                {
                    int removeChars = logBuilder.Length - maxChars;
                    logBuilder.Remove(0, Mathf.Clamp(removeChars, 0, logBuilder.Length));
                    break;
                }
            }
        }

        private bool RemoveOldestLogLine()
        {
            if (logBuilder.Length == 0)
            {
                logLineCount = 0;
                return false;
            }

            int newlineIndex = -1;
            for (int i = 0; i < logBuilder.Length; i++)
            {
                if (logBuilder[i] == '\n')
                {
                    newlineIndex = i;
                    break;
                }
            }

            if (newlineIndex < 0)
            {
                logBuilder.Length = 0;
                logLineCount = 0;
                return false;
            }

            logBuilder.Remove(0, newlineIndex + 1);
            logLineCount = Mathf.Max(0, logLineCount - 1);
            return true;
        }

        private void RepairLogLayout()
        {
            if (!logText)
            {
                return;
            }

            logText.alignment = TextAnchor.UpperLeft;
            logText.horizontalOverflow = HorizontalWrapMode.Wrap;
            logText.verticalOverflow = VerticalWrapMode.Overflow;
            logText.raycastTarget = false;

            RectTransform textRect = logText.rectTransform;
            textRect.anchorMin = new Vector2(0f, 1f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.pivot = new Vector2(0f, 1f);
            textRect.anchoredPosition = Vector2.zero;
            textRect.offsetMin = new Vector2(0f, textRect.offsetMin.y);
            textRect.offsetMax = new Vector2(0f, textRect.offsetMax.y);

            if (logScrollRect && logScrollRect.content)
            {
                RectTransform content = logScrollRect.content;
                content.anchorMin = new Vector2(0f, 1f);
                content.anchorMax = new Vector2(1f, 1f);
                content.pivot = new Vector2(0f, 1f);
                content.anchoredPosition = Vector2.zero;
            }
        }

        private void ResizeLogContent()
        {
            if (!logText)
            {
                return;
            }

            Canvas.ForceUpdateCanvases();
            RectTransform viewport = logScrollRect ? logScrollRect.viewport : null;
            float width = viewport ? Mathf.Max(80f, viewport.rect.width - 8f) : Mathf.Max(80f, logText.rectTransform.rect.width);
            if (width <= 100f)
            {
                width = Mathf.Max(220f, Screen.width - 96f);
            }

            float height = Mathf.Max(160f, logText.preferredHeight + 24f);

            RectTransform textRect = logText.rectTransform;
            textRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            textRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);

            if (logScrollRect && logScrollRect.content)
            {
                logScrollRect.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                logScrollRect.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            }
        }

        private static string ShortJsonPreview(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return string.Empty;
            }

            string compact = json.Replace('\n', ' ').Replace('\r', ' ');
            compact = Regex.Replace(compact, "\"token\"\\s*:\\s*\"[^\"]*\"", "\"token\":\"<redacted>\"");
            return compact.Length > 200 ? compact.Substring(0, 200) + "..." : compact;
        }
    }
}
