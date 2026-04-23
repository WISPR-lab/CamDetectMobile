using System.Collections.Generic;
using UnityEngine;

public class ActionSignalSourceSelector : ActionSignalSourceBase
{
    [Header("Configured Sources")]
    [SerializeField] private List<ActionSignalSourceBase> sources = new();
    [SerializeField] private int selectedSourceIndex;

    public override string SourceId
    {
        get
        {
            var active = GetActiveSource();
            return active != null ? active.SourceId : "unassigned";
        }
    }

    public override string PreparationHint
    {
        get
        {
            var active = GetActiveSource();
            return active != null ? active.PreparationHint : base.PreparationHint;
        }
    }

    public override string BuildActionPrompt(int actionIndex)
    {
        var active = GetActiveSource();
        return active != null ? active.BuildActionPrompt(actionIndex) : base.BuildActionPrompt(actionIndex);
    }

    public bool TrySelectSource(int index)
    {
        if (IsTracking)
        {
            Debug.LogWarning("[ActionSignalSourceSelector] Cannot switch sources while tracking.");
            return false;
        }

        if (index < 0 || index >= sources.Count)
        {
            Debug.LogWarning($"[ActionSignalSourceSelector] Invalid source index {index}.");
            return false;
        }

        if (sources[index] == null || sources[index] == this)
        {
            Debug.LogWarning($"[ActionSignalSourceSelector] Source index {index} is not a valid target.");
            return false;
        }

        selectedSourceIndex = index;
        return true;
    }

    public ActionSignalSourceBase GetActiveSource()
    {
        if (selectedSourceIndex < 0 || selectedSourceIndex >= sources.Count)
            return null;

        var source = sources[selectedSourceIndex];
        if (source == this)
        {
            Debug.LogWarning("[ActionSignalSourceSelector] Selector cannot target itself.");
            return null;
        }

        return source;
    }

    public override void BeginTracking()
    {
        var source = GetActiveSource();
        if (source == null)
        {
            Debug.LogError("[ActionSignalSourceSelector] No active action signal source is configured.");
            IsTracking = false;
            return;
        }

        source.BeginTracking();
        IsTracking = source.IsTracking;
    }

    public override void EndTracking()
    {
        var source = GetActiveSource();
        if (source != null)
            source.EndTracking();

        IsTracking = false;
    }

    public override string GetActionSignalStrict1Hz()
    {
        var source = GetActiveSource();
        return source != null ? source.GetActionSignalStrict1Hz() : string.Empty;
    }

    public override string GetSignalTimelineCsv()
    {
        var source = GetActiveSource();
        return source != null ? source.GetSignalTimelineCsv() : string.Empty;
    }
}
