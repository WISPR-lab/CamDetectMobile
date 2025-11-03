using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

[RequireComponent(typeof(RectTransform), typeof(Image))]
public class MovementTracker : MonoBehaviour, IDragHandler
{
    #region === Inspector: References ===
    [Header("References")]
    public Draw2DRoom roomRenderer;
    public Button confirmButton;
    public Button endButton;
    public TextMeshProUGUI instructionText;

    [Header("USB Bridge (optional)")]
    public UsbBridgeClient usbBridge;
    #endregion

    #region === Inspector: Recording / Algo Params ===
    [Header("Recording Settings")]
    [Tooltip("Sampling for interval list (seconds).")]
    public float recordInterval = 0.1f;

    [Header("Algorithm Output")]
    public TextMeshProUGUI algoResultText;

    [Header("Algorithm Params (Bridge)")]
    public int binSizeSec = 1;
    public int preSec = 3;
    public int actSec = 8;
    public int postSec = 30;
    public int startPaddingSplitSec = 0;
    public int testTimeShiftSec = 0;
    public int endPaddingSec = 0;
    public int manualNoActPeriodSec = 0;
    public int maxLag = 10;
    public double minPThreshold = 0.05;
    public int minRequiredSpikes = 3;
    public int earlyStopPatience = 5;
    public int defaultIntervalSec = 30;
    public int defaultNumActions = 4;
    #endregion

    #region === Inspector: Debug UI ===
    [Header("Debug UI")]
    public TextMeshProUGUI inRoomFlagsText;  // optional TMP
    public bool autoPrintInRoomFlags = false;
    [Range(0.1f, 5f)] public float debugRefreshInterval = 0.5f;
    public int debugLastN = 120;
    #endregion

    #region === Runtime State ===
    private RectTransform circleRT;
    private RectTransform roomRT;
    private Transform camTf;

    private bool tracking = false;
    private Vector3 startWorldPos;
    private Vector2 startUIPos;

    private float recordTimer = 0f;
    private float startTime = 0f;
    private float oneSecTimer = 0f;
    private float debugTimer = 0f;

    private readonly List<float> timestamps = new();
    private readonly List<Vector2> worldXZOffsets = new();
    private readonly List<Vector2> uiPositions = new();
    private readonly List<int> inRoomFlags = new();

    // 1-second sampled stream of '0'/'1', comma-separated (may end with comma)
    private readonly StringBuilder inRoom1sStream = new(1_000_000);

    // Optional snapshot (for your own inspection)
    private string sniffBlobAtEnd = string.Empty;
    #endregion

    #region === Unity Lifecycle ===
    private void Awake()
    {
        circleRT = GetComponent<RectTransform>();
        roomRT = roomRenderer ? roomRenderer.GetComponent<RectTransform>() : null;
        camTf = Camera.main ? Camera.main.transform : null;

        if (confirmButton) confirmButton.onClick.AddListener(StartTracking);
        if (endButton) endButton.onClick.AddListener(OnEndPressed);
        if (endButton) endButton.gameObject.SetActive(false);

        if (instructionText)
            instructionText.text = "Drag the circle to your start spot, then press Confirm";
    }

    public void OnDrag(PointerEventData evt)
    {
        if (!tracking) circleRT.anchoredPosition += evt.delta;
    }

