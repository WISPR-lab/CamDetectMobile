using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Presenter for the serialized Version A scene. It switches persistent screen
    /// roots and binds mock state; it never constructs or replaces the UI hierarchy.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomPrototypeController : MonoBehaviour
    {
        [Header("Serialized shell")]
        [SerializeField] private int authoredVersion = 4;
        [SerializeField] private RectTransform safeAreaRoot;
        [SerializeField] private MultiRoomPrototypeHeaderView header;
        [SerializeField] private RectTransform screenHost;
        [SerializeField] private MultiRoomPrototypeFooterView footer;
        [SerializeField] private GameObject modalLayer;
        [SerializeField] private MultiRoomResponsiveLayout responsiveLayout;

        [Header("Persistent screens")]
        [SerializeField] private MultiRoomPrototypeScreenView[] screens = Array.Empty<MultiRoomPrototypeScreenView>();

        [Header("Dynamic space controls")]
        [SerializeField, Min(1)] private int maxSpaceCount = 20;
        [SerializeField] private MultiRoomPrototypeSpaceRowView dynamicSpaceRowPrefab;

        [Header("Recovery modal")]
        [SerializeField] private TMP_Text modalTitle;
        [SerializeField] private TMP_Text modalBody;
        [SerializeField] private TMP_Text modalPrimaryLabel;
        [SerializeField] private Button modalPrimaryButton;
        [SerializeField] private TMP_Text modalSecondaryLabel;
        [SerializeField] private Button modalSecondaryButton;

        private readonly Dictionary<PrototypeScreen, MultiRoomPrototypeScreenView> screenLookup = new();
        private readonly List<MultiRoomPrototypeSpaceRowView> dynamicRoiRows = new();
        private MultiRoomPrototypeState state;
        private IMultiRoomPrototypeAdapter adapter;
        private MockConnectionStatus connectionStatus;
        private Rect lastSafeArea;
        private bool sessionStoppedEarly;
        private bool countResetModalVisible;
        private bool suppressInputCallbacks;
        private int pendingSpaceCount = MultiRoomPrototypeState.DefaultSpaceCount;
        private bool pendingSpaceCountValid = true;
        private string notice = string.Empty;
        private bool resetScrollToTopRequested;
        private bool hasBoundScreen;
        private PrototypeScreen lastBoundScreen;

        public MultiRoomPrototypeState State => state;
        public int AuthoredVersion => authoredVersion;
        public RectTransform SafeAreaRoot => safeAreaRoot;
        public MultiRoomPrototypeHeaderView Header => header;
        public RectTransform ScreenHost => screenHost;
        public MultiRoomPrototypeFooterView Footer => footer;
        public GameObject ModalLayer => modalLayer;
        public MultiRoomResponsiveLayout ResponsiveLayout => responsiveLayout;
        public IReadOnlyList<MultiRoomPrototypeScreenView> Screens => screens;
        public int MaxSpaceCount => maxSpaceCount;
        public MultiRoomPrototypeSpaceRowView DynamicSpaceRowPrefab => dynamicSpaceRowPrefab;
        public IReadOnlyList<MultiRoomPrototypeSpaceRowView> DynamicRoiRows => dynamicRoiRows;
        public TMP_Text ModalTitle => modalTitle;
        public TMP_Text ModalBody => modalBody;
        public TMP_Text ModalPrimaryLabel => modalPrimaryLabel;
        public Button ModalPrimaryButton => modalPrimaryButton;
        public TMP_Text ModalSecondaryLabel => modalSecondaryLabel;
        public Button ModalSecondaryButton => modalSecondaryButton;

        private void Awake()
        {
            Application.targetFrameRate = 60;
            Screen.orientation = ScreenOrientation.Portrait;

            state = new MultiRoomPrototypeState();
            pendingSpaceCount = state.Areas.Count;
            adapter = MultiRoomPrototypeAdapterFactory.Create(state.Method);
            IndexSerializedScreens();
            WireSerializedControls();
            ApplyResponsiveLayout();
            BindCurrentScreen();
        }

        private void Update()
        {
            if (Screen.safeArea != lastSafeArea)
                ApplyResponsiveLayout();
        }

        public void Configure(
            RectTransform safeArea,
            MultiRoomPrototypeHeaderView headerView,
            RectTransform host,
            MultiRoomPrototypeFooterView footerView,
            GameObject recoveryModalLayer,
            IReadOnlyList<MultiRoomPrototypeScreenView> serializedScreens,
            TMP_Text recoveryTitle,
            TMP_Text recoveryBody,
            Button recoveryPrimary,
            TMP_Text recoveryPrimaryText,
            Button recoverySecondary,
            TMP_Text recoverySecondaryText,
            MultiRoomPrototypeSpaceRowView spaceRowPrefab,
            MultiRoomResponsiveLayout responsive,
            int maximumSpaceCount = 20)
        {
            authoredVersion = 4;
            safeAreaRoot = safeArea;
            header = headerView;
            screenHost = host;
            footer = footerView;
            modalLayer = recoveryModalLayer;
            screens = serializedScreens.ToArray();
            modalTitle = recoveryTitle;
            modalBody = recoveryBody;
            modalPrimaryButton = recoveryPrimary;
            modalPrimaryLabel = recoveryPrimaryText;
            modalSecondaryButton = recoverySecondary;
            modalSecondaryLabel = recoverySecondaryText;
            dynamicSpaceRowPrefab = spaceRowPrefab;
            responsiveLayout = responsive;
            maxSpaceCount = Mathf.Max(1, maximumSpaceCount);
        }

        private void IndexSerializedScreens()
        {
            screenLookup.Clear();
            foreach (MultiRoomPrototypeScreenView view in screens)
            {
                if (view != null)
                    screenLookup[view.Screen] = view;
            }

            foreach (PrototypeScreen required in Enum.GetValues(typeof(PrototypeScreen)))
            {
                if (!screenLookup.ContainsKey(required))
                    Debug.LogError($"[Multi-room UI] Missing serialized screen: {required}", this);
            }
        }

        private void WireSerializedControls()
        {
            header.BackButton.onClick.RemoveAllListeners();
            header.BackButton.onClick.AddListener(GoBack);

            Wire(PrototypeScreen.Method, "ar", () => SelectMethod(PrototypeActionMethod.ArButton));
            Wire(PrototypeScreen.Method, "qr", () => SelectMethod(PrototypeActionMethod.QrCode));
            Wire(PrototypeScreen.Method, "nfc", () => SelectMethod(PrototypeActionMethod.NfcTag));
            Wire(PrototypeScreen.Connection, "runTest", RunConnectionTest);
            Wire(PrototypeScreen.SpaceCount, "minus", DecrementSpaceCount);
            Wire(PrototypeScreen.SpaceCount, "plus", IncrementSpaceCount);
            Wire(PrototypeScreen.Registration, "regularRole", () => SetCurrentSpaceRole(false));
            Wire(PrototypeScreen.Registration, "transitRole", () => SetCurrentSpaceRole(true));
            Wire(PrototypeScreen.AreaReview, "addArea", AddAnotherArea);
            Wire(PrototypeScreen.Connections, "boundary", () => ToggleRelationship(RelationshipKind.Boundary));
            Wire(PrototypeScreen.Connections, "passThrough", () => ToggleRelationship(RelationshipKind.PassThrough));
            Wire(PrototypeScreen.Connections, "visible", () => ToggleRelationship(RelationshipKind.Visible));
            Wire(PrototypeScreen.RoiSelection, "wholeHome", ToggleWholeHome);
            Wire(PrototypeScreen.ActionReady, "reportMistake", ReportMistake);
            Wire(PrototypeScreen.ActionActive, "reportMistake", ReportMistake);
            Wire(PrototypeScreen.Baseline, "stopSession", StopSessionEarly);
            Wire(PrototypeScreen.ActionReady, "stopSession", StopSessionEarly);
            Wire(PrototypeScreen.ActionActive, "stopSession", StopSessionEarly);
            Wire(PrototypeScreen.Ambiguity, "stopSession", StopSessionEarly);

            if (TryElement(PrototypeScreen.SpaceCount, "countInput", out MultiRoomPrototypeElementReference countInput) &&
                countInput.Input != null)
            {
                countInput.Input.onValueChanged.RemoveAllListeners();
                countInput.Input.onValueChanged.AddListener(OnSpaceCountInputChanged);
            }

            if (TryElement(PrototypeScreen.Registration, "spaceInput", out MultiRoomPrototypeElementReference spaceInput) &&
                spaceInput.Input != null)
            {
                spaceInput.Input.onValueChanged.RemoveAllListeners();
                spaceInput.Input.onValueChanged.AddListener(OnSpaceNameChanged);
            }
        }

        private void Wire(PrototypeScreen screen, string id, UnityAction action)
        {
            if (!screenLookup.TryGetValue(screen, out MultiRoomPrototypeScreenView view) ||
                !view.TryElement(id, out MultiRoomPrototypeElementReference element) ||
                element.Button == null)
                return;

            element.Button.onClick.RemoveAllListeners();
            element.Button.onClick.AddListener(action);
        }

        private void ApplyResponsiveLayout()
        {
            if (safeAreaRoot == null)
                return;

            lastSafeArea = Screen.safeArea;
            if (responsiveLayout != null)
            {
                responsiveLayout.ApplyCurrentDevice();
                return;
            }

            if (Screen.width <= 0 || Screen.height <= 0 || lastSafeArea.width <= 0f || lastSafeArea.height <= 0f)
            {
                safeAreaRoot.anchorMin = Vector2.zero;
                safeAreaRoot.anchorMax = Vector2.one;
            }
            else
            {
                Vector2 min = lastSafeArea.position;
                Vector2 max = lastSafeArea.position + lastSafeArea.size;
                min.x /= Screen.width;
                min.y /= Screen.height;
                max.x /= Screen.width;
                max.y /= Screen.height;
                safeAreaRoot.anchorMin = min;
                safeAreaRoot.anchorMax = max;
            }

            safeAreaRoot.offsetMin = Vector2.zero;
            safeAreaRoot.offsetMax = Vector2.zero;
        }

        private void BindCurrentScreen()
        {
            bool screenChanged = !hasBoundScreen || lastBoundScreen != state.Screen;
            bool resetScroll = screenChanged || resetScrollToTopRequested;
            float preservedScrollPosition = 1f;
            if (!resetScroll && screenLookup.TryGetValue(state.Screen, out MultiRoomPrototypeScreenView currentView))
                preservedScrollPosition = currentView.ScrollRect.verticalNormalizedPosition;

            foreach (MultiRoomPrototypeScreenView view in screens)
                view.gameObject.SetActive(view.Screen == state.Screen);

            bool showModal = state.Screen == PrototypeScreen.WrongTag || countResetModalVisible;
            modalLayer.SetActive(showModal);
            BindHeader();
            BindScreen();
            BindFooter();
            if (screenLookup.TryGetValue(state.Screen, out MultiRoomPrototypeScreenView activeView))
                activeView.MarkLayoutDirty();
            if (responsiveLayout != null)
                responsiveLayout.RefreshContent();
            if (countResetModalVisible)
                BindCountResetModal();
            else if (state.Screen == PrototypeScreen.WrongTag)
                BindWrongTagModal();

            Canvas.ForceUpdateCanvases();
            foreach (MultiRoomPrototypeScreenView view in screens)
            {
                if (!view.gameObject.activeSelf)
                    continue;
                LayoutRebuilder.ForceRebuildLayoutImmediate(view.Content);
                view.ScrollRect.verticalNormalizedPosition = resetScroll ? 1f : preservedScrollPosition;
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(screenHost);
            LayoutRebuilder.ForceRebuildLayoutImmediate(footer.transform as RectTransform);
            Canvas.ForceUpdateCanvases();
            lastBoundScreen = state.Screen;
            hasBoundScreen = true;
            resetScrollToTopRequested = false;
        }

        private void BindHeader()
        {
            bool welcome = state.Screen == PrototypeScreen.Welcome;
            bool live = IsLiveScreen(state.Screen);
            header.gameObject.SetActive(!welcome);
            if (!welcome)
                header.SetWelcomeMode(false);
            if (responsiveLayout != null)
                responsiveLayout.SetHeaderSuppressed(welcome);
            header.BackButton.gameObject.SetActive(!welcome && !live);

            LayoutElement stepLayout = header.StepText.GetComponent<LayoutElement>();
            if (stepLayout != null)
            {
                // Live progress carries both round and action context. Reserve enough
                // width for two complete lines instead of allowing TMP ellipsis.
                float stepWidth = live ? 280f : 164f;
                stepLayout.minWidth = stepWidth;
                stepLayout.preferredWidth = stepWidth;
            }

            if (welcome)
            {
                header.BadgeText.text = "v1 prototype";
                header.ProgressFill.anchorMax = new Vector2(0f, 1f);
            }
            else if (live)
            {
                header.StepText.text = sessionStoppedEarly
                    ? "SESSION STOPPED"
                    : $"Round {state.CurrentRound} of {Math.Max(1, state.RoundCount)}  |  " +
                      $"Action {Math.Min(state.CompletedActionCount + 1, Math.Max(1, state.TotalActionCount))} of {Math.Max(1, state.TotalActionCount)}";
                header.BadgeText.text = sessionStoppedEarly ? "STOPPED" : "CAPTURING  |  MOCK";
                header.ProgressFill.anchorMax = new Vector2(
                    state.TotalActionCount == 0 ? 0f : (float)state.CompletedActionCount / state.TotalActionCount,
                    1f);
            }
            else
            {
                int step = SetupStep(state.Screen);
                header.StepText.text = $"Step {step} of 7";
                header.BadgeText.text = "VERSION A";
                header.ProgressFill.anchorMax = new Vector2(Mathf.Clamp01(step / 7f), 1f);
            }
        }

        private void BindScreen()
        {
            switch (state.Screen)
            {
                case PrototypeScreen.Method:
                    BindMethod();
                    break;
                case PrototypeScreen.Connection:
                    BindConnection();
                    break;
                case PrototypeScreen.SpaceCount:
                    BindSpaceCount();
                    break;
                case PrototypeScreen.Registration:
                    BindRegistration();
                    break;
                case PrototypeScreen.AreaReview:
                    BindAreaReview();
                    break;
                case PrototypeScreen.Connections:
                    BindConnections();
                    break;
                case PrototypeScreen.RoiSelection:
                    BindRoiSelection();
                    break;
                case PrototypeScreen.Groups:
                    BindGroups();
                    break;
                case PrototypeScreen.Readiness:
                    BindReadiness();
                    break;
                case PrototypeScreen.Baseline:
                case PrototypeScreen.ActionReady:
                case PrototypeScreen.ActionActive:
                    BindLiveActionScreen(state.Screen);
                    break;
                case PrototypeScreen.WrongTag:
                    BindWrongTagScreen();
                    break;
                case PrototypeScreen.Ambiguity:
                    BindAmbiguity();
                    break;
                case PrototypeScreen.Complete:
                    BindComplete();
                    break;
                case PrototypeScreen.ComponentReference:
                    SetText(PrototypeScreen.ComponentReference, "detail", $"Selected method: {adapter.MethodLabel}");
                    break;
            }

            if (!string.IsNullOrEmpty(notice))
            {
                SetText(state.Screen, "notice", notice);
                SetTarget(state.Screen, "notice", true);
                notice = string.Empty;
            }
            else
            {
                SetTarget(state.Screen, "notice", false);
            }
        }

        private void BindMethod()
        {
            SetSelected(PrototypeScreen.Method, "ar", state.Method == PrototypeActionMethod.ArButton);
            SetSelected(PrototypeScreen.Method, "qr", state.Method == PrototypeActionMethod.QrCode);
            SetSelected(PrototypeScreen.Method, "nfc", state.Method == PrototypeActionMethod.NfcTag);

            string icon;
            string title;
            string before;
            string after;
            switch (state.Method)
            {
                case PrototypeActionMethod.ArButton:
                    icon = "AR";
                    title = "AR + Button";
                    before = "1  Before entering  ·  Tap Start Action";
                    after = "2  After exiting  ·  Tap Action Finished";
                    break;
                case PrototypeActionMethod.QrCode:
                    icon = "QR";
                    title = "QR Code";
                    before = "1  Before entering  ·  Scan the assigned space code";
                    after = "2  After exiting  ·  Scan the same space code";
                    break;
                default:
                    icon = "NFC";
                    title = "NFC Tag";
                    before = "1  Before entering  ·  Tap the assigned space tag";
                    after = "2  After exiting  ·  Tap the same space tag";
                    break;
            }

            SetText(PrototypeScreen.Method, "methodPreviewIcon", icon);
            SetText(PrototypeScreen.Method, "methodPreviewTitle", title);
            SetText(PrototypeScreen.Method, "methodPreviewStep1", before);
            SetText(PrototypeScreen.Method, "methodPreviewStep2", after);
        }

        private void BindConnection()
        {
            string status = !state.ConnectionChecked
                ? "Run the connection test before setup can continue.\n\nBluetooth        Not checked\nDetection server Not checked\nWi-Fi sniffer    Not checked\nNetwork capture  Starts with Detection"
                : $"Bluetooth        {(connectionStatus.BluetoothConnected ? "Connected" : "Unavailable")}\n" +
                  $"Detection server {(connectionStatus.DetectionServerReady ? "Ready" : "Unavailable")}\n" +
                  $"Wi-Fi sniffer    {(connectionStatus.SnifferAttached ? "Attached" : "Unavailable")}\n" +
                  $"Network capture  {(connectionStatus.CaptureDeferred ? "Starts with Detection" : "Unavailable")}";
            SetText(PrototypeScreen.Connection, "detail", status);
        }

        private void BindSpaceCount()
        {
            if (TryElement(PrototypeScreen.SpaceCount, "countInput", out MultiRoomPrototypeElementReference countInput) &&
                countInput.Input != null)
            {
                suppressInputCallbacks = true;
                countInput.Input.text = pendingSpaceCountValid ? pendingSpaceCount.ToString() : countInput.Input.text;
                suppressInputCallbacks = false;
            }

            if (TryElement(PrototypeScreen.SpaceCount, "minus", out MultiRoomPrototypeElementReference minus) && minus.Button != null)
                minus.Button.interactable = pendingSpaceCountValid && pendingSpaceCount > 1;
            if (TryElement(PrototypeScreen.SpaceCount, "plus", out MultiRoomPrototypeElementReference plus) && plus.Button != null)
                plus.Button.interactable = pendingSpaceCountValid && pendingSpaceCount < maxSpaceCount;

            if (TryElement(PrototypeScreen.SpaceCount, "preview", out MultiRoomPrototypeElementReference preview) &&
                preview.Target != null && preview.Target.TryGetComponent(out MultiRoomSpaceChipPreview chipPreview))
                chipPreview.BindCount(pendingSpaceCount, pendingSpaceCountValid);
            SetText(PrototypeScreen.SpaceCount, "validation", pendingSpaceCountValid
                ? $"Choose between 1 and {maxSpaceCount} spaces."
                : $"Enter a whole number from 1 to {maxSpaceCount}.");
        }

        private void BindRegistration()
        {
            PrototypeArea area = state.CurrentArea;
            if (area == null)
                return;
            SetText(PrototypeScreen.Registration, "eyebrow", adapter.MethodLabel.ToUpperInvariant() + " SPACE SETUP");
            SetText(PrototypeScreen.Registration, "title", $"Register space {state.RegistrationIndex + 1} of {state.Areas.Count}");
            SetText(PrototypeScreen.Registration, "body", adapter.RegistrationTitle + ", then save this space.");
            SetText(PrototypeScreen.Registration, "registrationIcon", area.IsRegistered ? "OK" : MethodIcon(state.Method));
            SetText(PrototypeScreen.Registration, "detail", area.IsRegistered ? "Space registered" : "Ready to register");
            SetText(PrototypeScreen.Registration, "registrationName", area.Name);
            SetText(PrototypeScreen.Registration, "registrationInstruction", area.IsRegistered
                ? "The mock identifier is assigned to this space."
                : RegistrationInstruction(state.Method));
            SetText(PrototypeScreen.Registration, "registrationIdentifier",
                area.IsRegistered ? area.TagId : "No tag assigned");
            SetText(PrototypeScreen.Registration, "registrationBadge",
                area.IsRegistered ? "REGISTERED" : "WAITING FOR MOCK TAG");
            SetSelected(PrototypeScreen.Registration, "regularRole", !area.IsTransit);
            SetSelected(PrototypeScreen.Registration, "transitRole", area.IsTransit);
            if (TryElement(PrototypeScreen.Registration, "spaceInput", out MultiRoomPrototypeElementReference input) && input.Input != null &&
                input.Input.text != area.Name)
            {
                suppressInputCallbacks = true;
                input.Input.text = area.Name;
                suppressInputCallbacks = false;
            }
        }

        private void BindAreaReview()
        {
            SetText(PrototypeScreen.AreaReview, "title", $"{state.Areas.Count} spaces mapped");
            SetText(PrototypeScreen.AreaReview, "detail", string.Join("\n", state.Areas.Select((area, index) =>
                $"{index + 1}.  {area.Name}  |  {(area.IsTransit ? "Pass-through / Safe" : "Regular / target-capable")}\n     {area.TagId}")));
            SetElementHeight(PrototypeScreen.AreaReview, "detail", Mathf.Max(330f, state.Areas.Count * 74f));
            if (TryElement(PrototypeScreen.AreaReview, "addArea", out MultiRoomPrototypeElementReference addArea) && addArea.Button != null)
                addArea.Button.interactable = state.Areas.Count < maxSpaceCount;
        }

        private void BindConnections()
        {
            PrototypeConnection connection = state.CurrentConnection;
            SetText(PrototypeScreen.Connections, "title", state.GraphReviewVisible
                ? "Review the connection graph"
                : "How are these spaces connected?");

            if (connection == null)
            {
                SetText(PrototypeScreen.Connections, "pair", "One configured space\nNo connection pairs are needed.");
                SetText(PrototypeScreen.Connections, "detail", state.Areas.Count == 0
                    ? "No spaces configured."
                    : $"Configured: {state.Areas[0].Name}");
                SetSelected(PrototypeScreen.Connections, "boundary", false);
                SetSelected(PrototypeScreen.Connections, "passThrough", false);
                SetSelected(PrototypeScreen.Connections, "visible", false);
                return;
            }

            PrototypeArea from = state.FindArea(connection.FromId);
            PrototypeArea to = state.FindArea(connection.ToId);
            SetText(PrototypeScreen.Connections, "pair", $"FROM\n{from?.Name ?? "Missing space"}\n\nTO\n{to?.Name ?? "Missing space"}");
            SetText(PrototypeScreen.Connections, "detail", state.GraphReviewVisible
                ? BuildConnectionReview()
                : $"Pair {state.ConnectionIndex + 1} of {state.Connections.Count}");
            SetElementHeight(PrototypeScreen.Connections, "detail", state.GraphReviewVisible
                ? Mathf.Max(180f, 104f + state.Connections.Count(connection => connection.IsConnected) * 40f)
                : 42f);
            SetSelected(PrototypeScreen.Connections, "boundary", connection.DoorOrOpenBoundary);
            SetSelected(PrototypeScreen.Connections, "passThrough", connection.RequiredPassThrough);
            SetSelected(PrototypeScreen.Connections, "visible", connection.VisibleFromEachOther);
        }

        private void BindRoiSelection()
        {
            SetSelected(PrototypeScreen.RoiSelection, "wholeHome", state.WholeHome);
            PopulateRoiRows();
            SetText(PrototypeScreen.RoiSelection, "detail", $"{state.TargetCount} target spaces selected. Pass-through spaces remain visible as Safe/Transit context.");
        }

        private string BuildConnectionReview()
        {
            List<string> selected = state.Connections
                .Where(connection => connection.IsConnected)
                .Select(connection =>
                {
                    PrototypeArea from = state.FindArea(connection.FromId);
                    PrototypeArea to = state.FindArea(connection.ToId);
                    return from == null || to == null ? null : $"{from.Name}  <->  {to.Name}";
                })
                .Where(value => value != null)
                .ToList();

            string configured = "Configured spaces: " + string.Join(", ", state.Areas.Select(area => area.Name));
            return selected.Count == 0
                ? configured + "\n\nNo direct relationships selected."
                : configured + "\n\n" + string.Join("\n", selected);
        }

        private void PopulateRoiRows()
        {
            foreach (MultiRoomPrototypeSpaceRowView row in dynamicRoiRows)
            {
                if (row != null)
                {
                    if (Application.isPlaying)
                    {
                        row.gameObject.SetActive(false);
                        Destroy(row.gameObject);
                    }
                    else
                        DestroyImmediate(row.gameObject);
                }
            }
            dynamicRoiRows.Clear();

            if (dynamicSpaceRowPrefab == null ||
                !TryElement(PrototypeScreen.RoiSelection, "spaceList", out MultiRoomPrototypeElementReference list) ||
                list.Target == null)
                return;

            foreach (PrototypeArea area in state.Areas)
            {
                string stableId = area.Id;
                bool selected = !area.IsTransit && (state.WholeHome || area.IsRoi);
                MultiRoomPrototypeSpaceRowView row = Instantiate(dynamicSpaceRowPrefab, list.Target.transform);
                row.name = "SpaceRow_" + stableId;
                row.gameObject.SetActive(true);
                row.Bind(
                    stableId,
                    area.Name,
                    area.IsTransit ? "Pass-through space" : "Regular / target-capable space",
                    area.IsTransit ? "Safe / Transit" : selected ? "ROI selected" : "Safe Zone",
                    selected,
                    !area.IsTransit && !state.WholeHome,
                    () => ToggleRoi(stableId));
                dynamicRoiRows.Add(row);
            }
        }

        private void BindGroups()
        {
            SetText(PrototypeScreen.Groups, "title", $"{state.RoundCount} rounds created");
            SetText(PrototypeScreen.Groups, "detail", string.Join("\n\n",
                Enumerable.Range(1, state.RoundCount).Select(group =>
                    $"ROUND {group}   " +
                    string.Join(" | ", state.Areas.Where(area => area.Group == group).Select(area => area.Name)) +
                    $"\n{state.Areas.Count(area => area.Group == group) * MultiRoomPrototypeState.RepetitionsPerArea} actions")));
        }

        private void BindReadiness()
        {
            SetText(PrototypeScreen.Readiness, "detail",
                $"OK  {adapter.MethodLabel} action method\n" +
                $"OK  {state.Areas.Count} spaces mapped: {string.Join(", ", state.Areas.Select(area => area.Name))}\n" +
                $"OK  {state.TargetCount} ROIs | {state.RoundCount} rounds\n" +
                "OK  RPi and sniffer connected | mock");
        }

        private void BindLiveActionScreen(PrototypeScreen screen)
        {
            if (state.ActiveArea == null)
                return;
            SetText(screen, "area", state.ActiveArea.Name);
            SetText(screen, "round", $"ROUND {state.CurrentRound} OF {Math.Max(1, state.RoundCount)}");
            SetText(screen, "repetition", $"REPETITION {state.CurrentRepetition} OF {MultiRoomPrototypeState.RepetitionsPerArea}");
            SetText(screen, "actionCount", $"ACTION {Math.Min(state.CompletedActionCount + 1, Math.Max(1, state.TotalActionCount))} OF {Math.Max(1, state.TotalActionCount)}");
            SetText(screen, "instruction", screen == PrototypeScreen.ActionActive
                ? adapter.FinishActionInstruction(state.ActiveArea.Name)
                : adapter.StartActionInstruction(state.ActiveArea.Name));
            SetText(screen, "tag", string.IsNullOrEmpty(state.ActiveArea.TagId) ? "Expected tag not registered" : $"Expected: {state.ActiveArea.TagId}");
            if (screen == PrototypeScreen.Baseline)
                SetText(screen, "startingPosition", BuildStartingPositionText());
            if (screen == PrototypeScreen.ActionReady)
            {
                bool unavailable = state.Method != PrototypeActionMethod.ArButton && !state.CanSimulateWrongTag;
                SetTarget(screen, "wrongTagHint", unavailable);
                SetText(screen, "wrongTagHint", "Wrong-tag simulation needs another registered space; the current target is never used as the detected space.");
            }
        }

        private string BuildStartingPositionText()
        {
            if (state.ActiveArea == null)
                return "Outside the configured target space.";

            IReadOnlyList<PrototypeArea> transit = state.TransitAreasForActiveArea;
            return transit.Count == 0
                ? $"Outside {state.ActiveArea.Name}. No pass-through space is configured for this target."
                : $"Outside {state.ActiveArea.Name}. Approach through {string.Join(" or ", transit.Select(area => area.Name))}.";
        }

        private void BindWrongTagScreen()
        {
            if (!state.TryGetDetectedWrongArea(out PrototypeArea detected))
                return;
            SetText(PrototypeScreen.WrongTag, "area", state.ActiveArea.Name);
            SetText(PrototypeScreen.WrongTag, "detail", $"Expected {state.ActiveArea.Name}, detected {detected.Name}. The attempted signal was not counted.");
        }

        private void BindWrongTagModal()
        {
            if (!state.TryGetDetectedWrongArea(out PrototypeArea detected))
                return;
            modalTitle.text = $"{detected.Name} tag detected";
            modalBody.text =
                $"The current target is {state.ActiveArea.Name}. No new space action was started.\n\n" +
                $"EXPECTED   {state.ActiveArea.Name} | {state.ActiveArea.TagId}\n" +
                $"DETECTED   {detected.Name} | {detected.TagId}";
            modalPrimaryLabel.text = $"Try {state.ActiveArea.Name} tag again";
            modalSecondaryLabel.text = "Report mistake & restart step";
            SetButtonAction(modalPrimaryButton, ReturnFromWrongTag);
            SetButtonAction(modalSecondaryButton, ReportMistake);
        }

        private void BindCountResetModal()
        {
            modalTitle.text = "Change the number of spaces?";
            modalBody.text =
                $"Changing from {state.Areas.Count} to {pendingSpaceCount} spaces resets tag registrations, space roles, " +
                "relationships, ROI choices, groups, and session progress.";
            modalPrimaryLabel.text = "Change count & reset";
            modalSecondaryLabel.text = "Cancel";
            SetButtonAction(modalPrimaryButton, ConfirmSpaceCountReset);
            SetButtonAction(modalSecondaryButton, CancelSpaceCountReset);
        }

        private void BindAmbiguity()
        {
            IReadOnlyList<PrototypeArea> configuredTransit = state.TransitAreasForActiveArea;
            PrototypeArea transit = configuredTransit.FirstOrDefault() ?? state.Areas.FirstOrDefault(area => area.IsTransit);
            string transitName = transit != null ? transit.Name : "the configured pass-through space";
            PrototypeArea approach = transit == null
                ? null
                : state.Connections
                    .Where(connection => connection.IsConnected &&
                        (connection.FromId == transit.Id || connection.ToId == transit.Id))
                    .Select(connection => state.FindArea(connection.FromId == transit.Id
                        ? connection.ToId
                        : connection.FromId))
                    .FirstOrDefault(area => area != state.ActiveArea);
            string approachName = approach != null ? approach.Name : "the starting point";

            SetText(PrototypeScreen.Ambiguity, "title", $"Transit-only control near {transitName}");
            SetText(PrototypeScreen.Ambiguity, "detail",
                $"Walk from {approachName} through {transitName} to the {state.ActiveArea.Name} doorway, then return.\n\n" +
                $"Do not enter or walk inside {state.ActiveArea.Name}. Target-space signals remain 0 during this check.");
        }

        private void BindComplete()
        {
            SetText(PrototypeScreen.Complete, "title", sessionStoppedEarly
                ? "The guided session was stopped"
                : "Guided detection finished");
            SetText(PrototypeScreen.Complete, "detail",
                sessionStoppedEarly
                    ? $"Stopped after {state.CompletedActionCount} of {state.TotalActionCount} mock actions. No hardware was active and no participant data was stored."
                    : $"{state.RoundCount} rounds | {state.CompletedActionCount} target-space actions\n" +
                      $"Spaces: {string.Join(", ", state.Areas.Select(area => area.Name))}\n" +
                      "Mock capture saved | no participant or network data was stored.");
        }

        private void BindFooter()
        {
            footer.gameObject.SetActive(state.Screen != PrototypeScreen.WrongTag);
            footer.SecondaryButton.gameObject.SetActive(false);
            footer.PrimaryButton.gameObject.SetActive(true);

            switch (state.Screen)
            {
                case PrototypeScreen.Welcome:
                    Primary("Begin setup  >", () => Navigate(PrototypeScreen.Method));
                    break;
                case PrototypeScreen.Method:
                    Primary("Continue", ContinueFromMethod);
                    break;
                case PrototypeScreen.Connection:
                    Primary("Continue", ContinueFromConnection, state.ConnectionChecked);
                    break;
                case PrototypeScreen.SpaceCount:
                    Primary("Continue", ContinueFromSpaceCount, pendingSpaceCountValid);
                    break;
                case PrototypeScreen.Registration:
                    Secondary(state.CurrentArea.IsRegistered ? "Register again" : adapter.RegistrationVerb, RegisterCurrentArea);
                    Primary("Save & next", SaveAreaAndContinue, state.CurrentArea.IsRegistered);
                    break;
                case PrototypeScreen.AreaReview:
                    Primary("Continue to connections", () => Navigate(PrototypeScreen.Connections));
                    break;
                case PrototypeScreen.Connections:
                    if (state.Connections.Count == 0)
                    {
                        Primary("Continue", () => Navigate(PrototypeScreen.RoiSelection));
                    }
                    else if (state.GraphReviewVisible)
                    {
                        Secondary("Edit pairs", () => { state.GraphReviewVisible = false; BindCurrentScreen(); });
                        Primary("Continue", () => Navigate(PrototypeScreen.RoiSelection));
                    }
                    else
                    {
                        Secondary("Next pair", NextConnectionPair, state.Connections.Count > 1);
                        Primary("Review graph", () => { state.GraphReviewVisible = true; BindCurrentScreen(); });
                    }
                    break;
                case PrototypeScreen.RoiSelection:
                    Primary("Build detection groups", BuildDetectionGroups, state.TargetCount > 0);
                    break;
                case PrototypeScreen.Groups:
                    Primary("Continue", () => Navigate(PrototypeScreen.Readiness));
                    break;
                case PrototypeScreen.Readiness:
                    Primary("Start Detection", StartMockSession);
                    break;
                case PrototypeScreen.Baseline:
                    Primary("Continue to prompt", () => Navigate(PrototypeScreen.ActionReady));
                    break;
                case PrototypeScreen.ActionReady:
                    if (state.Method != PrototypeActionMethod.ArButton)
                        Secondary("Simulate wrong tag", ShowWrongTag, state.CanSimulateWrongTag);
                    Primary(StartActionLabel(), StartMockAction);
                    break;
                case PrototypeScreen.ActionActive:
                    Primary(FinishActionLabel(), FinishMockAction);
                    break;
                case PrototypeScreen.Ambiguity:
                    Secondary("Complete mock session", StopSessionNormally);
                    Primary(state.TransitCheckStarted ? "Finish transit-only check" : "Start transit-only check", AdvanceTransitCheck);
                    break;
                case PrototypeScreen.Complete:
                    Secondary("Restart prototype", RestartPrototype);
                    Primary("Continue to questionnaire", () => Navigate(PrototypeScreen.ComponentReference));
                    break;
                case PrototypeScreen.ComponentReference:
                    Primary("Restart prototype", RestartPrototype);
                    break;
                default:
                    footer.PrimaryButton.gameObject.SetActive(false);
                    break;
            }
        }

        private void Primary(string label, UnityAction action, bool enabled = true)
        {
            footer.PrimaryLabel.text = label;
            footer.PrimaryButton.interactable = enabled;
            SetButtonAction(footer.PrimaryButton, action);
        }

        private void Secondary(string label, UnityAction action, bool enabled = true)
        {
            footer.SecondaryButton.gameObject.SetActive(true);
            footer.SecondaryLabel.text = label;
            footer.SecondaryButton.interactable = enabled;
            SetButtonAction(footer.SecondaryButton, action);
        }

        private static void SetButtonAction(Button button, UnityAction action)
        {
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(action);
        }

        private void SelectMethod(PrototypeActionMethod method)
        {
            state.Method = method;
            adapter = MultiRoomPrototypeAdapterFactory.Create(method);
            BindCurrentScreen();
        }

        private void ContinueFromMethod()
        {
            adapter = MultiRoomPrototypeAdapterFactory.Create(state.Method);
            state.ConnectionChecked = false;
            Navigate(PrototypeScreen.Connection);
        }

        private void RunConnectionTest()
        {
            connectionStatus = adapter.RunConnectionCheck();
            state.ConnectionChecked = connectionStatus.BluetoothConnected &&
                                      connectionStatus.DetectionServerReady &&
                                      connectionStatus.SnifferAttached &&
                                      connectionStatus.CaptureDeferred;
            notice = "Mock connection test completed.";
            BindCurrentScreen();
        }

        private void ContinueFromConnection()
        {
            if (!state.ConnectionChecked)
                return;

            pendingSpaceCount = state.Areas.Count;
            pendingSpaceCountValid = true;
            Navigate(PrototypeScreen.SpaceCount);
        }

        private void OnSpaceCountInputChanged(string value)
        {
            if (suppressInputCallbacks)
                return;

            pendingSpaceCountValid = int.TryParse(value, out int parsed) && parsed >= 1 && parsed <= maxSpaceCount;
            if (pendingSpaceCountValid)
                pendingSpaceCount = parsed;
            BindSpaceCount();
            BindFooter();
        }

        private void IncrementSpaceCount()
        {
            SetPendingSpaceCount(Math.Min(maxSpaceCount, pendingSpaceCountValid ? pendingSpaceCount + 1 : 1));
        }

        private void DecrementSpaceCount()
        {
            SetPendingSpaceCount(Math.Max(1, pendingSpaceCountValid ? pendingSpaceCount - 1 : 1));
        }

        private void SetPendingSpaceCount(int value)
        {
            pendingSpaceCount = value;
            pendingSpaceCountValid = value >= 1 && value <= maxSpaceCount;
            BindCurrentScreen();
        }

        private void ContinueFromSpaceCount()
        {
            if (!pendingSpaceCountValid)
                return;

            if (pendingSpaceCount != state.Areas.Count && state.HasDependentSetupData)
            {
                countResetModalVisible = true;
                BindCurrentScreen();
                return;
            }

            ApplyPendingSpaceCount();
        }

        private void ApplyPendingSpaceCount()
        {
            if (pendingSpaceCount != state.Areas.Count)
                state.ConfigureSpaces(pendingSpaceCount);
            state.RegistrationIndex = 0;
            countResetModalVisible = false;
            Navigate(PrototypeScreen.Registration);
        }

        private void ConfirmSpaceCountReset()
        {
            state.ConfigureSpaces(pendingSpaceCount);
            countResetModalVisible = false;
            Navigate(PrototypeScreen.Registration);
        }

        private void CancelSpaceCountReset()
        {
            countResetModalVisible = false;
            BindCurrentScreen();
        }

        private static string MethodIcon(PrototypeActionMethod method)
        {
            switch (method)
            {
                case PrototypeActionMethod.ArButton: return "AR";
                case PrototypeActionMethod.QrCode: return "QR";
                default: return "NFC";
            }
        }

        private static string RegistrationInstruction(PrototypeActionMethod method)
        {
            switch (method)
            {
                case PrototypeActionMethod.ArButton:
                    return "Confirm this space from the mock AR map.";
                case PrototypeActionMethod.QrCode:
                    return "Scan the assigned space code to register it.";
                default:
                    return "Hold the phone near the tag assigned to this space.";
            }
        }

        private void RegisterCurrentArea()
        {
            PrototypeArea area = state.CurrentArea;
            if (TryElement(PrototypeScreen.Registration, "spaceInput", out MultiRoomPrototypeElementReference input) &&
                input.Input != null && !string.IsNullOrWhiteSpace(input.Input.text))
                area.Name = input.Input.text.Trim();

            area.TagId = adapter.RegisterArea(area, state.RegistrationIndex);
            area.IsRegistered = true;
            notice = $"{area.Name} registered with the {adapter.MethodLabel} mock.";
            BindCurrentScreen();
        }

        private void OnSpaceNameChanged(string value)
        {
            if (suppressInputCallbacks || state.CurrentArea == null || string.IsNullOrWhiteSpace(value))
                return;
            state.CurrentArea.Name = value.Trim();
        }

        private void SetCurrentSpaceRole(bool isTransit)
        {
            if (state.CurrentArea == null)
                return;
            state.CurrentArea.IsTransit = isTransit;
            if (isTransit)
            {
                state.CurrentArea.IsRoi = false;
                state.CurrentArea.Group = 0;
            }
            BindCurrentScreen();
        }

        private void SaveAreaAndContinue()
        {
            if (!state.CurrentArea.IsRegistered)
                return;

            if (state.RegistrationIndex + 1 < state.Areas.Count)
            {
                state.RegistrationIndex++;
                BindCurrentScreen();
            }
            else
            {
                Navigate(PrototypeScreen.AreaReview);
            }
        }

        private void AddAnotherArea()
        {
            if (state.Areas.Count >= maxSpaceCount)
                return;
            PrototypeArea area = state.AddArea();
            // AddArea intentionally creates an unregistered area. The footer remains
            // disabled until RegisterCurrentArea succeeds for this exact area.
            notice = $"{area.Name} added. Register its action source before saving.";
            Navigate(PrototypeScreen.Registration);
        }

        private enum RelationshipKind { Boundary, PassThrough, Visible }

        private void ToggleRelationship(RelationshipKind kind)
        {
            PrototypeConnection connection = state.CurrentConnection;
            switch (kind)
            {
                case RelationshipKind.Boundary:
                    connection.DoorOrOpenBoundary = !connection.DoorOrOpenBoundary;
                    break;
                case RelationshipKind.PassThrough:
                    connection.RequiredPassThrough = !connection.RequiredPassThrough;
                    break;
                case RelationshipKind.Visible:
                    connection.VisibleFromEachOther = !connection.VisibleFromEachOther;
                    break;
            }
            BindCurrentScreen();
        }

        private void NextConnectionPair()
        {
            if (state.Connections.Count == 0)
                return;
            state.ConnectionIndex = (state.ConnectionIndex + 1) % state.Connections.Count;
            BindCurrentScreen();
        }

        private void ToggleWholeHome()
        {
            state.WholeHome = !state.WholeHome;
            BindCurrentScreen();
        }

        private void ToggleRoi(string id)
        {
            if (state.WholeHome)
                return;
            PrototypeArea area = state.FindArea(id);
            if (area == null || area.IsTransit)
                return;
            area.IsRoi = !area.IsRoi;
            BindCurrentScreen();
        }

        private void BuildDetectionGroups()
        {
            if (!state.TryBuildGroups(out string error))
            {
                notice = error;
                BindCurrentScreen();
                return;
            }
            Navigate(PrototypeScreen.Groups);
        }

        private void StartMockSession()
        {
            adapter.StartSession();
            sessionStoppedEarly = false;
            state.StartSession();
            BindCurrentScreen();
        }

        private void StartMockAction()
        {
            adapter.StartAction(state.ActiveArea);
            state.StartAction();
            BindCurrentScreen();
        }

        private void FinishMockAction()
        {
            adapter.FinishAction(state.ActiveArea);
            state.FinishAction();
            BindCurrentScreen();
        }

        private void ShowWrongTag()
        {
            if (!state.CanSimulateWrongTag)
                return;
            state.RecoveryReturnScreen = PrototypeScreen.ActionReady;
            Navigate(PrototypeScreen.WrongTag);
        }

        private void ReturnFromWrongTag()
        {
            Navigate(state.RecoveryReturnScreen);
        }

        private void ReportMistake()
        {
            state.ReportMistake();
            notice = "Mistake recorded in mock state. The current step was restarted.";
            BindCurrentScreen();
        }

        private void AdvanceTransitCheck()
        {
            if (!state.TransitCheckStarted)
            {
                state.TransitCheckStarted = true;
                BindCurrentScreen();
                return;
            }

            state.CompleteCurrentAction();
            BindCurrentScreen();
        }

        private void StopSessionNormally()
        {
            sessionStoppedEarly = false;
            state.StopSession();
            BindCurrentScreen();
        }

        private void StopSessionEarly()
        {
            sessionStoppedEarly = true;
            state.StopSession();
            BindCurrentScreen();
        }

        private void RestartPrototype()
        {
            state.Reset();
            pendingSpaceCount = state.Areas.Count;
            pendingSpaceCountValid = true;
            countResetModalVisible = false;
            adapter = MultiRoomPrototypeAdapterFactory.Create(state.Method);
            connectionStatus = default;
            sessionStoppedEarly = false;
            notice = string.Empty;
            BindCurrentScreen();
        }

        private void Navigate(PrototypeScreen screen)
        {
            if (!hasBoundScreen || state.Screen != screen)
                resetScrollToTopRequested = true;
            state.Screen = screen;
            BindCurrentScreen();
        }

        private void GoBack()
        {
            PrototypeScreen destination = state.Screen switch
            {
                PrototypeScreen.Method => PrototypeScreen.Welcome,
                PrototypeScreen.Connection => PrototypeScreen.Method,
                PrototypeScreen.SpaceCount => PrototypeScreen.Connection,
                PrototypeScreen.Registration => state.RegistrationIndex > 0
                    ? PrototypeScreen.Registration
                    : PrototypeScreen.SpaceCount,
                PrototypeScreen.AreaReview => PrototypeScreen.Registration,
                PrototypeScreen.Connections => PrototypeScreen.AreaReview,
                PrototypeScreen.RoiSelection => PrototypeScreen.Connections,
                PrototypeScreen.Groups => PrototypeScreen.RoiSelection,
                PrototypeScreen.Readiness => PrototypeScreen.Groups,
                PrototypeScreen.ComponentReference => PrototypeScreen.Complete,
                _ => state.Screen
            };

            if (state.Screen == PrototypeScreen.Registration && state.RegistrationIndex > 0)
                state.RegistrationIndex--;
            else if (state.Screen == PrototypeScreen.AreaReview)
                state.RegistrationIndex = Math.Max(0, state.Areas.Count - 1);
            if (destination == PrototypeScreen.SpaceCount)
            {
                pendingSpaceCount = state.Areas.Count;
                pendingSpaceCountValid = true;
            }
            Navigate(destination);
        }

        private string StartActionLabel()
        {
            return state.Method switch
            {
                PrototypeActionMethod.ArButton => "Start Action",
                PrototypeActionMethod.QrCode => "Scan mock start code",
                _ => "Tap mock start tag"
            };
        }

        private string FinishActionLabel()
        {
            return state.Method switch
            {
                PrototypeActionMethod.ArButton => "Action Finished",
                PrototypeActionMethod.QrCode => "Scan same code to finish",
                _ => "Tap same tag to finish"
            };
        }

        private void SetText(PrototypeScreen screen, string id, string value)
        {
            if (TryElement(screen, id, out MultiRoomPrototypeElementReference element) && element.Text != null)
                element.Text.text = value;
        }

        private void SetElementHeight(PrototypeScreen screen, string id, float height)
        {
            if (!TryElement(screen, id, out MultiRoomPrototypeElementReference element) || element.Target == null)
                return;
            LayoutElement layout = element.Target.GetComponent<LayoutElement>();
            if (layout == null && element.Target.transform.parent != null)
                layout = element.Target.transform.parent.GetComponent<LayoutElement>();
            if (layout == null)
                return;
            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.flexibleHeight = 0f;
            if (element.Text != null && element.Text.gameObject != element.Target)
            {
                LayoutElement textLayout = element.Text.GetComponent<LayoutElement>();
                if (textLayout != null)
                {
                    float textHeight = Mathf.Max(0f, height - 44f);
                    textLayout.minHeight = textHeight;
                    textLayout.preferredHeight = textHeight;
                    textLayout.flexibleHeight = 0f;
                }
            }
        }

        private void SetTarget(PrototypeScreen screen, string id, bool active)
        {
            if (TryElement(screen, id, out MultiRoomPrototypeElementReference element) && element.Target != null)
                element.Target.SetActive(active);
        }

        private void SetSelected(PrototypeScreen screen, string id, bool selected)
        {
            if (!TryElement(screen, id, out MultiRoomPrototypeElementReference element))
                return;
            if (element.Image != null)
                element.Image.color = element.FillImage != null
                    ? selected ? Hex("7061F2") : Hex("DDE1EC")
                    : selected ? Hex("F0EDFF") : Color.white;
            if (element.FillImage != null)
                element.FillImage.color = selected ? Hex("F5F3FF") : Color.white;
            if (element.Text != null)
                element.Text.color = Hex("17192B");
            if (element.SelectedIndicator != null)
                element.SelectedIndicator.SetActive(selected);
            if (element.SelectedCaption != null)
                element.SelectedCaption.gameObject.SetActive(selected);
        }

        private bool TryElement(PrototypeScreen screen, string id, out MultiRoomPrototypeElementReference element)
        {
            element = null;
            return screenLookup.TryGetValue(screen, out MultiRoomPrototypeScreenView view) &&
                   view.TryElement(id, out element);
        }

        private static int SetupStep(PrototypeScreen screen)
        {
            return screen switch
            {
                PrototypeScreen.Method => 1,
                PrototypeScreen.Connection => 2,
                PrototypeScreen.SpaceCount => 3,
                PrototypeScreen.Registration => 3,
                PrototypeScreen.AreaReview => 3,
                PrototypeScreen.Connections => 4,
                PrototypeScreen.RoiSelection => 5,
                PrototypeScreen.Groups => 6,
                PrototypeScreen.Readiness => 7,
                _ => 7
            };
        }

        private static bool IsLiveScreen(PrototypeScreen screen)
        {
            return screen == PrototypeScreen.Baseline ||
                   screen == PrototypeScreen.ActionReady ||
                   screen == PrototypeScreen.ActionActive ||
                   screen == PrototypeScreen.WrongTag ||
                   screen == PrototypeScreen.Ambiguity ||
                   screen == PrototypeScreen.Complete;
        }

        private static Color Hex(string value)
        {
            return ColorUtility.TryParseHtmlString("#" + value, out Color color) ? color : Color.white;
        }
    }
}
