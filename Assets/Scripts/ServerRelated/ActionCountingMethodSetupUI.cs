using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public enum ActionCountingMethod
{
    ArButton = 0,
    NfcTag = 1
}

/// <summary>
/// Runtime wiring for the existing one-room RpiIntegration scene. It owns the sole
/// selector path (AR recorder + one-room NFC source), assigns it to the enabled
/// TimerManager before TimerManager.Awake, builds the compact inline selector in the
/// scene-provided placeholder, and keeps NFC details in a separate setup modal. The
/// Bluetooth debug canvas is left untouched.
/// </summary>
[DefaultExecutionOrder(-1000)]
[DisallowMultipleComponent]
public class ActionCountingMethodSetupUI : MonoBehaviour
{
    public const string MethodPrefsKey = "CamDetect.RpiIntegration.ActionCountingMethod";

    [Header("Optional Scene References")]
    [SerializeField] private TimerManager timerManager;
    [SerializeField] private CanvasToggle canvasToggle;
    [SerializeField] private ActionSignalRecorder arButtonSource;
    [SerializeField] private ActionSignalSourceSelector selector;
    [SerializeField] private NfcDoorScanActionSignalSource nfcSource;
    [SerializeField] private NfcBridge nfcBridge;
    public RectTransform inlineSelectorRoot;

    [Header("Runtime UI")]
    public bool buildUiOnStart = true;
    public int maxDisplayedEventLines = 12;

    private ActionCountingMethod selectedMethod;
    private GameObject uiRoot;
    private GameObject modalPanel;
    private GameObject nfcPanel;
    private GameObject inlineSelectorPanel;
    private TMP_Dropdown methodDropdown;
    private TMP_Text methodDropdownCaption;
    private TextMeshProUGUI methodStatusText;
    private TextMeshProUGUI nfcStatusText;
    private TextMeshProUGUI eventLogText;
    private TMP_InputField roomLabelInput;
    private Button nfcSetupButton;
    private Button registerButton;
    private Button clearButton;
    private Button startReaderButton;
    private Button stopReaderButton;
    private Button saveRoomButton;
    private Button simulateButton;
    private Button reportMistakeButton;
    private float nextRefreshTime;

    private static readonly Color PanelColor = new(0.035f, 0.055f, 0.085f, 0.98f);
    private static readonly Color ButtonColor = new(0.10f, 0.30f, 0.52f, 1f);
    private static readonly Color SelectedColor = new(0.05f, 0.52f, 0.34f, 1f);
    private static readonly Color DangerColor = new(0.62f, 0.19f, 0.16f, 1f);

    private void Awake()
    {
        ResolveAndWireSources();
    }

    private void Start()
    {
        if (buildUiOnStart)
            BuildRuntimeUi();
    }

    private void Update()
    {
        if (Time.unscaledTime < nextRefreshTime) return;
        nextRefreshTime = Time.unscaledTime + 0.25f;
        RefreshUi();
    }