    private void Update()
    {
        if (!tracking) return;

        if (!camTf && Camera.main) camTf = Camera.main.transform; // lazy-recover

        // --- Move UI circle from camera delta in world ---
        Vector3 camPos = camTf ? camTf.position : Vector3.zero;
        Vector2 worldDelta = new(camPos.x - startWorldPos.x, camPos.z - startWorldPos.z);
        Vector2 uiDelta = worldDelta * (roomRenderer ? roomRenderer.unitsPerMeter : 1f);
        circleRT.anchoredPosition = startUIPos + uiDelta;

        // --- Inside room? ---
        Vector2 pos = circleRT.anchoredPosition;
        bool inside = true;
        if (roomRT)
        {
            Vector2 center = roomRT.anchoredPosition;
            Vector2 half = roomRT.sizeDelta * 0.5f;
            inside =
                pos.x >= center.x - half.x && pos.x <= center.x + half.x &&
                pos.y >= center.y - half.y && pos.y <= center.y + half.y;
        }

        // --- Interval samples (list) ---
        recordTimer += Time.deltaTime;
        if (recordTimer >= recordInterval)
        {
            recordTimer = 0f;
            float elapsed = Time.time - startTime;
            timestamps.Add(elapsed);
            worldXZOffsets.Add(worldDelta);
            uiPositions.Add(pos);
            inRoomFlags.Add(inside ? 1 : 0);
        }

        // --- 1-second stream ---
        oneSecTimer += Time.deltaTime;
        if (oneSecTimer >= 1f)
        {
            oneSecTimer -= 1f;
            inRoom1sStream.Append(inside ? '1' : '0');
            inRoom1sStream.Append(',');
        }

        // --- Debug print (optional) ---
        if (autoPrintInRoomFlags && inRoomFlagsText)
        {
            debugTimer += Time.deltaTime;
            if (debugTimer >= debugRefreshInterval)
            {
                debugTimer = 0f;
                PrintInRoomFlagsToTMP(useOneSecondStream: false);
            }
        }
    }
    #endregion

    #region === Start/Stop Tracking ===
    private void StartTracking()
    {
        if (usbBridge)
        {
            Debug.Log("[MovementTracker] SNIFF START");
            usbBridge.BeginCapture(clearFirst: true);  // writes '['
            usbBridge.SendString("SNIFF START");
        }

        if (!camTf && Camera.main) camTf = Camera.main.transform;
        startWorldPos = camTf ? camTf.position : Vector3.zero;
        startUIPos = circleRT.anchoredPosition;
        startTime = Time.time;
        tracking = true;

        if (confirmButton) confirmButton.gameObject.SetActive(false);
        if (endButton) endButton.gameObject.SetActive(true);
        if (instructionText) instructionText.text = "Press End when done.";

        // clear old
        timestamps.Clear(); worldXZOffsets.Clear(); uiPositions.Clear(); inRoomFlags.Clear();
        recordTimer = 0f; oneSecTimer = 0f; inRoom1sStream.Length = 0;
    }

    private void OnEndPressed() => StopTracking();

    public void EndExperiment() => StopTracking();

    private void StopTracking()
    {
        tracking = false;
        if (instructionText) instructionText.text = "Tracking stopped.";

        if (usbBridge)
        {
            usbBridge.SendString("SNIFF STOP");
            usbBridge.EndCapture();                // appends ']'
            sniffBlobAtEnd = usbBridge.GetCaptured();
        }

        // Optional debug dump
        for (int i = 0; i < timestamps.Count; i++)
            Debug.Log($"{timestamps[i]:F2}s → ({worldXZOffsets[i].x:F3}, {worldXZOffsets[i].y:F3}, {inRoomFlags[i]})");
    }
    #endregion

    #region === Debug Helpers ===
    public void PrintInRoomFlagsToTMP(bool useOneSecondStream = false)
    {
        if (!inRoomFlagsText) return;

        if (useOneSecondStream)
        {
            inRoomFlagsText.text = inRoom1sStream.ToString();
            return;
        }

        int count = inRoomFlags.Count;
        int start = Mathf.Max(0, count - Mathf.Max(1, debugLastN));
        var sb = new StringBuilder(Mathf.Max(debugLastN * 2, 256));
        for (int i = start; i < count; i++)
        {
            if (i > start) sb.Append(',');
            sb.Append(inRoomFlags[i]);
        }
        inRoomFlagsText.text = sb.ToString();
    }
    #endregion

    #region === Export / Build (RAW & STRICT) ===
    public List<int> GetInRoomFlagsCopy() => new(inRoomFlags);

    public string GetInRoomFlags1sStream() => inRoom1sStream.ToString(); // may end with comma

