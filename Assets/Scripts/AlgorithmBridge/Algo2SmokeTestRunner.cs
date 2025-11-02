using UnityEngine;
using TMPro;
using System;
using System.Text;

public class Algo2SmokeTestRunner : MonoBehaviour
{
    [Header("Refs")]
    public TextMeshProUGUI output;        // optional: show result here
    public MovementTracker moveTracker;   // optional: to reuse its builders (not required)

    [Header("Fake Data Settings")]
    public int sniffCount = 200;          // number of fake sniff objects
    public int sniffStepMs = 100;         // spacing between frames
    public int actionSeconds = 180;       // length of actionSignal in seconds
    public int onSeconds = 8;
    public int offSeconds = 30;
    public bool startWithOne = false;

    [Header("Algo Params")]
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

    [ContextMenu("Run Algo2 Smoke Test")]
    public void RunSmokeTest()
    {
        // 1) Build strict rowDataJson: [ {...},{...}, ... ]
        string rowDataJson = BuildRowDataJsonStrict(sniffCount, sniffStepMs);

        // 2) Build strict actionSignal: "0,1,1,0,..."
        string actionSignal = BuildActionSignalOnOffStrict(actionSeconds, onSeconds, offSeconds, startWithOne);

        // 3) Call the boxing wrapper (works on Android; Editor returns a mock string)
        string result = Algo2Bridge.CallRunAlgorithmFromJson(
            actionSignal,
            rowDataJson,
            binSizeSec,
            preSec,
            actSec,
            postSec,
            startPaddingSplitSec,
            testTimeShiftSec,
            endPaddingSec,
            manualNoActPeriodSec,
            maxLag,
            minPThreshold,
            minRequiredSpikes,
            earlyStopPatience,
            defaultIntervalSec,
            defaultNumActions
        );

        if (output) output.text = result;
        Debug.Log("[SmokeTest] Result: " + result);
    }

    // ---------- Helpers ----------

    // Strict JSON (no trailing comma): [ { ... }, { ... }, ... ]
    private static string BuildRowDataJsonStrict(int count, int stepMs)
    {
        var sb = new StringBuilder(Mathf.Max(1024, count * 90));
        long t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        sb.Append('[');
        for (int i = 0; i < count; i++)
        {
            if (i > 0) sb.Append(',');
            long ts = t0 + (long)i * stepMs;
            int len = UnityEngine.Random.Range(60, 1500);
            string sa = RandomMac();
            string da = RandomMac();

            // {"event":"sniff","meta":{"timestamp_utc_ms":...},"frame":{"len":...,"sa":"..","da":".."}}
            sb.Append("{\"event\":\"sniff\",\"meta\":{\"timestamp_utc_ms\":");
            sb.Append(ts);
            sb.Append("},\"frame\":{\"len\":");
            sb.Append(len);
            sb.Append(",\"sa\":\"");
            sb.Append(sa);
            sb.Append("\",\"da\":\"");
            sb.Append(da);
            sb.Append("\"}}");
        }
        sb.Append(']');
        return sb.ToString();
    }

    // Strict comma-separated 0/1 with NO trailing comma: "0,0,1,1,0"
    private static string BuildActionSignalOnOffStrict(int totalSeconds, int onSeconds, int offSeconds, bool startWithOne)
    {
        if (totalSeconds <= 0) return string.Empty;
        if (onSeconds <= 0) onSeconds = 1;
        if (offSeconds <= 0) offSeconds = 1;

        var sb = new StringBuilder(totalSeconds * 2 + 8);
        bool on = startWithOne;
        int remaining = on ? onSeconds : offSeconds;

        for (int t = 0; t < totalSeconds; t++)
        {
            if (t > 0) sb.Append(',');
            sb.Append(on ? '1' : '0');

            remaining--;
            if (remaining == 0)
            {
                on = !on;
                remaining = on ? onSeconds : offSeconds;
            }
        }
        return sb.ToString();
    }

    private static string RandomMac()
    {
        var b = new byte[6];
        for (int i = 0; i < 6; i++) b[i] = (byte)UnityEngine.Random.Range(0, 256);
        return $"{b[0]:x2}:{b[1]:x2}:{b[2]:x2}:{b[3]:x2}:{b[4]:x2}:{b[5]:x2}";
    }
}