    private void ResolveAndWireSources()
    {
        if (!timerManager) timerManager = GetComponent<TimerManager>();
        if (!canvasToggle) canvasToggle = GetComponent<CanvasToggle>();
        if (!arButtonSource) arButtonSource = FindObjectOfType<ActionSignalRecorder>(true);

        ResolveInlineSelectorRoot();

        if (!nfcBridge) nfcBridge = FindObjectOfType<NfcBridge>(true);
        if (!nfcBridge)
        {
            var bridgeObject = new GameObject(NfcBridge.ReceiverGameObjectName);
            bridgeObject.transform.SetParent(transform, false);
            nfcBridge = bridgeObject.AddComponent<NfcBridge>();
        }

        if (!nfcSource) nfcSource = FindObjectOfType<NfcDoorScanActionSignalSource>(true);
        if (!nfcSource) nfcSource = gameObject.AddComponent<NfcDoorScanActionSignalSource>();
        nfcSource.Configure(nfcBridge);

        if (!selector) selector = FindObjectOfType<ActionSignalSourceSelector>(true);
        if (!selector) selector = gameObject.AddComponent<ActionSignalSourceSelector>();

        int saved = PlayerPrefs.GetInt(MethodPrefsKey, (int)ActionCountingMethod.ArButton);
        selectedMethod = Enum.IsDefined(typeof(ActionCountingMethod), saved)
            ? (ActionCountingMethod)saved
            : ActionCountingMethod.ArButton;

        if (!arButtonSource)
        {
            Debug.LogError("[ActionMethodSetup] AR+Button source was not found in RpiIntegration.");
            selectedMethod = ActionCountingMethod.NfcTag;
        }

        var sources = new List<ActionSignalSourceBase>();
        if (arButtonSource) sources.Add(arButtonSource);
        sources.Add(nfcSource);
        int selectedIndex = arButtonSource ? (int)selectedMethod : 0;
        selector.ConfigureSources(sources, selectedIndex);

        if (timerManager)
            timerManager.ConfigureActionSignalSource(selector);
        else
            Debug.LogError("[ActionMethodSetup] Enabled TimerManager was not found on Managers.");

        int bridgeCount = FindObjectsOfType<NfcBridge>(true).Length;
        int nfcSourceCount = FindObjectsOfType<NfcDoorScanActionSignalSource>(true).Length;
        int selectorCount = FindObjectsOfType<ActionSignalSourceSelector>(true).Length;
        if (bridgeCount != 1 || nfcSourceCount != 1 || selectorCount != 1)
        {
            Debug.LogError($"[ActionMethodSetup] Expected exactly one runtime NFC bridge/source/selector but found " +
                           $"bridges={bridgeCount} nfc_sources={nfcSourceCount} selectors={selectorCount}.");
        }

        Debug.Log($"[ActionMethodSetup] selected_method={selectedMethod} active_source={selector.SourceId} " +
                  $"timer_source={(timerManager && timerManager.actionSignalSource ? timerManager.actionSignalSource.name : "(none)")} " +
                  $"registered_uid={(string.IsNullOrEmpty(nfcSource.RegisteredUid) ? "(none)" : nfcSource.RegisteredUid)} " +
                  $"nfc_reader_active={nfcSource.IsReaderActive} selector_path={GetTransformPath(selector.transform)} " +
                  $"nfc_source_path={GetTransformPath(nfcSource.transform)} bridge_path={GetTransformPath(nfcBridge.transform)}");
    }

    private void ResolveInlineSelectorRoot()
    {
        if (inlineSelectorRoot)
        {
            Debug.Log($"[ActionMethodSetup] inline_selector_binding=serialized path={GetTransformPath(inlineSelectorRoot)}");
            return;
        }

        RectTransform[] sceneRects = FindObjectsOfType<RectTransform>(true);
        RectTransform match = null;
        int matchCount = 0;
        for (int i = 0; i < sceneRects.Length; i++)
        {
            if (sceneRects[i].name != "ActionMethodInlineContainer") continue;
            match = sceneRects[i];
            matchCount++;
        }

        if (matchCount == 1)
        {
            inlineSelectorRoot = match;
            Debug.Log($"[ActionMethodSetup] inline_selector_binding=auto-found path={GetTransformPath(inlineSelectorRoot)}");
        }
        else
        {
            Debug.LogError($"[ActionMethodSetup] Expected one ActionMethodInlineContainer but found {matchCount}; " +
                           "the inline method selector was not built.");
        }
    }

