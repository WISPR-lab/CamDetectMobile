using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CamDetect.BluetoothDebug;
using UnityEngine;
using UnityEngine.Events;

[Serializable]
public class BluetoothMonitorServerStringEvent : UnityEvent<string> { }

public class BluetoothMonitorServerClient : MonoBehaviour
{
    public const string PrefRpiBluetoothMac = "CamDetect.RpiIntegration.RpiBluetoothMac";
    public const string PrefServiceUuid = "CamDetect.RpiIntegration.ServiceUuid";
    public const string PrefToken = "CamDetect.RpiIntegration.Token";
    public const string PrefSnifferInterface = "CamDetect.RpiIntegration.SnifferInterface";

    [Header("Bluetooth RFCOMM")]
    public string rpiBluetoothMac = "";
    public string serviceUuid = RfcommDebugProtocol.DefaultServiceUuid;
    public string token = "dev123";
    public string snifferInterface = "wlan1";
    public bool autoConnectOnStart;
    public bool connectBeforeRequests = true;

    [Header("Requests")]
    public int requestTimeoutSeconds = 120;
    public int resultsTimeoutSeconds = 300;
    public int analyzeTimeoutSeconds = 600;
    public int connectTimeoutSeconds = 30;
    public float defaultSampleRateHz = 1f;
    public int defaultDtMs = 1000;
    public bool defaultReachMaxInterval;
    public bool requestCompactResults = true;
    public bool verboseLogging = true;

    [Header("Events")]
    public BluetoothMonitorServerStringEvent OnConnected = new BluetoothMonitorServerStringEvent();
    public BluetoothMonitorServerStringEvent OnDisconnected = new BluetoothMonitorServerStringEvent();
    public BluetoothMonitorServerStringEvent OnStatus = new BluetoothMonitorServerStringEvent();
    public BluetoothMonitorServerStringEvent OnError = new BluetoothMonitorServerStringEvent();
    public BluetoothMonitorServerStringEvent OnSessionCreated = new BluetoothMonitorServerStringEvent();
    public BluetoothMonitorServerStringEvent OnSnifferStarted = new BluetoothMonitorServerStringEvent();
    public BluetoothMonitorServerStringEvent OnUploadCompleted = new BluetoothMonitorServerStringEvent();
    public BluetoothMonitorServerStringEvent OnAnalysisCompleted = new BluetoothMonitorServerStringEvent();
    public BluetoothMonitorServerStringEvent OnResultsReceived = new BluetoothMonitorServerStringEvent();

    private BluetoothRfcommClient client;
    private bool initialized;
    private bool waitingForConnect;
    private string lastConnectMessage;
    private string lastConnectError;
    private readonly CamDetect.MultiRoomPrototype.MultiRoomCaptureStartBarrier captureStartBarrier = new();

    public string RpiBluetoothMac
    {
        get => rpiBluetoothMac;
        set => rpiBluetoothMac = (value ?? string.Empty).Trim();
    }

    public string ServiceUuid
    {
        get => string.IsNullOrWhiteSpace(serviceUuid) ? RfcommDebugProtocol.DefaultServiceUuid : serviceUuid.Trim();
        set => serviceUuid = string.IsNullOrWhiteSpace(value) ? RfcommDebugProtocol.DefaultServiceUuid : value.Trim();
    }

    public string Token
    {
        get => token ?? string.Empty;
        set => token = value ?? string.Empty;
    }

    public string SnifferInterface
    {
        get => string.IsNullOrWhiteSpace(snifferInterface) ? "wlan1" : snifferInterface.Trim();
        set => snifferInterface = string.IsNullOrWhiteSpace(value) ? "wlan1" : value.Trim();
    }

    public bool IsConnected => client != null && client.IsConnected();
    public string LastError { get; private set; }
    public long LastSnifferT0UnixMs { get; private set; }

    private void Awake()
    {
        EnsureClient();
        ApplySavedConfigFromPlayerPrefs();
    }

    private void Start()
    {
        if (autoConnectOnStart)
        {
            StartCoroutine(EnsureConnected(null));
        }
    }

    private void OnDestroy()
    {
        if (!client)
        {
            return;
        }

        client.OnStatus -= HandleClientStatus;
        client.OnError -= HandleClientError;
        client.OnConnected -= HandleClientConnected;
        client.OnDisconnected -= HandleClientDisconnected;
        client.OnFrameSent -= HandleFrameSent;
        client.OnFrameSendError -= HandleFrameSendError;
        client.OnMessage -= HandleCaptureWireMessage;
    }

    public void RequestRequiredPermissions()
    {
        EnsureClient();
        client.RequestRequiredPermissions();
    }

    public void RequestPermissions()
    {
        RequestRequiredPermissions();
    }

    public void ApplyConfig(
        string mac,
        string uuid,
        string tokenValue,
        string interfaceName,
        bool saveToPlayerPrefs)
    {
        RpiBluetoothMac = mac;
        ServiceUuid = uuid;
        Token = tokenValue;
        SnifferInterface = interfaceName;

        if (saveToPlayerPrefs)
        {
            SaveConfigToPlayerPrefs();
        }

        ReportStatus("Applied Bluetooth config"
            + " mac=" + (string.IsNullOrWhiteSpace(RpiBluetoothMac) ? "(empty)" : RpiBluetoothMac)
            + " uuid=" + ServiceUuid
            + " interface=" + SnifferInterface
            + " token_present=" + (!string.IsNullOrWhiteSpace(Token))
            + " token_length=" + Token.Length
            + " client=" + GetGameObjectPath(gameObject));
    }

