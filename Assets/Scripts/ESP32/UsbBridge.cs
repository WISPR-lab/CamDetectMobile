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
    [Tooltip("Max number of lines kept in the on-screen log. Oldest lines are overwritten.")]
    [Range(10, 5000)] public int maxLines = 10;
    public bool autoInit = true;

    private const string BridgeClass = "com.wispr.wisprlab_usb_bridge.UsbBridge";
    private AndroidJavaClass bridge;
    private bool inited;

    // ==== LOG BUFFER (ring) ====
    private string[] _ring;
    private int _head;   // index of oldest line
    private int _count;  // number of valid lines (<= maxLines)
    private readonly StringBuilder _sb = new StringBuilder(16384);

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
            _head = 0;
            _count = 0;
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
                line => UI($"[USB] RX: {line}")
            );

            bridge = new AndroidJavaClass(BridgeClass);
            bridge.CallStatic("init", activity, callback);
            inited = true;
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

    // ===== UI / LOG =====
    private void UI(string msg, bool isError = false)
    {
        if (isError) Debug.LogError(msg); else Debug.Log(msg);
        AppendToRing(msg);
        RebuildLogText();
    }

    /// <summary>
    /// Adds one or multiple lines to the ring buffer, overwriting the oldest when full.
    /// </summary>
    private void AppendToRing(string msg)
    {
        if (_ring == null) InitRing();
        if (string.IsNullOrEmpty(msg)) return;

        // Normalize line endings and split
        var text = msg.Replace("\r\n", "\n");
        var parts = text.Split('\n');

        foreach (var part in parts)
        {
            // Calculate write index (tail)
            if (_count < maxLines)
            {
                int tail = (_head + _count) % maxLines;
                _ring[tail] = part;
                _count++;
            }
            else
            {
                // Buffer full ¡ú overwrite the oldest and advance head
                _ring[_head] = part;
                _head = (_head + 1) % maxLines;
            }
        }
    }

    /// <summary>
    /// Rebuilds TMP text from the ring buffer in order (oldest ¡ú newest).
    /// </summary>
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

    /// <summary>
    /// Optional: clear the on-screen log.
    /// </summary>
    public void ClearLog()
    {
        _head = 0;
        _count = 0;
        for (int i = 0; i < _ring.Length; i++) _ring[i] = null;
        if (logText) logText.text = string.Empty;
    }
}