    private void BuildRuntimeUi()
    {
        if (uiRoot) return;
        GameObject parentCanvas = canvasToggle && canvasToggle.defaultCanvas
            ? canvasToggle.defaultCanvas
            : FindMainCanvas();
        if (!parentCanvas)
        {
            Debug.LogError("[ActionMethodSetup] Main Canvas was not found; action method UI was not built.");
            return;
        }

        uiRoot = new GameObject("ActionCountingMethodUI", typeof(RectTransform));
        uiRoot.layer = 5;
        uiRoot.transform.SetParent(parentCanvas.transform, false);
        var rootRect = (RectTransform)uiRoot.transform;
        Stretch(rootRect);
        rootRect.SetAsLastSibling();

        modalPanel = new GameObject("ActionMethodSetupPanel", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
        modalPanel.layer = 5;
        modalPanel.transform.SetParent(uiRoot.transform, false);
        var modalRect = (RectTransform)modalPanel.transform;
        modalRect.anchorMin = new Vector2(0.04f, 0.04f);
        modalRect.anchorMax = new Vector2(0.96f, 0.96f);
        modalRect.offsetMin = Vector2.zero;
        modalRect.offsetMax = Vector2.zero;
        modalPanel.GetComponent<Image>().color = PanelColor;
        var modalLayout = modalPanel.GetComponent<VerticalLayoutGroup>();
        modalLayout.padding = new RectOffset(18, 18, 18, 18);
        modalLayout.spacing = 10f;
        modalLayout.childControlWidth = true;
        modalLayout.childControlHeight = true;
        modalLayout.childForceExpandWidth = true;
        modalLayout.childForceExpandHeight = false;

        Transform header = CreateRow(modalPanel.transform, 72f);
        CreateText(header, "One-Room NFC Setup", 30f, FontStyles.Bold, 64f, TextAlignmentOptions.MidlineLeft);
        CreateButton(header, "Close", () => modalPanel.SetActive(false), new Color(0.22f, 0.25f, 0.30f), 64f);

        Transform content = CreateScrollContent(modalPanel.transform);
        methodStatusText = CreateText(content, string.Empty, 23f, FontStyles.Bold, 58f);
        CreateText(content,
            "Choose the method with the inline selector before Confirm and Start. Use this panel to register and inspect the one-room NFC tag.",
            19f, FontStyles.Normal, 55f);

        nfcPanel = new GameObject("NfcSetup", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        nfcPanel.layer = 5;
        nfcPanel.transform.SetParent(content, false);
        var nfcLayout = nfcPanel.GetComponent<VerticalLayoutGroup>();
        nfcLayout.spacing = 9f;
        nfcLayout.padding = new RectOffset(4, 4, 4, 4);
        nfcLayout.childControlWidth = true;
        nfcLayout.childControlHeight = true;
        nfcLayout.childForceExpandWidth = true;
        nfcLayout.childForceExpandHeight = false;
        nfcPanel.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        CreateText(nfcPanel.transform, "One-Room NFC Setup", 25f, FontStyles.Bold, 52f);
        roomLabelInput = CreateInputField(nfcPanel.transform, "Room label", nfcSource.RoomLabel);
        Transform roomRow = CreateRow(nfcPanel.transform, 66f);
        saveRoomButton = CreateButton(roomRow, "Save Room Label", SaveRoomLabel, ButtonColor, 62f);

        Transform registrationRow = CreateRow(nfcPanel.transform, 70f);
        registerButton = CreateButton(registrationRow, "Register NFC Tag", BeginRegistration, SelectedColor, 66f);
        clearButton = CreateButton(registrationRow, "Clear Registered Tag", nfcSource.ClearRegisteredTag, DangerColor, 66f);

        Transform readerRow = CreateRow(nfcPanel.transform, 70f);
        startReaderButton = CreateButton(readerRow, "Start NFC Reader", () => nfcSource.StartReaderForSetup(), ButtonColor, 66f);
        stopReaderButton = CreateButton(readerRow, "Stop NFC Reader", nfcSource.StopReaderForSetup, new Color(0.25f, 0.29f, 0.34f), 66f);

        Transform recoveryRow = CreateRow(nfcPanel.transform, 70f);
        reportMistakeButton = CreateButton(recoveryRow, "Report Mistake / Retry", nfcSource.ReportMistakeAndRetry, DangerColor, 66f);
        simulateButton = CreateButton(recoveryRow, "Simulate NFC Tap", nfcSource.SimulateNfcTap, new Color(0.42f, 0.25f, 0.55f), 66f);
#if !UNITY_EDITOR
        simulateButton.gameObject.SetActive(false);
#endif

        nfcStatusText = CreateText(nfcPanel.transform, string.Empty, 19f, FontStyles.Normal, 250f);
        CreateText(nfcPanel.transform, "Recent NFC events (capped)", 21f, FontStyles.Bold, 44f);
        eventLogText = CreateText(nfcPanel.transform, string.Empty, 17f, FontStyles.Normal, 230f);

        modalPanel.SetActive(false);
        BuildInlineSelector();
        RefreshUi();
    }

    private void BuildInlineSelector()
    {
        if (inlineSelectorPanel || !inlineSelectorRoot) return;

        inlineSelectorPanel = new GameObject(
            "ActionMethodInlineSelector",
            typeof(RectTransform),
            typeof(HorizontalLayoutGroup));
        inlineSelectorPanel.layer = inlineSelectorRoot.gameObject.layer;
        inlineSelectorPanel.transform.SetParent(inlineSelectorRoot, false);
        Stretch((RectTransform)inlineSelectorPanel.transform);

        var layout = inlineSelectorPanel.GetComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(0, 0, 4, 4);
        layout.spacing = 8f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        Button styleSource = timerManager ? timerManager.finishButton : null;
        if (!styleSource)
            Debug.LogWarning("[ActionMethodSetup] Action Finished style source was not found; using fallback inline colors.");

        methodDropdown = CreateMethodDropdown(inlineSelectorPanel.transform, styleSource, 190f);
        nfcSetupButton = CreateInlineButton(
            inlineSelectorPanel.transform,
            "NFC Setup",
            OpenNfcSetup,
            styleSource,
            102f);

        Debug.Log($"[ActionMethodSetup] inline_selector_built root={GetTransformPath(inlineSelectorRoot)} " +
                  "hierarchy=ActionMethodInlineSelector/[Method Dropdown,NFC Setup] " +
                  $"style_source={(styleSource ? GetTransformPath(styleSource.transform) : "fallback")}");
    }

    private void HandleMethodDropdownChanged(int optionIndex)
    {
        ActionCountingMethod requestedMethod = optionIndex == (int)ActionCountingMethod.NfcTag
            ? ActionCountingMethod.NfcTag
            : ActionCountingMethod.ArButton;

        SelectMethod(requestedMethod);
        if (selectedMethod != requestedMethod)
            RestoreDropdownSelection();
    }

    private void SelectMethod(ActionCountingMethod method)
    {
        if (!timerManager || timerManager.IsExperimentActive || selector.IsTracking)
        {
            const string message = "Cannot switch method during an active experiment.";
            Debug.LogWarning("[ActionMethodSetup] " + message);
            if (nfcStatusText) nfcStatusText.text = message;
            RestoreDropdownSelection();
            return;
        }

        int index = arButtonSource ? (int)method : 0;
        if (!selector.TrySelectSource(index)) return;

        selectedMethod = method;
        PlayerPrefs.SetInt(MethodPrefsKey, (int)selectedMethod);
        PlayerPrefs.Save();
        if (method == ActionCountingMethod.ArButton)
            nfcSource.CancelRegistration();

        timerManager.RefreshActionSourceHint();
        Debug.Log($"[ActionMethodSetup] selected_method={selectedMethod} active_source={selector.SourceId}");
        RefreshUi();
    }

    private void BeginRegistration()
    {
        SaveRoomLabel();
        nfcSource.BeginRegistration();
    }

    private void SaveRoomLabel()
    {
        nfcSource.SetRoomLabel(roomLabelInput ? roomLabelInput.text : "Room");
    }

    private void OpenNfcSetup()
    {
        if (modalPanel) modalPanel.SetActive(true);
        RefreshUi();
    }

    private void RefreshUi()
    {
        if (!uiRoot || !selector || !nfcSource) return;

        bool locked = (timerManager && timerManager.IsExperimentActive) || selector.IsTracking;
        bool isNfc = selectedMethod == ActionCountingMethod.NfcTag;
        string methodLabel = isNfc ? "NFC Tag" : "AR + Button";
        RestoreDropdownSelection();
        if (methodDropdown) methodDropdown.interactable = !locked;
        UpdateDropdownCaption(methodLabel, isNfc);
        if (methodStatusText)
            methodStatusText.text = $"Current method: {methodLabel}   |   Source: {selector.SourceId}" +
                                    (locked ? "   |   LOCKED (experiment active)" : string.Empty);

        if (nfcSetupButton) nfcSetupButton.interactable = true;
        if (nfcPanel) nfcPanel.SetActive(true);

        bool setupEditable = !locked && !nfcSource.IsTracking;
        if (roomLabelInput) roomLabelInput.interactable = setupEditable;
        if (saveRoomButton) saveRoomButton.interactable = setupEditable;
        if (registerButton) registerButton.interactable = setupEditable;
        if (clearButton) clearButton.interactable = setupEditable;
        if (startReaderButton) startReaderButton.interactable = setupEditable;
        if (stopReaderButton) stopReaderButton.interactable = setupEditable && !nfcSource.IsRegistrationPending;
        if (reportMistakeButton)
            reportMistakeButton.interactable = nfcSource.IsTracking && timerManager && timerManager.IsWaitingForActionCompletion;

        if (nfcStatusText && modalPanel && modalPanel.activeSelf)
        {
            nfcStatusText.text =
                $"Selected method: {methodLabel}\n" +
                $"Room: {nfcSource.RoomLabel}\n" +
                $"Registered tag: {(string.IsNullOrEmpty(nfcSource.RegisteredUid) ? "(none)" : nfcSource.RegisteredUid)}\n" +
                $"NFC availability: {nfcSource.GetAvailabilityStatus()}\n" +
                $"NFC reader: {(nfcSource.IsReaderActive ? "active" : "inactive")}\n" +
                $"Last tag: {nfcSource.LastScannedUid}\n" +
                $"Last scan status/error: {nfcSource.LastScanStatus}\n" +
                $"Reader error: {nfcSource.LastReaderError}\n" +
                $"Current signal: {nfcSource.CurrentSignalValue}\n" +
                $"Action state: {nfcSource.ActionState}\n" +
                $"Action index: {nfcSource.CurrentActionIndex}   Retry count: {nfcSource.RetryCount}";
        }

        if (eventLogText)
            eventLogText.text = nfcSource.GetRecentEventLog(maxDisplayedEventLines);
    }

    private TMP_Dropdown CreateMethodDropdown(Transform parent, Button styleSource, float preferredWidth)
    {
        Image styleImage = styleSource ? styleSource.targetGraphic as Image : null;
        TMP_Text styleText = styleSource ? styleSource.GetComponentInChildren<TMP_Text>(true) : null;
        Sprite styleSprite = styleImage ? styleImage.sprite : null;
        var resources = new TMP_DefaultControls.Resources
        {
            standard = styleSprite,
            background = styleSprite,
            inputField = styleSprite,
            knob = styleSprite,
            checkmark = null,
            dropdown = null,
            mask = styleSprite
        };

        GameObject dropdownObject = TMP_DefaultControls.CreateDropdown(resources);
        dropdownObject.name = "Method Dropdown";
        dropdownObject.transform.SetParent(parent, false);
        SetLayerRecursively(dropdownObject, parent.gameObject.layer);

        var rootLayout = dropdownObject.AddComponent<LayoutElement>();
        rootLayout.minWidth = preferredWidth;
        rootLayout.preferredWidth = preferredWidth;
        rootLayout.minHeight = 84f;
        rootLayout.preferredHeight = 92f;
        rootLayout.flexibleWidth = 0f;

        var dropdown = dropdownObject.GetComponent<TMP_Dropdown>();
        var rootImage = dropdownObject.GetComponent<Image>();
        ApplyImageStyle(rootImage, styleImage);
        ApplySelectableStyle(dropdown, styleSource);
        dropdown.targetGraphic = rootImage;
        dropdown.alphaFadeSpeed = 0.1f;

        methodDropdownCaption = dropdown.captionText;
        ApplyTextStyle(methodDropdownCaption, styleText);
        methodDropdownCaption.alignment = TextAlignmentOptions.MidlineLeft;
        methodDropdownCaption.enableAutoSizing = true;
        methodDropdownCaption.fontSizeMin = 15f;
        methodDropdownCaption.fontSizeMax = 25f;
        methodDropdownCaption.enableWordWrapping = true;
        methodDropdownCaption.overflowMode = TextOverflowModes.Ellipsis;
        methodDropdownCaption.lineSpacing = -8f;
        var captionRect = (RectTransform)methodDropdownCaption.transform;
        captionRect.offsetMin = new Vector2(10f, 7f);
        captionRect.offsetMax = new Vector2(-28f, -7f);

        Transform arrow = dropdownObject.transform.Find("Arrow");
        if (arrow)
        {
            Image arrowImage = arrow.GetComponent<Image>();
            if (arrowImage) arrowImage.enabled = false;
            var arrowGlyphObject = new GameObject("Arrow Glyph", typeof(RectTransform), typeof(TextMeshProUGUI));
            arrowGlyphObject.layer = dropdownObject.layer;
            arrowGlyphObject.transform.SetParent(arrow, false);
            Stretch((RectTransform)arrowGlyphObject.transform);
            var arrowGlyph = arrowGlyphObject.GetComponent<TextMeshProUGUI>();
            ApplyTextStyle(arrowGlyph, styleText);
            arrowGlyph.text = "\u25BC";
            arrowGlyph.fontSize = 20f;
            arrowGlyph.alignment = TextAlignmentOptions.Center;
            arrowGlyph.raycastTarget = false;
            var arrowRect = (RectTransform)arrow;
            arrowRect.sizeDelta = new Vector2(24f, 34f);
            arrowRect.anchoredPosition = new Vector2(-15f, 0f);
        }

        RectTransform template = dropdown.template;
        template.sizeDelta = new Vector2(0f, 108f);
        template.anchoredPosition = new Vector2(0f, -3f);
        ApplyImageStyle(template.GetComponent<Image>(), styleImage);

        Transform viewport = template.Find("Viewport");
        if (viewport)
        {
            var viewportRect = (RectTransform)viewport;
            viewportRect.sizeDelta = new Vector2(-8f, -8f);
            Image viewportImage = viewport.GetComponent<Image>();
            if (viewportImage)
            {
                ApplyImageStyle(viewportImage, styleImage);
                viewportImage.color = Color.white;
            }
        }

        Transform item = template.Find("Viewport/Content/Item");
        if (item)
        {
            var itemRect = (RectTransform)item;
            itemRect.sizeDelta = new Vector2(0f, 48f);
            Toggle itemToggle = item.GetComponent<Toggle>();
            Image itemBackground = item.Find("Item Background")?.GetComponent<Image>();
            ApplyImageStyle(itemBackground, styleImage);
            ApplySelectableStyle(itemToggle, styleSource);
            if (itemToggle) itemToggle.targetGraphic = itemBackground;

            Image checkmark = item.Find("Item Checkmark")?.GetComponent<Image>();
            if (checkmark) checkmark.enabled = false;
        }

        ApplyTextStyle(dropdown.itemText, styleText);
        dropdown.itemText.alignment = TextAlignmentOptions.MidlineLeft;
        dropdown.itemText.enableAutoSizing = true;
        dropdown.itemText.fontSizeMin = 17f;
        dropdown.itemText.fontSizeMax = 26f;
        dropdown.itemText.enableWordWrapping = false;
        dropdown.itemText.overflowMode = TextOverflowModes.Ellipsis;

        dropdown.ClearOptions();
        dropdown.AddOptions(new List<string> { "AR + Button", "NFC Tag" });
        dropdown.SetValueWithoutNotify((int)selectedMethod);
        dropdown.onValueChanged.AddListener(HandleMethodDropdownChanged);
        template.gameObject.SetActive(false);
        return dropdown;
    }

    private static Button CreateInlineButton(
        Transform parent,
        string label,
        UnityAction action,
        Button styleSource,
        float preferredWidth)
    {
        var buttonObject = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        buttonObject.layer = parent.gameObject.layer;
        buttonObject.transform.SetParent(parent, false);
        var image = buttonObject.GetComponent<Image>();
        var button = buttonObject.GetComponent<Button>();
        button.targetGraphic = image;
        if (action != null) button.onClick.AddListener(action);
        ApplyImageStyle(image, styleSource ? styleSource.targetGraphic as Image : null);
        ApplySelectableStyle(button, styleSource);

        var layout = buttonObject.GetComponent<LayoutElement>();
        layout.minWidth = preferredWidth;
        layout.preferredWidth = preferredWidth;
        layout.minHeight = 84f;
        layout.preferredHeight = 92f;
        layout.flexibleWidth = 0f;

        TMP_Text styleText = styleSource ? styleSource.GetComponentInChildren<TMP_Text>(true) : null;
        TextMeshProUGUI text = CreateText(
            buttonObject.transform,
            label,
            28f,
            FontStyles.Normal,
            84f,
            TextAlignmentOptions.Center);
        ApplyTextStyle(text, styleText);
        text.enableAutoSizing = true;
        text.fontSizeMin = 16f;
        text.fontSizeMax = 28f;
        text.enableWordWrapping = true;
        text.margin = new Vector4(5f, 4f, 5f, 4f);
        Stretch((RectTransform)text.transform);
        text.GetComponent<LayoutElement>().enabled = false;
        return button;
    }

    private void RestoreDropdownSelection()
    {
        if (methodDropdown)
            methodDropdown.SetValueWithoutNotify((int)selectedMethod);
    }

    private void UpdateDropdownCaption(string methodLabel, bool isNfc)
    {
        if (!methodDropdownCaption) return;

        string status = isNfc
            ? (string.IsNullOrEmpty(nfcSource.RegisteredUid) ? "NFC: no tag" : "NFC: tag registered")
            : "AR mode";
        methodDropdownCaption.text = $"Method: {methodLabel}\n<size=68%>{status}</size>";
    }

    private static void ApplySelectableStyle(Selectable target, Selectable source)
    {
        if (!target || !source) return;

        target.transition = source.transition;
        target.colors = source.colors;
        target.spriteState = source.spriteState;
        target.animationTriggers = source.animationTriggers;
    }

    private static void ApplyImageStyle(Image target, Image source)
    {
        if (!target) return;
        if (!source)
        {
            target.color = ButtonColor;
            return;
        }

        target.sprite = source.sprite;
        target.type = source.type;
        target.color = source.color;
        target.material = source.material;
        target.preserveAspect = source.preserveAspect;
        target.fillCenter = source.fillCenter;
        target.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
    }

    private static void ApplyTextStyle(TMP_Text target, TMP_Text source)
    {
        if (!target) return;
        if (source)
        {
            target.font = source.font;
            target.fontSharedMaterial = source.fontSharedMaterial;
            target.color = source.color;
            target.fontStyle = source.fontStyle;
            target.fontWeight = source.fontWeight;
            target.characterSpacing = source.characterSpacing;
            target.wordSpacing = source.wordSpacing;
        }
        else
        {
            target.color = Color.white;
        }

        target.raycastTarget = false;
    }

    private static void SetLayerRecursively(GameObject target, int layer)
    {
        if (!target) return;
        target.layer = layer;
        for (int i = 0; i < target.transform.childCount; i++)
            SetLayerRecursively(target.transform.GetChild(i).gameObject, layer);
    }

    private GameObject FindMainCanvas()
    {
        Canvas[] canvases = FindObjectsOfType<Canvas>(true);
        for (int i = 0; i < canvases.Length; i++)
        {
            if (canvases[i].name == "Canvas") return canvases[i].gameObject;
        }
        return canvases.Length > 0 ? canvases[0].gameObject : null;
    }

    private static Transform CreateScrollContent(Transform parent)
    {
        var scrollObject = new GameObject("Scroll View", typeof(RectTransform), typeof(ScrollRect), typeof(LayoutElement));
        scrollObject.layer = 5;
        scrollObject.transform.SetParent(parent, false);
        scrollObject.GetComponent<LayoutElement>().flexibleHeight = 1f;

        var viewportObject = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(Mask));
        viewportObject.layer = 5;
        viewportObject.transform.SetParent(scrollObject.transform, false);
        var viewportRect = (RectTransform)viewportObject.transform;
        Stretch(viewportRect);
        viewportObject.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.05f);
        viewportObject.GetComponent<Mask>().showMaskGraphic = false;

        var contentObject = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentObject.layer = 5;
        contentObject.transform.SetParent(viewportObject.transform, false);
        var contentRect = (RectTransform)contentObject.transform;
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.offsetMin = new Vector2(8f, 0f);
        contentRect.offsetMax = new Vector2(-8f, 0f);
        var layout = contentObject.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 10f;
        layout.padding = new RectOffset(4, 4, 4, 14);
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        contentObject.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var scroll = scrollObject.GetComponent<ScrollRect>();
        scroll.viewport = viewportRect;
        scroll.content = contentRect;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 32f;
        return contentObject.transform;
    }