    public void ApplySavedConfigFromPlayerPrefs()
    {
        if (PlayerPrefs.HasKey(PrefRpiBluetoothMac))
            RpiBluetoothMac = PlayerPrefs.GetString(PrefRpiBluetoothMac, RpiBluetoothMac);
        if (PlayerPrefs.HasKey(PrefServiceUuid))
            ServiceUuid = PlayerPrefs.GetString(PrefServiceUuid, ServiceUuid);
        if (PlayerPrefs.HasKey(PrefToken))
            Token = PlayerPrefs.GetString(PrefToken, Token);
        if (PlayerPrefs.HasKey(PrefSnifferInterface))
            SnifferInterface = PlayerPrefs.GetString(PrefSnifferInterface, SnifferInterface);

        ReportStatus("Loaded Bluetooth config"
            + " mac=" + (string.IsNullOrWhiteSpace(RpiBluetoothMac) ? "(empty)" : RpiBluetoothMac)
            + " uuid=" + ServiceUuid
            + " interface=" + SnifferInterface
            + " token_present=" + (!string.IsNullOrWhiteSpace(Token))
            + " token_length=" + Token.Length
            + " client=" + GetGameObjectPath(gameObject));
    }

    public void SaveConfigToPlayerPrefs()
    {
        PlayerPrefs.SetString(PrefRpiBluetoothMac, RpiBluetoothMac);
        PlayerPrefs.SetString(PrefServiceUuid, ServiceUuid);
        PlayerPrefs.SetString(PrefToken, Token);
        PlayerPrefs.SetString(PrefSnifferInterface, SnifferInterface);
        PlayerPrefs.Save();

        ReportStatus("Saved Bluetooth config"
            + " mac=" + (string.IsNullOrWhiteSpace(RpiBluetoothMac) ? "(empty)" : RpiBluetoothMac)
            + " uuid=" + ServiceUuid
            + " interface=" + SnifferInterface
            + " token_present=" + (!string.IsNullOrWhiteSpace(Token))
            + " token_length=" + Token.Length);
    }

    public void Connect()
    {
        StartCoroutine(EnsureConnected(null));
    }

    public void Disconnect()
    {
        EnsureClient();
        client.Disconnect();
    }

    public IEnumerator EnsureConnected(Action<bool, string> cb)
    {
        EnsureClient();

        if (client.IsConnected())
        {
            cb?.Invoke(true, "Already connected.");
            yield break;
        }

        if (string.IsNullOrWhiteSpace(rpiBluetoothMac))
        {
            string error = "RPi Bluetooth MAC is empty.";
            ReportError(error);
            cb?.Invoke(false, error);
            yield break;
        }

        if (!client.HasBluetoothSupport())
        {
            string error = "Bluetooth Classic RFCOMM is not supported on this device.";
            ReportError(error);
            cb?.Invoke(false, error);
            yield break;
        }

        if (!client.HasRequiredPermissions())
        {
            ReportStatus("Requesting Bluetooth permissions before RFCOMM connect.");
            client.RequestRequiredPermissions();

            float permissionDeadline = Time.realtimeSinceStartup + Mathf.Max(1f, connectTimeoutSeconds);
            while (!client.HasRequiredPermissions() && Time.realtimeSinceStartup < permissionDeadline)
            {
                yield return null;
            }

            if (!client.HasRequiredPermissions())
            {
                string error = "Missing Bluetooth permission after request. Grant BLUETOOTH_CONNECT and try again.";
                ReportError(error);
                cb?.Invoke(false, error);
                yield break;
            }
        }

        waitingForConnect = true;
        lastConnectMessage = string.Empty;
        lastConnectError = string.Empty;
        string uuid = ServiceUuid;
        ReportStatus("Connecting RFCOMM mac=" + rpiBluetoothMac.Trim() + " uuid=" + uuid);
        client.Connect(rpiBluetoothMac.Trim(), uuid);

        float deadline = Time.realtimeSinceStartup + Mathf.Max(1f, connectTimeoutSeconds);
        while (Time.realtimeSinceStartup < deadline)
        {
            if (client.IsConnected())
            {
                waitingForConnect = false;
                string message = string.IsNullOrEmpty(lastConnectMessage) ? "Connected." : lastConnectMessage;
                cb?.Invoke(true, message);
                yield break;
            }

            if (!string.IsNullOrEmpty(lastConnectError))
            {
                waitingForConnect = false;
                cb?.Invoke(false, lastConnectError);
                yield break;
            }

            yield return null;
        }

        waitingForConnect = false;
        string timeout = "Timed out waiting for RFCOMM connection after " + connectTimeoutSeconds + "s.";
        ReportError(timeout);
        cb?.Invoke(false, timeout);
    }

    public IEnumerator Health(Action<bool, string> cb)
    {
        yield return SendRequest(RfcommDebugProtocol.Health(ReadToken()), (ok, msg, _) => cb?.Invoke(ok, msg), 30f);
    }

