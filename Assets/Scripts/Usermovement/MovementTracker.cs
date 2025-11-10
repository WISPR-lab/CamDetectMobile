using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using System;
using System.IO;

using System.Threading.Tasks;
using System.Threading;
using System.Collections;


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

    // non-blocking runner
    private volatile bool _algoBusy;
    #endregion

    public bool IsAlgoBusy => _algoBusy;

    [Header("Algo Input Debug")]
    public TextMeshProUGUI diagTMP;      // drag a TMP here in the Inspector
    [Range(1, 200)] public int diagMaxLines = 30;

    private readonly System.Collections.Generic.Queue<string> _diagLines
        = new System.Collections.Generic.Queue<string>();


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
            //sniffBlobAtEnd = usbBridge.GetCaptured();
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

    private string BuildRowDataJsonStrict(bool autoFinalizeCapture = false)
    {
        if (!usbBridge) return "[]";
        if (autoFinalizeCapture)
        {
            usbBridge.EndCapture();
            return TrimCommaBeforeClosingBracket(usbBridge.GetCaptured());
        }
        else
        {
            // keep capturing while we snapshot
            return usbBridge.GetCapturedSnapshotFast();
        }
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

    #region === save action signal and network signal for debugging ===
    /// <summary>
    /// Saves strict actionSignal and rowDataJson to persistentDataPath,
    /// and (Android only) optionally copies both to the public Downloads folder.
    /// Returns a short summary string with where files were written.
    /// </summary>
    /// <param name="useOneSecondStream">Use the 1 Hz stream for actionSignal.</param>
    /// <param name="autoFinalizeCapture">Finalize USB capture (safe / idempotent).</param>
    /// <param name="alsoCopyToDownloads">Android only: copy to public Downloads via MediaStore.</param>
    public string SaveAlgoInputsToLocal(bool useOneSecondStream = true,
                                        bool autoFinalizeCapture = true,
                                        bool alsoCopyToDownloads = false)
    {
        // Build STRICT payloads (exactly what Algo2 consumes)
        string actionSignal = BuildActionSignalStrict(useOneSecondStream);
        string rowDataJson = BuildRowDataJsonStrict(autoFinalizeCapture);

        // Timestamped file names
        string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string actionName = $"actionSignal_{ts}.csv";   // one-line comma-separated 0/1
        string rowName = $"rowData_{ts}.json";

        // 1) Save into app-private persistentDataPath
        string dumpDir = Path.Combine(Application.persistentDataPath, "debug_dumps");
        Directory.CreateDirectory(dumpDir);

        string actionPath = Path.Combine(dumpDir, actionName);
        string rowPath = Path.Combine(dumpDir, rowName);

        File.WriteAllText(actionPath, actionSignal, Encoding.UTF8);
        File.WriteAllText(rowPath, rowDataJson, Encoding.UTF8);

        // 2) (Android) Copy to public Downloads via MediaStore
#if UNITY_ANDROID && !UNITY_EDITOR
        if (alsoCopyToDownloads)
        {
            TrySaveToAndroidDownloads(actionName, Encoding.UTF8.GetBytes(actionSignal), "text/csv");
            TrySaveToAndroidDownloads(rowName,    Encoding.UTF8.GetBytes(rowDataJson),  "application/json");
        }
#endif

        string msg =
            $"Saved to:\n" +
            $"{actionPath}\n{rowPath}\n";
        //if (algoResultText) algoResultText.text = msg;
        //Debug.Log("[MovementTracker] " + msg);
        return msg;
    }

    // === Save algo RESULT string ===
    /// <summary>
    /// Saves the result string (e.g., JSON from RunAlgoRealNow) to persistentDataPath/debug_dumps.
    /// On Android, optionally copies to public Downloads via MediaStore.
    /// Returns a short message with file paths used.
    /// </summary>
    public string SaveAlgoResultToLocal(string result,
                                        bool alsoCopyToDownloads = false,
                                        string filenameSuffix = null)
    {
        if (string.IsNullOrEmpty(result))
            return "[SaveAlgoResultToLocal] Empty result; nothing written.";

        // Decide extension based on content
        string ext = "txt";
        for (int i = 0; i < result.Length; i++)
        {
            char ch = result[i];
            if (!char.IsWhiteSpace(ch))
            {
                if (ch == '{' || ch == '[') ext = "json";
                break;
            }
        }

        string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string suffix = string.IsNullOrWhiteSpace(filenameSuffix) ? "" : $"_{filenameSuffix}";
        string fileName = $"algoResult_{ts}{suffix}.{ext}";

        // Ensure dump dir exists
        string dumpDir = Path.Combine(Application.persistentDataPath, "debug_dumps");
        Directory.CreateDirectory(dumpDir);

        // Write file
        string fullPath = Path.Combine(dumpDir, fileName);
        File.WriteAllText(fullPath, result, Encoding.UTF8);

        // Also copy to Downloads on Android
#if UNITY_ANDROID && !UNITY_EDITOR
        if (alsoCopyToDownloads)
        {
            TrySaveToAndroidDownloads(fileName, Encoding.UTF8.GetBytes(result),
                                      ext == "json" ? "application/json" : "text/plain");
        }
#endif

        string msg = $"[SaveAlgoResultToLocal]\nSaved: {fullPath}\n";
        Debug.Log(msg);
        return msg;
    }


#if UNITY_ANDROID && !UNITY_EDITOR
    /// <summary>
    /// Writes a file into the public Downloads collection using MediaStore (Android 10+).
    /// Falls back to legacy external storage path on older Androids.
    /// </summary>
    private void TrySaveToAndroidDownloads(string displayName, byte[] data, string mime)
    {
        try
        {
            using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            {
                int sdkInt = version.GetStatic<int>("SDK_INT");
                var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                var resolver = activity.Call<AndroidJavaObject>("getContentResolver");

                if (sdkInt >= 29)
                {
                    // Use MediaStore Downloads
                    var mediaStore = new AndroidJavaClass("android.provider.MediaStore$Downloads");
                    var collection = mediaStore.GetStatic<AndroidJavaObject>("EXTERNAL_CONTENT_URI");

                    var contentValues = new AndroidJavaObject("android.content.ContentValues");
                    contentValues.Call<AndroidJavaObject>("put", "title", displayName);
                    contentValues.Call<AndroidJavaObject>("put", "display_name", displayName);
                    contentValues.Call<AndroidJavaObject>("put", "mime_type", mime);
                    contentValues.Call<AndroidJavaObject>("put", "relative_path", "Download/");

                    var uri = resolver.Call<AndroidJavaObject>("insert", collection, contentValues);
                    if (uri == null) throw new Exception("MediaStore insert returned null URI");

                    using (var outStream = resolver.Call<AndroidJavaObject>("openOutputStream", uri))
                    {
                        outStream.Call("write", data);
                        outStream.Call("flush");
                        outStream.Call("close");
                    }
                }
                else
                {
                    // Legacy: write to Environment.DIRECTORY_DOWNLOADS (needs legacy external write permission on old OS)
                    using (var env = new AndroidJavaClass("android.os.Environment"))
                    using (var dir = env.CallStatic<AndroidJavaObject>("getExternalStoragePublicDirectory",
                                env.GetStatic<string>("DIRECTORY_DOWNLOADS")))
                    {
                        string full = System.IO.Path.Combine(dir.Call<string>("getAbsolutePath"), displayName);
                        using (var fos = new AndroidJavaObject("java.io.FileOutputStream", full))
                        {
                            fos.Call("write", data);
                            fos.Call("flush");
                            fos.Call("close");
                        }
                    }
                }
            }
            Debug.Log($"[MovementTracker] Saved {displayName} to Android Downloads.");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[MovementTracker] Failed to save {displayName} to Downloads: {e.Message}");
        }
    }
#endif

    public IEnumerator RunAlgoRealNowAsync(
     bool useOneSecondStream = true,
     bool autoFinalizeCapture = false,
     bool saveInputs = false,
     bool saveResult = false,
     bool alsoCopyToDownloads = false,
     Action<string> onComplete = null,
     Action<Exception> onError = null,
     string resultLabel = null)                 // <— NEW: optional suffix like "phase1_end"
    {
        //if (_algoBusy) { Debug.LogWarning("[MovementTracker] Algo already running."); yield break; }
        //_algoBusy = true;

        // 1) SNAPSHOT on main thread
        //string actionSnapshot, rowSnapshot;
        //try
        //{
        string actRaw = BuildActionSignalStrict(useOneSecondStream);
        string rowRaw = BuildRowDataJsonStrict(autoFinalizeCapture);
        //}
        //catch (Exception snapEx)
        //{
        //    _algoBusy = false;
        //    onError?.Invoke(snapEx);
        //    yield break;
        //}

        float tSanity0 = Time.realtimeSinceStartup;
        bool actOk = TryMakeStrictAction(actRaw, out string actionSnapshot, out string actRep, autoFix: true);
        bool rowOk = TryMakeStrictRow(rowRaw, out string rowSnapshot, out string rowRep, autoFix: true);
        float tSanity = Time.realtimeSinceStartup - tSanity0;
        Diag($"[SANITY] {actRep}\n[SANITY] {rowRep}\n[SANITY] time={tSanity:0.000}s");

        // If either is completely unusable, surface an error
        if (actionSnapshot.Length == 0 || rowSnapshot.Length < 2)
        {
            //_algoBusy = false;
            onError?.Invoke(new Exception("Sanity check failed: empty action/row payload."));
            yield break;
        }

        // Cache params for worker
        int bin = binSizeSec, pre = preSec, act = actSec, post = postSec;
        int sPad = startPaddingSplitSec, tShift = testTimeShiftSec, ePad = endPaddingSec, noAct = manualNoActPeriodSec;
        int mLag = maxLag, minSpk = minRequiredSpikes, patience = earlyStopPatience, defInt = defaultIntervalSec, defNA = defaultNumActions;
        double pthr = minPThreshold;

        


        // 2) HEAVY WORK off main thread (attach JNI on Android)
        var task = Task.Run(() =>
        {
#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJNI.AttachCurrentThread();
        try
        {
#endif
            return Algo2Bridge.CallRunAlgorithmFromJson(
                actionSnapshot, rowSnapshot,
                bin, pre, act, post, sPad, tShift, ePad, noAct,
                mLag, pthr, minSpk, patience, defInt, defNA
            ) ?? string.Empty;
#if UNITY_ANDROID && !UNITY_EDITOR
        }
        finally
        {
            try { AndroidJNI.DetachCurrentThread(); } catch { /* ignore */ }
        }
#endif
        });

        // 3) Keep UI responsive
        while (!task.IsCompleted) yield return null;

        if (task.IsFaulted)
        {
            var ex = task.Exception.Flatten().InnerException ?? task.Exception;
            //_algoBusy = false;
            onError?.Invoke(ex);
            yield break;
        }

        string result = task.Result ?? string.Empty;

        // 4) Save (main thread) — inputs, then result (with optional suffix)
        try
        {
            if (saveInputs)
                SaveAlgoInputsFromSnapshot(actionSnapshot, rowSnapshot, alsoCopyToDownloads);

            if (saveResult)
                SaveAlgoResultToLocal(result, alsoCopyToDownloads, resultLabel); // <— use suffix here
        }
        catch (Exception saveEx)
        {
            // Surface save errors too (so you can see paths/permission issues)
            //_algoBusy = false;
            onError?.Invoke(saveEx);
            yield break;
        }

        //_algoBusy = false;
        onComplete?.Invoke(result);
    }


    // Save the *snapshotted* inputs (no re-reading live buffers)
    public string SaveAlgoInputsFromSnapshot(string actionSignal, string rowDataJson, bool alsoCopyToDownloads = true)
    {
        string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string dumpDir = Path.Combine(Application.persistentDataPath, "debug_dumps");
        Directory.CreateDirectory(dumpDir);

        string actionName = $"actionSignal_{ts}.csv";
        string rowName = $"rowData_{ts}.json";
        string actionPath = Path.Combine(dumpDir, actionName);
        string rowPath = Path.Combine(dumpDir, rowName);

        File.WriteAllText(actionPath, actionSignal, Encoding.UTF8);
        File.WriteAllText(rowPath, rowDataJson, Encoding.UTF8);

#if UNITY_ANDROID && !UNITY_EDITOR
    if (alsoCopyToDownloads)
    {
        TrySaveToAndroidDownloads(actionName, Encoding.UTF8.GetBytes(actionSignal), "text/csv");
        TrySaveToAndroidDownloads(rowName,    Encoding.UTF8.GetBytes(rowDataJson),  "application/json");
    }
#endif

        string msg = $"[SaveAlgoInputsFromSnapshot]\n{actionPath}\n{rowPath}\n";
        Debug.Log(msg);
        return msg;
    }

    public IEnumerator RunAlgoFakeNowAsync(
    Algo2FakeDataProvider fake,
    bool saveInputs = true,
    bool saveResult = true,
    bool alsoCopyToDownloads = false,
    Action<string> onComplete = null,
    Action<Exception> onError = null,
    string resultLabel = "fake")
    {
        if (fake == null) { onError?.Invoke(new ArgumentNullException(nameof(fake))); yield break; }
        if (_algoBusy) { onError?.Invoke(new InvalidOperationException("[MovementTracker] Algo already running.")); yield break; }
        _algoBusy = true;

        // Build FAKE snapshots (strict)
        string actRaw, rowRaw;
        try
        {
            actRaw = fake.BuildActionSignalPhasedStrict();
            rowRaw = fake.BuildRowDataJsonPhasedStrict();
        }
        catch (Exception e)
        {
            _algoBusy = false;
            onError?.Invoke(e);
            yield break;
        }

        // Sanity + auto-fix (reuses your helpers)
        float tSanity0 = Time.realtimeSinceStartup;
        bool actOk = TryMakeStrictAction(actRaw, out string actionSnapshot, out string actRep, autoFix: true);
        bool rowOk = TryMakeStrictRow(rowRaw, out string rowSnapshot, out string rowRep, autoFix: true);
        float tSanity = Time.realtimeSinceStartup - tSanity0;
        Diag($"[FAKE/SANITY] {actRep}\n[FAKE/SANITY] {rowRep}\n[FAKE/SANITY] time={tSanity:0.000}s");

        if (actionSnapshot.Length == 0 || rowSnapshot.Length < 2)
        {
            _algoBusy = false;
            onError?.Invoke(new Exception("Sanity check failed: empty action/row payload."));
            yield break;
        }

        // Cache params
        int bin = binSizeSec, pre = preSec, act = actSec, post = postSec;
        int sPad = startPaddingSplitSec, tShift = testTimeShiftSec, ePad = endPaddingSec, noAct = manualNoActPeriodSec;
        int mLag = maxLag, minSpk = minRequiredSpikes, patience = earlyStopPatience, defInt = defaultIntervalSec, defNA = defaultNumActions;
        double pthr = minPThreshold;

        // Heavy work off main thread
        var task = System.Threading.Tasks.Task.Run(() =>
        {
#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJNI.AttachCurrentThread();
        try
        {
#endif
            return Algo2Bridge.CallRunAlgorithmFromJson(
                actionSnapshot, rowSnapshot,
                bin, pre, act, post, sPad, tShift, ePad, noAct,
                mLag, pthr, minSpk, patience, defInt, defNA
            ) ?? string.Empty;
#if UNITY_ANDROID && !UNITY_EDITOR
        }
        finally { try { AndroidJNI.DetachCurrentThread(); } catch { } }
#endif
        });

        while (!task.IsCompleted) yield return null;

        if (task.IsFaulted)
        {
            var ex = task.Exception.Flatten().InnerException ?? task.Exception;
            _algoBusy = false;
            onError?.Invoke(ex);
            yield break;
        }

        string result = task.Result ?? string.Empty;

        try
        {
            if (saveInputs) SaveAlgoInputsFromSnapshot(actionSnapshot, rowSnapshot, alsoCopyToDownloads);
            if (saveResult) SaveAlgoResultToLocal(result, alsoCopyToDownloads, resultLabel);
        }
        catch (Exception saveEx)
        {
            _algoBusy = false;
            onError?.Invoke(saveEx);
            yield break;
        }

        _algoBusy = false;
        onComplete?.Invoke(result);
    }


    #endregion

    #region === sanity check helper ===
    private void Diag(string msg)
    {
        // timestamp the line
        string line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        _diagLines.Enqueue(line);
        while (_diagLines.Count > diagMaxLines) _diagLines.Dequeue();

        if (diagTMP)
        {
            // rebuild (cheap: at most diagMaxLines lines)
            var sb = new System.Text.StringBuilder(2048);
            foreach (var l in _diagLines) sb.AppendLine(l);
            diagTMP.text = sb.ToString();
        }
    }

    private static string Tail(string s, int n)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        return (s.Length <= n) ? s : s.Substring(s.Length - n, n);
    }

    // -------------------------------------------------------
    // Full sanity checks for action CSV and row JSON (strict)
    // -------------------------------------------------------
    private static bool TryMakeStrictAction(string raw,
                                            out string strict,
                                            out string report,
                                            bool autoFix = true)
    {
        // Accept digits '0'/'1' separated by single commas, no leading/trailing comma.
        if (string.IsNullOrEmpty(raw)) { strict = ""; report = "[ACT] empty"; return false; }

        int nDigits = 0, nCommas = 0, bad = 0;
        bool prevComma = true; // leading comma not allowed
        var sb = autoFix ? new System.Text.StringBuilder(raw.Length) : null;

        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '0' || c == '1')
            {
                nDigits++;
                if (sb != null) sb.Append(c);
                prevComma = false;
            }
            else if (c == ',')
            {
                // collapse consecutive commas
                if (prevComma) { bad++; if (sb == null) { /* keep going */ } else continue; }
                nCommas++;
                if (sb != null) sb.Append(',');
                prevComma = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                // strip whitespace
                if (autoFix) { /* skip */ } else { bad++; }
            }
            else
            {
                bad++;
                if (!autoFix) { /* keep as-is */ }
            }
        }

        // trim trailing comma if present
        if (autoFix)
        {
            if (sb.Length > 0 && sb[^1] == ',') sb.Length -= 1;
            strict = sb.ToString();
        }
        else
        {
            strict = raw;
            if (strict.Length > 0 && strict[^1] == ',') bad++;
        }

        bool ok = (nDigits > 0) && (bad == 0) && (strict.Length > 0) && (strict[^1] != ',');
        report = $"[ACT] lenRaw={raw.Length}, lenStrict={strict.Length}, digits={nDigits}, commas={nCommas}, bad={bad}, ok={ok}";
        return ok;
    }

    private static bool TryMakeStrictRow(string raw,
                                         out string strict,
                                         out string report,
                                         bool autoFix = true)
    {
        // Expect a JSON array [...] possibly with a trailing comma before ']'.
        if (string.IsNullOrEmpty(raw)) { strict = "[]"; report = "[ROW] empty→[]"; return false; }

        // Fast trim
        int start = 0; while (start < raw.Length && char.IsWhiteSpace(raw[start])) start++;
        int end = raw.Length - 1; while (end >= 0 && char.IsWhiteSpace(raw[end])) end--;

        if (start > end) { strict = "[]"; report = "[ROW] whitespace only→[]"; return false; }

        bool hasBracket = raw[start] == '[' && raw[end] == ']';
        // Fix common ",]" case while preserving content inside quotes
        bool removedTrailingComma = false;
        if (hasBracket && autoFix)
        {
            // walk backward to the char before the closing ']'
            int k = end - 1;
            while (k >= start && char.IsWhiteSpace(raw[k])) k--;
            if (k >= start && raw[k] == ',')
            {
                // make strict by removing that comma
                var sb = new System.Text.StringBuilder(end - start + 1);
                sb.Append(raw, start, k - start);     // everything before the comma
                sb.Append(raw, k + 1, end - k);       // skip comma, keep ']'
                strict = sb.ToString();
                removedTrailingComma = true;
            }
            else
            {
                strict = raw.Substring(start, end - start + 1);
            }
        }
        else
        {
            strict = raw.Substring(start, end - start + 1);
        }

        // Lightweight structural sweep: ensure brackets/quotes are balanced enough
        int depth = 0; bool inStr = false; bool ok = true;
        for (int i = 0; i < strict.Length; i++)
        {
            char c = strict[i];
            if (inStr)
            {
                if (c == '\\') { i++; continue; } // skip escaped char
                if (c == '\"') inStr = false;
                continue;
            }
            if (c == '\"') { inStr = true; continue; }
            if (c == '{') depth++;
            else if (c == '}') { depth--; if (depth < 0) { ok = false; break; } }
        }
        if (inStr) ok = false; // unclosed string

        // Final check: must start '[' end ']' and non-negative depth
        ok = ok && strict.Length >= 2 && strict[0] == '[' && strict[^1] == ']';

        report = $"[ROW] lenRaw={raw.Length}, lenStrict={strict.Length}, removedTrailingComma={removedTrailingComma}, depthOK={depth >= 0}, ok={ok}";
        return ok;
    }

    #endregion
}
