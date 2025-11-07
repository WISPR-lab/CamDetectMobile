using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;

public class Algo2PhoneTester : MonoBehaviour
{
    [Header("Refs")]
    public MovementTracker movementTracker;     // required
    public Algo2FakeDataProvider fakeProvider;  // optional; auto-created if null
    public TextMeshProUGUI output;              // optional: where to print results
    public TextMeshProUGUI savemsg_output;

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

    void Awake()
    {
        if (testRealButton) testRealButton.onClick.AddListener(() => StartCoroutine(RunRealOnPhone()));
        if (testFakeButton) testFakeButton.onClick.AddListener(() => StartCoroutine(RunFakeOnPhone()));
        if (testBothButton) testBothButton.onClick.AddListener(() => StartCoroutine(RunBothOnPhone()));
    }

    private IEnumerator RunBothOnPhone()
    {
        yield return RunRealOnPhone();
        yield return RunFakeOnPhone();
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
                autoFinalizeCapture: true
            );
        }
        catch (System.Exception e)
        {
            Print($"[REAL] Exception: {e}");
            yield break;
        }
        //string savemsg = movementTracker.SaveAlgoInputsToLocal();
        //savemsg_output.text = savemsg;
        float dt = Time.realtimeSinceStartup - t0;

        Print($"[REAL] flags={flagsCount}, strictCSVChars={strictChars}, resultLen={SafeLen(result)}, took {dt:0.000}s\n{Trunc(result)}");
#else
        Print("[REAL] Not running: build to Android.");
#endif
        yield break;
    }

    private IEnumerator RunFakeOnPhone()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!movementTracker)
        {
            Print("[FAKE] MovementTracker missing.");
            yield break;
        }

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

        float t0 = Time.realtimeSinceStartup;
        string result = string.Empty;
        try
        {
            result = movementTracker.RunAlgoFakeNow(fakeProvider);
        }
        catch (System.Exception e)
        {
            Print($"[FAKE] Exception: {e}");
            yield break;
        }
        float dt = Time.realtimeSinceStartup - t0;
        Print($"[FAKE] resultLen={SafeLen(result)}, took {dt:0.000}s\n{Trunc(result)}");
#else
        Print("[FAKE] Not running: build to Android.");
#endif
        yield break;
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
