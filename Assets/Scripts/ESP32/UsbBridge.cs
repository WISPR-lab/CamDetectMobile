using System;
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
            if (clearFirst) _capture.Length = 0;
            _capture.Append('[');
            _capturing = true;
            _captureOpen = true;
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

    private void AppendToCapture(string line)
    {
        if (!_capturing) return;
        if (line == null) line = string.Empty;

        // Normalize before locking (avoid doing this in the critical section)
        line = line.Replace("\r\n", "\n");
        var parts = line.Split('\n');

        lock (_capLock)
        {
            // Keep the critical section short: just append
            foreach (var p in parts)
            {
                _capture.Append(p);
                _capture.Append(','); // one JSON item per line, comma-separated
            }
        }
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
