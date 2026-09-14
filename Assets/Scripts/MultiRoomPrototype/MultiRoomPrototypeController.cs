using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Serialized Version A presentation shell. It owns one forwarding listener per control,
    /// accepts one command sink, and never selects services or changes study state.</summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomPrototypeController : MonoBehaviour
    {
        [Header("Serialized shell")]
        [SerializeField] private int authoredVersion = 4;
        [SerializeField] private MultiRoomFlowControllerCore coordinator;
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
        [SerializeField] private MultiRoomSpaceGraphView spaceGraph;

        [Header("Recovery modal")]
        [SerializeField] private TMP_Text modalTitle;
        [SerializeField] private TMP_Text modalBody;
        [SerializeField] private TMP_Text modalPrimaryLabel;
        [SerializeField] private Button modalPrimaryButton;
        [SerializeField] private TMP_Text modalSecondaryLabel;
        [SerializeField] private Button modalSecondaryButton;

        internal readonly List<MultiRoomPrototypeSpaceRowView> dynamicRoiRows = new();
        private readonly Dictionary<Button, MultiRoomUiIntent> commands = new();
        private readonly Dictionary<TMP_InputField, MultiRoomUiIntent> inputs = new();
        private bool initialized;
        private string blockingCode;
        public IMultiRoomUiCommandSink CommandSink { get; private set; }
        public MultiRoomFlowControllerCore Coordinator => coordinator;
        public MultiRoomPrototypeState State => coordinator?.State;
        public string BlockingCode => blockingCode;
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
        public MultiRoomSpaceGraphView SpaceGraph => spaceGraph;
        public void ConfigureSpaceGraph(MultiRoomSpaceGraphView graph) => spaceGraph = graph;
        public IReadOnlyList<MultiRoomPrototypeSpaceRowView> DynamicRoiRows => dynamicRoiRows;
        public TMP_Text ModalTitle => modalTitle;
        public TMP_Text ModalBody => modalBody;
        public TMP_Text ModalPrimaryLabel => modalPrimaryLabel;
        public Button ModalPrimaryButton => modalPrimaryButton;
        public TMP_Text ModalSecondaryLabel => modalSecondaryLabel;
        public Button ModalSecondaryButton => modalSecondaryButton;

        private void Awake() { InitializePresentation(); }
        public void InitializePresentation()
        {
            if (initialized) return;
            initialized = true;
            Application.targetFrameRate = 60;
            Screen.orientation = ScreenOrientation.Portrait;
            foreach (Button button in GetComponentsInChildren<Button>(true)) InitializeButton(button);
            foreach (TMP_InputField input in GetComponentsInChildren<TMP_InputField>(true)) InitializeInput(input);
        }
        public void ConfigureCommandSink(IMultiRoomUiCommandSink sink)
        {
            InitializePresentation();
            if (sink == null) { Block("UI_SINK_MISSING"); return; }
            if (CommandSink != null && !ReferenceEquals(CommandSink, sink))
            {
                Block("UI_SINK_DUPLICATE");
                throw new InvalidOperationException("A presenter cannot change its command sink during the scene lifetime.");
            }
            CommandSink = sink;
        }
        private void Start()
        {
            if (coordinator == null) { Block("UI_SINK_MISSING"); return; }
            coordinator.InitializeCommandFlow();
        }
        internal void InitializeButton(Button button)
        {
            if (button == null || commands.ContainsKey(button)) return;
            if (button.onClick.GetPersistentEventCount() != 0) Block("UI_PERSISTENT_COMMAND");
            commands[button] = default;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => Forward(button));
        }
        private void InitializeInput(TMP_InputField input)
        {
            if (input == null || inputs.ContainsKey(input)) return;
            if (input.onValueChanged.GetPersistentEventCount() != 0) Block("UI_PERSISTENT_INPUT");
            inputs[input] = default;
            input.onValueChanged.RemoveAllListeners();
            input.onValueChanged.AddListener(value =>
            {
                if (!CanForward || !inputs.TryGetValue(input, out var intent)) return;
                CommandSink.Execute(new MultiRoomUiIntent(intent.Command, intent.Binding, value));
            });
        }
        private bool CanForward => blockingCode == null && CommandSink != null && CommandSink.CanAcceptCommands;
        private void Forward(Button button)
        {
            if (!CanForward || button == null || !button.isActiveAndEnabled || !button.interactable) return;
            var intent = commands[button];
            if (intent.Command == MultiRoomUiCommand.RunConnectionTest) CommandSink.RunConnectionTest();
            else if (intent.Command == MultiRoomUiCommand.BeginNfcRegistration) CommandSink.BeginNfcRegistration();
            else CommandSink.Execute(intent);
        }
        internal void PresentCommand(Button button, MultiRoomUiIntent intent)
        { InitializeButton(button); if (button != null) commands[button] = intent; }
        internal void PresentInput(TMP_InputField input, MultiRoomUiIntent intent)
        { InitializeInput(input); if (input != null) inputs[input] = intent; }
        public int ForwardingListenerCount(Button button) => button != null && commands.ContainsKey(button) ? 1 : 0;
        public void Block(string code)
        {
            blockingCode = code;
            foreach (Button button in GetComponentsInChildren<Button>(true)) button.interactable = false;
            foreach (TMP_InputField input in GetComponentsInChildren<TMP_InputField>(true)) input.interactable = false;
        }
        private void OnGUI()
        {
            if (blockingCode == null) return;
            Color previous = GUI.backgroundColor; GUI.backgroundColor = Color.red;
            GUI.Box(new Rect(8, 45, Mathf.Max(320, Screen.width - 16), 110), "Device configuration blocked\n" + blockingCode);
            GUI.backgroundColor = previous;
        }
        // Compatibility with serialized-editor rendering checks: the owner supplies presentation.
        private void BindCurrentScreen() { coordinator?.InitializeCommandFlow(); coordinator?.RefreshPresentation(); }
        private void OnDestroy() { CommandSink = null; commands.Clear(); inputs.Clear(); }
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
            int maximumSpaceCount = 20,
            MultiRoomFlowControllerCore studyCoordinator = null)
        {
            authoredVersion = 4;
            coordinator = studyCoordinator;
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

    }
}
