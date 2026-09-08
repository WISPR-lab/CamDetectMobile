using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CamDetect.MultiRoomPrototype
{
    public abstract partial class MultiRoomFlowControllerCore
    {
        private MultiRoomFlowPresentation presentation;
        private MultiRoomPrototypeController presenter;
        private bool commandFlowInitialized;
        private bool integrityPassed;
        private bool rendering;
        private string integrityCode;
        public bool CanAcceptCommands => integrityPassed && string.IsNullOrEmpty(integrityCode);
        public string IntegrityCode => integrityCode;
        public int PreflightGeneration => preflightGeneration;
        protected virtual void Start() { InitializeCommandFlow(); }

        public void InitializeCommandFlow()
        {
            if (commandFlowInitialized) return;
            commandFlowInitialized = true;
            EnsureInitialized();
            presenter = GetComponent<MultiRoomPrototypeController>();
            if (presenter == null) { BlockIntegrity("UI_PRESENTER_MISSING"); return; }
            presenter.InitializePresentation();
            presenter.ConfigureCommandSink(this);
            presentation = new MultiRoomFlowPresentation(presenter, this);
            presentation.Initialize();
            AuditRuntimeDependencies();
            ValidateProductionText();
            LogBootIdentity();
        }
        public void RefreshPresentation()
        {
            if (rendering || presentation == null) return;
            rendering = true;
            try { presentation.BindCurrentScreen(); }
            finally { rendering = false; }
            ValidateProductionText();
            if (!CanAcceptCommands && presenter != null) presenter.Block(integrityCode ?? "UI_NOT_READY");
        }
        protected void SetPresentationNotice(string message) { presentation?.SetNotice(message); ValidateProductionText(); }
        public void Execute(MultiRoomUiIntent intent)
        {
            if (!CanAcceptCommands) return;
            LogCommand(intent.Command);
            presentation.Execute(intent);
            ValidateProductionText();
        }
        public void RunConnectionTest()
        {
            if (!CanAcceptCommands) return;
            TryRunConnectionPreflight();
            LogCommand(MultiRoomUiCommand.RunConnectionTest);
            ValidateProductionText();
        }
        public virtual void BeginNfcRegistration()
        {
            if (!CanAcceptCommands || !UsesProductionNfc) return;
            ArmCurrentNfcRegistration();
            LogCommand(MultiRoomUiCommand.BeginNfcRegistration);
            RefreshPresentation();
        }
        protected void LogCommand(MultiRoomUiCommand command)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[MultiRoomCommand] scene={gameObject.scene.name} mode={RuntimeMode} command={command} sink={GetType().Name} space_id={State.CurrentArea?.Id ?? "none"} generation={(command == MultiRoomUiCommand.BeginNfcRegistration ? nfc?.Generation ?? 0 : preflightGeneration)}", this);
#endif
        }
        public void AuditRuntimeDependencies()
        {
            var behaviours = gameObject.scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)).Where(b => b != null).ToArray();
            if (behaviours.OfType<MultiRoomPrototypeController>().Count() != 1 || presenter == null || !presenter.isActiveAndEnabled)
            { BlockIntegrity("UI_PRESENTER_COUNT"); return; }
            if (behaviours.OfType<IMultiRoomUiCommandSink>().Count() != 1 || presenter.CommandSink != this || !isActiveAndEnabled)
            { BlockIntegrity("UI_SINK_COUNT"); return; }
            if (presenter.BlockingCode != null) { BlockIntegrity(presenter.BlockingCode); return; }
            if (RuntimeMode == MultiRoomRuntimeMode.Production)
            {
                bool expectedScene = gameObject.scene.name == "MultiRoomStudy";
#if UNITY_EDITOR
                expectedScene |= gameObject.scene.name == "MultiRoomStudy.ValidationCopy";
#endif
                if (!expectedScene || SceneManager.GetActiveScene() != gameObject.scene ||
                    !(this is MultiRoomStudyCoordinator) || behaviours.OfType<MultiRoomStudyCoordinator>().Count() != 1 ||
                    SelectedRuntimeMode != MultiRoomRuntimeMode.Production || IsModeLockedToMock || !UsesProductionNfc)
                { BlockIntegrity("PROD_SCENE_MODE"); return; }
                if (behaviours.OfType<MultiRoomMockFlowController>().Any()) { BlockIntegrity("PROD_MOCK_OWNER"); return; }
                if (behaviours.Count(b => b.GetType().Name == "MultiRoomProductionConnectionService") != 1 ||
                    !(connectionService is IMultiRoomProductionConnectionService) || productionConnectionService == null ||
                    productionConnectionService.GetType().Name != "MultiRoomProductionConnectionService" ||
                    !productionConnectionService.isActiveAndEnabled || !ReferenceEquals(connectionService, productionConnectionService))
                { BlockIntegrity("PROD_CONNECTION"); return; }
                if (behaviours.OfType<IMultiRoomProductionNfcProvider>().Count() != 1 ||
                    !(productionNfcService is IMultiRoomProductionNfcProvider provider) ||
                    productionNfcService.GetType().Name != "MultiRoomNfcServiceProvider" ||
                    !productionNfcService.isActiveAndEnabled || productionNfcService.gameObject.scene != gameObject.scene ||
                    nfc == null || NfcBridgeCount != 1 || !string.IsNullOrEmpty(provider.ConfigurationError))
                { BlockIntegrity("PROD_NFC"); return; }
                if (provider.InputCount != 1 || !provider.InputIsProduction || provider.InputTypeName != "AndroidNfcTagInput")
                { BlockIntegrity("PROD_NFC_INPUT"); return; }
                if (IsNfcCaptureValidation && (behaviours.OfType<IMultiRoomCaptureSessionService>().Count() != 1 ||
                    !(productionSessionService is IMultiRoomCaptureSessionService) || productionSessionService.GetType().Name != "MultiRoomProductionSessionService" ||
                    !productionSessionService.isActiveAndEnabled || !ReferenceEquals(sessionService, productionSessionService) || CaptureSession == null))
                { BlockIntegrity("PROD_CAPTURE_SESSION"); return; }
                if (!string.IsNullOrEmpty(configurationError)) { BlockIntegrity("PROD_CONFIGURATION"); return; }
            }
            else if (!(this is MultiRoomMockFlowController) || behaviours.OfType<MultiRoomStudyCoordinator>().Any())
            { BlockIntegrity("MOCK_OWNER_CONFIGURATION"); return; }
            integrityPassed = true;
        }
        private static readonly string[] ProhibitedProductionText = { "MOCK", "UI PROTOTYPE", "Tap mock", "Simulate tag", "Simulate wrong tag", "mock_tag_", "Wi-Fi sniffer Attached", "Network capture Starts with Detection" };
        private readonly System.Collections.Generic.Dictionary<TMP_Text, string> checkedProductionLabels = new();
        private void ValidateProductionText()
        {
            if (RuntimeMode != MultiRoomRuntimeMode.Production || presenter == null || !integrityPassed) return;
            foreach (TMP_Text label in presenter.GetComponentsInChildren<TMP_Text>(false))
            {
                string raw = label.text ?? "";
                if (checkedProductionLabels.TryGetValue(label, out string previous) && previous == raw) continue;
                checkedProductionLabels[label] = raw;
                string visibleText = string.Join(" ", raw.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
                if (ProhibitedProductionText.Any(term => visibleText.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
                { BlockIntegrity("PROD_PARTICIPANT_TEXT"); return; }
            }
        }
        private void LateUpdate() { ValidateProductionText(); }
        private void BlockIntegrity(string code)
        {
            integrityCode = code; integrityPassed = false;
            CancelNfcOperation();
            if (preflightRunning) CancelConnectionPreflight();
            presenter?.Block(code);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.LogWarning($"[MultiRoomIntegrity] code={code} sink={GetType().Name} connection={ConnectionServiceType} nfc={productionNfcService?.GetType().Name ?? "missing"}", this);
#endif
        }
        private void LogBootIdentity()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var identity = MultiRoomBuildIdentity.Current;
            var provider = productionNfcService as IMultiRoomProductionNfcProvider;
            string captureEvidence = IsNfcCaptureValidation ? " session_service=" + (sessionService?.GetType().Name ?? "missing") : "";
            Debug.Log($"[MultiRoomBoot] build_id={identity.build_id} commit={identity.git_commit} scene={gameObject.scene.name} mode={RuntimeMode} stage={productionStage} command_sink={presenter?.CommandSink?.GetType().Name ?? "missing"} connection_service={ConnectionServiceType} nfc_service={productionNfcService?.GetType().Name ?? "missing"} input={provider?.InputTypeName ?? "none"} bridge_count={NfcBridgeCount}{captureEvidence} runtime_integrity={(CanAcceptCommands ? "passed" : "blocked")}", this);
#endif
        }
    }
}