    public IEnumerator ServerInfo(Action<bool, string> cb, Action<string> requestCreated = null,
        Action<string, string> responseReceived = null)
    {
        var request = RfcommDebugProtocol.ServerInfo(ReadToken());
        requestCreated?.Invoke(request.Id);
        yield return SendRequest(request, (ok, msg, response) =>
        {
            responseReceived?.Invoke(response?.Id ?? "", response?.Operation ?? "");
            cb?.Invoke(ok, msg);
        }, 30f);
    }

    public IEnumerator Ping(Action<bool, string> cb)
    {
        yield return SendRequest(RfcommDebugProtocol.Ping(ReadToken()), (ok, msg, _) => cb?.Invoke(ok, msg), 30f);
    }

    public IEnumerator CreateSession(Action<bool, string> cb)
    {
        yield return CreateSession(null, null, cb);
    }

    public IEnumerator CreateSession(string clientSessionId, string notes, Action<bool, string> cb)
    {
        yield return SendRequest(
            RfcommDebugProtocol.SessionCreate(clientSessionId, notes, ReadToken()),
            (ok, msg, response) =>
            {
                if (!ok)
                {
                    cb?.Invoke(false, msg);
                    return;
                }

                if (!RfcommResponse.TryGetStringField(response.RawJson, "session_id", out string sessionId)
                    || string.IsNullOrEmpty(sessionId))
                {
                    cb?.Invoke(false, "session.create succeeded but response did not include session_id: " + response.RawJson);
                    return;
                }

                OnSessionCreated.Invoke(sessionId);
                cb?.Invoke(true, sessionId);
            },
            60f);
    }

    public IEnumerator StartSniffer(Action<bool, string> cb, string interfaceName = null)
    {
        yield return StartSniffing(cb, interfaceName);
    }

    public IEnumerator SnifferStatus(Action<bool, string> cb, Action<string> requestCreated = null,
        Action<string, string> responseReceived = null)
    {
        var request = RfcommDebugProtocol.SnifferStatus(ReadToken());
        requestCreated?.Invoke(request.Id);
        yield return SendRequest(
            request,
            (ok, msg, response) =>
            {
                responseReceived?.Invoke(response?.Id ?? "", response?.Operation ?? "");
                if (ok && response != null
                    && RfcommResponse.TryGetLongField(response.RawJson, "sniffer_t0_unix_ms", out long t0))
                {
                    LastSnifferT0UnixMs = t0;
                }

                cb?.Invoke(ok, msg);
            },
            60f);
    }

    public IEnumerator StartSniffing(Action<bool, string> cb, string interfaceName = null)
    {
        string iface = string.IsNullOrWhiteSpace(interfaceName) ? snifferInterface : interfaceName;
        yield return SendRequest(
            RfcommDebugProtocol.SnifferStart(iface, ReadToken()),
            (ok, msg, response) =>
            {
                if (ok)
                {
                    if (RfcommResponse.TryGetLongField(response.RawJson, "sniffer_t0_unix_ms", out long t0))
                    {
                        LastSnifferT0UnixMs = t0;
                    }

                    OnSnifferStarted.Invoke(response.RawJson);
                }

                cb?.Invoke(ok, msg);
            },
            60f);
    }

    public IEnumerator StopSniffer(Action<bool, string> cb)
    {
        yield return StopSniffing(cb);
    }

    public IEnumerator StopSniffing(Action<bool, string> cb)
    {
        yield return SendRequest(RfcommDebugProtocol.SnifferStop(ReadToken()), (ok, msg, _) => cb?.Invoke(ok, msg), 60f);
    }

    public IEnumerator UploadActionSignal(
        string sessionId,
        string metadataJson,
        byte[] actionBin,
        Action<bool, string> cb)
    {
        string filename = ExtractMetadataString(metadataJson, "action_file", "action.bin");
        string enrichedMetadata = EnsureMetadataDefaults(metadataJson, filename, null);
        yield return UploadActionBinary(sessionId, filename, enrichedMetadata, actionBin, cb);
    }

    public IEnumerator UploadActionBinary(
        string sessionId,
        string filename,
        string metadataJson,
        byte[] actionBytes,
        Action<bool, string> cb)
    {
        string safeFilename = string.IsNullOrWhiteSpace(filename) ? "action.bin" : filename.Trim();
        string enrichedMetadata = EnsureMetadataDefaults(metadataJson, safeFilename, null);
        yield return SendRequest(
            RfcommDebugProtocol.SessionUploadAction(sessionId, safeFilename, enrichedMetadata, actionBytes, ReadToken()),
            (ok, msg, response) =>
            {
                if (ok)
                {
                    OnUploadCompleted.Invoke(response.RawJson);
                }

                cb?.Invoke(ok, msg);
            },
            Mathf.Max(60f, requestTimeoutSeconds));
    }

    public IEnumerator UploadActionBinary(
        string sessionId,
        byte[] actionBytes,
        string filename,
        string tag,
        long t0UnixMs,
        float sampleRateHz,
        int dtMs,
        bool reachMaxInterval,
        Action<bool, string> cb)
    {
        string safeFilename = string.IsNullOrWhiteSpace(filename) ? "action.bin" : filename.Trim();
        string metadata = BuildActionMetadataJson(
            t0UnixMs,
            sampleRateHz,
            dtMs,
            safeFilename,
            tag,
            reachMaxInterval);
        yield return UploadActionBinary(sessionId, safeFilename, metadata, actionBytes, cb);
    }

