using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using UnityGoogleDrive;
using System.Collections;
using System.Text;
[RequireComponent(typeof(RectTransform), typeof(Image))]
public class MovementTracker : MonoBehaviour, IDragHandler
{
    [Header("References")]
    [Tooltip("Your RoomRenderer (for unitsPerMeter)")]
    public Draw2DRoom roomRenderer;
    [Tooltip("Confirm button to start tracking")]
    public Button confirmButton;
    [Tooltip("End button to stop tracking")]
    public Button endButton;
    [Tooltip("Optional UI Text for instructions/status")]
    public TextMeshProUGUI instructionText;
    [Header("Recording Settings")]
    [Tooltip("How often (sec) to sample positions")]
    public float recordInterval = 0.1f;
    private RectTransform circleRT;
    private bool tracking = false;
    // for mapping world→UI
    private Vector3 startWorldPos;
    private Vector2 startUIPos;
    // to compute elapsed‐time samples
    private float recordTimer = 0f;
    private float startTime = 0f;
    // Recorded data
    private List<float> timestamps = new List<float>();
    private List<Vector2> worldXZOffsets = new List<Vector2>();
    private List<Vector2> uiPositions = new List<Vector2>();
    private List<int> inRoomFlags = new List<int>();

    void Awake()
    {
        circleRT = GetComponent<RectTransform>();
        confirmButton.onClick.AddListener(StartTracking);
        endButton.onClick.AddListener(OnEndPressed);
        endButton.gameObject.SetActive(false);
        if (instructionText != null)
            instructionText.text = "Drag the circle to your start spot, then press Confirm";
    }

    public void OnDrag(PointerEventData evt)
    {
        if (!tracking)
            circleRT.anchoredPosition += evt.delta;
    }

    private void StartTracking()
    {
        // capture start world/UI and time
        startWorldPos = Camera.main.transform.position;
        startUIPos = circleRT.anchoredPosition;
        startTime = Time.time;
        tracking = true;
        confirmButton.gameObject.SetActive(false);
        endButton.gameObject.SetActive(true);
        if (instructionText != null)
            instructionText.text = "Press End when done.";
        // clear old data
        timestamps.Clear();
        worldXZOffsets.Clear();
        uiPositions.Clear();
        recordTimer = 0f;
    }

    private void OnEndPressed()
    {
        StopTracking();
        StartCoroutine(UploadTrackToDrive());
    }

    public void EndExperiment()
    {
        StopTracking();
        StartCoroutine(UploadTrackToDrive());
    }

    private void StopTracking()
    {
        tracking = false;
        if (instructionText != null)
            instructionText.text = "Tracking stopped.";
        // debug output
        Debug.Log("Recorded samples (time, dx, dz, inroom):");
        for (int i = 0; i < timestamps.Count; i++)
            Debug.Log($"{timestamps[i]:F2}s → ({worldXZOffsets[i].x:F3}, {worldXZOffsets[i].y:F3}, {inRoomFlags[i]:F3})");
    }

    void Update()
    {
        if (!tracking) return;
        // compute world delta and move UI circle
        Vector3 cam = Camera.main.transform.position;
        Vector2 worldDelta = new Vector2(cam.x - startWorldPos.x, cam.z - startWorldPos.z);
        Vector2 uiDelta = worldDelta * roomRenderer.unitsPerMeter;
        circleRT.anchoredPosition = startUIPos + uiDelta;
        // record at interval
        recordTimer += Time.deltaTime;
        if (recordTimer >= recordInterval)
        {
            recordTimer = 0f;
            float elapsed = Time.time - startTime;
            timestamps.Add(elapsed);
            worldXZOffsets.Add(worldDelta);
            uiPositions.Add(circleRT.anchoredPosition);

            // check circleRT vs.room UI rect
            var roomRT = roomRenderer.GetComponent<RectTransform>();
            Vector2 center = roomRT.anchoredPosition;
            Vector2 half = roomRT.sizeDelta * 0.5f;
            Vector2 pos = circleRT.anchoredPosition;
            //Debug.Log("Roominfo:" + center.x + " " + center.y);
            //Debug.Log("Roominfo:" + half.x + " " + half.y);
            //Debug.Log("userinfo:" + pos.x + " " + pos.y);
            bool inside =
                pos.x >= center.x - half.x && pos.x <= center.x + half.x &&
                pos.y >= center.y - half.y && pos.y <= center.y + half.y;
            inRoomFlags.Add(inside ? 1 : 0);
        }
    }

    private IEnumerator UploadTrackToDrive()
    {
        // build CSV: timestamp,dx,dz,inRoom
        var sb = new StringBuilder();
        sb.AppendLine("timestamp,dx,dz,inRoom");
        for (int i = 0; i < timestamps.Count; i++)
        {
            sb.AppendLine(
                $"{timestamps[i]:F3}," +
                $"{worldXZOffsets[i].x:F3}," +
                $"{worldXZOffsets[i].y:F3}," +
                $"{inRoomFlags[i]}"
            );
        }
        byte[] content = Encoding.ASCII.GetBytes(sb.ToString());
        var file = new UnityGoogleDrive.Data.File()
        {
            Name = "movement_track.csv",
            Content = content
        };
        var request = GoogleDriveFiles.Create(file);
        request.Fields = new List<string> { "id" };
        yield return request.Send();
        if (request.IsError)
            Debug.LogError($"Drive upload failed: {request.Error}");
        else
            instructionText?.SetText("Upload complete.");
    }
}