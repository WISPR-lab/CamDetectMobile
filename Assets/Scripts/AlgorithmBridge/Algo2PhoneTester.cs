using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using System;
using System.Threading.Tasks; // for clarity if you add Task-based helpers later

public class Algo2PhoneTester : MonoBehaviour
{
    [Header("Refs")]
    public MovementTracker movementTracker;     // required
    public Algo2FakeDataProvider fakeProvider;  // optional; auto-created if null
    public TextMeshProUGUI output;              // optional: where to print results
    public TextMeshProUGUI savemsg_output;      // optional: where to print save path/status

    [Header("UI Buttons (phone only)")]
    public Button testRealButton;
    public Button testFakeButton;
    public Button testBothButton;

    [Header("Fake Defaults (if provider is auto-created)")]
    public int fakeSniffCount = 200;
    public int fakeSniffStepMs = 100;
    public int fakeTotalSeconds = 180;
    public int fakeOnSeconds = 8;
    public int fakeOffSeconds = 30;
    public bool fakeStartWithOne = false;
    public bool fakeRandomAction = false;
    [Range(0f, 1f)] public float fakeProbOne = 0.5f;
    public int fakeSeed = 0;

    // prevent double-taps
    private bool _busy;

    


    void Awake()
    {
        if (testRealButton) testRealButton.onClick.AddListener(() => StartCoroutine(RunRealOnPhoneAsync()));
        if (testFakeButton) testFakeButton.onClick.AddListener(() => StartCoroutine(RunFakeOnPhoneAsync()));
        //if (testBothButton) testBothButton.onClick.AddListener(() => StartCoroutine(RunBothOnPhoneAsync()));
    }

    private IEnumerator RunBothOnPhoneAsync()
    {
        yield return RunRealOnPhoneAsync();
        yield return RunFakeOnPhoneAsync();
    }

    private IEnumerator RunRealOnPhone()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!movementTracker)
        {
            Print("[REAL] MovementTracker missing.");
            yield break;
        }

        // --- gather action-signal lengths BEFORE the call ---
        string rawAction = movementTracker.GetInRoomFlags1sStream(); // may end with comma
        int flagsCount   = CountFlags01(rawAction);                  // number of 0/1 entries
        string strictCSV = TrimTrailingComma(rawAction);             // remove trailing comma for strict
        int strictChars  = SafeLen(strictCSV);

        float t0 = Time.realtimeSinceStartup;
        string result = string.Empty;
        try
        {
            result = movementTracker.RunAlgoRealNow(
                useOneSecondStream: true,
                autoFinalizeCapture: false
            );
        }
        catch (System.Exception e)
        {
            Print($"[REAL] Exception: {e}");
            yield break;
        }
        string savemsg = movementTracker.SaveAlgoInputsToLocal();
        savemsg_output.text = savemsg;
        float dt = Time.realtimeSinceStartup - t0;

        Print($"[REAL] flags={flagsCount}, strictCSVChars={strictChars}, resultLen={SafeLen(result)}, took {dt:0.000}s\n{Trunc(result)}");
#else
        Print("[REAL] Not running: build to Android.");
#endif
        yield break;
    }


    // ---------------- REAL (asynchronous) ----------------
    private IEnumerator RunRealOnPhoneAsync()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_busy) { Print("[REAL] Busy..."); yield break; }
        _busy = true;

        if (!movementTracker)
        {
            Print("[REAL] MovementTracker missing.");
            _busy = false;
            yield break;
        }

        // quick pre-stats for UI (non-blocking)
        string rawAction = movementTracker.GetInRoomFlags1sStream();  // may end with comma
        int flagsCount   = CountFlags01(rawAction);
        int strictChars  = SafeLen(TrimTrailingComma(rawAction));

        float t0 = Time.realtimeSinceStartup;
        string result = null;
        System.Exception err = null;

        //StartCoroutine(ShowBusySpinner());

       


        // Run heavy algo off the main thread; save inputs/results inside to avoid blocking
        yield return StartCoroutine(movementTracker.RunAlgoRealNowAsync(
            useOneSecondStream: true,
            autoFinalizeCapture: false,
            saveInputs: true,           // MovementTracker will save actionSignal & rowData
            saveResult: true,           // MovementTracker will save result
            alsoCopyToDownloads: false, // keep false for speed; you can export later
            onComplete: (r) => { result = r; },
            onError: (ex) => { err = ex; }
        ));

        float dt = Time.realtimeSinceStartup - t0;

        if (err != null)
        {
            Print("[REAL] Error: " + err.Message);
            if (savemsg_output) savemsg_output.text = "Save skipped due to error.";
            _busy = false;
            yield break;
        }

        // Where files went
        if (savemsg_output)
        {
            savemsg_output.text = $"Saved under:\n{Application.persistentDataPath}/debug_dumps";
        }

        Print($"[REAL] flags={flagsCount}, strictCSVChars={strictChars}, resultLen={SafeLen(result)}, took {dt:0.000}s\n{Trunc(result)}");
        _busy = false;