    public IEnumerator Analyze(string sessionId, Action<bool, string> cb)
    {
        yield return AnalyzeSession(sessionId, cb);
    }

    public IEnumerator AnalyzeSession(string sessionId, Action<bool, string> cb)
    {
        yield return SendRequest(
            RfcommDebugProtocol.SessionAnalyze(sessionId, ReadToken()),
            (ok, msg, response) =>
            {
                if (ok)
                {
                    OnAnalysisCompleted.Invoke(response.RawJson);
                }

                cb?.Invoke(ok, msg);
            },
            Mathf.Max(60f, analyzeTimeoutSeconds));
    }

    public IEnumerator GetResults(string sessionId, Action<bool, string> cb)
    {
        yield return SendRequest(
            RfcommDebugProtocol.SessionResults(sessionId, ReadToken(), requestCompactResults),
            (ok, msg, response) =>
            {
                if (ok)
                {
                    string bodyJson = !string.IsNullOrWhiteSpace(response.BodyRawJson) ? response.BodyRawJson : msg;
                    string summary = BuildResultsSummary(sessionId, bodyJson, response.RawJson, response.Status);
                    OnResultsReceived.Invoke(summary);
                    ReportStatus(summary);
                }

                cb?.Invoke(ok, msg);
            },
            Mathf.Max(120f, resultsTimeoutSeconds));
    }

    public IEnumerator DebugFiles(string sessionId, Action<bool, string> cb)
    {
        yield return SendRequest(RfcommDebugProtocol.SessionDebugFiles(sessionId, ReadToken()), (ok, msg, _) => cb?.Invoke(ok, msg), 60f);
    }

    public IEnumerator PollResultsUntilReady(
        string sessionId,
        float timeoutSec,
        float pollIntervalSec,
        Action<bool, string> cb)
    {
        float t0 = Time.realtimeSinceStartup;
        float safePoll = Mathf.Max(0.1f, pollIntervalSec);
        bool retriedAfterTransportDisconnect = false;

        while (true)
        {
            if (Time.realtimeSinceStartup - t0 > timeoutSec)
            {
                cb?.Invoke(false, "Timeout waiting for Bluetooth RFCOMM results after " + timeoutSec.ToString("0", CultureInfo.InvariantCulture) + "s");
                yield break;
            }

            bool got = false;
            string json = string.Empty;
            yield return GetResults(sessionId, (ok, msg) =>
            {
                got = ok;
                json = msg;
            });

            if (!got)
            {
                if (IsTransportDisconnect(json) && !retriedAfterTransportDisconnect)
                {
                    retriedAfterTransportDisconnect = true;
                    ReportError("session.results failed due to transport disconnect; reconnecting once before retry. error=" + Truncate(json, 600));
                    bool reconnectOk = false;
                    string reconnectMsg = string.Empty;
                    yield return EnsureConnected((ok, msg) =>
                    {
                        reconnectOk = ok;
                        reconnectMsg = msg;
                    });

                    if (!reconnectOk)
                    {
                        cb?.Invoke(false, "session.results transport disconnected and reconnect failed: " + reconnectMsg);
                        yield break;
                    }

                    yield return new WaitForSeconds(safePoll);
                    continue;
                }

                cb?.Invoke(false, "session.results request failed: " + Truncate(json, 1200));
                yield break;
            }
            ResultsResponseDTO dto = null;
            try
            {
                dto = JsonUtility.FromJson<ResultsResponseDTO>(json);
            }
            catch
            {
                // Treat malformed result JSON as a non-terminal response below.
            }

            string status = dto != null ? dto.status : null;
            int deviceCount = GetResultDeviceCount(dto);
            ReportStatus("session.results poll response: status=" + (status ?? "null")
                + " resultJsonChars=" + (json == null ? 0 : json.Length)
                + " deviceCount=" + deviceCount);

            if (IsTerminalStatus(status))
            {
                cb?.Invoke(true, json);
                yield break;
            }

            if (!IsPendingStatus(status))
            {
                cb?.Invoke(false, "Non-pending status='" + (status ?? "null") + "' with body: " + json);
                yield break;
            }

            yield return new WaitForSeconds(safePoll);
        }
    }

    public bool TryUpdateSharedMacStateFromResultsJson(string resultsJson, out string error)
    {
        error = null;
        if (!TryExtractClfSpikeMacs(resultsJson, out List<string> monitoringMacs, out List<string> tbdMacs, out error))
        {
            return false;
        }

        MonitoringSharedState.UpdateFromServer(monitoringMacs, tbdMacs);
        return true;
    }

    public bool TryExtractClfSpikeMacs(
        string resultsJson,
        out List<string> monitoringMacs,
        out List<string> tbdMacs,
        out string error)
    {
        monitoringMacs = new List<string>();
        tbdMacs = new List<string>();
        error = null;

        if (string.IsNullOrEmpty(resultsJson))
        {
            error = "Empty resultsJson";
            return false;
        }

        ResultsResponseDTO dto;
        try
        {
            dto = JsonUtility.FromJson<ResultsResponseDTO>(resultsJson);
        }
        catch (Exception ex)
        {
            error = "Json parse failed: " + ex.Message;
            return false;
        }

        if (HasCompactResults(dto))
        {
            ExtractCompactMacs(dto, monitoringMacs, tbdMacs);
            return true;
        }

        if (dto == null || dto.results == null || dto.results.devices == null)
        {
            error = "Missing results.devices in response JSON";
            return false;
        }

        foreach (DeviceDTO dev in dto.results.devices)
        {
            if (dev == null || string.IsNullOrEmpty(dev.device_id))
            {
                continue;
            }

            AlgoOutDTO spike = dev.algorithms != null ? dev.algorithms.ClfSpike : null;
            string status = spike != null ? spike.monitoring : null;
            if (string.IsNullOrEmpty(status))
            {
                continue;
            }

            if (status.Trim().Equals("Monitoring", StringComparison.OrdinalIgnoreCase))
            {
                monitoringMacs.Add(dev.device_id);
            }
            else if (status.Trim().Equals("TBD", StringComparison.OrdinalIgnoreCase))
            {
                tbdMacs.Add(dev.device_id);
            }
        }

        return true;
    }

