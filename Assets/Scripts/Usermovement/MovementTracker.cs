using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using System.Text;

[RequireComponent(typeof(RectTransform), typeof(Image))]
public class MovementTracker : MonoBehaviour, IDragHandler
{
    [Header("References")]
    public Draw2DRoom roomRenderer;
    public Button confirmButton;
    public Button endButton;
    public TextMeshProUGUI instructionText;

    [Header("USB Bridge (optional)")]
    public UsbBridgeClient usbBridge;

    [Header("Recording Settings")]
    public float recordInterval = 0.1f;

    private RectTransform circleRT;
    private bool tracking = false;

    private Vector3 startWorldPos;
    private Vector2 startUIPos;

    private float recordTimer = 0f;
    private float startTime = 0f;

    private readonly List<float> timestamps = new List<float>();
    private readonly List<Vector2> worldXZOffsets = new List<Vector2>();
    private readonly List<Vector2> uiPositions = new List<Vector2>();
    private readonly List<int> inRoomFlags = new List<int>();

    // NEW: long string builder with 1-second samples of inRoom flag (comma-separated)
    private readonly StringBuilder inRoom1sStream = new StringBuilder(1_000_000);
    private float oneSecTimer = 0f;

    // Optional snapshot of sniff blob
    private string sniffBlobAtEnd = string.Empty;

    [Header("Debug UI")]
    public TextMeshProUGUI inRoomFlagsText;      // Drag a TMP Text here in Inspector
    public bool autoPrintInRoomFlags = false;     // Auto-refresh in Update()
    [Range(0.1f, 5f)] public float debugRefreshInterval = 0.5f;
    public int debugLastN = 120;                  // How many recent flags to show (interval-sampled)

    private float debugTimer = 0f;


    void Awake()
    {
        circleRT = GetComponent<RectTransform>();
        confirmButton.onClick.AddListener(StartTracking);
        endButton.onClick.AddListener(OnEndPressed);
        endButton.gameObject.SetActive(false);
        if (instructionText != null)
            instructionText.text = "Drag the circle to your start spot, then press Confirm";
    }

    public void OnDrag(PointerEventData evt)
    {
        if (!tracking)
            circleRT.anchoredPosition += evt.delta;
    }

    private void StartTracking()
    {
        // start sniffing & capturing with '['
        if (usbBridge != null)
        {
            Debug.Log("SNIFFING START");
            usbBridge.BeginCapture(clearFirst: true);
            usbBridge.SendString("SNIFF START");
        }

        startWorldPos = Camera.main.transform.position;
        startUIPos = circleRT.anchoredPosition;
        startTime = Time.time;
        tracking = true;

        confirmButton.gameObject.SetActive(false);
        endButton.gameObject.SetActive(true);

        if (instructionText != null)
            instructionText.text = "Press End when done.";

        // clear old data
        timestamps.Clear();
        worldXZOffsets.Clear();
        uiPositions.Clear();
        inRoomFlags.Clear();
        recordTimer = 0f;

        // reset 1s stream
        inRoom1sStream.Length = 0;
        oneSecTimer = 0f;

        
    }

    private void OnEndPressed() => StopTracking();

    public void EndExperiment() => StopTracking();

    private void StopTracking()
    {
        tracking = false;
        if (instructionText != null)
            instructionText.text = "Tracking stopped.";

        if (usbBridge != null)
        {
            usbBridge.SendString("SNIFF STOP");
            usbBridge.EndCapture();              // append ']'
            sniffBlobAtEnd = usbBridge.GetCaptured();
        }

        // debug output remains
        Debug.Log("Recorded samples (time, dx, dz, inroom):");
        for (int i = 0; i < timestamps.Count; i++)
            Debug.Log($"{timestamps[i]:F2}s → ({worldXZOffsets[i].x:F3}, {worldXZOffsets[i].y:F3}, {inRoomFlags[i]})");
    }