#else
        Print("[REAL] Not running: build to Android.");
        yield break;
#endif
    }

    //private IEnumerator ShowBusySpinner()
    //{
    //    while (movementTracker != null && movementTracker.IsAlgoBusy)
    //    {
    //        Print("[REAL] Running¡­ " + DateTime.Now.ToLongTimeString());
    //        yield return new WaitForSeconds(0.5f);
    //    }
    //}

    // ---------------- FAKE (asynchronous to match pattern) ----------------
    private IEnumerator RunFakeOnPhoneAsync()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_busy) { Print("[FAKE] Busy..."); yield break; }
        _busy = true;

        if (!movementTracker)
        {
            Print("[FAKE] MovementTracker missing.");
            _busy = false;
            yield break;
        }

        // ensure we have a fake provider
        if (!fakeProvider)
        {
            var go = new GameObject("Algo2FakeDataProvider(Auto)");
            fakeProvider = go.AddComponent<Algo2FakeDataProvider>();
            fakeProvider.sniffCount   = fakeSniffCount;
            fakeProvider.sniffStepMs  = fakeSniffStepMs;
            fakeProvider.totalSeconds = fakeTotalSeconds;
            fakeProvider.onSeconds    = fakeOnSeconds;
            fakeProvider.offSeconds   = fakeOffSeconds;
            fakeProvider.startWithOne = fakeStartWithOne;
            fakeProvider.randomAction = fakeRandomAction;
            fakeProvider.probOne      = fakeProbOne;
            fakeProvider.randomSeed   = fakeSeed;
        }

        // SNAPSHOT fake inputs on main thread
        string actionSnapshot = fakeProvider.BuildActionSignalStrict();
        string rowSnapshot    = fakeProvider.BuildRowDataJsonStrict();

        float t0 = Time.realtimeSinceStartup;
        string result = string.Empty;
        System.Exception err = null;

        // Do the heavy part off the main thread
        bool done = false;
        Task<string> task = Task.Run(() =>
        {
            try
            {
                return Algo2Bridge.CallRunAlgorithmFromJson(
                    actionSnapshot, rowSnapshot,
                    movementTracker.binSizeSec,
                    movementTracker.preSec,
                    movementTracker.actSec,
                    movementTracker.postSec,
                    movementTracker.startPaddingSplitSec,
                    movementTracker.testTimeShiftSec,
                    movementTracker.endPaddingSec,
                    movementTracker.manualNoActPeriodSec,
                    movementTracker.maxLag,
                    movementTracker.minPThreshold,
                    movementTracker.minRequiredSpikes,
                    movementTracker.earlyStopPatience,
                    movementTracker.defaultIntervalSec,
                    movementTracker.defaultNumActions
                ) ?? string.Empty;
            }
            catch (System.Exception ex)
            {
                err = ex;
                return string.Empty;
            }
            finally { done = true; }
        });

        while (!done) yield return null;
        result = task.Result;
        float dt = Time.realtimeSinceStartup - t0;

        if (err != null)
        {
            Print("[FAKE] Error: " + err.Message);
            if (savemsg_output) savemsg_output.text = "Save skipped due to error.";
            _busy = false;
            yield break;
        }

        // Save the exact fake snapshots + result (main thread, quick)
        movementTracker.SaveAlgoInputsFromSnapshot(actionSnapshot, rowSnapshot, alsoCopyToDownloads: false);
        movementTracker.SaveAlgoResultToLocal(result, alsoCopyToDownloads: false, filenameSuffix: "fake");
        if (savemsg_output) savemsg_output.text = $"Saved under:\n{Application.persistentDataPath}/debug_dumps";

        Print($"[FAKE] resultLen={SafeLen(result)}, took {dt:0.000}s\n{Trunc(result)}");
        _busy = false;
#else
        Print("[FAKE] Not running: build to Android.");
        yield break;
#endif
    }

    // ---- helpers ----
    private void Print(string msg)
    {
        Debug.Log(msg);
        if (output) output.text = msg;
    }

    private static int SafeLen(string s) => string.IsNullOrEmpty(s) ? 0 : s.Length;

    private static string Trunc(string s, int max = 400)
    {
        if (string.IsNullOrEmpty(s)) return s;
        return s.Length <= max ? s : s.Substring(0, max) + " ...";
    }

    // Count how many 0/1 flags are present in the CSV (handles trailing comma)
    private static int CountFlags01(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int c = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch == '0' || ch == '1') c++;
        }
        return c;
    }

    private static string TrimTrailingComma(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        return (s[s.Length - 1] == ',') ? s.Substring(0, s.Length - 1) : s;
    }

    
}
