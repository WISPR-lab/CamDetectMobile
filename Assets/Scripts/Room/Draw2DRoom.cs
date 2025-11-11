using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
public class Draw2DRoom : MonoBehaviour
{
    [Header("Real-World Size (meters)")]
    public float widthInMeters = 8.0f;
    public float heightInMeters = 3.9f;

    [Header("Conversion & Line Settings")]
    [Tooltip("UI units (reference-pixels) per meter")]
    public float unitsPerMeter = 50f;
    [Tooltip("Wall line thickness in UI units")]
    public float lineThickness = 5f;
    public Color lineColor = Color.black;

    [Header("Door (static, closed)")]
    public bool hasDoor = true;

    public enum Wall { Top = 0, Bottom = 1, Left = 2, Right = 3 }
    [Tooltip("Which wall the door sits on")]
    public Wall doorWall = Wall.Left;

    [Tooltip("Door width in meters (length along the wall)")]
    public float doorWidthMeters = 0.9f;

    [Tooltip("Distance from the reference corner to the DOOR CENTER (meters).\n" +
             "Top/Bottom walls: measured from LEFT corner.\n" +
             "Left/Right walls: measured from BOTTOM corner.")]
    public float doorCenterMeters = 1.0f;

    [Header("Door Thickness")]
    [Tooltip("If ON, door uses the wall's lineThickness. If OFF, use doorThicknessPixels below.")]
    public bool doorMatchesWallThickness = false;

    [Min(1f)]
    [Tooltip("Door thickness in pixels (used only when doorMatchesWallThickness = OFF).")]
    public float doorThicknessPixels = 8f;

    [Tooltip("Door color")]
    public Color doorColor = new Color(0.10f, 0.6f, 0.9f, 1f);

    // walls
    private Image[] edges = new Image[4];
    // door panel (single rectangle crossing the wall line)
    private Image doorPanel;

   

    void Awake()
    {
        EnsureEdges();
        EnsureDoorPanel();
        DrawRoom();
    }

    void OnValidate()
    {
        widthInMeters = Mathf.Max(0.01f, widthInMeters);
        heightInMeters = Mathf.Max(0.01f, heightInMeters);
        unitsPerMeter = Mathf.Max(1f, unitsPerMeter);
        lineThickness = Mathf.Max(1f, lineThickness);
        doorWidthMeters = Mathf.Max(0.01f, doorWidthMeters);

        if (edges[0] != null) // live update in editor
        {
            EnsureDoorPanel();
            DrawRoom();
        }
    }

    // ---------- helpers ----------
    private void EnsureEdges()
    {
        string[] names = { "Top", "Bottom", "Left", "Right" };
        for (int i = 0; i < 4; i++)
        {
            if (edges[i] == null)
            {
                Transform t = transform.Find(names[i]);
                Image img;
                if (t == null)
                {
                    var go = new GameObject(names[i], typeof(Image));
                    go.transform.SetParent(transform, false);
                    img = go.GetComponent<Image>();
                }
                else img = t.GetComponent<Image>() ?? t.gameObject.AddComponent<Image>();

                edges[i] = img;
            }
        }
    }

    private void EnsureDoorPanel()
    {
        if (doorPanel == null)
        {
            Transform t = transform.Find("DoorPanel");
            if (t == null)
            {
                var go = new GameObject("DoorPanel", typeof(Image));
                go.transform.SetParent(transform, false);
                doorPanel = go.GetComponent<Image>();
            }
            else doorPanel = t.GetComponent<Image>() ?? t.gameObject.AddComponent<Image>();
        }
        doorPanel.color = doorColor;
    }

    private static void SetImage(RectTransform rt, float w, float h, Vector2 pos, float rotDeg = 0f)
    {
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = pos;
        rt.localRotation = Quaternion.Euler(0, 0, rotDeg);
        rt.pivot = new Vector2(0.5f, 0.5f);
    }

    // ---------- drawing ----------
    private void DrawRoom()
    {
        float roomW = widthInMeters * unitsPerMeter;
        float roomH = heightInMeters * unitsPerMeter;

        var rt = GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(roomW, roomH);
        rt.pivot = new Vector2(0.5f, 0.5f);

        // Walls
        // Top
        SetImage(edges[0].rectTransform, roomW, lineThickness, new Vector2(0, roomH / 2f));
        edges[0].color = lineColor; edges[0].enabled = true;
        // Bottom
        SetImage(edges[1].rectTransform, roomW, lineThickness, new Vector2(0, -roomH / 2f));
        edges[1].color = lineColor; edges[1].enabled = true;
        // Left
        SetImage(edges[2].rectTransform, lineThickness, roomH, new Vector2(-roomW / 2f, 0));
        edges[2].color = lineColor; edges[2].enabled = true;
        // Right
        SetImage(edges[3].rectTransform, lineThickness, roomH, new Vector2(roomW / 2f, 0));
        edges[3].color = lineColor; edges[3].enabled = true;

        // Door
        if (hasDoor)
        {
            DrawDoor(roomW, roomH);
            doorPanel.enabled = true;
        }
        else
        {
            doorPanel.enabled = false;
        }
    }

    private void DrawDoor(float roomW, float roomH)
    {
        float doorLenPx = doorWidthMeters * unitsPerMeter;
        float thicknessPx = doorMatchesWallThickness ? Mathf.Max(1f, lineThickness)
                                                     : Mathf.Max(1f, doorThicknessPixels);


        if (doorWall == Wall.Top || doorWall == Wall.Bottom)
        {
            // Horizontal segment ALONG the top/bottom wall
            float y = (doorWall == Wall.Top) ? (roomH / 2f) : (-roomH / 2f);

            float minX = -roomW / 2f + doorLenPx / 2f;
            float maxX = roomW / 2f - doorLenPx / 2f;
            float centerX = -roomW / 2f + doorCenterMeters * unitsPerMeter;
            centerX = Mathf.Clamp(centerX, minX, maxX);

            // width = door length, height = thickness
            SetImage(doorPanel.rectTransform, doorLenPx, thicknessPx, new Vector2(centerX, y), 0f);
        }
        else // Left or Right
        {
            // Vertical segment ALONG the left/right wall
            float x = (doorWall == Wall.Right) ? (roomW / 2f) : (-roomW / 2f);

            float minY = -roomH / 2f + doorLenPx / 2f;
            float maxY = roomH / 2f - doorLenPx / 2f;
            float centerY = -roomH / 2f + doorCenterMeters * unitsPerMeter;
            centerY = Mathf.Clamp(centerY, minY, maxY);

            // width = thickness, height = door length
            SetImage(doorPanel.rectTransform, thicknessPx, doorLenPx, new Vector2(x, centerY), 0f);
        }
    }

}