    public string GetInRoomTimelineCsv()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("elapsed_s,in_room");
        for (int i = 0; i < Mathf.Min(timestamps.Count, inRoomFlags.Count); i++)
            sb.AppendLine($"{timestamps[i]:F3},{inRoomFlags[i]}");
        return sb.ToString();
    }

    // RAW: trailing comma retained (CSV), and capture keeps comma before ']'
    private string BuildActionSignalStringRaw(bool useOneSecondStream = true)
    {
        if (useOneSecondStream) return inRoom1sStream.ToString();

        var sb = new StringBuilder(inRoomFlags.Count * 2 + 16);
        for (int i = 0; i < inRoomFlags.Count; i++)
        {
            sb.Append(inRoomFlags[i]);
            sb.Append(',');
        }
        return sb.ToString();
    }

    private string BuildRowDataJsonRaw(bool autoFinalizeCapture = true)
    {
        if (!usbBridge) return string.Empty;
        if (autoFinalizeCapture) usbBridge.EndCapture();  // idempotent
        return usbBridge.GetCaptured();                   // e.g., [ {...}, {...}, ]
    }

    // STRICT: trims trailing comma in CSV and the comma before ']' in JSON
    private static string TrimTrailingComma(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        return (s[^1] == ',') ? s[..^1] : s;
    }

    private static string TrimCommaBeforeClosingBracket(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        int rb = s.LastIndexOf(']');
        if (rb > 0 && s[rb - 1] == ',') return s.Remove(rb - 1, 1);
        return s;
    }

    private string BuildActionSignalStrict(bool useOneSecondStream = true)
    {
        string raw = useOneSecondStream ? inRoom1sStream.ToString()
                                        : BuildActionSignalStringRaw(false);
        return TrimTrailingComma(raw);
    }

    private string BuildRowDataJsonStrict(bool autoFinalizeCapture = true)
    {
        if (!usbBridge) return "[]";
        if (autoFinalizeCapture) usbBridge.EndCapture();
        string raw = usbBridge.GetCaptured();
        return TrimCommaBeforeClosingBracket(raw);
    }
    #endregion

    #region === Algo2Bridge: Public Entry Points ===
    /// <summary>
    /// Call Algo2 with REAL data (strict JSON/CSV).
    /// </summary>
    public string RunAlgoRealNow(bool useOneSecondStream = true, bool autoFinalizeCapture = true)
    {
        string actionSignal = BuildActionSignalStrict(useOneSecondStream);
        string rowDataJson = BuildRowDataJsonStrict(autoFinalizeCapture);

        string result = Algo2Bridge.CallRunAlgorithmFromJson(
            actionSignal, rowDataJson,
            binSizeSec, preSec, actSec, postSec,
            startPaddingSplitSec, testTimeShiftSec, endPaddingSec, manualNoActPeriodSec,
            maxLag, minPThreshold, minRequiredSpikes, earlyStopPatience,
            defaultIntervalSec, defaultNumActions
        );

        if (algoResultText) algoResultText.text = result;
        return result;
    }

    /// <summary>
    /// Call Algo2 with FAKE data from a provider (strict JSON/CSV).
    /// </summary>
    public string RunAlgoFakeNow(Algo2FakeDataProvider fake)
    {
        if (!fake)
        {
            Debug.LogError("[MovementTracker] Fake provider is null.");
            return string.Empty;
        }

        string actionSignal = fake.BuildActionSignalStrict();
        string rowDataJson = fake.BuildRowDataJsonStrict();

        string result = Algo2Bridge.CallRunAlgorithmFromJson(
            actionSignal, rowDataJson,
            binSizeSec, preSec, actSec, postSec,
            startPaddingSplitSec, testTimeShiftSec, endPaddingSec, manualNoActPeriodSec,
            maxLag, minPThreshold, minRequiredSpikes, earlyStopPatience,
            defaultIntervalSec, defaultNumActions
        );

        if (algoResultText) algoResultText.text = result;
        return result;
    }
    #endregion
}
