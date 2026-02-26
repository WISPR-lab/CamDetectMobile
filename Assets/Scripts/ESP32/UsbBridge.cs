using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using RF.Indoor.WisprBridge;   // for RFUsbLineOnlyProxy
#endif

public class UsbBridgeClient : MonoBehaviour
{
    [Header("UI")]
    public TMP_Text logText;
    [Range(10, 5000)] public int maxLines = 10;
    public bool autoInit = true;

    private const string BridgeClass = "com.wispr.wisprlab_usb_bridge.UsbBridge";
    private AndroidJavaClass bridge;
    private bool inited;

    // ==== LOG (unchanged UI ring buffer) ====
    private string[] _ring;
    private int _head, _count;
    private readonly StringBuilder _sb = new StringBuilder(16384);

    // ==== RAW CAPTURE (export) ====
    private StringBuilder _capture = new StringBuilder(1_000_000);
    private StringBuilder _spare = new StringBuilder(1_000_000);
    private readonly object _capLock = new object();
    private bool _capturing = false;
    private bool _captureOpen = false;


    // ==== FULL SNAPSHOT (append-only copy; never swaps) ====
    private StringBuilder _fullCopy = new StringBuilder(1_000_000);
    private int _fullCursor = 0; // number of chars from _capture that have been copied into _fullCopy

    // ---- Streaming JSON object assembler (for rowData) ----
    private readonly StringBuilder _objBuf = new StringBuilder(64 * 1024);
    private const int OBJBUF_SOFT_LIMIT = 8 * 1024 * 1024; // 8MB guard


    void Awake()
    {
        DontDestroyOnLoad(gameObject);
        InitRing();
    }

    void OnValidate()
    {
        if (maxLines < 1) maxLines = 1;
        InitRing();
        RebuildLogText();
    }

    private void InitRing()
    {
        if (_ring == null || _ring.Length != maxLines)
        {
            _ring = new string[maxLines];
            _head = 0; _count = 0;
        }
    }

    void OnEnable()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (autoInit) InitUsb();
#else
        UI("[USB] Mock mode (Editor).");
#endif
    }

    public void InitUsb()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (inited) { UI("[USB] already initialized"); return; }
        try
        {
            using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");

            var callback = new RFUsbLineOnlyProxy(
                line =>
                {
                    // disable it for performance
                    //UI($"[USB] RX: {line}");
                    AppendToCapture(line);
                }
            );

            bridge = new AndroidJavaClass(BridgeClass);
            bridge.CallStatic("init", activity, callback);
            inited = true;
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            SendString($"Time Sync {nowMs}");
            UI("[USB] init() called");
        }
        catch (Exception e)
        {
            UI("[USB] init failed: " + e, isError: true);
        }
#else
        UI("[USB] Mock init");
        inited = true;
#endif
    }

    public void SendString(string line)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!inited || bridge == null) { UI("[USB] not initialized"); return; }
        try { bridge.CallStatic("send", line); UI("[USB] TX: " + line); }
        catch (Exception e) { UI("[USB] send failed: " + e, isError: true); }
#else
        UI("[USB] TX (mock): " + line);
#endif
    }

    public void ReleaseUsb()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (bridge == null) return;
        try { bridge.CallStatic("release"); UI("[USB] release() called"); }
        catch { }
        inited = false;
