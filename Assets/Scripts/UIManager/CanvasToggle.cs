using UnityEngine;
using UnityEngine.UI;
// If you use TextMeshPro for the button label, uncomment the next line:
using TMPro;

public class CanvasToggle : MonoBehaviour
{
    [Header("Assign in Inspector")]
    public GameObject defaultCanvas;      // e.g., the object named "Canvas"
    public GameObject sniffingCanvas;     // e.g., the object named "SniffingCanvas"
    public Button switchButton;           // the UI Button to click

    //[Header("Optional: button label (standard UI Text)")]
    //public Text labelText;                // assign if using legacy Text

    [Header("Optional: button label (TMP)")]
    public TMP_Text labelTMP;          // assign if using TextMeshPro

    [Header("Label strings")]
    public string toSniffingLabel = "Show Sniffing";
    public string toDefaultLabel = "Show UI";

    private bool showingDefault = true;

    private void Start()
    {
        // Safety check
        if (defaultCanvas == null || sniffingCanvas == null)
        {
            Debug.LogError("CanvasToggle: Please assign both canvases in the Inspector.");
            return;
        }

        // Start with default canvas visible
        ShowDefault(true);

        // Wire up the button (you can also hook this in the Inspector)
        if (switchButton != null)
            switchButton.onClick.AddListener(Toggle);

        UpdateLabel();
    }

    public void Toggle()
    {
        ShowDefault(!showingDefault);
        UpdateLabel();
    }

    public void ShowDefault(bool show)
    {
        showingDefault = show;
        defaultCanvas.SetActive(show);
        sniffingCanvas.SetActive(!show);
    }

    private void UpdateLabel()
    {
        string s = showingDefault ? toSniffingLabel : toDefaultLabel;
        //if (labelText != null) labelText.text = s;
        if (labelTMP != null) labelTMP.text = s;
    }

    // (Optional) keyboard shortcut for quick testing
    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F1))
            Toggle();
    }
}
