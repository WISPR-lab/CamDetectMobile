using System;
using CamDetect.MultiRoomPrototype;
using UnityEngine;

/// <summary>Only this adapter subscribes to the existing Android bridge.</summary>
public sealed class AndroidNfcTagInput : INfcTagInput, INfcReaderFailureDetails, INfcForegroundInterception
{
    private readonly NfcBridge bridge;
    private long generation;
    private string operationId;
    private bool listening;
    private bool foregroundInterception;
    public int SubscriptionCount => listening ? 1 : 0;
    public string LastCallbackSource { get; private set; } = "none";
    public string LastReaderErrorCode { get; private set; } = "";
    public event Action<NfcTagScan> Scanned;
    public event Action<long> ReaderEnabled;
    public event Action Failed;
    public bool Available { get { bridge.Initialize(); return bridge.IsAvailable(); } }
    public bool Enabled { get { bridge.Initialize(); return bridge.IsEnabled(); } }
    public AndroidNfcTagInput(NfcBridge bridge) { this.bridge = bridge; }
    public void Begin(long operationGeneration)
    {
        End(); generation = operationGeneration;
        LastReaderErrorCode = "";
        operationId = Guid.NewGuid().ToString("N");
        bridge.OnTagScanned += OnTag;
        bridge.OnUidReaderEnabled += OnReaderEnabled;
        bridge.OnError += OnError;
        listening = true;
        if (!bridge.StartUidReader(operationId) && listening) OnError("reader_start_rejected");
    }
    private void OnReaderEnabled(string acknowledgedOperation)
    {
        if (!listening || acknowledgedOperation != operationId) return;
        ReaderEnabled?.Invoke(generation);
    }
    private void OnTag(NfcTagInfo tag)
    {
        // Native operation identity survives UnitySendMessage queuing and scene reloads.
        if (!listening || !bridge.IsReaderActive || tag == null || tag.readerOperationId != operationId || tag.callbackSource != "android_reader_mode") return;
        LastCallbackSource = tag.callbackSource;
        Scanned?.Invoke(new NfcTagScan(tag.uidHex, generation, tag.scannedAtUnixMs, tag.scannedAtUnixMs));
    }
    public void SetForegroundInterception(bool enabled)
    {
        if (foregroundInterception == enabled) return;
        foregroundInterception = enabled;
        if (!enabled) { bridge.StopUidReader(); return; }
        // Idle scans stay in reader mode without an action subscriber. Resuming
        // an armed step rotates its native identity to reject queued old scans.
        string readerOperation = Guid.NewGuid().ToString("N");
        if (listening) operationId = readerOperation;
        if (!bridge.StartUidReader(readerOperation) && listening) OnError("reader_start_rejected");
    }
    public void End()
    {
        listening = false;
        operationId = null;
        bridge.OnTagScanned -= OnTag;
        bridge.OnUidReaderEnabled -= OnReaderEnabled;
        bridge.OnError -= OnError;
        if (!foregroundInterception) bridge.StopUidReader();
    }
    public void Dispose() { foregroundInterception = false; End(); }
    private void OnError(string error)
    {
        if (!listening) return;
        LastReaderErrorCode = error == "device_locked" ? "device_locked" : "reader_failed";
        End();
        Failed?.Invoke();
    }
}