#endif
    }

    void OnDisable() => ReleaseUsb();

    // ======== CAPTURE CONTROL / ACCESS ========

    /// <summary>Begin buffering RX lines. Writes '[' at the start.</summary>
    public void BeginCapture(bool clearFirst = true)
    {
        lock (_capLock)
        {
            if (clearFirst)
            {
                _capture.Length = 0;
                _fullCopy.Length = 0;
                _fullCursor = 0;
            }
            _objBuf.Length = 0;          // <-- add this
            _capture.Append('[');
            if (_fullCopy.Length == 0) _fullCopy.Append('[');
            _capturing = true;
            _captureOpen = true;
            _fullCursor = _capture.Length;  // typically 1
        }
    }



    /// <summary>Stop buffering RX lines. Writes ']' at the end.</summary>
    public void EndCapture()
    {
        lock (_capLock)
        {
            _capturing = false;
            if (_captureOpen)
            {
                _capture.Append(']');   // trailing comma may exist by request
                _captureOpen = false;
            }
        }
    }
    /// <summary>
    /// Returns the FULL JSON array from BeginCapture() up to "now",
    /// without disturbing _capture. Internally keeps an open array
    /// string in _fullCopy and only appends the new slice of _capture
    /// since the last call.
    /// </summary>
    public string GetCapturedSnapshotFull()
    {
        int end;
        string slice = null;

        lock (_capLock)
        {
            if (_capture.Length == 0)
            {
                // No capture yet; make sure copy at least has an open bracket
                if (_fullCopy.Length == 0) _fullCopy.Append('[');
                // Return a closed empty array from the copy
                var empty = new StringBuilder(2);
                empty.Append('[').Append(']');
                return empty.ToString();
            }

            // Don't copy the final ']' if EndCapture has been called
            end = _capture[_capture.Length - 1] == ']' ? _capture.Length - 1 : _capture.Length;

            // Safety: if something reset capture, clamp cursor
            if (_fullCursor < 0 || _fullCursor > end) _fullCursor = 1; // skip '['

            int count = end - _fullCursor;
            if (count > 0)
            {
                // Copy just the delta since last time
                slice = _capture.ToString(_fullCursor, count);
                _fullCopy.Append(slice);
                _fullCursor = end;
            }
        }

        // Build a CLOSED snapshot to return (do NOT mutate _fullCopy)
        var ret = new StringBuilder(_fullCopy.Length + 1);
        ret.Append(_fullCopy);
        if (ret.Length == 0) { ret.Append("[]"); return ret.ToString(); }

        // Trim trailing comma if present, then close with ']'
        if (ret[ret.Length - 1] == ',') ret.Length -= 1;
        if (ret[ret.Length - 1] != ']') ret.Append(']');
        return ret.ToString();
    }


    /// <summary>Return the capture buffer as-is (with brackets if EndCapture() was called).</summary>
    public string GetCaptured()
    {
        lock (_capLock) { return _capture.ToString(); }
    }

    /// <summary>Clear capture buffer entirely.</summary>
    public void ClearCaptured()
    {
        lock (_capLock)
        {
            _capture.Length = 0;
            _captureOpen = false;
            _capturing = false;
        }
    }

    private void AppendToCapture(string chunk)
    {
        if (!_capturing || string.IsNullOrEmpty(chunk)) return;
        chunk = chunk.Replace("\r\n", "\n").Replace('\r', '\n');

        lock (_capLock)
        {
            // A) append new bytes
            _objBuf.Append(chunk);

            // B) scan inside the lock
            var complete = new List<(int from, int len)>(32);
            string raw = _objBuf.ToString();                 // snapshot while locked
            int tailStart = FindCompleteObjects(raw, complete);

            // C) move complete objects to _capture (with TBD filtering)
            for (int i = 0; i < complete.Count; i++)
            {
                var (from, len) = complete[i];

                // If clfspike never ran, keep everything.
                // If clfspike has run, keep only packets whose frame.sa is in TBD.
                if (!MonitoringSharedState.HasExecutedClfSpikeOnce)
                {
                    _capture.Append(raw, from, len);
                    _capture.Append(',');
                    continue;
                }

                // Extract "sa" quickly from this JSON object slice
                if (TryExtractSaFromJsonObjectSlice(raw, from, len, out var sa))
                {
                    if (MonitoringSharedState.AllowPacketFromSender(sa))
                    {
                        _capture.Append(raw, from, len);
                        _capture.Append(',');
                    }
                }
                else
                {
                    // If can't parse SA, drop it once filtering is active (sa is required for TBD tracking)
                    // If you'd rather keep unknowns, change this behavior.
                }
            }


            // D) keep only the unconsumed tail; DO NOT Clear() (would drop new bytes)
            if (tailStart > 0)
                _objBuf.Remove(0, tailStart);

            // guard mega tails
            if (_objBuf.Length > OBJBUF_SOFT_LIMIT)
                _objBuf.Length = 0; // drop pathological garbage to avoid OOM
        }
    }


    /// <summary>
    /// Scans 's' for complete top-level JSON objects `{ ... }`.
    /// Returns the start index of the remaining tail (incomplete part).
    /// </summary>
    private static int FindCompleteObjects(string s, List<(int from, int len)> outObjects)
    {
        if (string.IsNullOrEmpty(s)) return 0;

        bool inString = false;
        bool escape = false;
        int depth = 0;

        int objStart = -1;
        int lastConsumed = 0;

        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];

            if (inString)
            {
                if (escape) { escape = false; continue; }
                if (c == '\\') { escape = true; continue; }
                if (c == '"') { inString = false; }
                continue;
            }

            if (c == '"') { inString = true; continue; }
            if (c == '{')
            {
                if (depth == 0) objStart = i;
                depth++;
                continue;
            }
            if (c == '}')
            {
                if (depth > 0)
                {
                    depth--;
                    if (depth == 0 && objStart >= 0)
                    {
                        int len = i - objStart + 1;
                        outObjects.Add((objStart, len));
                        lastConsumed = i + 1;
                        objStart = -1;
                    }
                }
                continue;
            }
            // other chars ignored
        }

        // tail starts at lastConsumed (everything after last complete object)
        return lastConsumed;
    }



    /// <summary>
    /// Swap out the active buffer and immediately continue capturing in a fresh one.
    /// Trailing comma is trimmed on the snapshot OUTSIDE the lock.
    /// Returns a CLOSED JSON array string (e.g., "[{...},{...}]").
    /// </summary>
    public string GetCapturedSnapshotFast()
    {
        StringBuilder snap;

        lock (_capLock)
        {
            // Swap active and spare buffers in O(1)
            snap = _capture;
            _capture = _spare ?? new StringBuilder(Math.Max(1024, snap.Capacity));
            _capture.Length = 0;
            _capture.Append('[');
            _captureOpen = true;
            _capturing = true;
        }

        // Post-process snapshot OUTSIDE the lock
        if (snap.Length == 0)
        {
            // put it back in the pool and return "[]"
            lock (_capLock)
            {
                _spare = snap;
                _spare.Length = 0;
            }
            return "[]";
        }

        // If last char is comma, drop it; then ensure we close with ']'
        if (snap[snap.Length - 1] == ',') snap.Length -= 1;
        if (snap[snap.Length - 1] != ']') snap.Append(']');

        string json = snap.ToString(); // One copy here, but no lock held during it

        // Recycle the snapshot builder for next time
        lock (_capLock)
        {
            _spare = snap;
            _spare.Length = 0; // clear for reuse
        }

        return json;
    }

    public void GetCapturedSnapshotFastTest()
    {
        StringBuilder snap;

        lock (_capLock)
        {
            // Swap active and spare buffers in O(1)
            snap = _capture;
            _capture = _spare ?? new StringBuilder(Math.Max(1024, snap.Capacity));
            _capture.Length = 0;
            _capture.Append('[');
            _captureOpen = true;
            _capturing = true;
        }

        // Post-process snapshot OUTSIDE the lock
        if (snap.Length == 0)
        {
            // put it back in the pool and return "[]"
            lock (_capLock)
            {
                _spare = snap;
                _spare.Length = 0;
            }
            return;
        }

        // If last char is comma, drop it; then ensure we close with ']'
        if (snap[snap.Length - 1] == ',') snap.Length -= 1;
        if (snap[snap.Length - 1] != ']') snap.Append(']');

        string json = snap.ToString(); // One copy here, but no lock held during it

        // Recycle the snapshot builder for next time
        lock (_capLock)
        {
            _spare = snap;
            _spare.Length = 0; // clear for reuse
        }

        return;
    }

    public bool IsCapturing
    {
        get { lock (_capLock) return _capturing; }
    }

    /// <summary>
    /// Returns a JSON array snapshot of the current buffer WITHOUT stopping capture.
    /// If capture is open ("[...,"), this trims the trailing comma and closes with ']'.
    /// If already closed ("[...]"), it returns the closed buffer as-is.
    /// </summary>
    public string GetCapturedSnapshot()
    {
        lock (_capLock)
        {
            if (_capture.Length == 0) return "[]";

            char last = _capture[_capture.Length - 1];
            if (last == ']')
            {
                // already closed by a previous EndCapture/Mock
                return _capture.ToString();
            }

            // open case: clone, trim trailing comma, close with ']'
            var sb = new StringBuilder(_capture.Length + 1);
            sb.Append(_capture);
            if (sb.Length > 0 && sb[sb.Length - 1] == ',') sb.Length -= 1;
            sb.Append(']');
            return sb.ToString();
        }
    }



    // ===== UI / LOG (unchanged behavior) =====
    private void UI(string msg, bool isError = false)
    {
        if (isError) Debug.LogError(msg); else Debug.Log(msg);
        AppendToRing(msg);
        RebuildLogText();
    }

    private void AppendToRing(string msg)
    {
        if (_ring == null) InitRing();
        if (string.IsNullOrEmpty(msg)) return;

        var text = msg.Replace("\r\n", "\n");
        var parts = text.Split('\n');

        foreach (var part in parts)
        {
            if (_count < maxLines)
            {
                int tail = (_head + _count) % maxLines;
                _ring[tail] = part;
                _count++;
            }
            else
            {
                _ring[_head] = part;
                _head = (_head + 1) % maxLines;
            }
        }
    }

    private void RebuildLogText()
    {
        if (!logText || _ring == null) return;

        _sb.Length = 0;
        for (int i = 0; i < _count; i++)
        {
            if (i > 0) _sb.Append('\n');
            int idx = (_head + i) % maxLines;
            _sb.Append(_ring[idx]);
        }
        logText.text = _sb.ToString();
    }

    public void ClearLog()
    {
        _head = 0; _count = 0;
        for (int i = 0; i < _ring.Length; i++) _ring[i] = null;
        if (logText) logText.text = string.Empty;
    }

    private static bool TryExtractSaFromJsonObjectSlice(string s, int from, int len, out string sa)
    {
        sa = null;
        if (string.IsNullOrEmpty(s) || len <= 0) return false;

        // We search within the object substring range [from, from+len)
        int end = from + len;

        // Look for: "sa":"AA:BB:..."
        // This assumes your schema always uses "frame":{"...","sa":"..."}
        // and that "sa" appears only once. (Good for your rowData.)
        const string key = "\"sa\":\"";

        int k = s.IndexOf(key, from, end - from, StringComparison.Ordinal);
        if (k < 0) return false;

        int v0 = k + key.Length;
        if (v0 >= end) return false;

        int v1 = s.IndexOf('"', v0, end - v0);
        if (v1 < 0) return false;

        sa = s.Substring(v0, v1 - v0);
        return !string.IsNullOrEmpty(sa);
    }


