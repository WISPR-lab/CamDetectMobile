using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
public class Draw2DRoom : MonoBehaviour
{
    [Header("Real‑World Size (meters)")]
    [Tooltip("Width of the room in meters")]
    public float widthInMeters = 8.0f;
    [Tooltip("Height of the room in meters")]
    public float heightInMeters = 3.9f;

    [Header("Conversion & Line Settings")]
    [Tooltip("How many UI units (reference‑pixels) per meter")]
    public float unitsPerMeter = 50f;
    [Tooltip("Thickness of the lines in UI units")]
    public float lineThickness = 5f;
    public Color lineColor = Color.black;

    private Image[] edges = new Image[4];

    void Awake()
    {
        // create 4 edge Images
        string[] names = { "Top", "Bottom", "Left", "Right" };
        for (int i = 0; i < 4; i++)
        {
            var go = new GameObject(names[i], typeof(Image));
            go.transform.SetParent(transform, false);
            var img = go.GetComponent<Image>();
            img.color = lineColor;
            edges[i] = img;
        }
        DrawRoom();
    }

    void OnValidate()
    {
        // live update in the editor
        if (edges[0] != null) DrawRoom();
    }

    private void DrawRoom()
    {
        // compute UI‑units size from meters
        float roomW = widthInMeters * unitsPerMeter;
        float roomH = heightInMeters * unitsPerMeter;

        // configure our RectTransform
        var rt = GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(roomW, roomH);
        rt.pivot = new Vector2(0.5f, 0.5f);

        // top edge
        var top = edges[0].rectTransform;
        top.sizeDelta = new Vector2(roomW, lineThickness);
        top.anchoredPosition = new Vector2(0, roomH / 2);

        // bottom edge
        var bot = edges[1].rectTransform;
        bot.sizeDelta = new Vector2(roomW, lineThickness);
        bot.anchoredPosition = new Vector2(0, -roomH / 2);

        // left edge
        var left = edges[2].rectTransform;
        left.sizeDelta = new Vector2(lineThickness, roomH);
        left.anchoredPosition = new Vector2(-roomW / 2, 0);

        // right edge
        var right = edges[3].rectTransform;
        right.sizeDelta = new Vector2(lineThickness, roomH);
        right.anchoredPosition = new Vector2(roomW / 2, 0);
    }
}