    private static bool HasCompactResults(ResultsResponseDTO dto)
    {
        return dto != null
            && (dto.compact
                || dto.devices != null
                || dto.monitoring_macs != null
                || dto.tbd_macs != null
                || dto.device_count > 0);
    }

    private static void ExtractCompactMacs(ResultsResponseDTO dto, List<string> monitoringMacs, List<string> tbdMacs)
    {
        AddMacs(monitoringMacs, dto.monitoring_macs);
        AddMacs(tbdMacs, dto.tbd_macs);

        if (dto.devices == null)
        {
            return;
        }

        foreach (CompactResultDeviceDTO dev in dto.devices)
        {
            if (dev == null)
            {
                continue;
            }

            string mac = !string.IsNullOrWhiteSpace(dev.mac) ? dev.mac : dev.device_id;
            if (string.IsNullOrWhiteSpace(mac))
            {
                continue;
            }

            if (dev.monitoring || IsMonitoringStatus(dev.status) || IsMonitoringStatus(dev.clfspike_monitoring))
            {
                AddMac(monitoringMacs, mac);
            }
            else if (IsTbdStatus(dev.status) || IsTbdStatus(dev.clfspike_monitoring) || IsTbdStatus(dev.fused_monitoring))
            {
                AddMac(tbdMacs, mac);
            }
        }
    }

    private static void AddMacs(List<string> target, string[] macs)
    {
        if (macs == null)
        {
            return;
        }

        foreach (string mac in macs)
        {
            AddMac(target, mac);
        }
    }

