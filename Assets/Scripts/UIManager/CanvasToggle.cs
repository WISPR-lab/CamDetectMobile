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

    [Header("Visibility mode")]
    public bool hideByAlpha = true; // if true, canvases stay active; visuals & clicks are toggled

    private CanvasGroup defaultGroup, sniffGroup;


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
        defaultGroup = EnsureGroup(defaultCanvas);
        sniffGroup = EnsureGroup(sniffingCanvas);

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

        if (hideByAlpha)
        {
            // keep both canvases ACTIVE so scripts keep running
            if (!defaultCanvas.activeSelf) defaultCanvas.SetActive(true);
            if (!sniffingCanvas.activeSelf) sniffingCanvas.SetActive(true);

            SetGroup(defaultGroup, show);
            SetGroup(sniffGroup, !show);
        }
        else
        {
            // old behavior: de/activate GameObjects (scripts on the hidden one will pause)
            defaultCanvas.SetActive(show);
            sniffingCanvas.SetActive(!show);
        }
    }

    private static CanvasGroup EnsureGroup(GameObject go)
    {
        var g = go.GetComponent<CanvasGroup>();
        if (!g) g = go.AddComponent<CanvasGroup>();
        return g;
    }

    private static void SetGroup(CanvasGroup g, bool visible)
    {
        g.alpha = visible ? 1f : 0f;          // visual
        g.interactable = visible;             // UI interactability
        g.blocksRaycasts = visible;           // hit testing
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
