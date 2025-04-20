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
    private Vector3 startWorldPos;
    private Vector2 startUIPos;
    private float recordTimer = 0f;

    // Recorded data
    private List<Vector2> uiPositions = new List<Vector2>();
    private List<Vector2> worldXZOffsets = new List<Vector2>();

    void Awake()
    {
        circleRT = GetComponent<RectTransform>();

        confirmButton.onClick.AddListener(StartTracking);
        endButton.onClick.AddListener(OnEndPressed);

        // initial UI state
        endButton.gameObject.SetActive(false);
        if (instructionText != null)
            instructionText.text = "Drag the circle to your start spot, then press Confirm";
    }

    // Allow dragging only before tracking starts
    public void OnDrag(PointerEventData evt)
    {
        if (!tracking)
            circleRT.anchoredPosition += evt.delta;
    }

    private void StartTracking()
    {
        // capture start
        startWorldPos = Camera.main.transform.position;
        startUIPos = circleRT.anchoredPosition;
        tracking = true;

        // switch UI
        confirmButton.gameObject.SetActive(false);
        endButton.gameObject.SetActive(true);
        if (instructionText != null)
            instructionText.text = "Tracking¡­ move the camera. Press End when done.";

        // clear any old data
        uiPositions.Clear();
        worldXZOffsets.Clear();
        recordTimer = 0f;
    }
    private void OnEndPressed()
    {
        StopTracking();
        StartCoroutine(UploadTrackToDrive());
    }

    private void StopTracking()
    {
        tracking = false;
        if (instructionText != null)
            instructionText.text = "Tracking stopped.";

        // example: dump to console
        Debug.Log("Recorded world©\offsets (XZ):");
        foreach (var w in worldXZOffsets)
            Debug.Log(w);

        Debug.Log("Recorded UI positions:");
        foreach (var u in uiPositions)
            Debug.Log(u);
    }

    void Update()
    {
        if (!tracking) return;

        // map camera X,Z ¡ú UI delta
        Vector3 cam = Camera.main.transform.position;
        Vector2 worldDelta = new Vector2(cam.x - startWorldPos.x,
                                         cam.z - startWorldPos.z);
        Vector2 uiDelta = worldDelta * roomRenderer.unitsPerMeter;

        // move circle
        circleRT.anchoredPosition = startUIPos + uiDelta;

        // record at interval
        recordTimer += Time.deltaTime;
        if (recordTimer >= recordInterval)
        {
            recordTimer = 0f;
            uiPositions.Add(circleRT.anchoredPosition);
            worldXZOffsets.Add(worldDelta);
        }
    }

    private IEnumerator UploadTrackToDrive()
    {
        // build CSV: header + each offset pair
        var sb = new StringBuilder();
        sb.AppendLine("dx,dz");
        foreach (var v in worldXZOffsets)
            sb.AppendLine($"{v.x:F3},{v.y:F3}");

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
            Debug.Log($"Uploaded track as file");

        if (instructionText != null)
            instructionText.text = "Upload complete.";
    }
}