    void Update()
    {
        if (!tracking) return;

        // compute world delta and move UI circle
        Vector3 cam = Camera.main.transform.position;
        Vector2 worldDelta = new Vector2(cam.x - startWorldPos.x, cam.z - startWorldPos.z);
        Vector2 uiDelta = worldDelta * roomRenderer.unitsPerMeter;
        circleRT.anchoredPosition = startUIPos + uiDelta;

        // compute "inside" every frame
        var roomRT = roomRenderer.GetComponent<RectTransform>();
        Vector2 center = roomRT.anchoredPosition;
        Vector2 half = roomRT.sizeDelta * 0.5f;
        Vector2 pos = circleRT.anchoredPosition;
        bool inside =
            pos.x >= center.x - half.x && pos.x <= center.x + half.x &&
            pos.y >= center.y - half.y && pos.y <= center.y + half.y;

        // 1) record at custom interval (unchanged lists)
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

        // 2) ALSO build the long 1-second comma-separated flag stream
        oneSecTimer += Time.deltaTime;
        if (oneSecTimer >= 1f)
        {
            oneSecTimer -= 1f;
            // append only flag and a comma (always)
            inRoom1sStream.Append(inside ? '1' : '0');
            inRoom1sStream.Append(',');
        }

        // ==== Debug auto-print ====
        if (autoPrintInRoomFlags)
        {
            debugTimer += Time.deltaTime;
            if (debugTimer >= debugRefreshInterval)
            {
                debugTimer = 0f;
                // false = show the interval-sampled last N flags;
                // true  = show the 1-second long stream
                PrintInRoomFlagsToTMP(useOneSecondStream: false);
            }
        }
    }

    /// <summary>
    /// Print in-room flags to the assigned TMP text.
    /// useOneSecondStream=false -> prints the last N from interval-sampled list (comma-separated).
    /// useOneSecondStream=true  -> prints the 1-second sampled long string.
    /// </summary>
    public void PrintInRoomFlagsToTMP(bool useOneSecondStream = false)
    {
        if (!inRoomFlagsText) return;

        if (useOneSecondStream)
        {
            // Print the long 1-second stream as-is (may be very long, with trailing comma)
            inRoomFlagsText.text = inRoom1sStream.ToString();
            return;
        }

        // Print the last N of the interval-sampled flags as comma-separated values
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



    // ======= EXPORT HELPERS =======

    public List<int> GetInRoomFlagsCopy() => new List<int>(inRoomFlags);

    public string GetInRoomTimelineCsv()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("elapsed_s,in_room");
        for (int i = 0; i < Mathf.Min(timestamps.Count, inRoomFlags.Count); i++)
            sb.AppendLine($"{timestamps[i]:F3},{inRoomFlags[i]}");
        return sb.ToString();
    }

    /// <summary>1-second sampled flags, comma-separated (may end with a trailing comma).</summary>
    public string GetInRoomFlags1sStream() => inRoom1sStream.ToString();

    /// <summary>Sniff capture blob with '[' ... ']' (']' present after End()).</summary>
    public string GetSniffBlob()
    {
        if (!string.IsNullOrEmpty(sniffBlobAtEnd)) return sniffBlobAtEnd;
        if (usbBridge != null) return usbBridge.GetCaptured();
        return string.Empty;
    }

    // === NO-TRIM HELPERS ===

    // Returns the actionSignal as a comma-separated string WITH a trailing comma.
    // By default uses the 1-second stream you’re building live.
    private string BuildActionSignalStringRaw(bool useOneSecondStream = true)
    {
        if (useOneSecondStream)
        {
            // Already contains trailing commas by construction
            return inRoom1sStream.ToString();
        }
        // Build from interval-sampled flags, ensuring a trailing comma
        var sb = new System.Text.StringBuilder(inRoomFlags.Count * 2 + 16);
        for (int i = 0; i < inRoomFlags.Count; i++)
        {
            sb.Append(inRoomFlags[i]);
            sb.Append(',');
        }
        return sb.ToString();
    }

