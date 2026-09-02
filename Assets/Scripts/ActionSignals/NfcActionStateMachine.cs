using System;
using System.Text;

public enum NfcScanOutcome
{
    InvalidUid,
    DuplicateIgnored,
    WrongTag,
    OutsideActionWindow,
    ActionStarted,
    ActionEnded
}

/// <summary>
/// Pure C# one-room NFC state machine. Unity/Android lifecycle and logging stay in
/// NfcDoorScanActionSignalSource so matching and transition behavior can be tested directly.
/// </summary>
public sealed class NfcActionStateMachine
{
    private string lastObservedUid = string.Empty;
    private double lastObservedTime = double.NegativeInfinity;

    public string RegisteredUid { get; private set; } = string.Empty;
    public bool ActionWindowOpen { get; private set; }
    public bool ActionActive { get; private set; }
    public int SignalValue => ActionActive ? 1 : 0;
    public int ActionIndex { get; private set; }
    public int RetryCount { get; private set; }
    public double MinSecondsBetweenScans { get; set; } = 0.75d;

    public void SetRegisteredUid(string uid)
    {
        RegisteredUid = NormalizeUid(uid);
    }

    public void ResetForTracking()
    {
        ActionWindowOpen = false;
        ActionActive = false;
        ActionIndex = 0;
        RetryCount = 0;
        lastObservedUid = string.Empty;
        lastObservedTime = double.NegativeInfinity;
    }

    public void OpenActionWindow(int actionIndex)
    {
        ActionWindowOpen = true;
        ActionActive = false;
        ActionIndex = Math.Max(1, actionIndex);
        RetryCount = 0;
        lastObservedUid = string.Empty;
        lastObservedTime = double.NegativeInfinity;
    }

    public void CloseActionWindow()
    {
        ActionWindowOpen = false;
        ActionActive = false;
    }

    public void ReportMistake()
    {
        if (!ActionWindowOpen)
        {
            return;
        }

        ActionActive = false;
        RetryCount++;
        lastObservedUid = string.Empty;
        lastObservedTime = double.NegativeInfinity;
    }

    public NfcScanOutcome HandleScan(string scannedUid, double observedTimeSeconds)
    {
        string normalized = NormalizeUid(scannedUid);
        if (normalized.Length == 0)
        {
            return NfcScanOutcome.InvalidUid;
        }

        double debounce = Math.Max(0d, MinSecondsBetweenScans);
        if (string.Equals(normalized, lastObservedUid, StringComparison.Ordinal) &&
            observedTimeSeconds - lastObservedTime < debounce)
        {
            return NfcScanOutcome.DuplicateIgnored;
        }

        lastObservedUid = normalized;
        lastObservedTime = observedTimeSeconds;

        if (!string.Equals(normalized, RegisteredUid, StringComparison.Ordinal))
        {
            return NfcScanOutcome.WrongTag;
        }

        if (!ActionWindowOpen)
        {
            return NfcScanOutcome.OutsideActionWindow;
        }

        if (!ActionActive)
        {
            ActionActive = true;
            return NfcScanOutcome.ActionStarted;
        }

        ActionActive = false;
        ActionWindowOpen = false;
        return NfcScanOutcome.ActionEnded;
    }

    public static bool TryNormalizeUid(string uid, out string normalized)
    {
        normalized = NormalizeUid(uid);
        return normalized.Length >= 2 && normalized.Length % 2 == 0;
    }

    public static string NormalizeUid(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(uid.Length);
        foreach (char value in uid)
        {
            if (value == ':' || value == '-' || char.IsWhiteSpace(value))
            {
                continue;
            }

            if (!Uri.IsHexDigit(value))
            {
                return string.Empty;
            }

            builder.Append(char.ToUpperInvariant(value));
        }

        return builder.ToString();
    }
}
