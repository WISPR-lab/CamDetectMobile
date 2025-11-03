using UnityEngine;
using System.Text;
using System;

public class Algo2FakeDataProvider : MonoBehaviour
{
    [Header("Sniff (rowDataJson)")]
    public int sniffCount = 200;
    public int sniffStepMs = 100;
    public long startUtcMs = 0;  // 0 -> use now

    [Header("Action Signal")]
    public int totalSeconds = 180;
    public int onSeconds = 8;
    public int offSeconds = 30;
    public bool startWithOne = false;
    public bool randomAction = false;
    [Range(0f, 1f)] public float probOne = 0.5f;
    public int randomSeed = 0;

    // ---- PUBLIC: strict builders ----
    public string BuildRowDataJsonStrict()
    {
        int count = Mathf.Max(0, sniffCount);
        int step = Mathf.Max(1, sniffStepMs);
        long t0 = (startUtcMs == 0) ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : startUtcMs;

        var sb = new StringBuilder(Mathf.Max(1024, count * 96));
        sb.Append('[');
        for (int i = 0; i < count; i++)
        {
            if (i > 0) sb.Append(',');
            long ts = t0 + (long)i * step;
            int len = UnityEngine.Random.Range(60, 1500);
            string sa = RandomMac();
            string da = RandomMac();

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

    public string BuildActionSignalStrict()
    {
        return randomAction
            ? BuildActionSignalRandomStrict(totalSeconds, probOne, randomSeed)
            : BuildActionSignalOnOffStrict(totalSeconds, onSeconds, offSeconds, startWithOne);
    }

    // ---- helpers ----
    public static string BuildActionSignalOnOffStrict(int totalSeconds, int onSeconds, int offSeconds, bool startWithOne)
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

    public static string BuildActionSignalRandomStrict(int totalSeconds, float probOne, int seed)
    {
        if (totalSeconds <= 0) return string.Empty;
        var sb = new StringBuilder(totalSeconds * 2 + 8);
        var rng = (seed == 0) ? new System.Random() : new System.Random(seed);
        for (int i = 0; i < totalSeconds; i++)
        {
            if (i > 0) sb.Append(',');
            bool one = rng.NextDouble() < probOne;
            sb.Append(one ? '1' : '0');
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