    // Returns the USB capture as-is, including '[' ... ',]' (with trailing comma).
    // autoFinalizeCapture=true ensures ']' is present if you haven't ended capture yet.
    private string BuildRowDataJsonRaw(bool autoFinalizeCapture = true)
    {
        if (usbBridge == null) return string.Empty;
        if (autoFinalizeCapture)
        {
            usbBridge.EndCapture(); // idempotent: only appends ']' if still open
        }
        return usbBridge.GetCaptured(); // preserves the trailing comma before ']'
    }

    // === CALL AND RETURN RESULT (NO TRIMMING) ===
    public string RunAlgorithmTwoFromCurrentData_NoTrim(
        bool useOneSecondStream = true,
        bool autoFinalizeCapture = true)
    {
        string actionSignal = BuildActionSignalStringRaw(useOneSecondStream);
        string rowDataJson = BuildRowDataJsonRaw(autoFinalizeCapture);

    try
    {
        using (var cls = new AndroidJavaClass("com.wispr.AlgorithumTwoService"))
        {
            return cls.CallStatic<string>(
                "runAlgorithmFromJson",
                actionSignal,
                rowDataJson
            );
        }
    }
    catch (System.Exception e)
    {
        Debug.LogError("[Algo2] runAlgorithmFromJson failed: " + e);
        return string.Empty;
    }

    }

#if UNITY_EDITOR
    /// <summary>
    /// Build a continuous '0','1' stream with commas, ending with a comma.
    /// Example (on=3, off=2, total=10, startWithOne=false): "0,0,0,1,1,1,0,0,0,1,"
    /// </summary>
    public static string BuildActionSignalOnOff(
        int totalSeconds = 120,
        int onSeconds = 8,
        int offSeconds = 30,
        bool startWithOne = false)
    {
        if (totalSeconds <= 0) return string.Empty;
        if (onSeconds <= 0) onSeconds = 1;
        if (offSeconds <= 0) offSeconds = 1;

        var sb = new System.Text.StringBuilder(totalSeconds * 2 + 16);
        bool on = startWithOne;
        int remaining = on ? onSeconds : offSeconds;

        for (int t = 0; t < totalSeconds; t++)
        {
            sb.Append(on ? '1' : '0');
            sb.Append(',');

            remaining--;
            if (remaining == 0)
            {
                on = !on;
                remaining = on ? onSeconds : offSeconds;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Build a random '0','1' stream with given probability of '1', comma-separated, ends with comma.
    /// </summary>
    public static string BuildActionSignalRandom(int totalSeconds = 120, float probOne = 0.5f, int seed = 0)
    {
        if (totalSeconds <= 0) return string.Empty;
        var sb = new System.Text.StringBuilder(totalSeconds * 2 + 16);
        var rng = (seed == 0) ? new System.Random() : new System.Random(seed);
        for (int i = 0; i < totalSeconds; i++)
        {
            bool one = rng.NextDouble() < probOne;
            sb.Append(one ? '1' : '0');
            sb.Append(',');
        }
        return sb.ToString();
    }
#endif

#if UNITY_EDITOR
    public void EditorFakeTest(UsbBridgeClient usb)
    {
        // 1) fill USB capture with fake sniff objects
        usb.MockFillCaptureArray(count: 250, stepMs: 100);

        // 2) build a fake action signal (8s ON / 30s OFF for 3 minutes)
        string actionSignal = MovementTracker.BuildActionSignalOnOff(180, 8, 30, false);

        Debug.Log("actionsignal" + actionSignal);
        // 3) run the algorithm (no trimming; capture already bracketed with a trailing comma)
        // If you want to bypass MovementTracker’s internal builders:
        string rowDataJson = usb.GetCaptured();

        Debug.Log("rowDataJson" + rowDataJson);
        // call your Android bridge directly (Editor returns mock in earlier code)
        // or, if you prefer your MovementTracker wrapper:
        string result = RunAlgorithmTwoFromCurrentData_NoTrim(
            useOneSecondStream: true,  // or false if you want to supply your own actionSignal externally
            autoFinalizeCapture: false // already closed by MockFill
        );

        Debug.Log($"[EditorFakeTest] result: {result}");
    }
#endif



}
