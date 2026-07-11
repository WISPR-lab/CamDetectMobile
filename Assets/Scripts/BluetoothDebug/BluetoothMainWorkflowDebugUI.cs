using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class BluetoothMainWorkflowDebugUI : MonoBehaviour
{
    [Header("Shared Client")]
    public BluetoothMonitorServerClient client;
    public CanvasToggle canvasToggle;

    [Header("Runtime UI")]
    public RectTransform panelRoot;
    public bool buildUiOnStart = true;
    [Range(0.5f, 1f)] public float panelWidthFraction = 0.92f;
    [Range(0.5f, 1f)] public float panelHeightFraction = 0.86f;
    public int edgePadding = 18;
    public int controlHeight = 58;
    public int buttonHeight = 60;
    public int maxLogLines = 80;
    public int maxLogChars = 16000;

    private RectTransform safeAreaRect;
    private RectTransform modalRootRect;
    private RectTransform panelRect;
    private RectTransform contentRect;
    private ScrollRect scrollRect;
    private TMP_InputField macInput;
    private TMP_InputField tokenInput;
    private TMP_InputField interfaceInput;
    private TMP_InputField uuidInput;
    private TMP_Text statusText;
    private TMP_Text responseText;
    private readonly Queue<string> logLines = new Queue<string>();
    private bool uiBuilt;

    private void Awake()
    {
        if (!client)
            client = FindObjectOfType<BluetoothMonitorServerClient>();
        if (!canvasToggle)
            canvasToggle = FindObjectOfType<CanvasToggle>();

        if (client)
            client.ApplySavedConfigFromPlayerPrefs();
    }

    private void Start()
    {
        if (buildUiOnStart)
            BuildUiIfNeeded();

        WireClientEvents();
        RefreshInputsFromClient();
        FinalizeLayout();
        AppendLog("Bluetooth debug UI ready. client=" + BluetoothMonitorServerClient.GetGameObjectPath(client ? client.gameObject : null));
    }

    private void OnDestroy()
    {
        if (!client)
            return;

        client.OnStatus.RemoveListener(HandleClientStatus);
        client.OnError.RemoveListener(HandleClientError);
        client.OnConnected.RemoveListener(HandleClientConnected);
        client.OnDisconnected.RemoveListener(HandleClientDisconnected);
    }

    private void OnRectTransformDimensionsChange()
    {
        ApplySafeArea();
    }

    public void BackToMainCanvas()
    {
        if (canvasToggle)
        {
            canvasToggle.ShowDefault(true);
            AppendLog("Back to main canvas.");
            return;
        }

        if (modalRootRect)
        {
            modalRootRect.gameObject.SetActive(false);
            Debug.Log("[BluetoothMainWorkflowDebugUI] CanvasToggle missing; hid Bluetooth panel only.");
        }
    }

    public void RequestBluetoothPermission()
    {
        if (!EnsureClient())
            return;

        ApplyInputsToClient(false);
        AppendLog("Requesting Bluetooth permission.");
        client.RequestPermissions();
        UpdateStatus();
    }

    public void ConnectBluetooth()
    {
        if (!EnsureClient())
            return;

        ApplyInputsToClient(true);
        if (string.IsNullOrWhiteSpace(client.RpiBluetoothMac))
        {
            AppendError("RPi Bluetooth MAC is empty. Enter the RPi Bluetooth MAC before connecting.");
            return;
        }

        AppendLog("Connecting Bluetooth RFCOMM to mac=" + client.RpiBluetoothMac
            + " uuid=" + client.ServiceUuid
            + " interface=" + client.SnifferInterface
            + " token_present=" + (!string.IsNullOrWhiteSpace(client.Token))
            + " token_length=" + client.Token.Length);

        StartCoroutine(client.EnsureConnected((ok, msg) =>
        {
            AppendResult(ok, "connect", msg);
            UpdateStatus();
        }));
    }

    public void DisconnectBluetooth()
    {
        if (!EnsureClient())
            return;

        client.Disconnect();
        AppendLog("Disconnect requested.");
        UpdateStatus();
    }

    public void SaveConfig()
    {
        if (!EnsureClient())
            return;

        ApplyInputsToClient(true);
        RefreshInputsFromClient();
        UpdateStatus();
    }

    public void ClearStatusLog()
    {
        logLines.Clear();
        if (responseText)
            responseText.text = string.Empty;
        UpdateStatus();
    }

    public void SendHealth()
    {
        SendSimpleRequest("health", cb => StartCoroutine(client.Health(cb)));
    }

    public void SendServerInfo()
    {
        SendSimpleRequest("server_info", cb => StartCoroutine(client.ServerInfo(cb)));
    }

    public void SendPing()
    {
        SendSimpleRequest("ping", cb => StartCoroutine(client.Ping(cb)));
    }

    private delegate Coroutine RequestStarter(Action<bool, string> cb);

    private void SendSimpleRequest(string op, RequestStarter starter)
    {
        if (!EnsureClient())
            return;

        ApplyInputsToClient(true);
        AppendLog("Sending " + op + ".");
        starter((ok, msg) =>
        {
            AppendResult(ok, op, msg);
            UpdateStatus();
        });
    }

    private void BuildUiIfNeeded()
    {
        if (!panelRoot)
            panelRoot = transform as RectTransform;

        if (!panelRoot)
        {
            Debug.LogError("[BluetoothMainWorkflowDebugUI] panelRoot is not assigned and this object is not a RectTransform.");
            return;
        }

        if (uiBuilt)
            return;

        RemoveExistingGeneratedUi("Bluetooth RFCOMM Modal Root");
        RemoveExistingGeneratedUi("Bluetooth RFCOMM Safe Area");

        GameObject modalRoot = CreateUiObject("Bluetooth RFCOMM Modal Root", panelRoot);
        modalRoot.transform.SetAsLastSibling();
        modalRootRect = modalRoot.GetComponent<RectTransform>();
        StretchToParent(modalRootRect);
        modalRootRect.localScale = Vector3.one;

        Image modalBackground = modalRoot.AddComponent<Image>();
        modalBackground.color = new Color(0.015f, 0.018f, 0.022f, 0.92f);

        CanvasGroup modalGroup = modalRoot.AddComponent<CanvasGroup>();
        modalGroup.alpha = 1f;
        modalGroup.interactable = true;
        modalGroup.blocksRaycasts = true;

        GameObject safeArea = CreateUiObject("Safe Area Root", modalRoot.transform);
        safeAreaRect = safeArea.GetComponent<RectTransform>();
        safeAreaRect.localScale = Vector3.one;
        ApplySafeArea();

        GameObject panel = CreateUiObject("Bluetooth RFCOMM Panel", safeArea.transform);
        panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2((1f - panelWidthFraction) * 0.5f, (1f - panelHeightFraction) * 0.5f);
        panelRect.anchorMax = new Vector2(1f - panelRect.anchorMin.x, 1f - panelRect.anchorMin.y);
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;
        panelRect.localScale = Vector3.one;

        Image bg = panel.AddComponent<Image>();
        bg.color = new Color(0.045f, 0.055f, 0.065f, 0.985f);

        VerticalLayoutGroup panelLayout = panel.AddComponent<VerticalLayoutGroup>();
        panelLayout.padding = new RectOffset(edgePadding, edgePadding, edgePadding, edgePadding);
        panelLayout.spacing = 12f;
        panelLayout.childControlHeight = true;
        panelLayout.childControlWidth = true;
        panelLayout.childForceExpandHeight = false;
        panelLayout.childForceExpandWidth = true;

        BuildHeader(panel.transform);
        BuildScrollContent(panel.transform);
        FinalizeLayout();
        uiBuilt = true;
    }

    private void RemoveExistingGeneratedUi(string childName)
    {
        if (!panelRoot)
            return;

        Transform existing = panelRoot.Find(childName);
        if (!existing)
            return;

        if (Application.isPlaying)
            Destroy(existing.gameObject);
        else
            DestroyImmediate(existing.gameObject);
    }

    private static void StretchToParent(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
    }

    private void ApplySafeArea()
    {
        if (!safeAreaRect)
            return;

        Rect safe = Screen.safeArea;
        if (Screen.width <= 0 || Screen.height <= 0)
            safe = new Rect(0f, 0f, 1f, 1f);

        Vector2 anchorMin = safe.position;
        Vector2 anchorMax = safe.position + safe.size;
        anchorMin.x /= Mathf.Max(1, Screen.width);
        anchorMin.y /= Mathf.Max(1, Screen.height);
        anchorMax.x /= Mathf.Max(1, Screen.width);
        anchorMax.y /= Mathf.Max(1, Screen.height);

        safeAreaRect.anchorMin = anchorMin;
        safeAreaRect.anchorMax = anchorMax;
        safeAreaRect.offsetMin = new Vector2(edgePadding, edgePadding);
        safeAreaRect.offsetMax = new Vector2(-edgePadding, -edgePadding);
    }

    private void BuildHeader(Transform parent)
    {
        GameObject header = CreateRow(parent, "Header", 68f);
        HorizontalLayoutGroup row = header.GetComponent<HorizontalLayoutGroup>();
        row.spacing = 14f;

        TMP_Text title = CreateLabel(header.transform, "Bluetooth RFCOMM / RPi Connection", 27, FontStyles.Bold);
        title.enableWordWrapping = true;
        LayoutElement titleLayout = title.gameObject.AddComponent<LayoutElement>();
        titleLayout.flexibleWidth = 1f;

        Button back = CreateButton(header.transform, "Back to Main", BackToMainCanvas, 58f, 20);
        LayoutElement backLayout = back.gameObject.GetComponent<LayoutElement>();
        backLayout.minWidth = 170f;
        backLayout.preferredWidth = 210f;
        backLayout.flexibleWidth = 0f;
    }

    private void BuildScrollContent(Transform parent)
    {
        GameObject scrollGo = CreateUiObject("Bluetooth RFCOMM Scroll View", parent);
        LayoutElement scrollLayout = scrollGo.AddComponent<LayoutElement>();
        scrollLayout.flexibleHeight = 1f;
        scrollLayout.minHeight = 360f;

        Image scrollBg = scrollGo.AddComponent<Image>();
        scrollBg.color = new Color(0f, 0f, 0f, 0.18f);

        scrollRect = scrollGo.AddComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        scrollRect.scrollSensitivity = 28f;

        GameObject viewport = CreateUiObject("Viewport", scrollGo.transform);
        RectTransform viewportRect = viewport.GetComponent<RectTransform>();
        StretchToParent(viewportRect);
        Image viewportImage = viewport.AddComponent<Image>();
        viewportImage.color = new Color(0f, 0f, 0f, 0f);
        viewport.AddComponent<RectMask2D>();

        GameObject content = CreateUiObject("Content", viewport.transform);
        contentRect = content.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.offsetMin = Vector2.zero;
        contentRect.offsetMax = Vector2.zero;
        contentRect.localScale = Vector3.one;

        VerticalLayoutGroup contentLayout = content.AddComponent<VerticalLayoutGroup>();
        contentLayout.padding = new RectOffset(8, 8, 8, 8);
        contentLayout.spacing = 12f;
        contentLayout.childControlHeight = true;
        contentLayout.childControlWidth = true;
        contentLayout.childForceExpandHeight = false;
        contentLayout.childForceExpandWidth = true;
        ContentSizeFitter fitter = content.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scrollRect.viewport = viewportRect;
        scrollRect.content = contentRect;

        CreateSectionLabel(content.transform, "Connection Fields");
        CreateFieldLabel(content.transform, "RPi Bluetooth MAC");
        macInput = CreateInput(content.transform, "RPi Bluetooth MAC", controlHeight);
        CreateFieldLabel(content.transform, "Token");
        tokenInput = CreateInput(content.transform, "Token", controlHeight);
        CreateFieldLabel(content.transform, "Sniffer interface");
        interfaceInput = CreateInput(content.transform, "Sniffer interface", controlHeight);
        CreateFieldLabel(content.transform, "Service UUID");
        uuidInput = CreateInput(content.transform, "Service UUID", controlHeight);

        CreateSectionLabel(content.transform, "Primary Actions");
        GameObject primaryRow1 = CreateRow(content.transform, "Primary Row 1", buttonHeight);
        CreateButton(primaryRow1.transform, "Save Config", SaveConfig, buttonHeight, 19);
        CreateButton(primaryRow1.transform, "Request Permission", RequestBluetoothPermission, buttonHeight, 19);

        GameObject primaryRow2 = CreateRow(content.transform, "Primary Row 2", buttonHeight);
        CreateButton(primaryRow2.transform, "Connect Bluetooth", ConnectBluetooth, buttonHeight, 19);
        CreateButton(primaryRow2.transform, "Disconnect", DisconnectBluetooth, buttonHeight, 19);

        CreateSectionLabel(content.transform, "Tests");
        GameObject testRow = CreateRow(content.transform, "Test Row", buttonHeight);
        CreateButton(testRow.transform, "Server Info", SendServerInfo, buttonHeight, 19);
        CreateButton(testRow.transform, "Health", SendHealth, buttonHeight, 19);
        CreateButton(testRow.transform, "Ping", SendPing, buttonHeight, 19);

        CreateSectionLabel(content.transform, "Status");
        statusText = CreateLabel(content.transform, "Status: initializing", 20, FontStyles.Bold);
        statusText.enableWordWrapping = true;
        LayoutElement statusLayout = statusText.gameObject.AddComponent<LayoutElement>();
        statusLayout.minHeight = 54f;

        responseText = CreateLabel(content.transform, "", 17, FontStyles.Normal);
        responseText.enableWordWrapping = true;
        LayoutElement responseLayout = responseText.gameObject.AddComponent<LayoutElement>();
        responseLayout.minHeight = 180f;
        responseLayout.preferredHeight = 220f;

        GameObject logRow = CreateRow(content.transform, "Log Row", buttonHeight);
        CreateButton(logRow.transform, "Clear Log", ClearStatusLog, buttonHeight, 19);
        CreateButton(logRow.transform, "Back to Main", BackToMainCanvas, buttonHeight, 19);
    }

    private void FinalizeLayout()
    {
        Canvas.ForceUpdateCanvases();
        if (contentRect)
            LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
        if (panelRect)
            LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);
        Canvas.ForceUpdateCanvases();

        if (scrollRect)
        {
            scrollRect.verticalNormalizedPosition = 1f;
            scrollRect.velocity = Vector2.zero;
        }
    }

    private static GameObject CreateUiObject(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        return go;
    }

    private static TMP_Text CreateLabel(Transform parent, string text, int size, FontStyles style)
    {
        GameObject go = CreateUiObject(text.Length > 0 ? text : "Text", parent);
        TextMeshProUGUI label = go.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = size;
        label.fontStyle = style;
        label.color = Color.white;
        label.enableWordWrapping = false;
        return label;
    }

    private static TMP_Text CreateSectionLabel(Transform parent, string text)
    {
        TMP_Text label = CreateLabel(parent, text, 21, FontStyles.Bold);
        label.color = new Color(0.74f, 0.9f, 1f, 1f);
        LayoutElement layout = label.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = 32f;
        return label;
    }

    private static TMP_Text CreateFieldLabel(Transform parent, string text)
    {
        TMP_Text label = CreateLabel(parent, text, 17, FontStyles.Bold);
        label.color = new Color(0.9f, 0.95f, 1f, 1f);
        LayoutElement layout = label.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = 24f;
        layout.preferredHeight = 28f;
        return label;
    }

    private static GameObject CreateRow(Transform parent, string name, float height)
    {
        GameObject row = CreateUiObject(name, parent);
        HorizontalLayoutGroup layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 10f;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;
        LayoutElement element = row.AddComponent<LayoutElement>();
        element.minHeight = height;
        element.preferredHeight = height;
        return row;
    }

    private static TMP_InputField CreateInput(Transform parent, string placeholder, float height)
    {
        GameObject go = CreateUiObject(placeholder, parent);
        Image image = go.AddComponent<Image>();
        image.color = new Color(1f, 1f, 1f, 0.95f);
        TMP_InputField input = go.AddComponent<TMP_InputField>();

        RectTransform rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(0f, height);
        LayoutElement element = go.AddComponent<LayoutElement>();
        element.minHeight = height;
        element.preferredHeight = height;

        GameObject textArea = CreateUiObject("Text Area", go.transform);
        RectTransform textAreaRect = textArea.GetComponent<RectTransform>();
        textAreaRect.anchorMin = Vector2.zero;
        textAreaRect.anchorMax = Vector2.one;
        textAreaRect.offsetMin = new Vector2(14f, 6f);
        textAreaRect.offsetMax = new Vector2(-14f, -6f);

        TMP_Text text = CreateInputText(textArea.transform, "Text", Color.black, 21f);
        TMP_Text placeholderText = CreateInputText(textArea.transform, "Placeholder", new Color(0.25f, 0.25f, 0.25f, 0.7f), 21f);
        placeholderText.text = placeholder;
        placeholderText.fontStyle = FontStyles.Italic;

        input.textComponent = text;
        input.placeholder = placeholderText;
        input.targetGraphic = image;
        input.textViewport = textAreaRect;
        input.pointSize = 21f;
        return input;
    }

    private static TMP_Text CreateInputText(Transform parent, string name, Color color, float size)
    {
        GameObject go = CreateUiObject(name, parent);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.enableWordWrapping = false;
        return text;
    }

    private static Button CreateButton(Transform parent, string label, UnityEngine.Events.UnityAction onClick, float height, int fontSize)
    {
        GameObject go = CreateUiObject(label, parent);
        Image image = go.AddComponent<Image>();
        image.color = new Color(0.18f, 0.36f, 0.58f, 0.96f);
        Button button = go.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(onClick);

        LayoutElement layout = go.AddComponent<LayoutElement>();
        layout.minHeight = height;
        layout.preferredHeight = height;

        TextMeshProUGUI text = (TextMeshProUGUI)CreateLabel(go.transform, label, fontSize, FontStyles.Bold);
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = true;
        RectTransform textRect = text.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(8f, 4f);
        textRect.offsetMax = new Vector2(-8f, -4f);

        return button;
    }

    private void WireClientEvents()
    {
        if (!client)
            return;

        client.OnStatus.RemoveListener(HandleClientStatus);
        client.OnError.RemoveListener(HandleClientError);
        client.OnConnected.RemoveListener(HandleClientConnected);
        client.OnDisconnected.RemoveListener(HandleClientDisconnected);
        client.OnStatus.AddListener(HandleClientStatus);
        client.OnError.AddListener(HandleClientError);
        client.OnConnected.AddListener(HandleClientConnected);
        client.OnDisconnected.AddListener(HandleClientDisconnected);
    }

    private bool EnsureClient()
    {
        if (client)
            return true;

        AppendError("BluetoothMonitorServerClient is not assigned. The main workflow debug UI must use the shared Managers client.");
        return false;
    }

    private void RefreshInputsFromClient()
    {
        if (!client)
            return;

        SetInput(macInput, client.RpiBluetoothMac);
        SetInput(tokenInput, string.IsNullOrEmpty(client.Token) ? "dev123" : client.Token);
        SetInput(interfaceInput, client.SnifferInterface);
        SetInput(uuidInput, client.ServiceUuid);
        UpdateStatus();
    }

    private static void SetInput(TMP_InputField input, string value)
    {
        if (input)
            input.text = value ?? string.Empty;
    }

    private void ApplyInputsToClient(bool save)
    {
        if (!client)
            return;

        client.ApplyConfig(
            macInput ? macInput.text : client.RpiBluetoothMac,
            uuidInput ? uuidInput.text : client.ServiceUuid,
            tokenInput ? tokenInput.text : client.Token,
            interfaceInput ? interfaceInput.text : client.SnifferInterface,
            save);

        AppendLog("Config applied to client=" + BluetoothMonitorServerClient.GetGameObjectPath(client.gameObject)
            + " mac=" + (string.IsNullOrWhiteSpace(client.RpiBluetoothMac) ? "(empty)" : client.RpiBluetoothMac)
            + " interface=" + client.SnifferInterface
            + " token_present=" + (!string.IsNullOrWhiteSpace(client.Token))
            + " token_length=" + client.Token.Length);
    }

    private void UpdateStatus()
    {
        if (!statusText)
            return;

        if (!client)
        {
            statusText.text = "Status: no BluetoothMonitorServerClient assigned";
            return;
        }

        statusText.text = "Status: "
            + (client.IsConnected ? "Connected" : "Disconnected")
            + " | MAC=" + (string.IsNullOrWhiteSpace(client.RpiBluetoothMac) ? "(empty)" : client.RpiBluetoothMac)
            + " | Interface=" + client.SnifferInterface
            + " | Token present=" + (!string.IsNullOrWhiteSpace(client.Token))
            + " len=" + client.Token.Length;
    }

    private void AppendResult(bool ok, string op, string msg)
    {
        if (ok)
            AppendLog(op + " OK: " + Truncate(msg, 1800));
        else
            AppendError(op + " FAIL: " + Truncate(msg, 1800));
    }

    private void AppendLog(string message)
    {
        AddLine(DateTime.Now.ToString("HH:mm:ss") + " " + message);
        Debug.Log("[BluetoothMainWorkflowDebugUI] " + message);
    }

    private void AppendError(string message)
    {
        AddLine(DateTime.Now.ToString("HH:mm:ss") + " ERROR " + message);
        Debug.LogError("[BluetoothMainWorkflowDebugUI] " + message);
    }

    private void AddLine(string line)
    {
        logLines.Enqueue(line ?? string.Empty);
        while (logLines.Count > Mathf.Max(10, maxLogLines))
            logLines.Dequeue();

        string text = string.Join("\n", logLines.ToArray());
        int maxCharsClamped = Mathf.Clamp(maxLogChars, 2048, 60000);
        while (text.Length > maxCharsClamped && logLines.Count > 1)
        {
            logLines.Dequeue();
            text = string.Join("\n", logLines.ToArray());
        }

        if (responseText)
            responseText.text = text;
    }

    private void HandleClientStatus(string message)
    {
        AppendLog(message);
        UpdateStatus();
    }

    private void HandleClientError(string message)
    {
        AppendError(message);
        UpdateStatus();
    }

    private void HandleClientConnected(string message)
    {
        AppendLog("Connected: " + message);
        UpdateStatus();
    }

    private void HandleClientDisconnected(string message)
    {
        AppendLog("Disconnected: " + message);
        UpdateStatus();
    }

    private static string Truncate(string value, int maxChars)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxChars)
            return value ?? string.Empty;
        return value.Substring(0, maxChars) + "...";
    }
}
