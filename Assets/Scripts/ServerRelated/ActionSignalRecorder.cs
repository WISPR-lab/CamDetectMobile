using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Records action signal (in-room 0/1) aligned to 1 Hz stream.
/// Does NOT talk to ESP32 or server.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class ActionSignalRecorder : MonoBehaviour, IDragHandler
{
    [Header("Room Mapping")]
    public Draw2DRoom roomRenderer;

    [Header("Recording")]
    public float recordInterval = 0.1f;

    private RectTransform circleRT;
    private RectTransform roomRT;
    private Transform camTf;

    private bool tracking;
    private Vector3 startWorldPos;
    private Vector2 startUIPos;
    private float startTime;

    private float recordTimer;
    private float oneSecTimer;

    // Optional debug streams
    private readonly List<float> timestamps = new();
    private readonly List<Vector2> worldXZOffsets = new();
    private readonly List<Vector2> uiPositions = new();
    private readonly List<int> inRoomFlags = new();

    // 1 Hz action stream: "0,1,1,0,..." (no trailing comma after strict finalize)
    private readonly StringBuilder inRoom1sStream = new(1_000_000);

    public bool IsTracking => tracking;

    private void Awake()
    {
        circleRT = GetComponent<RectTransform>();
        roomRT = roomRenderer ? roomRenderer.GetComponent<RectTransform>() : null;
        camTf = Camera.main ? Camera.main.transform : null;
    }

    public void OnDrag(PointerEventData evt)
    {
        // allow user position before start (optional)
        if (!tracking) circleRT.anchoredPosition += evt.delta;
    }

    public void BeginTracking()
    {
        if (!camTf && Camera.main) camTf = Camera.main.transform;

        startWorldPos = camTf ? camTf.position : Vector3.zero;
        startUIPos = circleRT.anchoredPosition;
        startTime = Time.time;

        tracking = true;

        timestamps.Clear(); worldXZOffsets.Clear(); uiPositions.Clear(); inRoomFlags.Clear();
        recordTimer = 0f; oneSecTimer = 0f;
        inRoom1sStream.Length = 0;

        Debug.Log("[ActionSignalRecorder] BeginTracking");
    }

    public void EndTracking()
    {
        tracking = false;
        Debug.Log("[ActionSignalRecorder] EndTracking");
    }

    private void Update()
    {
        if (!tracking) return;
        if (!camTf && Camera.main) camTf = Camera.main.transform;

        // Move UI circle based on camera delta
        Vector3 camPos = camTf ? camTf.position : Vector3.zero;
        Vector2 worldDelta = new(camPos.x - startWorldPos.x, camPos.z - startWorldPos.z);
        Vector2 uiDelta = worldDelta * (roomRenderer ? roomRenderer.unitsPerMeter : 1f);
        circleRT.anchoredPosition = startUIPos + uiDelta;

        // Inside room?
        Vector2 pos = circleRT.anchoredPosition;
        bool inside = true;
        if (roomRT)
        {
            Vector2 center = roomRT.anchoredPosition;
            Vector2 half = roomRT.sizeDelta * 0.5f;
            inside =
                pos.x >= center.x - half.x && pos.x <= center.x + half.x &&
                pos.y >= center.y - half.y && pos.y <= center.y + half.y;
        }

        // interval samples (optional)
        recordTimer += Time.deltaTime;
        if (recordTimer >= recordInterval)
        {
            recordTimer = 0f;
            float elapsed = Time.time - startTime;
            timestamps.Add(elapsed);
            worldXZOffsets.Add(worldDelta);
            uiPositions.Add(pos);
            inRoomFlags.Add(inside ? 1 : 0);
        }

        // 1-second stream
        oneSecTimer += Time.deltaTime;
        if (oneSecTimer >= 1f)
        {
            oneSecTimer -= 1f;
            inRoom1sStream.Append(inside ? '1' : '0');
            inRoom1sStream.Append(',');
        }
    }

    public string GetActionSignalStrict1Hz()
    {
        // remove trailing comma
        if (inRoom1sStream.Length > 0 && inRoom1sStream[inRoom1sStream.Length - 1] == ',')
            return inRoom1sStream.ToString(0, inRoom1sStream.Length - 1);

        return inRoom1sStream.ToString();
    }

    // If you still want a CSV timeline for debugging:
    public string GetInRoomTimelineCsv()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("elapsed_s,in_room");
        for (int i = 0; i < Mathf.Min(timestamps.Count, inRoomFlags.Count); i++)
            sb.AppendLine($"{timestamps[i]:F3},{inRoomFlags[i]}");
        return sb.ToString();
    }
}
