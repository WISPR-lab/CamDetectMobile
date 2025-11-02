using UnityEngine;

public static class Algo2Bridge
{
    // Box helpers so JNI can match java.lang.Integer / java.lang.Double
    private static AndroidJavaObject JInt(int v) => new AndroidJavaObject("java.lang.Integer", v);
    private static AndroidJavaObject JDbl(double v) => new AndroidJavaObject("java.lang.Double", v);

    /// <summary>
    /// Calls com.wispr.AlgorithumTwoService.runAlgorithmFromJson(String,String,Integer...).
    /// Prints full Java stack traces if anything fails.
    /// </summary>
    public static string CallRunAlgorithmFromJson(
        string actionSignalString,
        string rowDataJson,
        // Reasonable defaults ¨C replace with your real config
        int binSizeSec = 1,
        int preSec = 3,
        int actSec = 8,
        int postSec = 30,
        int startPaddingSplitSec = 0,
        int testTimeShiftSec = 0,
        int endPaddingSec = 0,
        int manualNoActPeriodSec = 0,
        int maxLag = 10,
        double minPThreshold = 0.05,
        int minRequiredSpikes = 3,
        int earlyStopPatience = 5,
        int defaultIntervalSec = 30,
        int defaultNumActions = 4
    )
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var cls = new AndroidJavaClass("com.wispr.AlgorithumTwoService"))
            {
                object[] args =
                {
                    actionSignalString, rowDataJson,
                    JInt(binSizeSec), JInt(preSec), JInt(actSec), JInt(postSec),
                    JInt(startPaddingSplitSec), JInt(testTimeShiftSec), JInt(endPaddingSec), JInt(manualNoActPeriodSec),
                    JInt(maxLag), JDbl(minPThreshold), JInt(minRequiredSpikes), JInt(earlyStopPatience),
                    JInt(defaultIntervalSec), JInt(defaultNumActions)
                };

                string result = cls.CallStatic<string>("runAlgorithmFromJson", args);
                return result;
            }
        }
        catch (AndroidJavaException e)
        {
            // Dump the Java-side stack trace so you can see exactly where it failed
            Debug.LogError("[Algo2Bridge] AndroidJavaException: " + e.Message + "\n" + e.StackTrace);

            // Also log small previews of your inputs (helps spot JSON issues)
            string aPrev = (actionSignalString == null) ? "null" : actionSignalString.Substring(0, Mathf.Min(200, actionSignalString.Length));
            string rPrev = (rowDataJson == null) ? "null" : rowDataJson.Substring(0, Mathf.Min(200, rowDataJson.Length));
            Debug.LogError($"[Algo2Bridge] actionSignal preview: {aPrev}");
            Debug.LogError($"[Algo2Bridge] rowDataJson preview: {rPrev}");

            return string.Empty;
        }
#else
        Debug.Log("[Algo2Bridge] Editor mock call.");
        return "{\"status\":\"editor-mock\"}";
#endif
    }
}
