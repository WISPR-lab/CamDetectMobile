using UnityEngine;

public abstract class ActionSignalSourceBase : MonoBehaviour
{
    public virtual string SourceId => GetType().Name;
    public virtual string MethodCondition => SourceId;
    public virtual bool UsesSourceDrivenCompletion => false;
    public virtual string PreparationHint => "Complete the setup and get ready to start.";
    public virtual string BuildActionPrompt(int actionIndex) =>
        $"It's time to do Action#{actionIndex}! Press Finish after completing the action.";

    public bool IsTracking { get; protected set; }

    public abstract void BeginTracking();
    public abstract void EndTracking();
    public abstract string GetActionSignalStrict1Hz();

    public virtual string GetSignalTimelineCsv() => string.Empty;
}