    private static void AddMac(List<string> target, string mac)
    {
        if (target == null || string.IsNullOrWhiteSpace(mac))
        {
            return;
        }

        foreach (string existing in target)
        {
            if (string.Equals(existing, mac, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        target.Add(mac);
    }

    private static bool IsMonitoringStatus(string status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return false;
        }

        string value = status.Trim();
        return value.Equals("Monitoring", StringComparison.OrdinalIgnoreCase)
            || value.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTbdStatus(string status)
    {
        return !string.IsNullOrWhiteSpace(status)
            && status.Trim().Equals("TBD", StringComparison.OrdinalIgnoreCase);
    }

    public IEnumerator SendCaptureValidationRequest(CamDetect.MultiRoomPrototype.CaptureWireRequest packet, Action<string> completed, Action<string> observed = null,
        Action<CamDetect.MultiRoomPrototype.CaptureTransportFailure> transportFailed = null)
    {
        // CaptureWireRequest enforces the exact runtime allowlist. Reuse the same
        // correlation, native frame writer and diagnostics as the existing client.
        var frame = new RfcommDebugProtocol.RequestFrame
        {
            Id = packet.Id, Operation = packet.Operation,
            Json = packet.WithToken(ReadToken(), SnifferInterface), Binary = packet.Binary
        };
        bool startsCapture = packet.Operation == "sniffer.start";
        yield return SendRequest(frame, (ok, message, response) =>
        {
            if (!string.IsNullOrWhiteSpace(response?.RawJson)) { completed?.Invoke(response.RawJson); return; }
            // Native timeout/disconnect replies intentionally have no RawJson.
            // Do not feed an empty string to the strict server object parser or
            // fabricate a rejected server acknowledgement for an uncertain send.
            if (transportFailed == null) { completed?.Invoke(null); return; }
            string reason = response?.Error ?? message ?? "";
            transportFailed(reason.StartsWith("TIMEOUT ", StringComparison.Ordinal) || reason.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0
                ? CamDetect.MultiRoomPrototype.CaptureTransportFailure.Timeout : CamDetect.MultiRoomPrototype.CaptureTransportFailure.ConnectionLost);
        }, packet.TimeoutSeconds,
            startsCapture ? () => captureStartBarrier.BeforeNativeStart(frame.Id) : (Action)null,
            response => { if (startsCapture) captureStartBarrier.WireResponse(response?.Id, response?.Operation, !string.IsNullOrEmpty(response?.RawJson)); observed?.Invoke(response?.RawJson); },
            startsCapture ? () => captureStartBarrier.NativeRequestNotQueued(frame.Id) : (Action)null);
    }

    public void SendCaptureCleanupRequest(CamDetect.MultiRoomPrototype.CaptureWireRequest packet, Action<string> completed)
    {
        EnsureClient();
        if (captureStartBarrier.WaitingForNativeStart)
            ReportStatus("[MultiRoomCapture] cleanup_waiting_for_start_flush op=" + packet.Operation + " request_id=" + packet.Id);
        captureStartBarrier.AfterStartTransmission(() => DispatchCaptureCleanupRequest(packet, completed));
    }

    private void DispatchCaptureCleanupRequest(CamDetect.MultiRoomPrototype.CaptureWireRequest packet, Action<string> completed)
    {
        var frame = new RfcommDebugProtocol.RequestFrame
        { Id = packet.Id, Operation = packet.Operation, Json = packet.WithToken(ReadToken(), SnifferInterface), Binary = packet.Binary };
        if (client.IsConnected())
        {
            // Queue the native write immediately, including inside OnApplicationPause.
            // Its correlation callback is independent of the ordinary coroutine owner.
            client.SendRequest(frame, response => completed?.Invoke(response?.RawJson), 40f);
        }
        else StartCoroutine(SendRequest(frame, (ok, message, response) => completed?.Invoke(response?.RawJson), 40f));
    }

    private IEnumerator SendRequest(
        RfcommDebugProtocol.RequestFrame request,
        Action<bool, string, RfcommResponse> cb,
        float timeoutSeconds,
        Action beforeNativeSend = null,
        Action<RfcommResponse> responseObserved = null,
        Action nativeRequestNotQueued = null)
    {
        EnsureClient();

        if (connectBeforeRequests && !client.IsConnected())
        {
            bool connected = false;
            string connectMsg = string.Empty;
            yield return EnsureConnected((ok, msg) =>
            {
                connected = ok;
                connectMsg = msg;
            });

            if (!connected)
            {
                cb?.Invoke(false, "Bluetooth connect failed before " + request.Operation + ": " + connectMsg, null);
                yield break;
            }
        }

        ReportStatus("RFCOMM request op=" + request.Operation + " id=" + request.Id
            + " jsonBytes=" + Encoding.UTF8.GetByteCount(request.Json ?? string.Empty)
            + " binaryBytes=" + (request.Binary == null ? 0 : request.Binary.Length));

        bool completed = false;
        RfcommResponse captured = null;
        beforeNativeSend?.Invoke();
        string requestId = client.SendRequest(request, response =>
        {
            responseObserved?.Invoke(response);
            captured = response;
            completed = true;
        }, Mathf.Max(1f, timeoutSeconds));

        if (string.IsNullOrEmpty(requestId))
        {
            nativeRequestNotQueued?.Invoke();
            string error = captured != null ? DescribeResponse(captured) : "RFCOMM request was not queued.";
            cb?.Invoke(false, error, captured);
            yield break;
        }

        float localDeadline = Time.realtimeSinceStartup + Mathf.Max(2f, timeoutSeconds + 2f);
        while (!completed && Time.realtimeSinceStartup < localDeadline)
        {
            yield return null;
        }

        if (!completed)
        {
            cb?.Invoke(false, "Unity timed out waiting for local RFCOMM callback op=" + request.Operation + " id=" + request.Id, null);
            yield break;
        }

        bool ok = captured != null && captured.Ok;
        string bodyJson = captured != null && !string.IsNullOrWhiteSpace(captured.BodyRawJson)
            ? captured.BodyRawJson
            : (captured != null ? captured.RawJson : string.Empty);
        if (captured != null)
        {
            ReportStatus("RFCOMM response op=" + request.Operation
                + " id=" + request.Id
                + " ok=" + captured.Ok
                + " status=" + captured.Status
                + " rawChars=" + (captured.RawJson == null ? 0 : captured.RawJson.Length)
                + " bodyChars=" + (captured.BodyRawJson == null ? 0 : captured.BodyRawJson.Length));
        }
        string message = ok ? bodyJson : DescribeResponse(captured);
        cb?.Invoke(ok, message, captured);
    }

    private void EnsureClient()
    {
        if (initialized)
        {
            return;
        }

        client = GetComponent<BluetoothRfcommClient>();
        if (!client)
        {
            client = gameObject.AddComponent<BluetoothRfcommClient>();
        }

        client.OnStatus += HandleClientStatus;
        client.OnError += HandleClientError;
        client.OnConnected += HandleClientConnected;
        client.OnDisconnected += HandleClientDisconnected;
        client.OnFrameSent += HandleFrameSent;
        client.OnFrameSendError += HandleFrameSendError;
        client.OnMessage += HandleCaptureWireMessage;
        client.Initialize(gameObject);
        initialized = true;
    }

    private void HandleClientStatus(string message)
    {
        ReportStatus(message);
    }

    private void HandleClientError(string message)
    {
        if (waitingForConnect)
        {
            lastConnectError = message;
        }

        ReportError(message);
    }

    private void HandleClientConnected(string message)
    {
        lastConnectMessage = message;
        OnConnected.Invoke(message ?? string.Empty);
        ReportStatus("Connected: " + message);
    }

    private void HandleClientDisconnected(string message)
    {
        OnDisconnected.Invoke(message ?? string.Empty);
        ReportStatus("Disconnected: " + message);
    }

    private void HandleFrameSent(string message)
    {
        captureStartBarrier.NativeFrameCompleted(message);
        ReportStatus("FRAME SENT: " + message);
    }

    private void HandleFrameSendError(string message)
    {
        captureStartBarrier.NativeFrameCompleted(message);
        ReportError("FRAME SEND ERROR: " + message);
    }

    private void HandleCaptureWireMessage(string message)
    {
        if (!captureStartBarrier.WaitingForNativeStart || string.IsNullOrEmpty(message)) return;
        var response = RfcommResponse.ParseTopLevel(message);
        captureStartBarrier.WireResponse(response.Id, response.Operation, true);
    }

    private void ReportStatus(string message)
    {
        string safe = MaskBluetoothDiagnostic(message);
        OnStatus.Invoke(safe);
        if (verboseLogging)
        {
            Debug.Log("[BluetoothMonitorServerClient] " + safe);
        }
    }

    private void ReportError(string message)
    {
        string safe = MaskBluetoothDiagnostic(message);
        LastError = safe;
        OnError.Invoke(safe);
        Debug.LogError("[BluetoothMonitorServerClient] " + safe);
    }

    private static string MaskBluetoothDiagnostic(string message) => Regex.Replace(
        Regex.Replace(message ?? "", @"(?i)(?:[0-9a-f]{2}:){4}([0-9a-f]{2}:[0-9a-f]{2})", "**:**:**:**:$1"),
        @"(?i)(?:[0-9a-f]{2}_){4}([0-9a-f]{2}_[0-9a-f]{2})", "**_**_**_**_$1");

    private string ReadToken()
    {
        return string.IsNullOrWhiteSpace(token) ? string.Empty : token.Trim();
    }

    private string EnsureMetadataDefaults(string metadataJson, string filename, string tag)
    {
        string json = string.IsNullOrWhiteSpace(metadataJson) ? "{}" : metadataJson.Trim();
        if (!json.StartsWith("{", StringComparison.Ordinal) || !json.EndsWith("}", StringComparison.Ordinal))
        {
            json = "{}";
        }

        List<string> additions = new List<string>();
        long fallbackT0 = LastSnifferT0UnixMs > 0 ? LastSnifferT0UnixMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        AddJsonNumberDefault(additions, json, "t0_unix_ms", fallbackT0.ToString(CultureInfo.InvariantCulture));
        AddJsonStringDefault(additions, json, "action_file", filename);
        AddJsonStringDefault(additions, json, "filename", filename);
        AddJsonNumberDefault(additions, json, "sample_rate_hz", defaultSampleRateHz.ToString("0.###", CultureInfo.InvariantCulture));
        AddJsonNumberDefault(additions, json, "dt_ms", defaultDtMs.ToString(CultureInfo.InvariantCulture));
        AddJsonBoolDefault(additions, json, "ReachMaxInterval", defaultReachMaxInterval);
        if (!string.IsNullOrWhiteSpace(tag))
        {
            AddJsonStringDefault(additions, json, "tag", tag);
        }

        if (additions.Count == 0)
        {
            return json;
        }

        string inner = json.Substring(1, json.Length - 2).Trim();
        if (inner.Length == 0)
        {
            return "{" + string.Join(",", additions) + "}";
        }

        return "{" + inner + "," + string.Join(",", additions) + "}";
    }

    private static string BuildActionMetadataJson(
        long t0UnixMs,
        float sampleRateHz,
        int dtMs,
        string filename,
        string tag,
        bool reachMaxInterval)
    {
        return "{"
            + "\"schema_version\":1"
            + ",\"t0_unix_ms\":" + t0UnixMs.ToString(CultureInfo.InvariantCulture)
            + ",\"sample_rate_hz\":" + Mathf.Max(0.001f, sampleRateHz).ToString("0.###", CultureInfo.InvariantCulture)
            + ",\"dt_ms\":" + Mathf.Max(1, dtMs).ToString(CultureInfo.InvariantCulture)
            + ",\"action_file\":\"" + RfcommDebugProtocol.EscapeJson(filename) + "\""
            + ",\"filename\":\"" + RfcommDebugProtocol.EscapeJson(filename) + "\""
            + ",\"tag\":\"" + RfcommDebugProtocol.EscapeJson(tag ?? string.Empty) + "\""
            + ",\"ReachMaxInterval\":" + (reachMaxInterval ? "true" : "false")
            + "}";
    }

    private static void AddJsonStringDefault(List<string> additions, string json, string fieldName, string value)
    {
        if (!HasJsonField(json, fieldName))
        {
            additions.Add("\"" + fieldName + "\":\"" + RfcommDebugProtocol.EscapeJson(value ?? string.Empty) + "\"");
        }
    }

    private static void AddJsonNumberDefault(List<string> additions, string json, string fieldName, string value)
    {
        if (!HasJsonField(json, fieldName))
        {
            additions.Add("\"" + fieldName + "\":" + value);
        }
    }

    private static void AddJsonBoolDefault(List<string> additions, string json, string fieldName, bool value)
    {
        if (!HasJsonField(json, fieldName))
        {
            additions.Add("\"" + fieldName + "\":" + (value ? "true" : "false"));
        }
    }

    private static bool HasJsonField(string json, string fieldName)
    {
        return Regex.IsMatch(json ?? string.Empty, "\"" + Regex.Escape(fieldName) + "\"\\s*:");
    }

    private static string BuildResultsSummary(string sessionId, string bodyJson, string rawJson, int rfcommStatus)
    {
        string status = null;
        bool compact = false;
        int deviceCount = -1;
        int monitoringCount = -1;
        int tbdCount = -1;

        try
        {
            ResultsResponseDTO dto = JsonUtility.FromJson<ResultsResponseDTO>(bodyJson);
            if (dto != null)
            {
                if (!string.IsNullOrWhiteSpace(dto.session_id))
                {
                    sessionId = dto.session_id;
                }

                status = dto.status;
                compact = HasCompactResults(dto);
                if (compact)
                {
                    deviceCount = GetResultDeviceCount(dto);
                    monitoringCount = GetCompactMonitoringCount(dto);
                    tbdCount = GetCompactTbdCount(dto);
                }
                else if (dto.results != null && dto.results.devices != null)
                {
                    deviceCount = dto.results.devices.Length;
                    monitoringCount = 0;
                    tbdCount = 0;
                    foreach (DeviceDTO dev in dto.results.devices)
                    {
                        string monitoring = dev != null && dev.algorithms != null && dev.algorithms.ClfSpike != null
                            ? dev.algorithms.ClfSpike.monitoring
                            : null;
                        if (string.Equals(monitoring, "Monitoring", StringComparison.OrdinalIgnoreCase))
                        {
                            monitoringCount++;
                        }
                        else if (string.Equals(monitoring, "TBD", StringComparison.OrdinalIgnoreCase))
                        {
                            tbdCount++;
                        }
                    }
                }
            }
        }
        catch
        {
            // Keep the summary best-effort; the caller still receives the original JSON.
        }

        return "session.results summary:"
            + " session_id=" + (string.IsNullOrWhiteSpace(sessionId) ? "(unknown)" : sessionId)
            + " rfcommStatus=" + rfcommStatus
            + " status=" + (string.IsNullOrWhiteSpace(status) ? "(unknown)" : status)
            + " compact=" + compact
            + " rawChars=" + (rawJson == null ? 0 : rawJson.Length)
            + " bodyChars=" + (bodyJson == null ? 0 : bodyJson.Length)
            + " deviceCount=" + deviceCount
            + " monitoringCount=" + monitoringCount
            + " tbdCount=" + tbdCount;
    }

    private static int GetResultDeviceCount(ResultsResponseDTO dto)
    {
        if (dto == null)
        {
            return -1;
        }

        if (dto.device_count > 0)
        {
            return dto.device_count;
        }

        if (dto.devices != null)
        {
            return dto.devices.Length;
        }

        return dto.results != null && dto.results.devices != null ? dto.results.devices.Length : -1;
    }

    private static int GetCompactMonitoringCount(ResultsResponseDTO dto)
    {
        if (dto == null)
        {
            return -1;
        }

        if (dto.monitoring_count > 0)
        {
            return dto.monitoring_count;
        }

        if (dto.monitoring_macs != null)
        {
            return dto.monitoring_macs.Length;
        }

        if (dto.devices == null)
        {
            return -1;
        }

        int count = 0;
        foreach (CompactResultDeviceDTO dev in dto.devices)
        {
            if (dev != null && (dev.monitoring || IsMonitoringStatus(dev.status) || IsMonitoringStatus(dev.clfspike_monitoring)))
            {
                count++;
            }
        }

        return count;
    }

    private static int GetCompactTbdCount(ResultsResponseDTO dto)
    {
        if (dto == null)
        {
            return -1;
        }

        if (dto.tbd_count > 0)
        {
            return dto.tbd_count;
        }

        if (dto.tbd_macs != null)
        {
            return dto.tbd_macs.Length;
        }

        if (dto.devices == null)
        {
            return -1;
        }

        int count = 0;
        foreach (CompactResultDeviceDTO dev in dto.devices)
        {
            if (dev != null && (IsTbdStatus(dev.status) || IsTbdStatus(dev.clfspike_monitoring) || IsTbdStatus(dev.fused_monitoring)))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsTransportDisconnect(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        return message.IndexOf("disconnect", StringComparison.OrdinalIgnoreCase) >= 0
            || message.IndexOf("not connected", StringComparison.OrdinalIgnoreCase) >= 0
            || message.IndexOf("transport endpoint", StringComparison.OrdinalIgnoreCase) >= 0
            || message.IndexOf("read error", StringComparison.OrdinalIgnoreCase) >= 0
            || message.IndexOf("socket", StringComparison.OrdinalIgnoreCase) >= 0
            || message.IndexOf("timed out waiting for local RFCOMM callback", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string ExtractMetadataString(string json, string fieldName, string fallback)
    {
        return RfcommResponse.TryGetStringField(json, fieldName, out string value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : fallback;
    }

    private static bool IsTerminalStatus(string status)
    {
        if (string.IsNullOrEmpty(status))
        {
            return false;
        }

        string s = status.Trim().ToLowerInvariant();
        return s == "done" || s == "ok" || s == "complete" || s == "completed" || s == "success";
    }

    private static bool IsPendingStatus(string status)
    {
        if (string.IsNullOrEmpty(status))
        {
            return true;
        }

        string s = status.Trim().ToLowerInvariant();
        return s == "pending" || s == "running" || s == "processing" || s == "queued" || s == "started";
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
            + " raw=" + Truncate(response.RawJson, 1200);
    }

    private static string Truncate(string value, int maxChars)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxChars)
        {
            return value ?? string.Empty;
        }

        return value.Substring(0, maxChars) + "...";
    }

    public static string GetGameObjectPath(GameObject go)
    {
        if (!go)
            return "(null)";

        string path = go.name;
        Transform current = go.transform.parent;
        while (current)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }

        return path;
    }
}
