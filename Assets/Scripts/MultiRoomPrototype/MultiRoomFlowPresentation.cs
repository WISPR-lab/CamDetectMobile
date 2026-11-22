using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Owner-held view-model builder and setup helpers. Only the configured command
    /// sink can execute its commands; this object never owns a Unity button listener.</summary>
    internal sealed partial class MultiRoomFlowPresentation : IDisposable
    {
        private readonly MultiRoomPrototypeController presenter;
        private readonly MultiRoomFlowControllerCore coordinator;
        private readonly Dictionary<int, UnityAction> actions = new();
        private GameObject gameObject => presenter.gameObject;
        private Transform transform => presenter.transform;
        private bool isActiveAndEnabled => presenter.isActiveAndEnabled;
        private MultiRoomRuntimeMode RuntimeMode => coordinator.RuntimeMode;
        private RectTransform safeAreaRoot => presenter.SafeAreaRoot;
        private MultiRoomPrototypeHeaderView header => presenter.Header;
        private RectTransform screenHost => presenter.ScreenHost;
        private MultiRoomPrototypeFooterView footer => presenter.Footer;
        private GameObject modalLayer => presenter.ModalLayer;
        private MultiRoomResponsiveLayout responsiveLayout => presenter.ResponsiveLayout;
        private IReadOnlyList<MultiRoomPrototypeScreenView> screens => presenter.Screens;
        private int maxSpaceCount => presenter.MaxSpaceCount;
        private MultiRoomPrototypeSpaceRowView dynamicSpaceRowPrefab => presenter.DynamicSpaceRowPrefab;
        private TMP_Text modalTitle => presenter.ModalTitle;
        private TMP_Text modalBody => presenter.ModalBody;
        private TMP_Text modalPrimaryLabel => presenter.ModalPrimaryLabel;
        private Button modalPrimaryButton => presenter.ModalPrimaryButton;
        private TMP_Text modalSecondaryLabel => presenter.ModalSecondaryLabel;
        private Button modalSecondaryButton => presenter.ModalSecondaryButton;
        private readonly Dictionary<PrototypeScreen, MultiRoomPrototypeScreenView> screenLookup = new();
        private List<MultiRoomPrototypeSpaceRowView> dynamicRoiRows => presenter.dynamicRoiRows;
        private MultiRoomPrototypeState state => coordinator.State;
        private IMultiRoomActionMethodService actionMethodService;
        private Rect lastSafeArea;
        private bool sessionStoppedEarly;
        private bool countResetModalVisible;
        private bool suppressInputCallbacks;
        private int pendingSpaceCount = MultiRoomPrototypeState.DefaultSpaceCount;
        private bool pendingSpaceCountValid = true;
        // Redesign v2: names typed on the space count screen (one per row) and the open row on Connections.
        private const int SpaceRows = 20;
        private readonly string[] pendingNames = new string[SpaceRows];
        private int openLinkRow;
        // Redesign v2, steps 5 to 7.
        private int openFixRow;
        private bool fixSheetOpen;
        private bool[] fixSnapshot;
        private bool roiListTab;
        private int roundPreview;
        private readonly HashSet<string> openDisclosures = new();
        private string notice = string.Empty;
        private bool resetScrollToTopRequested;
        private bool hasBoundScreen;
        private PrototypeScreen lastBoundScreen;

        public MultiRoomFlowPresentation(MultiRoomPrototypeController view, MultiRoomFlowControllerCore owner) { presenter = view; coordinator = owner; }
        public void Initialize()
        {
            pendingSpaceCount = state.Areas.Count;
            LoadPendingNames();
            actionMethodService = coordinator.ActionMethodService;
            IndexSerializedScreens(); WireSerializedControls(); WireGraphControls();
            coordinator.PreflightChanged += HandlePreflightChanged;
            coordinator.DeviceChanged += RefreshNfcView;
            ApplyResponsiveLayout(); BindCurrentScreen();
        }
        public void TickLayout() { if (Screen.safeArea != lastSafeArea) ApplyResponsiveLayout(); TickBaselineClock(); TickAutoArmRegistration(); }

        // Production NFC: the reader starts listening as soon as an unregistered space's Registration screen is
        // open, so the participant just taps the tag. Runs once per space per visit (outside binding, so it never
        // re-enters the render). "Register tag" stays as the fallback if the reader could not start.
        private string autoArmSpaceId;
        private void TickAutoArmRegistration()
        {
            if (state == null || state.Screen != PrototypeScreen.Registration)
            {
                autoArmSpaceId = null;
                return;
            }
            PrototypeArea area = state.CurrentArea;
            if (area == null || area.IsRegistered || !coordinator.UsesProductionNfc || autoArmSpaceId == area.Id)
                return;
            if (!coordinator.CanRegisterNfc || coordinator.Nfc == null || coordinator.Nfc.RegistrationArmed)
                return;
            autoArmSpaceId = area.Id;
            coordinator.BeginNfcRegistration();
        }
        public void Dispose() { coordinator.PreflightChanged -= HandlePreflightChanged; coordinator.DeviceChanged -= RefreshNfcView; actions.Clear(); }
        public void Execute(MultiRoomUiIntent intent)
        {
            if (intent.Binding == 0 && intent.Command == MultiRoomUiCommand.ConfigureSpaceCount) OnSpaceCountInputChanged(intent.Value);
            else if (intent.Binding == 0 && intent.Command == MultiRoomUiCommand.ChangeSpaceName) OnSpaceNameChanged(intent.Value);
            // Name fields on the space count screen bind their row number (1 to 20); buttons never send ChangeSpaceName.
            else if (intent.Command == MultiRoomUiCommand.ChangeSpaceName && intent.Binding > 0 && intent.Binding <= SpaceRows) OnPendingNameChanged(intent.Binding - 1, intent.Value);
            else if (actions.TryGetValue(intent.Binding, out var action)) action?.Invoke();
        }
        public void SetNotice(string message) { notice = message; BindCurrentScreen(); }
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
                    Debug.LogError($"[Multi-room UI] Missing serialized screen: {required}", presenter);
            }
        }

        private void WireSerializedControls()
        {
            SetButtonAction(header.BackButton, GoBack);

            Wire(PrototypeScreen.Method, "ar", () => SelectMethod(PrototypeActionMethod.ArButton));
            Wire(PrototypeScreen.Method, "qr", () => SelectMethod(PrototypeActionMethod.QrCode));
            Wire(PrototypeScreen.Method, "nfc", () => SelectMethod(PrototypeActionMethod.NfcTag));
            Wire(PrototypeScreen.Connection, "runTest", RunConnectionTest);
            Wire(PrototypeScreen.SpaceCount, "minus", DecrementSpaceCount);
            Wire(PrototypeScreen.SpaceCount, "plus", IncrementSpaceCount);
            Wire(PrototypeScreen.Registration, "tagTip", () => ToggleDisclosure("tagTip"));
            Wire(PrototypeScreen.Groups, "groupDetails", () => ToggleDisclosure("groupDetails"));
            Wire(PrototypeScreen.Readiness, "readyDetails", () => ToggleDisclosure("readyDetails"));
            Wire(PrototypeScreen.Readiness, "statusDetails", () => ToggleDisclosure("statusDetails"));
            Wire(PrototypeScreen.Readiness, "waitDetails", () => ToggleDisclosure("waitDetails"));
            Wire(PrototypeScreen.Baseline, "baselineDetails", () => ToggleDisclosure("baselineDetails"));
            Wire(PrototypeScreen.RoiSelection, "mapTab", () => SetRoiTab(false));
            Wire(PrototypeScreen.RoiSelection, "listTab", () => SetRoiTab(true));
            Wire(PrototypeScreen.RoiSelection, "fixConnections", OpenFixSheet);
            Wire(PrototypeScreen.RoiSelection, "fixClose", DiscardFixSheet);
            Wire(PrototypeScreen.RoiSelection, "fixUpdate", CloseFixSheet);
            Wire(PrototypeScreen.Readiness, "sessionDetails", OpenSessionSheet);
            Wire(PrototypeScreen.Readiness, "sessionClose", CloseSessionSheet);
            Wire(PrototypeScreen.Complete, "completeDetails", () => ToggleDisclosure("completeDetails"));
            Wire(PrototypeScreen.Groups, "prevRound", () => ChangeRoundPreview(-1));
            Wire(PrototypeScreen.Groups, "nextRound", () => ChangeRoundPreview(1));
            Wire(PrototypeScreen.AreaReview, "addArea", AddAnotherArea);
            for (int row = 0; row < SpaceRows; row++)
            {
                int index = row;
                Wire(PrototypeScreen.Connections, $"linkRow{index + 1}", () => ToggleLinkRow(index));
                Wire(PrototypeScreen.Connections, $"linkChip{index + 1}", () => ToggleLink(index));
                Wire(PrototypeScreen.RoiSelection, $"fixRow{index + 1}", () => ToggleFixRow(index));
                Wire(PrototypeScreen.RoiSelection, $"fixChip{index + 1}", () => ToggleFixLink(index));
                Wire(PrototypeScreen.RoiSelection, $"roiNode{index + 1}", () => ToggleRoiAt(index));
                Wire(PrototypeScreen.RoiSelection, $"roiRow{index + 1}", () => ToggleRoiAt(index));
                Wire(PrototypeScreen.Complete, $"resultRow{index + 1}", () => ToggleResultRow(index));
            }
            Wire(PrototypeScreen.RoiSelection, "wholeHome", ToggleWholeHome);
            Wire(PrototypeScreen.ActionActive, "actionContinue", ContinueFromActionDone);
            Wire(PrototypeScreen.ActionReady, "actionDetails", () => ToggleDisclosure("actionDetails"));
            Wire(PrototypeScreen.ActionActive, "actionDetails", () => ToggleDisclosure("actionDetails"));
            Wire(PrototypeScreen.ActionReady, "reportMistake", ReportMistake);
            Wire(PrototypeScreen.ActionActive, "reportMistake", ReportMistake);
            Wire(PrototypeScreen.Baseline, "stopSession", StopSessionEarly);
            Wire(PrototypeScreen.ActionReady, "stopSession", StopSessionEarly);
            Wire(PrototypeScreen.ActionActive, "stopSession", StopSessionEarly);
            Wire(PrototypeScreen.Ambiguity, "stopSession", StopSessionEarly);

            if (TryElement(PrototypeScreen.SpaceCount, "countInput", out MultiRoomPrototypeElementReference countInput) &&
                countInput.Input != null)
            {
                presenter.PresentInput(countInput.Input, new MultiRoomUiIntent(MultiRoomUiCommand.ConfigureSpaceCount));
            }

            for (int row = 1; row <= SpaceRows; row++)
            {
                if (TryElement(PrototypeScreen.SpaceCount, $"spaceName{row}", out MultiRoomPrototypeElementReference nameField) &&
                    nameField.Input != null)
                    presenter.PresentInput(nameField.Input, new MultiRoomUiIntent(MultiRoomUiCommand.ChangeSpaceName, row));
            }

            if (TryElement(PrototypeScreen.Registration, "spaceInput", out MultiRoomPrototypeElementReference spaceInput) &&
                spaceInput.Input != null)
            {
                presenter.PresentInput(spaceInput.Input, new MultiRoomUiIntent(MultiRoomUiCommand.ChangeSpaceName));
            }
        }

        private void Wire(PrototypeScreen screen, string id, UnityAction action)
        {
            if (!screenLookup.TryGetValue(screen, out MultiRoomPrototypeScreenView view) ||
                !view.TryElement(id, out MultiRoomPrototypeElementReference element) ||
                element.Button == null)
                return;

            MultiRoomUiCommand? command = screen == PrototypeScreen.Method ? MultiRoomUiCommand.SelectMethod :
                screen == PrototypeScreen.SpaceCount ? MultiRoomUiCommand.ConfigureSpaceCount :
                screen == PrototypeScreen.Registration ? MultiRoomUiCommand.ChangeSpaceRole :
                screen == PrototypeScreen.Connections || screen == PrototypeScreen.RoiSelection || id == "addArea" ? MultiRoomUiCommand.Setup : null;
            SetButtonAction(element.Button, action, command);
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

        public void BindCurrentScreen()
        {
            bool screenChanged = !hasBoundScreen || lastBoundScreen != state.Screen;
            bool resetScroll = screenChanged || resetScrollToTopRequested;
            float preservedScrollPosition = 1f;
            float preservedScrollOffset = 0f;
            if (!resetScroll && screenLookup.TryGetValue(state.Screen, out MultiRoomPrototypeScreenView currentView))
            {
                preservedScrollPosition = currentView.ScrollRect.verticalNormalizedPosition;
                preservedScrollOffset = currentView.Content.anchoredPosition.y;
            }
            // Live study screens re-bind every second and their text changes length (timer, status, results).
            // Keep the reader at the same pixel offset there, so the list doesn't jump while they read.
            bool liveScroll = IsLiveScreen(state.Screen) || state.Screen == PrototypeScreen.Complete ||
                              (state.Screen == PrototypeScreen.Readiness && coordinator.CaptureSession != null);

            TrackActionDoneOverlay();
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

            if (coordinator.UsesProductionNfc) BindNfcDeviceView();
            if (coordinator.UsesCaptureSession) BindCaptureView();
            if (coordinator.IsNfcAnalyzedStudy) BindAnalyzedStudyView();
            BindSpaceGraph();
            BindFixSheet();
            BindSessionSheet();
            BindReadinessStatus();
            BindActionDoneOverlay();

            Canvas.ForceUpdateCanvases();
            foreach (MultiRoomPrototypeScreenView view in screens)
            {
                if (!view.gameObject.activeSelf)
                    continue;
                LayoutRebuilder.ForceRebuildLayoutImmediate(view.Content);
                // The live study re-binds every second. Snapping the scroll back while a finger is on the screen
                // (or the list is still gliding) made long details impossible to scroll on the phone.
                bool userScrolling = !resetScroll && (Input.touchCount > 0 || view.ScrollRect.velocity.sqrMagnitude > 1f);
                if (userScrolling)
                    continue;
                if (resetScroll)
                    view.ScrollRect.verticalNormalizedPosition = 1f;
                else if (liveScroll)
                {
                    float maxOffset = Mathf.Max(0f, view.Content.rect.height - view.ScrollRect.viewport.rect.height);
                    Vector2 position = view.Content.anchoredPosition;
                    view.Content.anchoredPosition = new Vector2(position.x, Mathf.Clamp(preservedScrollOffset, 0f, maxOffset));
                }
                else
                    view.ScrollRect.verticalNormalizedPosition = preservedScrollPosition;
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
            // Redesign v2 (screen 15): the action screens carry their own round / action bar.
            bool actionScreen = state.Screen == PrototypeScreen.ActionReady || state.Screen == PrototypeScreen.ActionActive ||
                                state.Screen == PrototypeScreen.Baseline || state.Screen == PrototypeScreen.Complete;
            header.gameObject.SetActive(!welcome && !actionScreen);
            if (!welcome)
                header.SetWelcomeMode(false);
            if (responsiveLayout != null)
                responsiveLayout.SetHeaderSuppressed(welcome || actionScreen);
            header.BackButton.gameObject.SetActive(!welcome && !live);
            // Recovery temporarily disables Back. Restore it for a fresh archived session.
            header.BackButton.interactable = true;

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
                header.BadgeText.text = RuntimeMode == MultiRoomRuntimeMode.Mock
                    ? "v1 prototype"
                    : "integration";
                header.ProgressFill.anchorMax = new Vector2(0f, 1f);
            }
            else if (live)
            {
                header.StepText.text = sessionStoppedEarly
                    ? "SESSION STOPPED"
                    : $"Round {state.CurrentRound} of {Math.Max(1, state.RoundCount)}  |  " +
                      $"Action {Math.Min(state.CompletedActionCount + 1, Math.Max(1, state.TotalActionCount))} of {Math.Max(1, state.TotalActionCount)}";
                header.BadgeText.text = sessionStoppedEarly
                    ? "STOPPED"
                    : RuntimeMode == MultiRoomRuntimeMode.Mock ? "CAPTURING  |  MOCK" : "SESSION PREVIEW";
                header.ProgressFill.anchorMax = new Vector2(
                    state.TotalActionCount == 0 ? 0f : (float)state.CompletedActionCount / state.TotalActionCount,
                    1f);
            }
            else
            {
                int step = SetupStep(state.Screen);
                header.StepText.text = state.Screen == PrototypeScreen.Readiness ? "Setup complete" : $"Step {step} of 7";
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
                    SetText(PrototypeScreen.ComponentReference, "detail", $"Selected method: {actionMethodService.MethodLabel}");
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
                    before = "Tap Start Action";
                    after = "Tap Action Finished";
                    break;
                case PrototypeActionMethod.QrCode:
                    icon = "QR";
                    title = "QR Code";
                    before = "Scan the assigned space code";
                    after = "Scan the same space code";
                    break;
                default:
                    icon = "NFC";
                    title = "NFC Tag";
                    before = "Tap the assigned space tag";
                    after = "Tap the same space tag";
                    break;
            }

            SetText(PrototypeScreen.Method, "methodPreviewIcon", icon);
            SetText(PrototypeScreen.Method, "methodPreviewTitle", title);
            SetText(PrototypeScreen.Method, "methodPreviewStep1", before);
            SetText(PrototypeScreen.Method, "methodPreviewStep2", after);
        }

        private void BindConnection()
        {
            MultiRoomPreflightResult result = coordinator.LatestPreflight;

            // Keep the accepted Version A mock copy pixel-for-pixel stable. The
            // production scene uses the richer component-level result below.
            if (RuntimeMode == MultiRoomRuntimeMode.Mock)
            {
                // Redesign v2: same mock statuses as before, shown as rows.
                bool mockDone = result.CanContinue;
                SetConnectionDetail(mockDone ? string.Empty : "Run the connection test before setup can continue.");
                // Same six rows, labels and values the production preflight shows, so mock matches the phone.
                BindConnectionRows(new List<(string Label, string Value, int Tone)>
                {
                    ("Bluetooth", mockDone ? "Ready" : "Not checked", mockDone ? 1 : 0),
                    ("Bluetooth RFCOMM", mockDone ? "Connected" : "Not checked", mockDone ? 1 : 0),
                    ("Detection server", mockDone ? "Ready" : "Not checked", mockDone ? 1 : 0),
                    ("Capture process", mockDone ? "Stopped" : "Not checked", mockDone ? 1 : 0),
                    ("Sniffer hardware", "Not checked by this preflight", 0),
                    ("Network capture", "Not started", 0)
                });
                BindConnectionLink(mockDone);
                if (TryElement(PrototypeScreen.Connection, "runTest", out MultiRoomPrototypeElementReference mockRunTest))
                {
                    if (mockRunTest.Text != null)
                        mockRunTest.Text.text = mockDone ? "Run connection test again" : "Run connection test";
                    if (mockRunTest.Button != null)
                        mockRunTest.Button.interactable = true;
                }
                return;
            }

            // Redesign v2: one row per preflight component (same labels and values as before).
            var rows = new List<(string Label, string Value, int Tone)>();
            foreach (MultiRoomPreflightComponentResult component in result.Components)
            {
                if (component == null)
                    continue;
                string label = component.Component == MultiRoomPreflightComponent.CaptureState ? "Capture process" :
                    component.Component == MultiRoomPreflightComponent.RfcommConnection ? "Bluetooth RFCOMM" :
                    component.Component == MultiRoomPreflightComponent.SnifferReadiness ? "Sniffer hardware" : component.Label;
                string message = ProductionStatus(component);
                int tone = message == "Failed" || message == "Unexpected state" ? 2 :
                    component.State == MultiRoomPreflightComponentState.Ready &&
                    component.Component != MultiRoomPreflightComponent.SnifferReadiness ? 1 : 0;
                rows.Add((label, message, tone));
            }
            if (coordinator.UsesProductionNfc) rows.Add(("Network capture", "Not started", 0));
            SetConnectionDetail(result.CanContinue ? string.Empty : result.ParticipantMessage);
            BindConnectionRows(rows);
            BindConnectionLink(result.CanContinue);

            if (TryElement(PrototypeScreen.Connection, "runTest", out MultiRoomPrototypeElementReference runTest))
            {
                if (runTest.Text != null)
                    runTest.Text.text = result.State == MultiRoomPreflightState.Checking
                        ? "Checking…"
                        : result.CanRetry || result.CanContinue ? "Run connection test again" : "Run connection test";
                if (runTest.Button != null)
                    runTest.Button.interactable = result.State != MultiRoomPreflightState.Checking;
            }
        }

        private void BindConnectionLink(bool connected)
        {
            if (TryElement(PrototypeScreen.Connection, "connLink", out MultiRoomPrototypeElementReference link))
            {
                if (link.Image != null)
                    link.Image.color = connected ? Hex("39B996") : Hex("C3C7D4");
                if (link.Text != null)
                    link.Text.color = connected ? Hex("1A7A5E") : Hex("646A7E");
            }
            if (TryElement(PrototypeScreen.Connection, "connDetector", out MultiRoomPrototypeElementReference detector))
            {
                if (detector.Image != null)
                    detector.Image.color = connected ? Hex("E6F6F0") : Hex("F1F2F7");
                if (detector.FillImage != null)
                    detector.FillImage.color = connected ? Hex("1A7A5E") : Hex("646A7E");
            }
            // After a passed test the re-run button becomes white with a purple outline, so Continue reads as the main action.
            if (TryElement(PrototypeScreen.Connection, "runTest", out MultiRoomPrototypeElementReference runTest) && runTest.Image != null)
                runTest.Image.color = connected ? Hex("D9D5F7") : Hex("F0EDFF");
            if (TryElement(PrototypeScreen.Connection, "runTestFill", out MultiRoomPrototypeElementReference runFill) && runFill.Image != null)
                runFill.Image.color = connected ? Color.white : Hex("F0EDFF");
        }

        private bool DetailVisible()
        {
            return TryElement(PrototypeScreen.Connection, "detail", out MultiRoomPrototypeElementReference detail) &&
                   detail.Target != null && detail.Target.activeSelf;
        }

        private void SetConnectionDetail(string message)
        {
            SetText(PrototypeScreen.Connection, "detail", message);
            if (TryElement(PrototypeScreen.Connection, "detail", out MultiRoomPrototypeElementReference detail) &&
                detail.Target != null)
                detail.Target.SetActive(!string.IsNullOrEmpty(message));
        }

        private void BindConnectionRows(IReadOnlyList<(string Label, string Value, int Tone)> rows)
        {
            for (int index = 0; ; index++)
            {
                if (!TryElement(PrototypeScreen.Connection, "connRow" + index, out MultiRoomPrototypeElementReference row))
                    break;
                bool visible = rows != null && index < rows.Count;
                if (row.Target != null)
                {
                    row.Target.SetActive(visible);
                    Transform divider = row.Target.transform.Find("Divider");
                    if (divider != null)
                        divider.gameObject.SetActive(index > 0 || DetailVisible());
                }
                if (!visible)
                    continue;
                (string label, string value, int tone) = rows[index];
                if (row.Text != null)
                    row.Text.text = label;
                if (row.Image != null)
                    row.Image.color = tone == 1 ? Hex("39B996") : tone == 2 ? Hex("E76472") : Hex("E5E7F0");
                if (row.SelectedIndicator != null)
                    row.SelectedIndicator.SetActive(tone == 1);
                if (TryElement(PrototypeScreen.Connection, "connValue" + index, out MultiRoomPrototypeElementReference valueElement) &&
                    valueElement.Text != null)
                {
                    valueElement.Text.text = value;
                    valueElement.Text.color = tone == 1 ? Hex("1A7A5E") : tone == 2 ? Hex("B4233A") : Hex("646A7E");
                    valueElement.Text.fontStyle = tone == 0 ? FontStyles.Normal : FontStyles.Bold;
                }
            }
        }

        private static string ProductionStatus(MultiRoomPreflightComponentResult component)
        {
            if (component.Component == MultiRoomPreflightComponent.SnifferReadiness) return "Not checked by this preflight";
            if (component.State == MultiRoomPreflightComponentState.Checking) return "Checking";
            if (component.State == MultiRoomPreflightComponentState.NotChecked) return "Not checked";
            if (component.State == MultiRoomPreflightComponentState.Ready)
                return component.Component == MultiRoomPreflightComponent.RfcommConnection ? "Connected" :
                    component.Component == MultiRoomPreflightComponent.CaptureState ? "Stopped" : "Ready";
            if (component.Component == MultiRoomPreflightComponent.CaptureState &&
                (component.ParticipantMessage == "Already running" || component.ParticipantMessage == "Capture state is unknown"))
                return "Unexpected state";
            return "Failed";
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

            int limit = Math.Min(maxSpaceCount, SpaceRows);
            if (TryElement(PrototypeScreen.SpaceCount, "minus", out MultiRoomPrototypeElementReference minus) && minus.Button != null)
                minus.Button.interactable = pendingSpaceCountValid && pendingSpaceCount > 1;
            if (TryElement(PrototypeScreen.SpaceCount, "plus", out MultiRoomPrototypeElementReference plus) && plus.Button != null)
                plus.Button.interactable = pendingSpaceCountValid && pendingSpaceCount < limit;

            SetTarget(PrototypeScreen.SpaceCount, "validation", !pendingSpaceCountValid);
            SetText(PrototypeScreen.SpaceCount, "validation", $"Enter a whole number from 1 to {limit}.");

            // One numbered name field per space. The newest empty field gets the focus border.
            int shownRows = Math.Min(pendingSpaceCount, SpaceRows);
            int focusRow = -1;
            for (int row = shownRows - 1; row >= 0; row--)
            {
                if (string.IsNullOrWhiteSpace(pendingNames[row]))
                {
                    focusRow = row;
                    break;
                }
            }

            for (int row = 0; row < SpaceRows; row++)
            {
                SetTarget(PrototypeScreen.SpaceCount, $"spaceRow{row + 1}", row < shownRows);
                if (!TryElement(PrototypeScreen.SpaceCount, $"spaceName{row + 1}", out MultiRoomPrototypeElementReference field))
                    continue;
                string name = pendingNames[row] ?? string.Empty;
                if (field.Input != null && field.Input.text != name)
                {
                    suppressInputCallbacks = true;
                    field.Input.text = name;
                    suppressInputCallbacks = false;
                }
                if (field.Target != null && field.Target.TryGetComponent(out MultiRoomV2TextField behaviour))
                    behaviour.SetSuggested(row == focusRow);
                else if (field.Image != null)
                    field.Image.color = row == focusRow ? Hex("5B4BE0") : Hex("E5E7F0");
            }
        }

        private void LoadPendingNames()
        {
            for (int row = 0; row < SpaceRows; row++)
            {
                pendingNames[row] = row < state.Areas.Count &&
                    !MultiRoomPrototypeState.IsDefaultSpaceName(state.Areas[row].Name, row + 1)
                    ? state.Areas[row].Name
                    : string.Empty;
            }
        }

        private void OnPendingNameChanged(int row, string value)
        {
            if (suppressInputCallbacks || row < 0 || row >= SpaceRows)
                return;
            pendingNames[row] = value ?? string.Empty;
            BindSpaceCount();
            BindFooter();
        }

        private bool AllPendingNamesFilled()
        {
            int shownRows = Math.Min(pendingSpaceCount, SpaceRows);
            for (int row = 0; row < shownRows; row++)
            {
                if (string.IsNullOrWhiteSpace(pendingNames[row]))
                    return false;
            }
            return true;
        }

        private void BindRegistration()
        {
            PrototypeArea area = state.CurrentArea;
            if (area == null)
                return;
            bool production = RuntimeMode == MultiRoomRuntimeMode.Production;
            bool registered = area.IsRegistered;
            const PrototypeScreen screen = PrototypeScreen.Registration;
            SetText(screen, "title", $"Register space {state.RegistrationIndex + 1} of {state.Areas.Count}");
            SetText(screen, "body", registered ? "Tag saved. Check the details, then continue." : "Name this space, then tap its tag.");
            SetText(screen, "registrationInstruction", $"Tap the back of your phone to the {area.Name} tag");
            SetText(screen, "detail", production
                ? "Production registration unavailable"
                : registered ? "Space registered" : "Ready to register");
            SetTarget(screen, "detail", false);
            SetTarget(screen, "registrationReady", !registered);
            SetTarget(screen, "registrationDone", registered);
            SetText(screen, "registrationIdentifier", "Tag \u2022\u2022\u2022\u2022 " + TagSuffix(area));
            SetTarget(screen, "tagTip", !registered);
            BindDisclosure(screen, "tagTip");
            SetTarget(screen, "tagWarning", registered);
            SetText(screen, "tagWarning", $"Keep this tag at {area.Name}'s doorway. Don't swap it with another space's tag.");
            if (TryElement(screen, "spaceInput", out MultiRoomPrototypeElementReference input) && input.Input != null &&
                input.Input.text != area.Name && !input.Input.isFocused)
            {
                suppressInputCallbacks = true;
                input.Input.text = area.Name;
                suppressInputCallbacks = false;
            }
        }

        private string TagSuffix(PrototypeArea area)
        {
            if (area == null || !area.IsRegistered)
                return "----";
            string source = coordinator.UsesProductionNfc
                ? coordinator.Nfc?.Registry.FingerprintFor(area.Id)
                : area.TagId;
            string clean = new string((source ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            return clean.Length == 0 ? "----" : clean.Substring(Math.Max(0, clean.Length - 4));
        }

        private void ToggleDisclosure(string id)
        {
            if (!openDisclosures.Remove(id))
                openDisclosures.Add(id);
            BindCurrentScreen();
        }

        private void BindDisclosure(PrototypeScreen screen, string id)
        {
            bool open = openDisclosures.Contains(id);
            SetTarget(screen, id + "Body", open);
            if (TryElement(screen, id, out MultiRoomPrototypeElementReference element) && element.SelectedIndicator != null)
                element.SelectedIndicator.transform.localRotation = Quaternion.Euler(0f, 0f, open ? 180f : 0f);
        }

        private void BindAreaReview()
        {
            const PrototypeScreen screen = PrototypeScreen.AreaReview;
            int count = state.Areas.Count;
            SetText(screen, "title", $"{count} {(count == 1 ? "space" : "spaces")} mapped");
            SetText(screen, "detail", string.Join("\n", state.Areas.Select((area, index) =>
                $"{index + 1}.  {area.Name}\n     {area.TagId}")));
            for (int row = 0; row < SpaceRows; row++)
            {
                bool shown = row < count;
                SetTarget(screen, $"reviewRow{row + 1}", shown);
                if (!shown || !TryElement(screen, $"reviewRow{row + 1}", out MultiRoomPrototypeElementReference element))
                    continue;
                PrototypeArea area = state.Areas[row];
                if (element.Text != null)
                    element.Text.text = area.Name;
                if (element.SelectedIndicator != null)
                    element.SelectedIndicator.SetActive(row > 0);
                if (element.Image != null)
                    element.Image.color = area.IsRegistered ? Hex("1F9D63") : Hex("D5D8E2");
                SetText(screen, $"reviewTag{row + 1}", area.IsRegistered
                    ? "Tag \u2022\u2022\u2022\u2022 " + TagSuffix(area)
                    : "No tag yet");
            }
            if (TryElement(screen, "addArea", out MultiRoomPrototypeElementReference addArea) && addArea.Button != null)
                addArea.Button.interactable = count < Math.Min(maxSpaceCount, SpaceRows);
        }

        // Redesign v2: one row per space. The open row shows a chip for every other space; links are two-way.
        private void BindConnections()
        {
            BindLinkList(PrototypeScreen.Connections, "link", ref openLinkRow);
        }

        private void BindLinkList(PrototypeScreen screen, string prefix, ref int openRow)
        {
            int count = state.Areas.Count;
            if (openRow >= count)
                openRow = count - 1;

            for (int row = 0; row < SpaceRows; row++)
            {
                bool shown = row < count;
                SetTarget(screen, $"{prefix}Row{row + 1}", shown);
                if (!shown || !TryElement(screen, $"{prefix}Row{row + 1}", out MultiRoomPrototypeElementReference element))
                    continue;
                PrototypeArea area = state.Areas[row];
                bool open = row == openRow;
                if (element.Text != null)
                    element.Text.text = area.Name;
                if (element.Image != null)
                    element.Image.color = open ? Hex("5B4BE0") : Hex("E5E7F0");
                if (element.SelectedIndicator != null)
                    element.SelectedIndicator.transform.localRotation = Quaternion.Euler(0f, 0f, open ? 180f : 0f);

                List<string> linked = state.Areas
                    .Where(other => other.Id != area.Id && state.AreLinked(area.Id, other.Id))
                    .Select(other => other.Name)
                    .ToList();
                if (TryElement(screen, $"{prefix}Summary{row + 1}", out MultiRoomPrototypeElementReference summary) &&
                    summary.Text != null)
                {
                    summary.Text.text = linked.Count == 0 ? "Not connected yet" : string.Join(", ", linked);
                    summary.Text.color = linked.Count == 0 ? Hex("9AA0B2") : Hex("646A7E");
                }
            }

            BindLinkChips(screen, prefix, openRow);
        }

        private void BindLinkChips(PrototypeScreen screen, string prefix, int openRow)
        {
            if (!TryElement(screen, prefix + "Chips", out MultiRoomPrototypeElementReference panel) || panel.Target == null)
                return;
            if (openRow < 0 || openRow >= state.Areas.Count ||
                !TryElement(screen, $"{prefix}Row{openRow + 1}", out MultiRoomPrototypeElementReference openElement) ||
                openElement.Target == null)
            {
                panel.Target.SetActive(false);
                return;
            }

            if (panel.Target.transform.parent != openElement.Target.transform)
                panel.Target.transform.SetParent(openElement.Target.transform, false);
            panel.Target.transform.SetAsLastSibling();
            panel.Target.SetActive(true);

            PrototypeArea from = state.Areas[openRow];
            for (int index = 0; index < SpaceRows; index++)
            {
                bool shown = index < state.Areas.Count && index != openRow;
                SetTarget(screen, $"{prefix}Chip{index + 1}", shown);
                if (!shown || !TryElement(screen, $"{prefix}Chip{index + 1}", out MultiRoomPrototypeElementReference chip))
                    continue;
                bool linked = state.AreLinked(from.Id, state.Areas[index].Id);
                if (chip.Text != null)
                {
                    chip.Text.text = state.Areas[index].Name;
                    chip.Text.color = linked ? Hex("2F2785") : Hex("17192B");
                    chip.Text.fontStyle = linked ? FontStyles.Bold : FontStyles.Normal;
                }
                if (chip.Image != null)
                    chip.Image.color = linked ? Hex("5B4BE0") : Hex("E5E7F0");
                if (chip.FillImage != null)
                    chip.FillImage.color = linked ? Hex("F0EDFF") : Color.white;
                if (chip.SelectedIndicator != null)
                    chip.SelectedIndicator.SetActive(linked);
            }
        }

        private void ToggleLinkRow(int row)
        {
            openLinkRow = openLinkRow == row ? -1 : row;
            BindCurrentScreen();
        }

        private void ToggleLink(int index)
        {
            ToggleLinkFrom(openLinkRow, index);
        }

        private void ToggleFixRow(int row)
        {
            openFixRow = openFixRow == row ? -1 : row;
            BindCurrentScreen();
        }

        private void ToggleFixLink(int index)
        {
            ToggleLinkFrom(openFixRow, index);
        }

        private void ToggleLinkFrom(int openRow, int index)
        {
            if (openRow < 0 || openRow >= state.Areas.Count || index < 0 || index >= state.Areas.Count || index == openRow)
                return;
            string fromId = state.Areas[openRow].Id;
            string toId = state.Areas[index].Id;
            state.SetLinked(fromId, toId, !state.AreLinked(fromId, toId));
            BindCurrentScreen();
        }

        // Every space must connect to at least one other before setup continues (a one-space home is exempt).
        private bool EverySpaceConnected()
        {
            return state.Areas.Count < 2 || state.Areas.All(space =>
                state.Areas.Any(other => other != space && state.AreLinked(space.Id, other.Id)));
        }

        private void ContinueFromConnections()
        {
            if (!EverySpaceConnected())
                return;
            state.RegistrationIndex = 0;
            Navigate(PrototypeScreen.Registration);
        }

        private void BindRoiSelection()
        {
            const PrototypeScreen screen = PrototypeScreen.RoiSelection;
            SetText(screen, "body", roiListTab
                ? "Choose the spaces you intentionally want to test."
                : "Check your map, then tap the spaces you intentionally want to test.");
            foreach ((string id, bool selected) in new[] { ("mapTab", !roiListTab), ("listTab", roiListTab) })
            {
                if (!TryElement(screen, id, out MultiRoomPrototypeElementReference tab))
                    continue;
                if (tab.Image != null)
                    tab.Image.color = selected ? Color.white : new Color(1f, 1f, 1f, 0f);
                if (tab.Text != null)
                {
                    tab.Text.color = selected ? Hex("17192B") : Hex("454B5E");
                    tab.Text.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
                }
            }
            SetTarget(screen, "roiMapPanel", !roiListTab);
            SetTarget(screen, "roiListPanel", roiListTab);

            BindSpaceMap(screen, "roi", area => IsTargetSelected(area) ? MapNodeStyle.Selected : MapNodeStyle.Plain);

            if (TryElement(screen, "wholeHome", out MultiRoomPrototypeElementReference all))
                SetSwitch(all, state.WholeHome);
            for (int row = 0; row < SpaceRows; row++)
            {
                bool shown = row < state.Areas.Count;
                SetTarget(screen, $"roiRow{row + 1}", shown);
                SetTarget(screen, $"roiDivider{row + 1}", shown && row > 0);
                if (!shown || !TryElement(screen, $"roiRow{row + 1}", out MultiRoomPrototypeElementReference element))
                    continue;
                PrototypeArea area = state.Areas[row];
                bool selected = IsTargetSelected(area);
                if (element.Text != null)
                {
                    element.Text.text = area.Name;
                    element.Text.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
                }
                SetSwitch(element, selected);
            }
            SetText(screen, "detail", $"{state.TargetCount} target spaces selected.");
        }

        private bool IsTargetSelected(PrototypeArea area)
        {
            return area != null && !area.IsTransit && (state.WholeHome || area.IsRoi);
        }

        private static void SetSwitch(MultiRoomPrototypeElementReference element, bool on)
        {
            if (element.Image != null)
                element.Image.color = on ? Hex("5B4BE0") : Hex("D5D8E2");
            if (element.SelectedIndicator != null && element.SelectedIndicator.transform is RectTransform knob)
            {
                knob.anchorMin = knob.anchorMax = new Vector2(on ? 1f : 0f, 0.5f);
                knob.pivot = new Vector2(on ? 1f : 0f, 0.5f);
                knob.anchoredPosition = new Vector2(on ? -5.5f : 5.5f, 0f);
            }
        }

        private enum MapNodeStyle { Plain, Selected, Checking, Waiting }

        private void BindSpaceMap(PrototypeScreen screen, string prefix, Func<PrototypeArea, MapNodeStyle> styleFor)
        {
            if (!TryElement(screen, prefix + "Map", out MultiRoomPrototypeElementReference mapElement) || mapElement.Target == null ||
                !mapElement.Target.TryGetComponent(out MultiRoomV2SpaceMap map))
                return;
            var index = new Dictionary<string, int>();
            for (int i = 0; i < state.Areas.Count; i++)
                index[state.Areas[i].Id] = i;
            var links = state.Connections
                .Where(connection => connection.IsConnected && index.ContainsKey(connection.FromId) && index.ContainsKey(connection.ToId))
                .Select(connection => (index[connection.FromId], index[connection.ToId]))
                .ToList();
            map.SetGraph(Math.Min(state.Areas.Count, SpaceRows), links);

            for (int i = 0; i < state.Areas.Count && i < SpaceRows; i++)
            {
                if (!TryElement(screen, $"{prefix}Node{i + 1}", out MultiRoomPrototypeElementReference node))
                    continue;
                MapNodeStyle style = styleFor(state.Areas[i]);
                Color border, fill, text, number;
                switch (style)
                {
                    case MapNodeStyle.Selected:
                    case MapNodeStyle.Checking:
                        border = fill = Hex("5B4BE0"); text = Color.white; number = Hex("E0DCFF");
                        break;
                    case MapNodeStyle.Waiting:
                        border = Hex("7FD1AE"); fill = Hex("E7F6EF"); text = Hex("17794B"); number = Hex("2E9E6A");
                        break;
                    default:
                        border = Hex("D5D8E2"); fill = Color.white; text = Hex("17192B"); number = Hex("646A7E");
                        break;
                }
                if (node.Image != null)
                    node.Image.color = border;
                if (node.FillImage != null)
                    node.FillImage.color = fill;
                if (node.Text != null)
                {
                    node.Text.text = state.Areas[i].Name;
                    node.Text.color = text;
                }
                bool check = style == MapNodeStyle.Selected;
                if (node.SelectedIndicator != null)
                    node.SelectedIndicator.SetActive(check);
                if (node.SelectedCaption != null)
                {
                    node.SelectedCaption.gameObject.SetActive(!check);
                    node.SelectedCaption.text = (i + 1).ToString();
                    node.SelectedCaption.color = number;
                }
            }
        }

        private void SetRoiTab(bool list)
        {
            roiListTab = list;
            BindCurrentScreen();
        }

        private void ToggleRoiAt(int index)
        {
            if (index < 0 || index >= state.Areas.Count)
                return;
            PrototypeArea area = state.Areas[index];
            if (area.IsTransit)
                return;
            if (state.WholeHome)
            {
                // Leaving "All spaces": keep every other space picked and drop this one.
                state.WholeHome = false;
                foreach (PrototypeArea other in state.Areas)
                    other.IsRoi = !other.IsTransit;
            }
            area.IsRoi = !area.IsRoi;
            BindCurrentScreen();
        }

        private void OpenFixSheet()
        {
            fixSnapshot = state.Connections.Select(connection => connection.DoorOrOpenBoundary).ToArray();
            fixSheetOpen = true;
            openFixRow = 0;
            BindCurrentScreen();
        }

        private void DiscardFixSheet()
        {
            if (fixSnapshot != null && fixSnapshot.Length == state.Connections.Count)
            {
                for (int i = 0; i < fixSnapshot.Length; i++)
                    state.Connections[i].DoorOrOpenBoundary = fixSnapshot[i];
            }
            fixSnapshot = null;
            fixSheetOpen = false;
            BindCurrentScreen();
        }

        private void CloseFixSheet()
        {
            fixSnapshot = null;
            fixSheetOpen = false;
            BindCurrentScreen();
        }

        // The fix sheet edits connections only. It never changes the number of spaces, tags or picks.
        private void BindFixSheet()
        {
            if (!TryElement(PrototypeScreen.RoiSelection, "fixSheet", out MultiRoomPrototypeElementReference sheet) || sheet.Target == null)
                return;
            bool open = fixSheetOpen && state.Screen == PrototypeScreen.RoiSelection;
            if (open)
            {
                Transform host = modalLayer.transform.parent;
                if (sheet.Target.transform.parent != host)
                    sheet.Target.transform.SetParent(host, false);
                sheet.Target.transform.SetAsLastSibling();
                BindLinkList(PrototypeScreen.RoiSelection, "fix", ref openFixRow);
                // Same rule as the connections screen: no space may be left without a connection.
                if (TryElement(PrototypeScreen.RoiSelection, "fixUpdate", out MultiRoomPrototypeElementReference update) && update.Button != null)
                    update.Button.interactable = EverySpaceConnected();
            }
            sheet.Target.SetActive(open);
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
                        UnityEngine.Object.Destroy(row.gameObject);
                    }
                    else
                        UnityEngine.Object.DestroyImmediate(row.gameObject);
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
                MultiRoomPrototypeSpaceRowView row = UnityEngine.Object.Instantiate(dynamicSpaceRowPrefab, list.Target.transform);
                row.name = "SpaceRow_" + stableId;
                row.gameObject.SetActive(true);
                row.Bind(
                    stableId,
                    area.Name,
                    area.IsTransit ? "Pass-through space" : "Regular / target-capable space",
                    area.IsTransit ? "Safe / Transit" : selected ? "ROI selected" : "Safe Zone",
                    selected,
                    !area.IsTransit && !state.WholeHome,
                    null);
                SetButtonAction(row.ToggleButton, () => ToggleRoi(stableId), MultiRoomUiCommand.Setup);
                dynamicRoiRows.Add(row);
            }
        }

        private void BindGroups()
        {
            const PrototypeScreen screen = PrototypeScreen.Groups;
            int rounds = state.RoundCount;
            roundPreview = Mathf.Clamp(roundPreview, 0, Math.Max(0, rounds - 1));
            string Names(int round) => string.Join(", ", state.Areas.Where(area => area.Group == round).Select(area => area.Name));
            int Actions(int round) => state.Areas.Count(area => area.Group == round) * MultiRoomPrototypeState.RepetitionsPerArea;

            SetText(screen, "title", $"{rounds} {(rounds == 1 ? "round" : "rounds")} created");
            int shownRound = roundPreview + 1;
            SetText(screen, "roundTitle", $"Round {shownRound} of {Math.Max(1, rounds)}");
            SetText(screen, "roundDetail", $"Checking {Names(shownRound)} \u00B7 {Actions(shownRound)} actions");
            SetRoundArrow(screen, "prevRound", roundPreview > 0);
            SetRoundArrow(screen, "nextRound", roundPreview < rounds - 1);
            BindSpaceMap(screen, "round", area => area.Group == shownRound ? MapNodeStyle.Checking : MapNodeStyle.Waiting);

            for (int row = 0; row < SpaceRows; row++)
            {
                bool shown = row < rounds;
                SetTarget(screen, $"roundRow{row + 1}", shown);
                if (!shown || !TryElement(screen, $"roundRow{row + 1}", out MultiRoomPrototypeElementReference element))
                    continue;
                if (element.Text != null)
                    element.Text.text = $"<b>Round {row + 1}</b> \u00B7 {Names(row + 1)}";
                if (element.SelectedIndicator != null)
                    element.SelectedIndicator.SetActive(row > 0);
                SetText(screen, $"roundActions{row + 1}", $"{Actions(row + 1)} actions");
            }

            SetText(screen, "detail",
                $"{MultiRoomAnalyzedStudyBuildProfile.ValidActionsPerRoi} actions per space in each timing phase\n" +
                $"Timing phases: {TimingPhasesText()} seconds\n" +
                string.Join(" \u00B7 ", Enumerable.Range(1, rounds).Select(round => $"Round {round}: {Names(round)}")));
            BindDisclosure(screen, "groupDetails");
        }

        private void SetRoundArrow(PrototypeScreen screen, string id, bool enabled)
        {
            if (!TryElement(screen, id, out MultiRoomPrototypeElementReference arrow))
                return;
            if (arrow.Button != null)
                arrow.Button.interactable = enabled;
            if (arrow.FillImage != null)
                arrow.FillImage.color = enabled ? Color.white : Hex("F1F2F7");
            if (arrow.SelectedIndicator != null && arrow.SelectedIndicator.TryGetComponent(out Image glyph))
                glyph.color = enabled ? Hex("17192B") : Hex("B4B8C6");
        }

        private void ChangeRoundPreview(int delta)
        {
            roundPreview = Mathf.Clamp(roundPreview + delta, 0, Math.Max(0, state.RoundCount - 1));
            BindCurrentScreen();
        }

        private static string TimingPhasesText()
        {
            var phases = new List<int>();
            for (int seconds = MultiRoomAdaptiveStudyScheduler.DefaultIntervalSeconds;
                 seconds < MultiRoomAdaptiveStudyScheduler.MaximumIntervalSeconds;
                 seconds *= 2)
                phases.Add(seconds);
            return string.Join(" / ", phases);
        }

        private static string CooldownText()
        {
            int seconds = MultiRoomAnalyzedStudyBuildProfile.CooldownSeconds;
            if (seconds % 60 != 0)
                return $"{seconds} seconds";
            int minutes = seconds / 60;
            return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        }

        private static string ReadyBodyText()
        {
            return $"The app tells you where to go and when. It starts with {CooldownText()} of waiting.";
        }

        private void BindReadiness()
        {
            const PrototypeScreen screen = PrototypeScreen.Readiness;
            // Three layouts share this screen: ready (also while capture starts, screen 12), the live waiting
            // view (screens 13, 16, 17), and a status card for recovering, failed or interrupted sessions.
            CapturePhase phase = coordinator.CaptureSession?.Phase ?? CapturePhase.Idle;
            bool live = IsLiveWaiting;
            bool waiting = !live && (coordinator.ShowingInterruptedExperiment ||
                           (coordinator.CaptureSession != null && phase != CapturePhase.Idle && phase != CapturePhase.Failed &&
                            !IsCaptureStarting(phase)));
            SetTarget(screen, "readyIcon", !waiting && !live);
            SetTarget(screen, "readySummary", !waiting && !live);
            SetTarget(screen, "liveDetail", waiting);
            SetTarget(screen, "waitingView", live);
            SetTarget(screen, "waitEyebrow", false);
            SetTarget(screen, "statusDetails", false);
            SetTarget(screen, "body", !live);
            if (TryElement(screen, "body", out MultiRoomPrototypeElementReference bodyElement) && bodyElement.Text != null)
                bodyElement.Text.alignment = waiting ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Top;
            if (TryElement(screen, "title", out MultiRoomPrototypeElementReference titleElement) && titleElement.Text != null)
                titleElement.Text.alignment = waiting ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Top;

            SetText(screen, "title", "Ready to start");
            SetText(screen, "body", ReadyBodyText());
            SetText(screen, "readyMapped", state.Areas.Count.ToString());
            SetText(screen, "readyTargets", state.TargetCount == 0 ? "None" : string.Join(", ", state.TargetAreas.Select(area => area.Name)));
            SetText(screen, "readyRounds", state.RoundCount.ToString());
            SetText(screen, "readyDetailsBody",
                $"Timing phases: {TimingPhasesText()} seconds\n" +
                $"Cooldown at the start and between phases: {MultiRoomAnalyzedStudyBuildProfile.CooldownSeconds} seconds\n" +
                $"{MultiRoomAnalyzedStudyBuildProfile.ValidActionsPerRoi} actions per unresolved space in each phase\n" +
                "Capture starts before the first cooldown and analysis runs in the background\n" +
                "Where you wait is instructed, not measured\n" +
                "You don't need to run the sniffer");
            BindDisclosure(screen, "readyDetails");

            string runtimeLine = RuntimeMode == MultiRoomRuntimeMode.Mock
                ? "OK  RPi and sniffer connected | mock"
                : "WAIT  Session, capture, and action services are not production-wired";
            SetText(screen, "detail",
                $"OK  {actionMethodService.MethodLabel} action method\n" +
                $"OK  {state.Areas.Count} spaces mapped: {string.Join(", ", state.Areas.Select(area => area.Name))}\n" +
                $"OK  {state.TargetCount} ROIs | {state.RoundCount} rounds\n" +
                runtimeLine);
            if (RuntimeMode == MultiRoomRuntimeMode.Production && !coordinator.IsNfcAnalyzedStudy)
            {
                SetText(screen, "body",
                    "Session, capture, and action-method integration is intentionally unavailable in this build.");
            }
        }

        private void BindLiveActionScreen(PrototypeScreen screen)
        {
            if (state.ActiveArea == null)
                return;
            if (screen == PrototypeScreen.ActionReady || screen == PrototypeScreen.ActionActive)
                BindActionScreen(screen);
            else
                SetText(screen, "area", state.ActiveArea.Name);
            if (screen == PrototypeScreen.Baseline)
                BindBaselineWait();

            SetText(screen, "instruction", screen == PrototypeScreen.ActionActive
                ? actionMethodService.FinishActionInstruction(state.ActiveArea.Name)
                : actionMethodService.StartActionInstruction(state.ActiveArea.Name));
            SetText(screen, "tag", string.IsNullOrEmpty(state.ActiveArea.TagId) ? "Expected tag not registered" : $"Expected: {state.ActiveArea.TagId}");
            if (screen == PrototypeScreen.ActionActive && RuntimeMode == MultiRoomRuntimeMode.Production)
            {
                SetText(screen, "actionStatus",
                    "Action capture is not production-wired in this integration build.");
            }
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
                $"Changing from {state.Areas.Count} to {pendingSpaceCount} spaces resets tag registrations, connections, " +
                "ROI choices, groups, and session progress. The names you typed are kept.";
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
            BindCompleteView(sessionStoppedEarly ? StatusKind.Stopped : StatusKind.Success,
                sessionStoppedEarly ? "Study stopped" : "Study complete",
                sessionStoppedEarly ? "Your data was saved.\nA stopped study is not a complete study." : "Thank you. Everything was saved.",
                state.TargetCount, state.CompletedActionCount, state.RoundCount, false, false, "Study details");
            SetText(PrototypeScreen.Complete, "detail",
                RuntimeMode == MultiRoomRuntimeMode.Production
                    ? "Production session operations are not wired in this integration build. No session, capture, or action was started."
                    : sessionStoppedEarly
                    ? $"Stopped after {state.CompletedActionCount} of {state.TotalActionCount} mock actions. No hardware was active and no participant data was stored."
                    : $"{state.RoundCount} rounds | {state.CompletedActionCount} target-space actions\n" +
                      $"Spaces: {string.Join(", ", state.Areas.Select(area => area.Name))}\n" +
                      "Mock capture saved | no participant or network data was stored.");
            if (RuntimeMode == MultiRoomRuntimeMode.Production)
            {
                SetText(PrototypeScreen.Complete, "body",
                    "No production session, capture, or action operation was run.");
            }
        }

        private void BindFooter()
        {
            footer.gameObject.SetActive(state.Screen != PrototypeScreen.WrongTag);
            footer.SecondaryButton.gameObject.SetActive(false);
            footer.PrimaryButton.gameObject.SetActive(true);
            SetPrimaryBusy(false);

            switch (state.Screen)
            {
                case PrototypeScreen.Welcome:
                    Primary("Begin setup  >", () => Navigate(PrototypeScreen.Method));
                    break;
                case PrototypeScreen.Method:
                    Primary("Continue", ContinueFromMethod);
                    break;
                case PrototypeScreen.Connection:
                    Primary("Continue", ContinueFromConnection, coordinator.CanContinueFromConnection);
                    break;
                case PrototypeScreen.MapGuide:
                    Primary("List my spaces", ContinueFromMapGuide);
                    break;
                case PrototypeScreen.SpaceCount:
                    Primary("Continue", ContinueFromSpaceCount, pendingSpaceCountValid && AllPendingNamesFilled());
                    break;
                case PrototypeScreen.Registration:
                    if (RuntimeMode == MultiRoomRuntimeMode.Production)
                    {
                        Secondary("Registration not wired", () => { }, false);
                        Primary("Save & next", SaveAreaAndContinue, false);
                    }
                    else
                    {
                        if (state.CurrentArea.IsRegistered)
                        {
                            Secondary("Register again", RegisterCurrentArea);
                            Primary("Save & next", SaveAreaAndContinue);
                        }
                        else
                        {
                            Primary("Register tag", RegisterCurrentArea);
                        }
                    }
                    break;
                case PrototypeScreen.AreaReview:
                    Primary("Continue", () => Navigate(PrototypeScreen.RoiSelection));
                    break;
                case PrototypeScreen.Connections:
                    Primary("Done", ContinueFromConnections, EverySpaceConnected());
                    break;
                case PrototypeScreen.RoiSelection:
                    Primary($"Continue with {state.TargetCount} {(state.TargetCount == 1 ? "space" : "spaces")}",
                        BuildDetectionGroups, state.TargetCount > 0);
                    break;
                case PrototypeScreen.Groups:
                    Primary("Continue", () => Navigate(PrototypeScreen.Readiness));
                    break;
                case PrototypeScreen.Readiness:
                    Primary(RuntimeMode == MultiRoomRuntimeMode.Mock ? "Start Detection" : "Detection not wired",
                        StartPreviewSession,
                        RuntimeMode == MultiRoomRuntimeMode.Mock);
                    break;
                case PrototypeScreen.Baseline:
                    if (mockRetryRequired)
                        Primary("Retry action", RetryMockAction);
                    else
                        Primary(RuntimeMode == MultiRoomRuntimeMode.Mock ? "Skip the wait (mock)" : "Continue to prompt", () => Navigate(PrototypeScreen.ActionReady));
                    break;
                case PrototypeScreen.ActionReady:
                    if (state.Method != PrototypeActionMethod.ArButton)
                        Secondary("Simulate wrong tag", ShowWrongTag, state.CanSimulateWrongTag);
                    Primary(StartActionLabel(), StartPreviewAction);
                    break;
                case PrototypeScreen.ActionActive:
                    Primary(FinishActionLabel(), FinishPreviewAction);
                    break;
                case PrototypeScreen.Ambiguity:
                    Secondary(RuntimeMode == MultiRoomRuntimeMode.Mock ? "Complete mock session" : "Complete session preview", StopSessionNormally);
                    Primary(state.TransitCheckStarted ? "Finish transit-only check" : "Start transit-only check", AdvanceTransitCheck);
                    break;
                case PrototypeScreen.Complete:
                    // Redesign v2 (screen 18): the end screen has no button. Data is pulled to the lab machine afterwards.
                    footer.PrimaryButton.gameObject.SetActive(false);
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

        private void SetButtonAction(Button button, UnityAction action, MultiRoomUiCommand? explicitCommand = null)
        {
            if (button == null) return;
            actions[button.GetInstanceID()] = action;
            string method = action?.Method.Name ?? "";
            MultiRoomUiCommand command = explicitCommand ?? (method == nameof(RunConnectionTest) ? MultiRoomUiCommand.RunConnectionTest :
                method == nameof(RegisterCurrentArea) ? MultiRoomUiCommand.BeginNfcRegistration :
                method == nameof(GoBack) ? MultiRoomUiCommand.GoBack :
                method == nameof(SaveAreaAndContinue) ? MultiRoomUiCommand.SaveRegisteredSpace :
                method == nameof(ReportMistake) ? MultiRoomUiCommand.ReportMistake :
                method.StartsWith("Cancel", StringComparison.Ordinal) ? MultiRoomUiCommand.Cancel :
                method == "RetryNfcTag" ? MultiRoomUiCommand.RetryNfcTag :
                method.StartsWith("Stop", StringComparison.Ordinal) ? MultiRoomUiCommand.Stop : MultiRoomUiCommand.Continue);
            presenter.PresentCommand(button, new MultiRoomUiIntent(command, button.GetInstanceID()));
        }

        private void SelectMethod(PrototypeActionMethod method)
        {
            coordinator.SelectMethod(method);
            actionMethodService = coordinator.ActionMethodService;
            BindCurrentScreen();
        }

        private void ContinueFromMethod()
        {
            Navigate(PrototypeScreen.Connection);
        }

        private void RunConnectionTest()
        {
            coordinator.RunConnectionTest();
        }

        private void HandlePreflightChanged(MultiRoomPreflightResult result)
        {
            if (RuntimeMode == MultiRoomRuntimeMode.Mock &&
                result != null && result.State == MultiRoomPreflightState.Ready)
                notice = "Mock connection test completed.";
            if (state != null && state.Screen == PrototypeScreen.Connection)
                BindCurrentScreen();
        }

        private void ContinueFromConnection()
        {
            if (!state.ConnectionChecked)
                return;

            // Redesign v2: the map guide comes between the connection test and the space count.
            Navigate(PrototypeScreen.MapGuide);
        }

        private void ContinueFromMapGuide()
        {
            pendingSpaceCount = state.Areas.Count;
            pendingSpaceCountValid = true;
            LoadPendingNames();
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
            if (!pendingSpaceCountValid || !AllPendingNamesFilled())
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
            state.ApplySpaceNames(pendingNames);
            state.RegistrationIndex = 0;
            countResetModalVisible = false;
            openLinkRow = 0;
            // Redesign v2: connections come before tag registration.
            Navigate(PrototypeScreen.Connections);
        }

        private void ConfirmSpaceCountReset()
        {
            state.ConfigureSpaces(pendingSpaceCount);
            state.ApplySpaceNames(pendingNames);
            coordinator.SyncNfcRegistry(true);
            countResetModalVisible = false;
            openLinkRow = 0;
            Navigate(PrototypeScreen.Connections);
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

        // This method is only a command descriptor; the presenter forwards directly to its sink.
        private void RegisterCurrentArea() { coordinator.BeginNfcRegistration(); }

        private void OnSpaceNameChanged(string value)
        {
            if (suppressInputCallbacks || state.CurrentArea == null || string.IsNullOrWhiteSpace(value))
                return;
            state.CurrentArea.Name = value.Trim();
        }

        private void SaveAreaAndContinue()
        {
            if (coordinator.UsesProductionNfc)
            {
                if (!coordinator.CanSaveNfc) return;
                coordinator.CancelNfcOperation();
            }
            if (!state.CurrentArea.IsRegistered)
                return;
            // Redesign v2: the pass-through role is gone; every space can be a target.
            state.CurrentArea.IsTransit = false;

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

        private void ToggleWholeHome()
        {
            state.WholeHome = !state.WholeHome;
            if (!state.WholeHome)
                foreach (PrototypeArea area in state.Areas)
                    area.IsRoi = false;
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

        private void StartPreviewSession()
        {
            if (!coordinator.TryStartPreviewSession(out string error))
            {
                notice = error;
                BindCurrentScreen();
                return;
            }
            sessionStoppedEarly = false; mockRetryRequired = false;
            BindCurrentScreen();
        }

        private void StartPreviewAction()
        {
            if (!coordinator.TryStartPreviewAction(out string error))
            {
                notice = error;
                BindCurrentScreen();
                return;
            }
            BindCurrentScreen();
        }

        private void FinishPreviewAction()
        {
            if (!coordinator.TryFinishPreviewAction(out string error))
            {
                notice = error;
                BindCurrentScreen();
                return;
            }
            // Redesign v2: the mock no longer shows the old transit-only check after each action.
            if (RuntimeMode == MultiRoomRuntimeMode.Mock && state.Screen == PrototypeScreen.Ambiguity)
                state.CompleteCurrentAction();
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
            coordinator.ReportPreviewMistake();
            // Study build: the coordinator returns to the waiting screen in its retry state (17c), which
            // shows "Mistake reported..." and the Retry action button, so no extra notice is needed.
            // Mock: mirror 17c on the mock waiting screen. Capture validation: back to the tap card.
            mistakeJustReported = coordinator.IsNfcCaptureValidation;
            notice = coordinator.IsNfcCaptureValidation ? "Mistake recorded. Scan the target tag to restart this action." : string.Empty;
            if (RuntimeMode == MultiRoomRuntimeMode.Mock)
            {
                mockRetryRequired = true;
                Navigate(PrototypeScreen.Baseline);
                return;
            }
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
            sessionStoppedEarly = false; mockRetryRequired = false;
            coordinator.StopPreviewSession();
            BindCurrentScreen();
        }

        private void StopSessionEarly()
        {
            sessionStoppedEarly = true; mockRetryRequired = false;
            coordinator.StopPreviewSession();
            BindCurrentScreen();
        }

        private void RestartPrototype()
        {
            coordinator.ResetStudyState();
            pendingSpaceCount = state.Areas.Count;
            pendingSpaceCountValid = true;
            countResetModalVisible = false;
            actionMethodService = coordinator.ActionMethodService;
            sessionStoppedEarly = false; mockRetryRequired = false;
            notice = string.Empty;
            BindCurrentScreen();
        }

        private void Navigate(PrototypeScreen screen)
        {
            if (!hasBoundScreen || state.Screen != screen)
            {
                resetScrollToTopRequested = true;
                fixSheetOpen = false;
                if (screen == PrototypeScreen.Groups)
                    roundPreview = 0;
            }
            coordinator.NavigateTo(screen);
            BindCurrentScreen();
        }

        private void GoBack()
        {
            if (coordinator.UsesProductionNfc && state.Screen == PrototypeScreen.Registration)
                coordinator.CancelNfcOperation();
            PrototypeScreen destination = state.Screen switch
            {
                PrototypeScreen.Method => PrototypeScreen.Welcome,
                PrototypeScreen.Connection => PrototypeScreen.Method,
                PrototypeScreen.MapGuide => PrototypeScreen.Connection,
                PrototypeScreen.SpaceCount => PrototypeScreen.MapGuide,
                PrototypeScreen.Connections => PrototypeScreen.SpaceCount,
                PrototypeScreen.Registration => state.RegistrationIndex > 0
                    ? PrototypeScreen.Registration
                    : PrototypeScreen.Connections,
                PrototypeScreen.AreaReview => PrototypeScreen.Registration,
                PrototypeScreen.RoiSelection => PrototypeScreen.AreaReview,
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
                LoadPendingNames();
            }
            Navigate(destination);
        }

        private string StartActionLabel()
        {
            if (RuntimeMode == MultiRoomRuntimeMode.Production)
                return "Action method not wired";
            return state.Method switch
            {
                PrototypeActionMethod.ArButton => "Start Action",
                PrototypeActionMethod.QrCode => "Scan mock start code",
                _ => "Tap mock start tag"
            };
        }

        private string FinishActionLabel()
        {
            if (RuntimeMode == MultiRoomRuntimeMode.Production)
                return "Action method not wired";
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
                element.FillImage.color = Color.white;
            // Redesign v2: unavailable options (disabled buttons) render as grey "Coming soon" cards.
            if (!selected && element.Button != null && !element.Button.interactable)
            {
                if (element.Image != null)
                    element.Image.color = Hex("E5E7F0");
                if (element.FillImage != null)
                    element.FillImage.color = Hex("F1F2F7");
            }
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
                PrototypeScreen.MapGuide => 3,
                PrototypeScreen.SpaceCount => 3,
                PrototypeScreen.Connections => 4,
                PrototypeScreen.Registration => 5,
                PrototypeScreen.AreaReview => 5,
                PrototypeScreen.RoiSelection => 6,
                PrototypeScreen.Groups => 7,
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
