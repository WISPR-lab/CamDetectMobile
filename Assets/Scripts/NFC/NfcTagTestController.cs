using System;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class NfcTagTestController : MonoBehaviour
{
    [SerializeField] private NfcBridge bridge;

    private TextMeshProUGUI statusText;
    private TextMeshProUGUI uidText;
    private TextMeshProUGUI technologiesText;
    private TextMeshProUGUI ndefText;
    private TextMeshProUGUI rawJsonText;

    private NfcTagInfo lastTag;
    private string lastJson = string.Empty;
    private float nextStatusRefresh;

    private void Awake()
    {
        if (bridge == null)
        {
            bridge = GetComponent<NfcBridge>();
        }

        if (bridge == null)
        {
            bridge = gameObject.AddComponent<NfcBridge>();
        }

        BuildUi();
    }

    private void OnEnable()
    {
        bridge.OnTagScanned += HandleTagScanned;
        bridge.OnError += HandleError;
    }

    private void OnDisable()
    {
        bridge.OnTagScanned -= HandleTagScanned;
        bridge.OnError -= HandleError;
    }

    private void Start()
    {
        bridge.Initialize();
        RefreshStatus();
        ClearTagDetails();
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextStatusRefresh)
        {
            RefreshStatus();
            nextStatusRefresh = Time.unscaledTime + 0.5f;
        }
    }

    private void BuildUi()
    {
        if (FindObjectOfType<EventSystem>() == null)
        {
            var eventSystem = new GameObject("EventSystem");
            eventSystem.AddComponent<EventSystem>();
            eventSystem.AddComponent<StandaloneInputModule>();
        }

        var canvasGo = new GameObject("NfcTagTestCanvas", typeof(RectTransform));
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasGo.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        canvasGo.AddComponent<GraphicRaycaster>();

        var root = canvasGo.GetComponent<RectTransform>();
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = new Vector2(24, 24);
        root.offsetMax = new Vector2(-24, -24);

        var layout = canvasGo.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 10;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        var title = CreateText("Title", canvasGo.transform, 30, FontStyles.Bold);
        title.text = "NFC Tag Test";
        title.alignment = TextAlignmentOptions.Center;
        title.gameObject.AddComponent<LayoutElement>().preferredHeight = 42;

        statusText = CreateText("StatusText", canvasGo.transform, 18, FontStyles.Normal);
        statusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 142;

        uidText = CreateText("UidText", canvasGo.transform, 20, FontStyles.Bold);
        uidText.gameObject.AddComponent<LayoutElement>().preferredHeight = 48;

        technologiesText = CreateText("TechnologiesText", canvasGo.transform, 17, FontStyles.Normal);
        technologiesText.gameObject.AddComponent<LayoutElement>().preferredHeight = 100;

        ndefText = CreateText("NdefText", canvasGo.transform, 17, FontStyles.Normal);
        ndefText.gameObject.AddComponent<LayoutElement>().preferredHeight = 145;

        CreateRawJsonScroll(canvasGo.transform);
        CreateButtons(canvasGo.transform);
    }

    private TextMeshProUGUI CreateText(string name, Transform parent, int fontSize, FontStyles fontStyle)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var text = go.AddComponent<TextMeshProUGUI>();
        text.fontSize = fontSize;
        text.fontStyle = fontStyle;
        text.color = new Color(0.08f, 0.09f, 0.11f);
        text.enableWordWrapping = true;
        text.overflowMode = TextOverflowModes.Overflow;
        text.margin = new Vector4(8, 4, 8, 4);
        return text;
    }

    private void CreateRawJsonScroll(Transform parent)
    {
        var scrollGo = new GameObject("RawJsonScroll", typeof(RectTransform));
        scrollGo.transform.SetParent(parent, false);
        var scrollImage = scrollGo.AddComponent<Image>();
        scrollImage.color = new Color(0.94f, 0.95f, 0.97f);
        var scrollRect = scrollGo.AddComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollGo.AddComponent<LayoutElement>().preferredHeight = 250;

        var viewportGo = new GameObject("Viewport", typeof(RectTransform));
        viewportGo.transform.SetParent(scrollGo.transform, false);
        var viewport = viewportGo.GetComponent<RectTransform>();
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(8, 8);
        viewport.offsetMax = new Vector2(-8, -8);
        var viewportImage = viewportGo.AddComponent<Image>();
        viewportImage.color = Color.clear;
        var mask = viewportGo.AddComponent<Mask>();
        mask.showMaskGraphic = false;

        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(viewportGo.transform, false);
        var content = contentGo.GetComponent<RectTransform>();
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = new Vector2(1, 1);
        content.pivot = new Vector2(0.5f, 1);
        content.offsetMin = Vector2.zero;
        content.offsetMax = Vector2.zero;

        rawJsonText = contentGo.AddComponent<TextMeshProUGUI>();
        rawJsonText.fontSize = 15;
        rawJsonText.color = new Color(0.05f, 0.06f, 0.08f);
        rawJsonText.enableWordWrapping = true;
        rawJsonText.overflowMode = TextOverflowModes.Overflow;
        rawJsonText.margin = new Vector4(4, 4, 4, 4);
        contentGo.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scrollRect.viewport = viewport;
        scrollRect.content = content;
    }

    private void CreateButtons(Transform parent)
    {
        var row = new GameObject("Buttons", typeof(RectTransform));
        row.transform.SetParent(parent, false);
        var rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 8;
        rowLayout.childControlWidth = true;
        rowLayout.childControlHeight = true;
        rowLayout.childForceExpandWidth = true;
        rowLayout.childForceExpandHeight = true;
        row.AddComponent<LayoutElement>().preferredHeight = 54;

        CreateButton("Start NFC Reader", row.transform, () =>
        {
            bridge.StartReader();
            RefreshStatus();
        });

        CreateButton("Stop NFC Reader", row.transform, () =>
        {
            bridge.StopReader();
            RefreshStatus();
        });

        CreateButton("Clear", row.transform, ClearTagDetails);
        CreateButton("Simulate Tag", row.transform, bridge.SimulateTag);
        CreateButton("Copy Last JSON", row.transform, CopyLastJson);
    }

    private void CreateButton(string label, Transform parent, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject(label, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var image = go.AddComponent<Image>();
        image.color = new Color(0.12f, 0.28f, 0.48f);
        var button = go.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(onClick);

        var text = CreateText("Label", go.transform, 15, FontStyles.Bold);
        text.text = label;
        text.color = Color.white;
        text.alignment = TextAlignmentOptions.Center;
        var rect = text.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private void RefreshStatus()
    {
        var platform = Application.platform == RuntimePlatform.Android ? "Android" : "Editor";
        var builder = new StringBuilder();
        builder.AppendLine("Platform: " + platform);
        builder.AppendLine("Bridge initialized: " + bridge.IsInitialized);
        builder.AppendLine("NFC hardware available: " + bridge.IsAvailable());
        builder.AppendLine("NFC enabled: " + bridge.IsEnabled());
        builder.AppendLine("Reader mode active: " + bridge.IsReaderActive);
        builder.AppendLine("Last error: " + (string.IsNullOrEmpty(bridge.LastError) ? "none" : bridge.LastError));
        statusText.text = builder.ToString();
    }

    private void HandleTagScanned(NfcTagInfo tag)
    {
        lastTag = tag;
        lastJson = string.IsNullOrEmpty(tag.rawJson) ? JsonUtility.ToJson(tag, true) : tag.rawJson;

        var timestamp = DateTimeOffset.FromUnixTimeMilliseconds(tag.scannedAtUnixMs).LocalDateTime;
        uidText.text = "Last UID: " + EmptyFallback(tag.uidHex) + " (" + tag.rawUidLength + " bytes)\nScanned: " + timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff");
        technologiesText.text = "Technologies:\n" + FormatList(tag.technologies);
        ndefText.text = FormatNdef(tag);
        rawJsonText.text = string.IsNullOrEmpty(lastJson) ? JsonUtility.ToJson(tag, true) : lastJson;
        RefreshStatus();
    }

    private void HandleError(string message)
    {
        RefreshStatus();
    }

    private void ClearTagDetails()
    {
        lastTag = null;
        lastJson = string.Empty;
        uidText.text = "Last UID: none";
        technologiesText.text = "Technologies: none";
        ndefText.text = "NDEF: no tag scanned";
        rawJsonText.text = "{}";
    }

    private void CopyLastJson()
    {
        GUIUtility.systemCopyBuffer = string.IsNullOrEmpty(lastJson) ? "{}" : lastJson;
    }

    private string FormatNdef(NfcTagInfo tag)
    {
        var builder = new StringBuilder();
        builder.AppendLine("NDEF supported: " + tag.hasNdef);
        builder.AppendLine("NDEF formatted: " + tag.isNdefFormatted);
        builder.AppendLine("NDEF formatable: " + tag.isNdefFormatable);
        builder.AppendLine("Writable: " + tag.isWritable);
        builder.AppendLine("Max size: " + tag.maxSize);
        builder.AppendLine("Cached message size: " + tag.cachedMessageSize);

        if (tag.textRecords != null && tag.textRecords.Length > 0)
        {
            builder.AppendLine("Text records: " + string.Join(" | ", tag.textRecords));
        }

        if (tag.uriRecords != null && tag.uriRecords.Length > 0)
        {
            builder.AppendLine("URI records: " + string.Join(" | ", tag.uriRecords));
        }

        if (tag.records != null && tag.records.Length > 0)
        {
            builder.AppendLine("Records:");
            for (var i = 0; i < tag.records.Length; i++)
            {
                var record = tag.records[i];
                builder.Append("#").Append(i + 1)
                    .Append(" TNF=").Append(record.tnf)
                    .Append(" type=").Append(EmptyFallback(record.type))
                    .Append(" payloadHex=").Append(EmptyFallback(record.payloadHex));

                if (!string.IsNullOrEmpty(record.text))
                {
                    builder.Append(" text=").Append(record.text);
                }

                if (!string.IsNullOrEmpty(record.uri))
                {
                    builder.Append(" uri=").Append(record.uri);
                }

                builder.AppendLine();
            }
        }

        return builder.ToString();
    }

    private string FormatList(string[] values)
    {
        if (values == null || values.Length == 0)
        {
            return "none";
        }

        return "- " + string.Join("\n- ", values);
    }

    private string EmptyFallback(string value)
    {
        return string.IsNullOrEmpty(value) ? "none" : value;
    }
}
