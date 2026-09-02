using System;
using System.Collections.Generic;
using UnityEngine;

public class ActionSignalSourceSelector : ActionSignalSourceBase,
    IActionSignalSourcePreflight,
    IActionCompletionNotifier,
    IActionWindowController
{
    [Header("Configured Sources")]
    [SerializeField] private List<ActionSignalSourceBase> sources = new();
    [SerializeField] private int selectedSourceIndex;

    private IActionCompletionNotifier activeCompletionNotifier;

    public event Action OnActionCompleted;

    public override string SourceId
    {
        get
        {
            var active = GetActiveSource();
            return active != null ? active.SourceId : "unassigned";
        }
    }

    public override string MethodCondition
    {
        get
        {
            var active = GetActiveSource();
            return active != null ? active.MethodCondition : "unassigned";
        }
    }

    public override bool UsesSourceDrivenCompletion
    {
        get
        {
            var active = GetActiveSource();
            return active != null && active.UsesSourceDrivenCompletion;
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
        Debug.Log($"[ActionSignalSourceSelector] Selected index={index} source_id={sources[index].SourceId} method={sources[index].MethodCondition}");
        return true;
    }

    public bool ConfigureSources(IList<ActionSignalSourceBase> configuredSources, int initialIndex)
    {
        if (IsTracking)
        {
            Debug.LogWarning("[ActionSignalSourceSelector] Cannot reconfigure sources while tracking.");
            return false;
        }

        sources.Clear();
        if (configuredSources != null)
        {
            for (int i = 0; i < configuredSources.Count; i++)
            {
                var source = configuredSources[i];
                if (source != null && source != this && !sources.Contains(source))
                    sources.Add(source);
            }
        }

        if (sources.Count == 0)
        {
            selectedSourceIndex = -1;
            return false;
        }

        selectedSourceIndex = Mathf.Clamp(initialIndex, 0, sources.Count - 1);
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

        AttachCompletionNotifier(source);
        source.BeginTracking();
        IsTracking = source.IsTracking;
        if (!IsTracking)
            DetachCompletionNotifier();
    }

    public override void EndTracking()
    {
        var source = GetActiveSource();
        if (source != null)
            source.EndTracking();

        DetachCompletionNotifier();
        IsTracking = false;
    }

    public bool TryValidateReady(out string error)
    {
        var source = GetActiveSource();
        if (source == null)
        {
            error = "No action-counting method is selected.";
            return false;
        }

        if (source is IActionSignalSourcePreflight preflight)
            return preflight.TryValidateReady(out error);

        error = string.Empty;
        return true;
    }

    public void OnActionPrompted(int actionIndex)
    {
        if (GetActiveSource() is IActionWindowController controller)
            controller.OnActionPrompted(actionIndex);
    }

    public void OnActionWindowClosed()
    {
        if (GetActiveSource() is IActionWindowController controller)
            controller.OnActionWindowClosed();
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

    private void AttachCompletionNotifier(ActionSignalSourceBase source)
    {
        DetachCompletionNotifier();
        activeCompletionNotifier = source as IActionCompletionNotifier;
        if (activeCompletionNotifier != null)
            activeCompletionNotifier.OnActionCompleted += HandleActiveSourceCompleted;
    }

    private void DetachCompletionNotifier()
    {
        if (activeCompletionNotifier != null)
            activeCompletionNotifier.OnActionCompleted -= HandleActiveSourceCompleted;

        activeCompletionNotifier = null;
    }

    private void HandleActiveSourceCompleted()
    {
        OnActionCompleted?.Invoke();
    }

    private void OnDestroy()
    {
        DetachCompletionNotifier();
    }
}