#if UNITY_EDITOR
    /// <summary>
    /// Fill the capture buffer with a synthetic sniff array:
    /// [ {event:"sniff", meta:{timestamp_utc_ms: ...}, frame:{len, sa, da}}, ... ,]
    /// Trailing comma is intentionally kept before the closing bracket to match your parser.
    /// </summary>
    public void MockFillCaptureArray(
        int count = 200,
        long startUtcMs = 0,
        int stepMs = 100,
        bool includeTrailingCommaBeforeBracket = true)
    {
        if (startUtcMs == 0)
            startUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        lock (_capLock)
        {
            _capture.Length = 0;
            _capture.Append('[');

            for (int i = 0; i < count; i++)
            {
                long ts = startUtcMs + (long)i * stepMs;
                int len = UnityEngine.Random.Range(60, 1500);
                string sa = RandomMac();
                string da = RandomMac();

                // Build one JSON object
                _capture.Append("{\"event\":\"sniff\",\"meta\":{\"timestamp_utc_ms\":");
                _capture.Append(ts);
                _capture.Append("},\"frame\":{\"len\":");
                _capture.Append(len);
                _capture.Append(",\"sa\":\"");
                _capture.Append(sa);
                _capture.Append("\",\"da\":\"");
                _capture.Append(da);
                _capture.Append("\"}}");

                _capture.Append(','); // keep per-item comma
            }

            if (!includeTrailingCommaBeforeBracket && _capture.Length > 0 && _capture[_capture.Length - 1] == ',')
                _capture.Length -= 1;

            _capture.Append(']');

            // mark as closed; EndCapture() won¡¯t add an extra ']'
            _captureOpen = false;
            _capturing = false;
        }

        UI($"[USB] MockFillCaptureArray done (count={count})");
    }

    // Random MAC generator (lowercase, colon-separated)
    private static string RandomMac()
    {
        var b = new byte[6];
        for (int i = 0; i < 6; i++) b[i] = (byte)UnityEngine.Random.Range(0, 256);
        return string.Format("{0:x2}:{1:x2}:{2:x2}:{3:x2}:{4:x2}:{5:x2}", b[0], b[1], b[2], b[3], b[4], b[5]);
    }
#endif



}
