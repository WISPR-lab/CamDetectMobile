using UnityEngine;
using System.Text;
using System;
using System.Collections.Generic;

public class Algo2FakeDataProvider : MonoBehaviour
{
    [Header("Phased Action Pattern")]
    public int startPeriodSec = 300;  // leading zeros
    public int actionSec = 8;    // each 'on' burst
    public int intervalSec = 34;   // non-action gap
    public int numActions = 4;    // number of bursts
    public int endPaddingSec = 10;   // trailing zeros

    [Header("Sniff Synthesis")]
    public int backgroundMacCount = 6;
    public int primaryOnPerSec = 40;
    public int primaryOffPerSec = 2;
    public int backgroundPerSec = 10;

    public int jitterMsPerEvent = 12;
    public long startUtcMs = 0;   // 0 -> now
    public int randomSeed = 1234;

    [Tooltip("If >0, scale the overall rates to approx hit this many events.")]
    public int targetTotalEvents = 0;

    // --- Action CSV (strict) ---
    public string BuildActionSignalPhasedStrict()
    {
        var sb = new StringBuilder(Mathf.Max(1024, TotalSeconds() * 2 + 16));

        void AppendZeros(int n) { for (int i = 0; i < n; i++) { if (sb.Length > 0) sb.Append(','); sb.Append('0'); } }
        void AppendOnes(int n) { for (int i = 0; i < n; i++) { if (sb.Length > 0) sb.Append(','); sb.Append('1'); } }

        AppendZeros(startPeriodSec);
        for (int k = 0; k < numActions; k++)
        {
            AppendOnes(actionSec);
            if (k < numActions - 1) AppendZeros(intervalSec);
        }
        AppendZeros(endPaddingSec);
        return sb.ToString();
    }

    // Keep compatibility if you still call these elsewhere:
    public string BuildActionSignalStrict() => BuildActionSignalPhasedStrict();

    private int TotalSeconds()
    {
        if (numActions <= 0) return startPeriodSec + endPaddingSec;
        return startPeriodSec + endPaddingSec + numActions * actionSec + (numActions - 1) * intervalSec;
    }

    // --- Row JSON (strict) ---
    public string BuildRowDataJsonPhasedStrict()
    {
        int T = TotalSeconds();
        var rng = (randomSeed == 0) ? new System.Random() : new System.Random(randomSeed);
        long t0 = (startUtcMs == 0) ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : startUtcMs;

        // primary spiky MAC + background MACs
        string primaryMac = RandomMac(rng);
        var bgMacs = new List<string>(Mathf.Max(0, backgroundMacCount));
        for (int i = 0; i < backgroundMacCount; i++) bgMacs.Add(RandomMac(rng));

        var flags = BuildActionSignalPhasedStrict().Split(',');
        if (flags.Length != T) T = flags.Length; // defensive

        // Optional global scaling to hit targetTotalEvents
        double scale = 1.0;
        if (targetTotalEvents > 0)
        {
            double expPrimary = 0, expBg = 0;
            for (int s = 0; s < T; s++)
            {
                bool on = flags[s] == "1";
                expPrimary += on ? primaryOnPerSec : primaryOffPerSec;
                expBg += backgroundPerSec;
            }
            double expTotal = expPrimary + expBg;
            if (expTotal > 1e-6) scale = Math.Max(0.05, targetTotalEvents / expTotal);
        }

        var events = new List<(long ts, int len, string sa, string da)>(Mathf.Max(2048, T * (primaryOnPerSec + backgroundPerSec)));

        for (int s = 0; s < T; s++)
        {
            bool on = flags[s] == "1";
            int pCount = (int)Math.Round((on ? primaryOnPerSec : primaryOffPerSec) * scale);
            int bCount = (int)Math.Round(backgroundPerSec * scale);

            MakeIntraSecond(events, t0 + s * 1000L, pCount, primaryMac, rng);
            MakeBackground(events, t0 + s * 1000L, bCount, bgMacs, rng);
        }

        events.Sort((a, b) => a.ts.CompareTo(b.ts));

        var sb = new StringBuilder(Mathf.Max(4096, events.Count * 96));
        sb.Append('[');
        for (int i = 0; i < events.Count; i++)
        {
            var (ts, len, sa, da) = events[i];
            if (i > 0) sb.Append(',');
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

    // Keep compatibility if you still call this elsewhere:
    public string BuildRowDataJsonStrict() => BuildRowDataJsonPhasedStrict();

    private void MakeIntraSecond(List<(long ts, int len, string sa, string da)> outList,
                                 long secStartMs, int count, string sa, System.Random rng)
    {
        if (count <= 0) return;
        double step = 1000.0 / (count + 1);
        for (int i = 1; i <= count; i++)
        {
            int jitter = (jitterMsPerEvent > 0) ? rng.Next(-jitterMsPerEvent, jitterMsPerEvent + 1) : 0;
            long ts = secStartMs + (long)Math.Round(i * step) + jitter;
            int len = rng.Next(300, 1500);
            string da = RandomMac(rng);
            outList.Add((ts, len, sa, da));
        }
    }

    private void MakeBackground(List<(long ts, int len, string sa, string da)> outList,
                                long secStartMs, int total, List<string> bgMacs, System.Random rng)
    {
        if (total <= 0 || bgMacs.Count == 0) return;
        double step = 1000.0 / (total + 1);
        for (int i = 1; i <= total; i++)
        {
            int jitter = (jitterMsPerEvent > 0) ? rng.Next(-jitterMsPerEvent, jitterMsPerEvent + 1) : 0;
            long ts = secStartMs + (long)Math.Round(i * step) + jitter;
            int len = rng.Next(100, 800);
            string sa = bgMacs[rng.Next(bgMacs.Count)];
            string da = RandomMac(rng);
            outList.Add((ts, len, sa, da));
        }
    }

    private static string RandomMac(System.Random rng)
    {
        Span<byte> b = stackalloc byte[6];
        for (int i = 0; i < 6; i++) b[i] = (byte)rng.Next(0, 256);
        return $"{b[0]:x2}:{b[1]:x2}:{b[2]:x2}:{b[3]:x2}:{b[4]:x2}:{b[5]:x2}";
    }
}
