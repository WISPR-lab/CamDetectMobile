using UnityEngine;
using UnityEngine.UI;           // for legacy UI Text
                                // If you use TextMeshPro, uncomment:
using TMPro;

public class ARCamPositionToText : MonoBehaviour
{
    [Header("Assign one of these")]
    //public Text uiText;          // Legacy UI Text on your Canvas
    public TMP_Text tmpText;  // TextMeshProUGUI on your Canvas

    [Header("Optional: leave empty to use Camera.main")]
    public Camera arCamera;

    void Awake()
    {
        if (arCamera == null) arCamera = Camera.main;   // AR Foundation camera is usually tagged MainCamera
    }

    void Update()
    {
        if (arCamera == null) return;

        Vector3 p = arCamera.transform.position;
        string msg = $"AR Camera: ({p.x:F3}, {p.y:F3}, {p.z:F3})";

        //if (uiText != null) uiText.text = msg;
        if (tmpText != null) tmpText.text = msg;
    }
}