    private static Transform CreateRow(Transform parent, float height)
    {
        var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        row.layer = 5;
        row.transform.SetParent(parent, false);
        row.GetComponent<LayoutElement>().preferredHeight = height;
        var layout = row.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 10f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = true;
        return row.transform;
    }

    private static Button CreateButton(Transform parent, string label, UnityAction action, Color color, float height)
    {
        var buttonObject = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        buttonObject.layer = 5;
        buttonObject.transform.SetParent(parent, false);
        var image = buttonObject.GetComponent<Image>();
        image.color = color;
        var button = buttonObject.GetComponent<Button>();
        button.targetGraphic = image;
        if (action != null) button.onClick.AddListener(action);
        var layout = buttonObject.GetComponent<LayoutElement>();
        layout.minHeight = height;
        layout.preferredHeight = height;
        layout.flexibleWidth = 1f;

        TextMeshProUGUI text = CreateText(buttonObject.transform, label, 21f, FontStyles.Bold, height, TextAlignmentOptions.Center);
        var textRect = (RectTransform)text.transform;
        Stretch(textRect);
        textRect.offsetMin = new Vector2(8f, 4f);
        textRect.offsetMax = new Vector2(-8f, -4f);
        text.GetComponent<LayoutElement>().enabled = false;
        return button;
    }

