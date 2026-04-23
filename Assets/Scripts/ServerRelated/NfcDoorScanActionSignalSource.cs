using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class NfcDoorScanActionSignalSource : SampledActionSignalSourceBase
{
    [Header("NFC Scan Behavior")]
    [Tooltip("Ignore repeated scans that arrive too close together.")]
    public float minSecondsBetweenScans = 0.75f;

    [Header("Optional Debug / UI")]
    public Button simulateScanButton;
    public TextMeshProUGUI statusText;

    private int currentSignalValue;
    private int scanCount;
    private string lastScanPayload = "none";
    private float lastAcceptedScanTime = -999f;

    public override string SourceId => "nfc_door_scan";
    public override string PreparationHint =>
        "Complete settings and get ready to scan the door tag when entering and leaving the room.";
    public override string BuildActionPrompt(int actionIndex) =>
        $"It's time to do Action#{actionIndex}! Scan the door tag at entry and exit, then press Finish after the exit scan.";

    protected virtual void Awake()
    {
        if (simulateScanButton)
            simulateScanButton.onClick.AddListener(RegisterDoorScan);

        RefreshStatusText();
    }

    private void OnDestroy()
    {
        if (simulateScanButton)
            simulateScanButton.onClick.RemoveListener(RegisterDoorScan);
    }

    protected override void OnTrackingStarted()
    {
        currentSignalValue = 0;
        scanCount = 0;
        lastScanPayload = "none";
        lastAcceptedScanTime = -999f;
        RefreshStatusText();
        Debug.Log("[NfcDoorScanActionSignalSource] BeginTracking");
    }

    protected override void OnTrackingEnded()
    {
        RefreshStatusText();
        Debug.Log("[NfcDoorScanActionSignalSource] EndTracking");
    }

    protected override int GetCurrentSignalValue() => currentSignalValue;

    public void RegisterDoorScan()
    {
        HandleDoorScan("manual");
    }

    // This is a good target for a future UnitySendMessage/Android NFC bridge callback.
    public void RegisterDoorScanPayload(string payload)
    {
        HandleDoorScan(string.IsNullOrWhiteSpace(payload) ? "nfc" : payload);
    }

    public void MarkEntered()
    {
        SetSignalState(1, "entered");
    }

    public void MarkExited()
    {
        SetSignalState(0, "exited");
    }

    private void HandleDoorScan(string payload)
    {
        if (!IsTracking)
        {
            Debug.LogWarning("[NfcDoorScanActionSignalSource] Ignored scan because tracking is not active.");
            return;
        }

        float now = Time.unscaledTime;
        if (now - lastAcceptedScanTime < Mathf.Max(0f, minSecondsBetweenScans))
        {
            Debug.Log("[NfcDoorScanActionSignalSource] Ignored duplicate scan inside debounce window.");
            return;
        }

        scanCount++;
        lastScanPayload = payload;
        lastAcceptedScanTime = now;
        currentSignalValue = currentSignalValue == 0 ? 1 : 0;

        RefreshStatusText();
        Debug.Log($"[NfcDoorScanActionSignalSource] Scan #{scanCount} => signal={currentSignalValue}");
    }

    private void SetSignalState(int value, string payload)
    {
        if (!IsTracking)
        {
            Debug.LogWarning("[NfcDoorScanActionSignalSource] Ignored state change because tracking is not active.");
            return;
        }

        scanCount++;
        lastScanPayload = payload;
        lastAcceptedScanTime = Time.unscaledTime;
        currentSignalValue = Mathf.Clamp(value, 0, 1);

        RefreshStatusText();
        Debug.Log($"[NfcDoorScanActionSignalSource] Explicit state => signal={currentSignalValue}");
    }

    private void RefreshStatusText()
    {
        if (!statusText) return;

        statusText.text =
            $"Source: NFC door scan\n" +
            $"Tracking: {(IsTracking ? "ON" : "OFF")}\n" +
            $"Signal: {currentSignalValue}\n" +
            $"Scans: {scanCount}\n" +
            $"Last: {lastScanPayload}";
    }
}
