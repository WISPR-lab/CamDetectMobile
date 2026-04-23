using System.Collections.Generic;
using System.Text;
using UnityEngine;

public abstract class SampledActionSignalSourceBase : ActionSignalSourceBase
{
    [Header("Recording")]
    public float recordInterval = 0.1f;

    private readonly List<float> timestamps = new();
    private readonly List<int> sampledValues = new();
    private readonly StringBuilder oneSecondStream = new(1_000_000);

    private float startTime;
    private float recordTimer;
    private float oneSecondTimer;

    public override void BeginTracking()
    {
        startTime = Time.time;
        recordTimer = 0f;
        oneSecondTimer = 0f;

        timestamps.Clear();
        sampledValues.Clear();
        oneSecondStream.Length = 0;

        IsTracking = true;
        OnTrackingStarted();
    }

    public override void EndTracking()
    {
        if (!IsTracking) return;

        IsTracking = false;
        OnTrackingEnded();
    }

    private void Update()
    {
        if (!IsTracking) return;

        OnTrackingFrame();

        int signalValue = Mathf.Clamp(GetCurrentSignalValue(), 0, 1);
        float elapsed = Time.time - startTime;
        float safeRecordInterval = Mathf.Max(0.01f, recordInterval);

        recordTimer += Time.deltaTime;
        while (recordTimer >= safeRecordInterval)
        {
            recordTimer -= safeRecordInterval;
            timestamps.Add(elapsed);
            sampledValues.Add(signalValue);
        }

        oneSecondTimer += Time.deltaTime;
        while (oneSecondTimer >= 1f)
        {
            oneSecondTimer -= 1f;
            oneSecondStream.Append(signalValue);
            oneSecondStream.Append(',');
        }
    }

    protected virtual void OnTrackingStarted() { }
    protected virtual void OnTrackingEnded() { }
    protected virtual void OnTrackingFrame() { }
    protected abstract int GetCurrentSignalValue();

    protected IReadOnlyList<float> Timestamps => timestamps;
    protected IReadOnlyList<int> SampledValues => sampledValues;

    public override string GetActionSignalStrict1Hz()
    {
        if (oneSecondStream.Length > 0 && oneSecondStream[oneSecondStream.Length - 1] == ',')
            return oneSecondStream.ToString(0, oneSecondStream.Length - 1);

        return oneSecondStream.ToString();
    }

    public override string GetSignalTimelineCsv()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("elapsed_s,signal");

        int count = Mathf.Min(timestamps.Count, sampledValues.Count);
        for (int i = 0; i < count; i++)
            sb.AppendLine($"{timestamps[i]:F3},{sampledValues[i]}");

        return sb.ToString();
    }
}
