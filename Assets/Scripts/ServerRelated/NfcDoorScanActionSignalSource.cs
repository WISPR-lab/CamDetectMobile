using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[Serializable]
public class NfcActionEventRecord
{
    public string event_type;
    public long scannedAtUnixMs;
    public string registered_uid;
    public string scanned_uid;
    public string method_condition = "NFC";
    public int action_index;
    public bool success;
    public int retry_count;
}

[DisallowMultipleComponent]
public class NfcDoorScanActionSignalSource : SampledActionSignalSourceBase,
    IActionSignalSourcePreflight,
    IActionCompletionNotifier,
    IActionWindowController
{
    public const string RegisteredUidPrefsKey = "CamDetect.RpiIntegration.NfcRegisteredUid";
    public const string RoomLabelPrefsKey = "CamDetect.RpiIntegration.NfcRoomLabel";

    [Header("NFC")]
    [SerializeField] private NfcBridge nfcBridge;
    [Tooltip("Ignore repeat scans of the same UID that arrive too close together.")]
    public float minSecondsBetweenScans = 0.75f;
    public bool allowEditorSimulation = true;

    [Header("Optional Debug / UI")]
    public Button simulateScanButton;
    public TextMeshProUGUI statusText;

    private readonly NfcActionStateMachine state = new();
    private readonly List<NfcActionEventRecord> eventLog = new();
    private bool registrationPending;
    private string registeredUid = string.Empty;
    private string roomLabel = "Room";
    private string lastScannedUid = "(none)";
    private string lastScanStatus = "No NFC scan yet.";
    private long trackingStartedUnixMs;

    public event Action OnActionCompleted;
    public event Action OnStatusChanged;

    public override string SourceId => "nfc_tag";
    public override string MethodCondition => "NFC";
    public override bool UsesSourceDrivenCompletion => true;
    public override string PreparationHint =>
        "Register the room NFC tag before starting, then tap it once before entry and once after exit.";
    public override string BuildActionPrompt(int actionIndex) =>
        $"Action#{actionIndex}: Tap the registered NFC tag before entering. After exiting, tap the same tag again.";

    public string RegisteredUid => registeredUid;
    public string RoomLabel => roomLabel;
    public string LastScannedUid => lastScannedUid;
    public string LastScanStatus => lastScanStatus;
    public string LastReaderError => nfcBridge == null || string.IsNullOrEmpty(nfcBridge.LastError)
        ? "(none)"
        : nfcBridge.LastError;
    public bool IsRegistrationPending => registrationPending;
    public bool IsReaderActive => nfcBridge != null && nfcBridge.IsReaderActive;
    public int CurrentSignalValue => state.SignalValue;
    public int CurrentActionIndex => state.ActionIndex;
    public int RetryCount => state.RetryCount;
    public string ActionState
    {
        get
        {
            if (!IsTracking) return "waiting to start experiment";
            if (!state.ActionWindowOpen) return "waiting for next action";
            return state.ActionActive ? "action active; waiting for end tap" : "waiting for start tap";
        }
    }
    public IReadOnlyList<NfcActionEventRecord> EventLog => eventLog;

    protected virtual void Awake()
    {
        registeredUid = NfcActionStateMachine.NormalizeUid(PlayerPrefs.GetString(RegisteredUidPrefsKey, string.Empty));
        roomLabel = PlayerPrefs.GetString(RoomLabelPrefsKey, "Room");
        if (string.IsNullOrWhiteSpace(roomLabel)) roomLabel = "Room";
        state.SetRegisteredUid(registeredUid);

        if (nfcBridge != null)
            AttachBridge(nfcBridge);

        if (simulateScanButton)
            simulateScanButton.onClick.AddListener(SimulateNfcTap);

        RefreshStatusText();
    }

    public void Configure(NfcBridge bridge)
    {
        AttachBridge(bridge);
        RefreshStatusText();
    }

    public bool TryValidateReady(out string error)
    {
        if (string.IsNullOrEmpty(registeredUid))
        {
            error = "NFC mode selected but no NFC tag is registered. Press NFC Setup and register a tag.";
            return false;
        }

        if (nfcBridge == null)
        {
            error = "NFC mode selected but the NFC reader bridge is not configured.";
            return false;
        }

#if UNITY_EDITOR
        if (allowEditorSimulation)
        {
            error = string.Empty;
            return true;
        }
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        nfcBridge.Initialize();
        if (!nfcBridge.IsAvailable())
        {
            error = "NFC mode selected but this Android device has no NFC hardware.";
            return false;
        }

        if (!nfcBridge.IsEnabled())
        {
            error = "NFC mode selected but NFC is disabled. Enable NFC in Android settings and try again.";
            return false;
        }

        error = string.Empty;
        return true;
#else
        error = "NFC mode requires an NFC-capable Android device (Editor simulation is disabled).";
        return false;
#endif
    }

    public void BeginRegistration()
    {
        if (IsTracking)
        {
            SetStatus("Cannot register a different NFC tag during an active experiment.");
            return;
        }

        if (nfcBridge == null)
        {
            SetStatus("NFC reader bridge is not configured.");
            return;
        }

        registrationPending = true;
        bool started = nfcBridge.StartReader();
#if UNITY_EDITOR
        if (allowEditorSimulation)
        {
            SetStatus("Registration armed. Tap Simulate NFC Tap in the Editor.");
            return;
        }
#endif
        if (!started)
        {
            registrationPending = false;
            SetStatus(string.IsNullOrEmpty(nfcBridge.LastError)
                ? "NFC reader did not start."
                : nfcBridge.LastError);
            return;
        }

        SetStatus("Registration armed. Tap the one-room entrance NFC tag now.");
    }

    public void ClearRegisteredTag()
    {
        if (IsTracking)
        {
            SetStatus("Cannot clear the registered NFC tag during an active experiment.");
            return;
        }

        registeredUid = string.Empty;
        state.SetRegisteredUid(string.Empty);
        registrationPending = false;
        nfcBridge?.StopReader();
        PlayerPrefs.DeleteKey(RegisteredUidPrefsKey);
        PlayerPrefs.Save();
        SetStatus("Registered NFC tag cleared.");
    }

    public void CancelRegistration()
    {
        if (IsTracking) return;
        registrationPending = false;
        nfcBridge?.StopReader();
        SetStatus("NFC registration canceled; reader stopped.");
    }

    public void SetRoomLabel(string value)
    {
        roomLabel = string.IsNullOrWhiteSpace(value) ? "Room" : value.Trim();
        PlayerPrefs.SetString(RoomLabelPrefsKey, roomLabel);
        PlayerPrefs.Save();
        SetStatus("One-room NFC mapping saved as " + roomLabel + ".");
    }

    public bool StartReaderForSetup()
    {
        if (nfcBridge == null)
        {
            SetStatus("NFC reader bridge is not configured.");
            return false;
        }

        bool started = nfcBridge.StartReader();
#if UNITY_EDITOR
        if (allowEditorSimulation)
        {
            SetStatus("Editor simulation ready. Use Simulate NFC Tap.");
            return true;
        }
#endif
        SetStatus(started ? "NFC reader started." : nfcBridge.LastError);
        return started;
    }

    public void StopReaderForSetup()
    {
        if (IsTracking || registrationPending)
        {
            SetStatus("NFC reader is required by the current NFC operation.");
            return;
        }

        nfcBridge?.StopReader();
        SetStatus("NFC reader stopped.");
    }

    public void SimulateNfcTap()
    {
#if UNITY_EDITOR
        if (nfcBridge != null && allowEditorSimulation)
            nfcBridge.SimulateTag();
#else
        SetStatus("Simulated NFC taps are available only in the Unity Editor.");
#endif
    }

    public void ReportMistakeAndRetry()
    {
        if (!IsTracking || !state.ActionWindowOpen)
        {
            SetStatus("No NFC action is waiting to be restarted.");
            return;
        }

        string scanned = lastScannedUid == "(none)" ? string.Empty : lastScannedUid;
        state.ReportMistake();
        LogEvent("mistake_reported", NowUnixMs(), scanned, false);
        SetStatus("Mistake recorded. Signal reset to 0; restart this action with the registered tag.");
    }

    public string GetAvailabilityStatus()
    {
        if (nfcBridge == null) return "bridge missing";
#if UNITY_EDITOR
        return allowEditorSimulation ? "Editor simulation" : "Editor simulation disabled";
#elif UNITY_ANDROID
        nfcBridge.Initialize();
        if (!nfcBridge.IsAvailable()) return "hardware unavailable";
        return nfcBridge.IsEnabled() ? "available and enabled" : "available but disabled";
#else
        return "Android only";
#endif
    }

    public string GetRecentEventLog(int maxLines)
    {
        int start = Mathf.Max(0, eventLog.Count - Mathf.Max(1, maxLines));
        var builder = new StringBuilder();
        for (int i = start; i < eventLog.Count; i++)
        {
            var item = eventLog[i];
            builder.Append(item.event_type)
                .Append(" action=").Append(item.action_index)
                .Append(" scanned=").Append(string.IsNullOrEmpty(item.scanned_uid) ? "(none)" : item.scanned_uid)
                .Append(" ok=").Append(item.success)
                .Append(" retry=").Append(item.retry_count)
                .AppendLine();
        }

        return builder.Length == 0 ? "(no NFC events)" : builder.ToString().TrimEnd();
    }

    protected override void OnTrackingStarted()
    {
        if (!TryValidateReady(out string error))
        {
            IsTracking = false;
            SetStatus(error);
            return;
        }

        registrationPending = false;
        state.MinSecondsBetweenScans = minSecondsBetweenScans;
        state.SetRegisteredUid(registeredUid);
        state.ResetForTracking();
        trackingStartedUnixMs = NowUnixMs();

#if UNITY_EDITOR
        bool readerReady = allowEditorSimulation;
#else
        bool readerReady = nfcBridge.StartReader();
#endif
        if (!readerReady)
        {
            IsTracking = false;
            state.ResetForTracking();
            SetStatus(string.IsNullOrEmpty(nfcBridge.LastError)
                ? "NFC reader failed to start."
                : nfcBridge.LastError);
            return;
        }

        SetStatus("NFC tracking started. Signal=0; waiting for the next action prompt.");
        Debug.Log($"[NFC] BeginTracking source_id={SourceId} registered_uid={registeredUid} reader_active={IsReaderActive}");
    }

    protected override void OnTrackingEnded()
    {
        if (state.ActionActive)
            LogEvent("mistake_reported", NowUnixMs(), lastScannedUid, false);

        state.CloseActionWindow();
        registrationPending = false;
        nfcBridge?.StopReader();
        SetStatus("NFC tracking ended. Signal reset to 0; reader stopped.");
        Debug.Log("[NFC] EndTracking signal=0 reader_active=false");
    }

    protected override int GetCurrentSignalValue() => state.SignalValue;

    public void OnActionPrompted(int actionIndex)
    {
        if (!IsTracking) return;
        state.OpenActionWindow(actionIndex);
        SetStatus("Waiting for start tap on the registered NFC tag.");
    }

    public void OnActionWindowClosed()
    {
        state.CloseActionWindow();
        RefreshStatusText();
    }

    public override string GetSignalTimelineCsv()
    {
        var builder = new StringBuilder(4096);
        builder.AppendLine("elapsed_s,signal,event_type,registered_uid,scanned_uid,success,action_index,retry_count");
        int sampleCount = Mathf.Min(Timestamps.Count, SampledValues.Count);
        for (int i = 0; i < sampleCount; i++)
        {
            builder.Append(Timestamps[i].ToString("F3", CultureInfo.InvariantCulture))
                .Append(',').Append(SampledValues[i]).AppendLine(",,,,,,");
        }

        for (int i = 0; i < eventLog.Count; i++)
        {
            var item = eventLog[i];
            double elapsed = trackingStartedUnixMs > 0
                ? Math.Max(0d, (item.scannedAtUnixMs - trackingStartedUnixMs) / 1000d)
                : 0d;
            builder.Append(elapsed.ToString("F3", CultureInfo.InvariantCulture)).Append(",,")
                .Append(item.event_type).Append(',')
                .Append(item.registered_uid).Append(',')
                .Append(item.scanned_uid).Append(',')
                .Append(item.success ? "true" : "false").Append(',')
                .Append(item.action_index).Append(',')
                .Append(item.retry_count).AppendLine();
        }

        return builder.ToString();
    }

    private void AttachBridge(NfcBridge bridge)
    {
        if (nfcBridge != null)
        {
            nfcBridge.OnTagScanned -= HandleTagScanned;
            nfcBridge.OnError -= HandleBridgeError;
        }

        nfcBridge = bridge;
        if (nfcBridge != null)
        {
            nfcBridge.OnTagScanned += HandleTagScanned;
            nfcBridge.OnError += HandleBridgeError;
        }
    }

    private void HandleTagScanned(NfcTagInfo tag)
    {
        long scannedAt = tag != null && tag.scannedAtUnixMs > 0 ? tag.scannedAtUnixMs : NowUnixMs();
        string rawUid = tag == null ? string.Empty : tag.uidHex;
        if (!NfcActionStateMachine.TryNormalizeUid(rawUid, out string normalized))
        {
            lastScannedUid = string.IsNullOrWhiteSpace(rawUid) ? "(invalid)" : rawUid;
            SetStatus("NFC scan did not contain a valid UID.");
            if (IsTracking) LogEvent("wrong_tag", scannedAt, rawUid, false);
            return;
        }

        lastScannedUid = normalized;
        if (registrationPending && !IsTracking)
        {
            registeredUid = normalized;
            state.SetRegisteredUid(registeredUid);
            PlayerPrefs.SetString(RegisteredUidPrefsKey, registeredUid);
            PlayerPrefs.SetString(RoomLabelPrefsKey, roomLabel);
            PlayerPrefs.Save();
            registrationPending = false;
            LogEvent("nfc_tag_registered", scannedAt, normalized, true);
            nfcBridge?.StopReader();
            SetStatus($"Registered tag {registeredUid} for {roomLabel}. Reader stopped.");
            return;
        }

        if (!IsTracking)
        {
            SetStatus("Tag scanned, but registration/tracking is not active.");
            return;
        }

        state.MinSecondsBetweenScans = minSecondsBetweenScans;
        NfcScanOutcome outcome = state.HandleScan(normalized, Time.unscaledTimeAsDouble);
        switch (outcome)
        {
            case NfcScanOutcome.ActionStarted:
                LogEvent("action_start", scannedAt, normalized, true);
                SetStatus("Action started. Signal=1. Tap the same registered tag after exiting.");
                break;
            case NfcScanOutcome.ActionEnded:
                LogEvent("action_end", scannedAt, normalized, true);
                SetStatus("Action ended. Signal=0. Waiting for the next action.");
                OnActionCompleted?.Invoke();
                break;
            case NfcScanOutcome.WrongTag:
                LogEvent("wrong_tag", scannedAt, normalized, false);
                SetStatus("Wrong NFC tag. Please tap the registered room tag or report mistake.");
                break;
            case NfcScanOutcome.DuplicateIgnored:
                LogEvent("duplicate_ignored", scannedAt, normalized, false);
                SetStatus("Duplicate NFC scan ignored.");
                break;
            case NfcScanOutcome.OutsideActionWindow:
                LogEvent("mistake_reported", scannedAt, normalized, false);
                SetStatus("No action is waiting. This NFC tap was ignored; wait for the action prompt.");
                break;
            default:
                LogEvent("wrong_tag", scannedAt, normalized, false);
                SetStatus("NFC scan did not contain a valid UID.");
                break;
        }
    }

    private void HandleBridgeError(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
            SetStatus(message);
    }

    private void LogEvent(string eventType, long scannedAt, string scannedUid, bool success)
    {
        var record = new NfcActionEventRecord
        {
            event_type = eventType,
            scannedAtUnixMs = scannedAt > 0 ? scannedAt : NowUnixMs(),
            registered_uid = registeredUid,
            scanned_uid = NfcActionStateMachine.NormalizeUid(scannedUid),
            action_index = state.ActionIndex,
            success = success,
            retry_count = state.RetryCount
        };
        eventLog.Add(record);
        if (eventLog.Count > 80) eventLog.RemoveAt(0);
        Debug.Log("[NFC_EVENT] " + JsonUtility.ToJson(record));
    }

    private void SetStatus(string value)
    {
        lastScanStatus = string.IsNullOrWhiteSpace(value) ? "(none)" : value;
        RefreshStatusText();
        OnStatusChanged?.Invoke();
    }

    private void RefreshStatusText()
    {
        if (!statusText) return;
        statusText.text =
            $"Source: {SourceId}\n" +
            $"Registered: {(string.IsNullOrEmpty(registeredUid) ? "(none)" : registeredUid)} ({roomLabel})\n" +
            $"Reader: {(IsReaderActive ? "active" : "inactive")}\n" +
            $"Signal: {state.SignalValue}\n" +
            $"Action state: {ActionState}\n" +
            $"Last tag: {lastScannedUid}\n" +
            $"Status: {lastScanStatus}";
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused)
        {
            nfcBridge?.StopReader();
        }
        else if (IsTracking || registrationPending)
        {
#if !UNITY_EDITOR
            if (nfcBridge != null && !nfcBridge.StartReader())
                SetStatus(string.IsNullOrEmpty(nfcBridge.LastError) ? "NFC reader did not resume." : nfcBridge.LastError);
#endif
        }
    }

    private void OnApplicationQuit()
    {
        nfcBridge?.StopReader();
    }

    private void OnDisable()
    {
        registrationPending = false;
        state.CloseActionWindow();
        IsTracking = false;
        nfcBridge?.StopReader();
    }

    private void OnDestroy()
    {
        if (simulateScanButton)
            simulateScanButton.onClick.RemoveListener(SimulateNfcTap);
        AttachBridge(null);
    }

    private static long NowUnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
