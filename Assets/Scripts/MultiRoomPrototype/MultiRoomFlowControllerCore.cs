using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Owns the authoritative multi-room state and coordinates it with runtime
    /// services. It deliberately has no references to Bluetooth, Java, RFCOMM,
    /// TimerManager, NFC, QR, AR, or visual prefab implementations.
    /// </summary>
    [DefaultExecutionOrder(-900)]
    [DisallowMultipleComponent]
    public abstract partial class MultiRoomFlowControllerCore : MonoBehaviour, IMultiRoomUiCommandSink
    {
        [Header("Runtime boundary")]
        [SerializeField] private MultiRoomRuntimeMode runtimeMode = MultiRoomRuntimeMode.Mock;
        [SerializeField] private bool lockRuntimeModeToMock = true;
        [SerializeField] private MonoBehaviour productionConnectionService;
        [SerializeField, Min(1f)] private float preflightTimeoutSeconds = 45f;

        private readonly Queue<Action> mainThreadQueue = new();
        private readonly object mainThreadQueueLock = new();
        private MultiRoomPrototypeState state;
        private IMultiRoomConnectionService connectionService;
        private IMultiRoomSessionService sessionService;
        private IMultiRoomActionMethodService actionMethodService;
        private IStudyEventLogger eventLogger;
        private Func<PrototypeActionMethod, IMultiRoomActionMethodService> actionMethodFactory;
        private MultiRoomPreflightResult latestPreflight;
        private bool initialized;
        private bool preflightRunning;
        private int preflightGeneration;
        private float preflightDeadline;
        private int mainThreadId;
        private Action<MultiRoomPreflightResult> activeServiceProgressHandler;
        private Action<string> boundConnectionLostHandler;
        private int serviceBindingGeneration;

        private IMultiRoomConnectionService testConnectionService;
        private IMultiRoomSessionService testSessionService;
        private IStudyEventLogger testEventLogger;
        private Func<PrototypeActionMethod, IMultiRoomActionMethodService> testActionMethodFactory;
        private MultiRoomPrototypeState testState;
        private string configurationError = "";
        [SerializeField] private string buildCommit = "unavailable";
        public string ConfigurationError => configurationError;
        public string ConnectionServiceType => connectionService?.GetType().Name ?? "missing";
        public MonoBehaviour ProductionNfcService => productionNfcService;

        public event Action<MultiRoomPreflightResult> PreflightChanged;

        public MultiRoomPrototypeState State
        {
            get
            {
                EnsureInitialized();
                return state;
            }
        }

        public MultiRoomRuntimeMode SelectedRuntimeMode => runtimeMode;
        public virtual MultiRoomRuntimeMode RuntimeMode => lockRuntimeModeToMock ? MultiRoomRuntimeMode.Mock : runtimeMode;
        public bool IsModeLockedToMock => lockRuntimeModeToMock;
        public MonoBehaviour ProductionConnectionService => productionConnectionService;
        public MultiRoomPreflightResult LatestPreflight
        {
            get
            {
                EnsureInitialized();
                return latestPreflight;
            }
        }
        public bool IsPreflightRunning => preflightRunning;
        public bool CanContinueFromConnection => LatestPreflight.CanContinue && (!commandFlowInitialized || CanAcceptCommands);
        public IMultiRoomActionMethodService ActionMethodService
        {
            get
            {
                EnsureInitialized();
                return actionMethodService;
            }
        }

        protected virtual void Awake()
        {
            EnsureInitialized();
        }

        private void Update()
        {
            if (preflightRunning && Time.realtimeSinceStartup >= preflightDeadline)
                TimeOutActivePreflight();
            DrainMainThreadQueue();
            TickNfc();
            presentation?.TickLayout();
        }

        private void OnDisable()
        {
            if (initialized) { AbortNfc(UsesCaptureSession ? "coordinator_disabled" : "action_reset"); nfc?.Dispose(); }
            if (initialized && preflightRunning)
            {
                InvalidateActivePreflight(true);
                return;
            }

            // A production provider unsubscribes from transport events while its
            // hierarchy is disabled. Force a fresh check so a disconnect during
            // that interval can never leave a stale enabled Continue button.
            if (initialized && RuntimeMode == MultiRoomRuntimeMode.Production &&
                latestPreflight != null && latestPreflight.CanContinue)
            {
                preflightGeneration++;
                ApplyPreflight(MultiRoomPreflightResult.ConnectionLost(
                    "Coordinator was disabled after readiness passed; production status must be rechecked."), false);
                Log("connection_readiness_invalidated_on_disable");
            }
        }

        protected virtual void OnDestroy()
        {
            presentation?.Dispose();
            if (CaptureSession != null)
            {
                CaptureSession.Changed -= HandleCaptureState;
                CaptureSession.StudyAnalysisReceived -= HandleStudyAnalysis;
                CaptureSession.CheckpointDeferred -= HandleStudyCheckpointDeferred;
            }
            if (nfc != null) { nfc.Changed -= HandleNfc; nfc.Dispose(); }
            if (!initialized)
                return;

            if (preflightRunning)
                InvalidateActivePreflight(false);
            else
                DetachServiceProgress();
            UnbindConnectionLoss();
            initialized = false;
        }

        public void ConfigureScene(
            MultiRoomRuntimeMode selectedMode,
            bool forceMockMode,
            MonoBehaviour productionService,
            float timeoutSeconds = 45f)
        {
            if (initialized)
                throw new InvalidOperationException(
                    "ConfigureScene must run before the coordinator initializes. Select the serialized runtime mode before Play.");

            runtimeMode = selectedMode;
            lockRuntimeModeToMock = forceMockMode;
            productionConnectionService = productionService;
            preflightTimeoutSeconds = Mathf.Max(1f, timeoutSeconds);
        }

        /// <summary>
        /// Deterministic dependency injection for EditMode/PlayMode tests. Call it
        /// before activating the GameObject.
        /// </summary>
        public void ConfigureForTests(
            MultiRoomRuntimeMode selectedMode,
            IMultiRoomConnectionService connection,
            IMultiRoomSessionService session = null,
            Func<PrototypeActionMethod, IMultiRoomActionMethodService> methodFactory = null,
            IStudyEventLogger logger = null,
            MultiRoomPrototypeState authoritativeState = null)
        {
            if (nfc != null) { nfc.Changed -= HandleNfc; nfc.Dispose(); nfc = null; }
            if (initialized)
            {
                if (preflightRunning)
                    InvalidateActivePreflight(false);
                else
                    DetachServiceProgress();
                UnbindConnectionLoss();
            }

            runtimeMode = selectedMode;
            lockRuntimeModeToMock = false;
            testConnectionService = connection;
            testSessionService = session;
            testActionMethodFactory = methodFactory;
            testEventLogger = logger;
            testState = authoritativeState;
            initialized = false;
            EnsureInitialized();
        }

        public void SelectMethod(PrototypeActionMethod method)
        {
            EnsureInitialized();
            if (RuntimeMode == MultiRoomRuntimeMode.Production) return;
            state.Method = method;
            actionMethodService = actionMethodFactory(method);
        }

        public bool TryRunConnectionPreflight()
        {
            EnsureInitialized();
            if (preflightRunning || state.Screen != PrototypeScreen.Connection)
                return false;

            if (!string.IsNullOrEmpty(configurationError))
            {
                ApplyPreflight(FailedResult("Device setup error. Rebuild with the production validator.", configurationError));
                return true;
            }

            preflightRunning = true;
            int generation = ++preflightGeneration;
            preflightDeadline = Time.realtimeSinceStartup + Mathf.Max(1f, preflightTimeoutSeconds);
            ApplyPreflight(MultiRoomPreflightResult.Checking());
            PreflightLog(generation, "started");
            Log("connection_preflight_started", new Dictionary<string, string>
            {
                { "runtime_mode", RuntimeMode.ToString() }
            });

            // A UI listener may navigate or cancel synchronously while receiving
            // the Checking state. Never start transport work for that stale request.
            if (!preflightRunning || generation != preflightGeneration)
                return false;
            if (state.Screen != PrototypeScreen.Connection)
            {
                InvalidateActivePreflight(true);
                return false;
            }

            bool accepted;
            try
            {
                AttachServiceProgress(generation);
                accepted = connectionService.TryRunPreflight(
                    preflightTimeoutSeconds,
                    result => DispatchToMainThread(() => CompletePreflight(generation, result)));
            }
            catch (Exception ex)
            {
                accepted = true;
                CompletePreflight(generation, FailedResult(
                    "The detector connection check could not start. Check the setup, then retry.",
                    ex.GetType().Name + ": " + ex.Message));
            }

            if (!accepted && preflightRunning && generation == preflightGeneration)
            {
                CompletePreflight(generation, FailedResult(
                    "A connection check is already running. Wait for it to finish, then retry.",
                    "IMultiRoomConnectionService rejected the preflight request."));
            }

            return accepted;
        }

        public void CancelConnectionPreflight()
        {
            EnsureInitialized();
            if (!preflightRunning)
                return;

            InvalidateActivePreflight(true);
        }

        public void NavigateTo(PrototypeScreen screen)
        {
            EnsureInitialized();
            if (IsNfcAnalyzedStudy && !AllowAnalyzedNavigation(screen)) return;
            if (IsNfcCaptureValidation && !AllowCaptureNavigation(screen)) return;
            if (UsesProductionNfc)
            {
                if (state.Screen == PrototypeScreen.Registration && screen != state.Screen) CancelNfcOperation();
                if (recoveryPending && state.Screen == PrototypeScreen.Connection && CanContinueFromConnection && screen != PrototypeScreen.Connection)
                { recoveryPending = false; screen = PrototypeScreen.ActionReady; }
                if (screen == PrototypeScreen.ActionReady && deviceRunning && CanContinueFromConnection)
                { state.Screen = screen; OpenExpectedNfcAction(); return; }
                if (deviceRunning && screen != PrototypeScreen.ActionActive && screen != PrototypeScreen.WrongTag)
                { CancelNfcOperation(); state.ActionActive = false; }
            }
            if (state.Screen == PrototypeScreen.Connection && screen != PrototypeScreen.Connection && preflightRunning)
                InvalidateActivePreflight(true);

            // Preserve the accepted mock flow: beginning setup from the method
            // screen requires its simulated check again. Production deliberately
            // retains the latest real status when the participant returns.
            if (RuntimeMode == MultiRoomRuntimeMode.Mock &&
                state.Screen == PrototypeScreen.Method && screen == PrototypeScreen.Connection)
            {
                latestPreflight = MultiRoomPreflightResult.NotChecked();
                state.ConnectionChecked = false;
            }
            state.Screen = screen;
        }

        public string RegisterArea(PrototypeArea area, int areaIndex)
        {
            EnsureInitialized();
            if (RuntimeMode == MultiRoomRuntimeMode.Production) { ArmCurrentNfcRegistration(); return ""; }
            return actionMethodService.RegisterArea(area, areaIndex);
        }

        public bool TryStartPreviewSession(out string error)
        {
            EnsureInitialized();
            if (IsNfcAnalyzedStudy) return StartAnalyzedStudy(out error);
            if (IsNfcCaptureValidation) return StartCaptureValidation(out error);
            if (UsesProductionNfc) return StartNfcTest(out error);
            if (RuntimeMode != MultiRoomRuntimeMode.Mock)
            {
                error = "Detection-session operations are not production-wired in this build.";
                return false;
            }

            sessionService.StartSession(state);
            sessionService.StartCapture(state);
            state.StartSession();
            error = string.Empty;
            return true;
        }

        public bool TryStartPreviewAction(out string error)
        {
            EnsureInitialized();
            if (RuntimeMode != MultiRoomRuntimeMode.Mock)
            {
                error = "Action methods are not production-wired in this build.";
                return false;
            }

            if (!actionMethodService.ValidateStartAction(state.ActiveArea, state.ActiveArea?.TagId, out error))
                return false;
            state.StartAction();
            return true;
        }

        public bool TryFinishPreviewAction(out string error)
        {
            EnsureInitialized();
            if (RuntimeMode != MultiRoomRuntimeMode.Mock)
            {
                error = "Action methods are not production-wired in this build.";
                return false;
            }

            if (!actionMethodService.ValidateFinishAction(state.ActiveArea, state.ActiveArea?.TagId, out error))
                return false;
            state.FinishAction();
            return true;
        }

        public void ReportPreviewMistake()
        {
            EnsureInitialized();
            if (IsNfcAnalyzedStudy) { InvalidateAnalyzedAction("mistake_reported"); return; }
            if (IsNfcCaptureValidation) { ReportCaptureMistake(); return; }
            if (UsesProductionNfc)
            {
                if (!deviceRunning) return;
                LogDevice("mistake_reported"); CancelNfcOperation(MultiRoomNfcState.MistakeRecovery); state.ReportMistake();
                LogDevice("action_reset"); OpenExpectedNfcAction(); DeviceChanged?.Invoke(); return;
            }
            actionMethodService.ResetAfterMistake(state.ActiveArea);
            state.ReportMistake();
        }

        public void StopPreviewSession()
        {
            EnsureInitialized();
            if (UsesCaptureSession) { StopCaptureValidation(); return; }
            if (UsesProductionNfc)
            { CancelNfcOperation(); vectors.Stop(Time.realtimeSinceStartupAsDouble); deviceRunning = false; recoveryPending = false; LogDevice("device_test_stopped"); }
            if (RuntimeMode == MultiRoomRuntimeMode.Mock)
            {
                sessionService.StopCapture(state);
                sessionService.StopOrFinalizeSession(state);
            }
            state.StopSession();
        }

        public void ResetStudyState()
        {
            EnsureInitialized();
            if (UsesCaptureSession && (CaptureSession?.HasRecovery == true || CaptureSession?.Interrupted == true)) return;
            if (preflightRunning)
                InvalidateActivePreflight(false);
            state.Reset();
            if (UsesProductionNfc) { SyncNfcRegistry(true); actionMethodService = nfc; }
            else actionMethodService = actionMethodFactory(state.Method);
            latestPreflight = MultiRoomPreflightResult.NotChecked();
            state.ConnectionChecked = false;
        }

        private void EnsureInitialized()
        {
            if (initialized)
                return;

            initialized = true;
            configurationError = "";
            mainThreadId = Thread.CurrentThread.ManagedThreadId;
            state = testState ?? new MultiRoomPrototypeState();
            actionMethodFactory = testActionMethodFactory ?? CreateDefaultActionService;
            actionMethodService = actionMethodFactory(state.Method);
            sessionService = testSessionService ?? CreateSessionService();
            eventLogger = testEventLogger ?? new InMemoryStudyEventLogger();

            if (testConnectionService != null)
            {
                connectionService = testConnectionService;
            }
            else if (RuntimeMode == MultiRoomRuntimeMode.Mock)
            {
                DeactivateProductionProviderIfNeeded();
                connectionService = CreateMockConnectionService();
            }
            else
            {
                IMultiRoomConnectionService productionProvider = productionConnectionService != null
                    ? productionConnectionService as IMultiRoomProductionConnectionService
                    : null;
                connectionService = productionProvider != null && ActivateProductionProviderIfNeeded()
                    ? productionProvider
                    : new MultiRoomUnavailableConnectionService();
                if (connectionService is MultiRoomUnavailableConnectionService)
                    configurationError = "Missing or invalid production connection service.";
            }

            BindConnectionLoss();
            BindCaptureService();
            latestPreflight = MultiRoomPreflightResult.NotChecked();
            state.ConnectionChecked = false;
            if (UsesProductionNfc && testConnectionService == null)
            {
                try
                {
                    if (!(productionNfcService is IMultiRoomProductionNfcProvider provider))
                        configurationError = "Missing or invalid production NFC service.";
                    else if (!string.IsNullOrEmpty(provider.ConfigurationError))
                        configurationError = provider.ConfigurationError;
                    else if (string.IsNullOrEmpty(configurationError)) BindNfc(provider.CreateInput());
                }
                catch (Exception)
                {
                    configurationError = "Production NFC initialization failed.";
                }
            }
            if (!string.IsNullOrEmpty(configurationError))
                latestPreflight = FailedResult("Device setup error. Rebuild with the production validator.", configurationError);


        }

        private bool ActivateProductionProviderIfNeeded()
        {
            if (productionConnectionService == null || !productionConnectionService.enabled ||
                productionConnectionService.gameObject.scene != gameObject.scene)
                return false;

            GameObject providerObject = productionConnectionService.gameObject;
            if (!providerObject.activeSelf)
                providerObject.SetActive(true);
            if (providerObject.activeInHierarchy)
                return true;

            // An inactive parent means the provider cannot run coroutines. Keep it
            // inert so it cannot unexpectedly activate after this fail-closed bind.
            if (providerObject != gameObject)
                providerObject.SetActive(false);
            return false;
        }

        protected virtual IMultiRoomActionMethodService CreateDefaultActionService(PrototypeActionMethod method) => new MultiRoomUnavailableActionMethodService();
        protected virtual IMultiRoomConnectionService CreateMockConnectionService() => new MultiRoomUnavailableConnectionService();
        protected virtual IMultiRoomSessionService CreateSessionService() => UsesCaptureSession && productionSessionService is IMultiRoomCaptureSessionService capture ? capture : new MultiRoomUnavailableSessionService();

        private void DeactivateProductionProviderIfNeeded()
        {
            if (productionConnectionService is IMultiRoomConnectionService &&
                productionConnectionService.gameObject != gameObject &&
                productionConnectionService.gameObject.activeSelf)
                productionConnectionService.gameObject.SetActive(false);
        }

        private void CompletePreflight(int generation, MultiRoomPreflightResult result)
        {
            if (!preflightRunning || generation != preflightGeneration)
                return;
            if (Time.realtimeSinceStartup >= preflightDeadline)
            {
                TimeOutActivePreflight();
                return;
            }

            preflightRunning = false;
            DetachServiceProgress();
            ApplyPreflight(result ?? FailedResult(
                "The detector returned no connection result. Retry the check.",
                "Connection service completed with a null result."));
            Log("connection_preflight_completed", new Dictionary<string, string>
            {
                { "runtime_mode", RuntimeMode.ToString() },
                { "state", latestPreflight.State.ToString() }
            });
        }

        private void ApplyPreflight(MultiRoomPreflightResult result, bool interruptCapture = true)
        {
            latestPreflight = result ?? MultiRoomPreflightResult.NotChecked();
            if (IsNfcAnalyzedStudy && latestPreflight.CanContinue && !AnalyzedStudySupported)
                latestPreflight = FailedResult("Safe-area waiting policy 2 unavailable on detector.", "WAITING_POLICY_UNSUPPORTED");
            if (IsNfcCaptureValidation && latestPreflight.CanContinue && !CaptureOnly)
                latestPreflight = FailedResult("Capture-only detector mode is required. Check the Raspberry Pi gateway.", "CAPTURE_ONLY_REQUIRED");
            if (latestPreflight.State != MultiRoomPreflightState.Checking)
                PreflightLog(preflightGeneration, latestPreflight.State == MultiRoomPreflightState.TimedOut ? "timed_out" : latestPreflight.State.ToString().ToLowerInvariant());
            state.ConnectionChecked = latestPreflight.CanContinue;
            if (latestPreflight.CanContinue && CaptureSession?.Interrupted == true &&
                CaptureSession.Phase != CapturePhase.Archived && !CaptureSession.SafetyCleanupPending)
                CaptureSession.RetryInterruptedPreservation();
            if (UsesProductionNfc && !latestPreflight.CanContinue && latestPreflight.State != MultiRoomPreflightState.Checking)
            {
                if (interruptCapture) AbortNfc("connection_lost");
                if (state.Screen != PrototypeScreen.Welcome && state.Screen != PrototypeScreen.Method)
                    state.Screen = UsesCaptureSession && (CaptureSession?.HasRecovery == true || CaptureSession?.Interrupted == true) ? PrototypeScreen.Readiness : PrototypeScreen.Connection;
            }
            PreflightChanged?.Invoke(latestPreflight);
        }

        private void InvalidateActivePreflight(bool publishCancelled)
        {
            preflightGeneration++;
            preflightRunning = false;
            DetachServiceProgress();
            string cancellationDiagnostic = CancelConnectionServiceSafely();
            if (publishCancelled)
            {
                ApplyPreflight(MultiRoomPreflightResult.Cancelled(
                    "The active request generation was invalidated." + cancellationDiagnostic));
                Log("connection_preflight_cancelled");
            }
        }

        private void TimeOutActivePreflight()
        {
            if (!preflightRunning)
                return;

            string lastDiagnostic = ReadServiceDiagnosticSafely();
            preflightGeneration++;
            preflightRunning = false;
            DetachServiceProgress();
            string cancellationDiagnostic = CancelConnectionServiceSafely();
            ApplyPreflight(MultiRoomPreflightResult.TimedOut(
                "Coordinator deadline elapsed. Last service state: " +
                (string.IsNullOrEmpty(lastDiagnostic) ? "(none)" : lastDiagnostic) +
                cancellationDiagnostic));
            Log("connection_preflight_timed_out");
        }

        private void BindConnectionLoss()
        {
            int binding = ++serviceBindingGeneration;
            boundConnectionLostHandler = reason => DispatchToMainThread(() =>
            {
                if (!initialized || binding != serviceBindingGeneration)
                    return;

                bool wasRunning = preflightRunning;
                preflightGeneration++;
                preflightRunning = false;
                DetachServiceProgress();
                if (wasRunning)
                    CancelConnectionServiceSafely();
                ApplyPreflight(MultiRoomPreflightResult.ConnectionLost(reason));
                Log("connection_lost");
            });
            connectionService.ConnectionLost += boundConnectionLostHandler;
        }

        private void UnbindConnectionLoss()
        {
            serviceBindingGeneration++;
            if (connectionService != null && boundConnectionLostHandler != null)
                connectionService.ConnectionLost -= boundConnectionLostHandler;
            boundConnectionLostHandler = null;
        }

        private void AttachServiceProgress(int generation)
        {
            DetachServiceProgress();
            activeServiceProgressHandler = result => DispatchToMainThread(() =>
            {
                if (!preflightRunning || generation != preflightGeneration ||
                    result == null || result.State != MultiRoomPreflightState.Checking)
                    return;
                if (Time.realtimeSinceStartup >= preflightDeadline)
                {
                    TimeOutActivePreflight();
                    return;
                }
                ApplyPreflight(result);
            });
            connectionService.StateChanged += activeServiceProgressHandler;
        }

        private void DetachServiceProgress()
        {
            if (connectionService != null && activeServiceProgressHandler != null)
                connectionService.StateChanged -= activeServiceProgressHandler;
            activeServiceProgressHandler = null;
        }

        private string CancelConnectionServiceSafely()
        {
            if (connectionService == null)
                return string.Empty;
            try
            {
                connectionService.CancelPreflight();
                return string.Empty;
            }
            catch (Exception ex)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.LogWarning("[Multi-room study] Connection-service cancellation failed: " + ex.GetType().Name, this);
#endif
                return " Cancellation failed: " + ex.GetType().Name + ".";
            }
        }

        private string ReadServiceDiagnosticSafely()
        {
            try
            {
                return connectionService?.CurrentResult?.DiagnosticMessage ?? string.Empty;
            }
            catch (Exception ex)
            {
                return "Could not read service state: " + ex.GetType().Name + ".";
            }
        }

        private void DispatchToMainThread(Action action)
        {
            if (action == null)
                return;
            if (Thread.CurrentThread.ManagedThreadId == mainThreadId)
            {
                action();
                return;
            }

            lock (mainThreadQueueLock)
                mainThreadQueue.Enqueue(action);
        }

        private void DrainMainThreadQueue()
        {
            while (true)
            {
                Action action;
                lock (mainThreadQueueLock)
                {
                    if (mainThreadQueue.Count == 0)
                        return;
                    action = mainThreadQueue.Dequeue();
                }
                action();
            }
        }

        private void Log(string eventType, IReadOnlyDictionary<string, string> fields = null)
        {
            eventLogger?.Log(new StudyEvent(eventType, fields));
        }

        private void PreflightLog(int generation, string result)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (RuntimeMode == MultiRoomRuntimeMode.Production)
                Debug.Log($"[MultiRoomPreflight] generation={generation} state={result}", this);
#endif
        }

        private static MultiRoomPreflightResult FailedResult(string participantMessage, string diagnosticMessage)
        {
            return new MultiRoomPreflightResult(
                MultiRoomPreflightState.Failed,
                new[]
                {
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.Unavailable, true, "Check failed"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.Unavailable, true, "Check failed"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.Unavailable, true, "Check failed"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.SnifferReadiness, "Wi-Fi sniffer", MultiRoomPreflightComponentState.NotExposed, false, "Attachment is not exposed by the server"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.CaptureState, "Network capture", MultiRoomPreflightComponentState.Unavailable, true, "Check failed")
                },
                participantMessage,
                diagnosticMessage);
        }
    }
}
