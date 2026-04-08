using System;
using UnityEngine;

/// <summary>
/// Owns USB sniff start/stop and returns a STRICT JSON array string snapshot ("[...]").
/// No action logic, no server logic.
/// </summary>
public class Esp32CaptureService : MonoBehaviour
{
    [Header("USB Bridge")]
    public UsbBridgeClient usbBridge;

    private bool capturing;

    public bool IsCapturing => capturing;

    public void BeginCapture(bool clearFirst = true)
    {
        if (!usbBridge)
        {
            Debug.LogWarning("[Esp32CaptureService] usbBridge is null.");
            return;
        }

        capturing = true;
        usbBridge.BeginCapture(clearFirst: clearFirst); // writes '['
        usbBridge.SendString("SNIFF START");
        Debug.Log("[Esp32CaptureService] SNIFF START");
    }

    public void EndCapture()
    {
        if (!usbBridge) return;

        usbBridge.SendString("SNIFF STOP");
        usbBridge.EndCapture(); // appends ']'
        capturing = false;
        Debug.Log("[Esp32CaptureService] SNIFF STOP");
    }

    /// <summary>
    /// Get a strict JSON array snapshot for upload.
    /// If finalize=true, it will EndCapture() first (idempotent).
    /// </summary>
    public string GetRowJsonStrict(bool finalize = false)
    {
        if (!usbBridge) return "[]";

        if (finalize && capturing)
            EndCapture();

        // Snapshot since BeginCapture; should already be strict if EndCapture() called.
        // If you want "live tail", use GetCapturedSnapshotFull() from your bridge.
        string raw = usbBridge.GetCapturedSnapshotFull();
        return TrimCommaBeforeClosingBracket(raw);
    }

    private static string TrimCommaBeforeClosingBracket(string s)
    {
        if (string.IsNullOrEmpty(s)) return "[]";
        int rb = s.LastIndexOf(']');
        if (rb > 0 && s[rb - 1] == ',') return s.Remove(rb - 1, 1);
        return s;
    }
}
