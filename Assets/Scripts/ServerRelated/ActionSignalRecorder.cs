using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// AR-based action signal source.
/// Uses the camera position to determine whether the user icon is inside the room.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class ActionSignalRecorder : SampledActionSignalSourceBase, IDragHandler
{
    [Header("Room Mapping")]
    public Draw2DRoom roomRenderer;

    private RectTransform circleRT;
    private RectTransform roomRT;
    private Transform camTf;

    private Vector3 startWorldPos;
    private Vector2 startUIPos;
    private bool insideRoom = true;

    public override string SourceId => "ar_room_presence";
    public override string MethodCondition => "AR+Button";
    public override string PreparationHint => "Complete settings and move the User ICON to your Start Position";
    public override string BuildActionPrompt(int actionIndex) =>
        $"It's time to do Action#{actionIndex}! Click Finish action after exit the room.";

    protected virtual void Awake()
    {
        circleRT = GetComponent<RectTransform>();
        roomRT = roomRenderer ? roomRenderer.GetComponent<RectTransform>() : null;
        camTf = Camera.main ? Camera.main.transform : null;
    }

    public void OnDrag(PointerEventData evt)
    {
        // allow user position before start (optional)
        if (!IsTracking) circleRT.anchoredPosition += evt.delta;
    }

    protected override void OnTrackingStarted()
    {
        if (!camTf && Camera.main) camTf = Camera.main.transform;

        startWorldPos = camTf ? camTf.position : Vector3.zero;
        startUIPos = circleRT.anchoredPosition;
        insideRoom = IsInsideRoom(startUIPos);
        Debug.Log("[ActionSignalRecorder] BeginTracking");
    }

    protected override void OnTrackingEnded()
    {
        Debug.Log("[ActionSignalRecorder] EndTracking");
    }

    protected override void OnTrackingFrame()
    {
        if (!camTf && Camera.main) camTf = Camera.main.transform;

        // Move UI circle based on camera delta
        Vector3 camPos = camTf ? camTf.position : Vector3.zero;
        Vector2 worldDelta = new(camPos.x - startWorldPos.x, camPos.z - startWorldPos.z);
        Vector2 uiDelta = worldDelta * (roomRenderer ? roomRenderer.unitsPerMeter : 1f);
        Vector2 newPosition = startUIPos + uiDelta;
        circleRT.anchoredPosition = newPosition;
        insideRoom = IsInsideRoom(newPosition);
    }

    protected override int GetCurrentSignalValue() => insideRoom ? 1 : 0;

    public string GetInRoomTimelineCsv()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("elapsed_s,in_room");

        int count = Mathf.Min(Timestamps.Count, SampledValues.Count);
        for (int i = 0; i < count; i++)
            sb.AppendLine($"{Timestamps[i]:F3},{SampledValues[i]}");

        return sb.ToString();
    }

    private bool IsInsideRoom(Vector2 position)
    {
        if (!roomRT) return true;

        Vector2 center = roomRT.anchoredPosition;
        Vector2 half = roomRT.sizeDelta * 0.5f;

        return
            position.x >= center.x - half.x && position.x <= center.x + half.x &&
            position.y >= center.y - half.y && position.y <= center.y + half.y;
    }
}
