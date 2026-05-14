using CamDetect.BluetoothDebug;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class CreateBluetoothRfcommDebugScene
{
    private const int PanelWidth = 920;
    private const int InputHeight = 46;
    private const int ButtonHeight = 44;
    private static Font builtinFont;

    [MenuItem("Tools/CamDetect/Create Bluetooth RFCOMM Debug Scene")]
    public static void CreateScene()
    {
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        GameObject eventSystem = new GameObject("EventSystem");
        eventSystem.AddComponent<UnityEngine.EventSystems.EventSystem>();
        eventSystem.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();

        GameObject canvasObject = new GameObject("Canvas");
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;
        canvasObject.AddComponent<GraphicRaycaster>();

        GameObject root = CreateRect("Root", canvasObject.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Stretch(root.GetComponent<RectTransform>(), 18, 18, 18, 18);
        VerticalLayoutGroup layout = root.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(12, 12, 12, 12);
        layout.spacing = 8;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        Text title = CreateText("Title", root.transform, "Bluetooth RFCOMM Debug", 30, FontStyle.Bold);
        AddLayout(title.gameObject, -1, 44);

        Text state = CreateText("ConnectionState", root.transform, "Disconnected", 22, FontStyle.Bold);
        AddLayout(state.gameObject, -1, 30);

        InputField macInput = CreateInput(root.transform, "RPi Bluetooth MAC address", "");
        GameObject row1 = CreateButtonRow(root.transform);
        Button requestPermissions = CreateButton(row1.transform, "Request Permissions", 0, 3);
        Button connect = CreateButton(row1.transform, "Connect", 1, 3);
        Button disconnect = CreateButton(row1.transform, "Disconnect", 2, 3);

        GameObject row2 = CreateButtonRow(root.transform);
        Button serverInfo = CreateButton(row2.transform, "Server Info", 0, 3);
        Button ping = CreateButton(row2.transform, "Ping", 1, 3);
        Button echo = CreateButton(row2.transform, "Echo", 2, 3);

        GameObject row3 = CreateButtonRow(root.transform);
        Button binary = CreateButton(row3.transform, "Binary SHA256 Test", 0, 2);
        Button clear = CreateButton(row3.transform, "Clear Log", 1, 2);

        InputField uuidInput = CreateInput(root.transform, "Service UUID", RfcommDebugProtocol.DefaultServiceUuid);
        InputField tokenInput = CreateInput(root.transform, "Optional debug token", "");
        InputField echoInput = CreateInput(root.transform, "Echo text", "hello from Unity");
        InputField binarySizeInput = CreateInput(root.transform, "Binary size bytes", "1024");

        ScrollRect scrollRect = CreateLog(root.transform, out Text logText);

        GameObject controllerObject = new GameObject("BluetoothRfcommDebugController");
        BluetoothRfcommDebugController controller = controllerObject.AddComponent<BluetoothRfcommDebugController>();
        controller.macAddressInput = macInput;
        controller.serviceUuidInput = uuidInput;
        controller.tokenInput = tokenInput;
        controller.echoInput = echoInput;
        controller.binarySizeInput = binarySizeInput;
        controller.connectionStateText = state;
        controller.logText = logText;
        controller.logScrollRect = scrollRect;
        controller.requestPermissionsButton = requestPermissions;
        controller.connectButton = connect;
        controller.serverInfoButton = serverInfo;
        controller.pingButton = ping;
        controller.echoButton = echo;
        controller.binarySha256Button = binary;
        controller.disconnectButton = disconnect;
        controller.clearLogButton = clear;

        Selection.activeGameObject = controllerObject;
        EditorSceneManager.MarkSceneDirty(scene);
    }

    private static InputField CreateInput(Transform parent, string placeholder, string text)
    {
        GameObject inputObject = CreateRect(placeholder, parent, Vector2.zero, Vector2.zero, new Vector2(PanelWidth, InputHeight), Vector2.zero);
        Image image = inputObject.AddComponent<Image>();
        image.color = new Color(0.95f, 0.95f, 0.95f);
        InputField input = inputObject.AddComponent<InputField>();
        AddLayout(inputObject, -1, InputHeight);

        Text inputText = CreateText("Text", inputObject.transform, text, 18, FontStyle.Normal);
        Stretch(inputText.rectTransform, 18, 6, 18, 6);
        inputText.color = Color.black;

        Text placeholderText = CreateText("Placeholder", inputObject.transform, placeholder, 18, FontStyle.Italic);
        Stretch(placeholderText.rectTransform, 18, 6, 18, 6);
        placeholderText.color = new Color(0.45f, 0.45f, 0.45f);

        input.textComponent = inputText;
        input.placeholder = placeholderText;
        input.text = text;
        input.targetGraphic = image;
        return input;
    }

    private static Button CreateButton(Transform parent, string label, int index, int count)
    {
        GameObject buttonObject = CreateRect(label, parent, Vector2.zero, Vector2.zero, new Vector2(1, ButtonHeight), Vector2.zero);
        buttonObject.layer = parent.gameObject.layer;
        RectTransform rect = buttonObject.GetComponent<RectTransform>();
        float gap = 8f;
        float cellStart = (float)index / count;
        float cellEnd = (float)(index + 1) / count;
        rect.anchorMin = new Vector2(cellStart, 0f);
        rect.anchorMax = new Vector2(cellEnd, 1f);
        rect.offsetMin = new Vector2(index == 0 ? 0f : gap * 0.5f, 0f);
        rect.offsetMax = new Vector2(index == count - 1 ? 0f : -gap * 0.5f, 0f);

        Image image = buttonObject.AddComponent<Image>();
        image.raycastTarget = true;
        image.color = new Color(0.03f, 0.36f, 0.72f);
        Button button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.ColorTint;
        button.interactable = true;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(0.03f, 0.36f, 0.72f);
        colors.highlightedColor = new Color(0.08f, 0.48f, 0.9f);
        colors.pressedColor = new Color(0.02f, 0.22f, 0.48f);
        colors.disabledColor = new Color(0.25f, 0.25f, 0.25f);
        button.colors = colors;

        Text text = CreateText("Text", buttonObject.transform, label, 15, FontStyle.Bold);
        Stretch(text.rectTransform, 8, 4, 8, 4);
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;

        LayoutElement layout = buttonObject.AddComponent<LayoutElement>();
        layout.flexibleWidth = 1;
        layout.preferredHeight = ButtonHeight;
        return button;
    }

    private static GameObject CreateButtonRow(Transform parent)
    {
        GameObject row = CreateRect("ButtonRow", parent, Vector2.zero, Vector2.zero, new Vector2(PanelWidth, ButtonHeight), Vector2.zero);
        Image image = row.AddComponent<Image>();
        image.color = new Color(0f, 0f, 0f, 0f);
        image.raycastTarget = false;
        LayoutElement layout = row.AddComponent<LayoutElement>();
        layout.minHeight = ButtonHeight;
        layout.preferredHeight = ButtonHeight;
        layout.flexibleHeight = 0;
        return row;
    }

    private static ScrollRect CreateLog(Transform parent, out Text logText)
    {
        GameObject scrollObject = CreateRect("LogScroll", parent, Vector2.zero, Vector2.zero, new Vector2(PanelWidth, 220), Vector2.zero);
        Image bg = scrollObject.AddComponent<Image>();
        bg.color = new Color(0.08f, 0.09f, 0.1f);
        ScrollRect scrollRect = scrollObject.AddComponent<ScrollRect>();
        LayoutElement scrollLayout = scrollObject.AddComponent<LayoutElement>();
        scrollLayout.minHeight = 160;
        scrollLayout.preferredHeight = 240;
        scrollLayout.flexibleHeight = 1;

        GameObject viewport = CreateRect("Viewport", scrollObject.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Stretch(viewport.GetComponent<RectTransform>(), 8, 8, 8, 8);
        Mask mask = viewport.AddComponent<Mask>();
        mask.showMaskGraphic = false;
        Image viewportImage = viewport.AddComponent<Image>();
        viewportImage.color = Color.white;

        GameObject content = CreateRect("Content", viewport.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0, 220), Vector2.zero);
        RectTransform contentRect = content.GetComponent<RectTransform>();
        contentRect.pivot = new Vector2(0f, 1f);
        contentRect.anchoredPosition = Vector2.zero;

        logText = CreateText("LogText", content.transform, "", 18, FontStyle.Normal);
        RectTransform logRect = logText.rectTransform;
        logRect.anchorMin = new Vector2(0f, 1f);
        logRect.anchorMax = new Vector2(1f, 1f);
        logRect.pivot = new Vector2(0f, 1f);
        logRect.anchoredPosition = Vector2.zero;
        logRect.offsetMin = new Vector2(0f, -180f);
        logRect.offsetMax = Vector2.zero;
        logText.alignment = TextAnchor.UpperLeft;
        logText.horizontalOverflow = HorizontalWrapMode.Wrap;
        logText.verticalOverflow = VerticalWrapMode.Overflow;
        logText.raycastTarget = false;
        logText.color = new Color(0.9f, 0.95f, 0.9f);
        LayoutElement textLayout = logText.gameObject.AddComponent<LayoutElement>();
        textLayout.minHeight = 180;

        scrollRect.viewport = viewport.GetComponent<RectTransform>();
        scrollRect.content = content.GetComponent<RectTransform>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        return scrollRect;
    }

    private static Text CreateText(string name, Transform parent, string text, int fontSize, FontStyle style)
    {
        GameObject textObject = CreateRect(name, parent, Vector2.zero, Vector2.zero, new Vector2(1, 40), Vector2.zero);
        Text uiText = textObject.AddComponent<Text>();
        uiText.font = BuiltinFont;
        uiText.text = text;
        uiText.fontSize = fontSize;
        uiText.fontStyle = style;
        uiText.alignment = TextAnchor.MiddleLeft;
        uiText.color = new Color(0.08f, 0.08f, 0.08f);
        return uiText;
    }

    private static GameObject CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 sizeDelta, Vector2 anchoredPosition)
    {
        GameObject go = new GameObject(name);
        RectTransform rect = go.AddComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.sizeDelta = sizeDelta;
        rect.anchoredPosition = anchoredPosition;
        return go;
    }

    private static void Stretch(RectTransform rect, float left, float top, float right, float bottom)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
    }

    private static void AddLayout(GameObject go, float preferredWidth, float preferredHeight)
    {
        LayoutElement layout = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
        if (preferredWidth > 0) layout.preferredWidth = preferredWidth;
        if (preferredHeight > 0) layout.preferredHeight = preferredHeight;
    }

    private static Font BuiltinFont
    {
        get
        {
            if (!builtinFont)
            {
                builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (!builtinFont)
                {
                    builtinFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
                }
            }

            return builtinFont;
        }
    }
}