    private static TextMeshProUGUI CreateText(
        Transform parent,
        string value,
        float fontSize,
        FontStyles style,
        float height,
        TextAlignmentOptions alignment = TextAlignmentOptions.TopLeft)
    {
        var textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
        textObject.layer = 5;
        textObject.transform.SetParent(parent, false);
        var text = textObject.GetComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.color = Color.white;
        text.alignment = alignment;
        text.enableWordWrapping = true;
        text.overflowMode = TextOverflowModes.Overflow;
        text.margin = new Vector4(6f, 4f, 6f, 4f);
        textObject.GetComponent<LayoutElement>().preferredHeight = height;
        return text;
    }

    private static TMP_InputField CreateInputField(Transform parent, string placeholderValue, string initialValue)
    {
        var inputObject = new GameObject("Room Label Input", typeof(RectTransform), typeof(Image), typeof(TMP_InputField), typeof(LayoutElement));
        inputObject.layer = 5;
        inputObject.transform.SetParent(parent, false);
        inputObject.GetComponent<Image>().color = new Color(0.12f, 0.15f, 0.20f, 1f);
        inputObject.GetComponent<LayoutElement>().preferredHeight = 66f;

        var viewportObject = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
        viewportObject.layer = 5;
        viewportObject.transform.SetParent(inputObject.transform, false);
        var viewportRect = (RectTransform)viewportObject.transform;
        Stretch(viewportRect);
        viewportRect.offsetMin = new Vector2(14f, 6f);
        viewportRect.offsetMax = new Vector2(-14f, -6f);

        TextMeshProUGUI placeholder = CreateText(viewportObject.transform, placeholderValue, 21f, FontStyles.Italic, 54f, TextAlignmentOptions.MidlineLeft);
        placeholder.color = new Color(0.7f, 0.72f, 0.75f, 0.8f);
        Stretch((RectTransform)placeholder.transform);
        placeholder.GetComponent<LayoutElement>().enabled = false;

        TextMeshProUGUI valueText = CreateText(viewportObject.transform, initialValue, 22f, FontStyles.Normal, 54f, TextAlignmentOptions.MidlineLeft);
        Stretch((RectTransform)valueText.transform);
        valueText.GetComponent<LayoutElement>().enabled = false;

        var input = inputObject.GetComponent<TMP_InputField>();
        input.textViewport = viewportRect;
        input.textComponent = valueText;
        input.placeholder = placeholder;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.contentType = TMP_InputField.ContentType.Standard;
        input.text = initialValue;
        return input;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static string GetTransformPath(Transform target)
    {
        if (!target) return "(none)";

        string path = target.name;
        while (target.parent)
        {
            target = target.parent;
            path = target.name + "/" + path;
        }
        return path;
    }
}
