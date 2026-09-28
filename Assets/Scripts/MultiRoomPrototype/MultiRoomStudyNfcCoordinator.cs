using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    public abstract partial class MultiRoomFlowControllerCore
    {
        [SerializeField] private MultiRoomProductionStage productionStage;
        [SerializeField, Range(1, 4)] private int deviceTestRepetitions = 1;
        [SerializeField] private MonoBehaviour productionNfcService;
        [SerializeField] private bool enableDevelopmentDiagnostics;
        private bool diagnosticsOpen;
        private MultiRoomNfcActionMethodService nfc;
        private readonly MultiRoomActionVectorRecorder localVectors = new();
        private MultiRoomActionVectorRecorder vectors => UsesCaptureSession && CaptureSession != null ? CaptureSession.Vectors : localVectors;
        private string[] deviceSchedule = Array.Empty<string>();
        private int deviceAction;
        private bool deviceRunning;
        private bool recoveryPending;
        private bool replacementConfirmation;
        private string registrationContext;
        private string lastDeviceEvent = "";
        private double nextNfcHealthCheck;
        private bool nfcAppFocused = true, nfcAppPaused;
        public event Action DeviceChanged;
        public bool IsNfcDeviceValidation => RuntimeMode == MultiRoomRuntimeMode.Production && productionStage == MultiRoomProductionStage.NfcDeviceValidation;
        public bool UsesProductionNfc => IsNfcDeviceValidation || UsesCaptureSession;
        public MultiRoomProductionStage ProductionStage => productionStage;
        public MultiRoomNfcActionMethodService Nfc => nfc;
        public int NfcBridgeCount => gameObject.scene.GetRootGameObjects().Sum(root =>
            root.GetComponentsInChildren<MonoBehaviour>(true).Count(component => component != null && component.GetType().Name == "NfcBridge"));
        public MultiRoomActionVectorRecorder Vectors => vectors;
        public int DeviceRepetitions => UsesCaptureSession ? CaptureRepetitions : Mathf.Clamp(deviceTestRepetitions, 1, 4);
        public int DeviceCompletedActions => deviceAction;
        public int DeviceTotalActions => deviceSchedule.Length;
        public bool DeviceRunning => deviceRunning;
        public bool CanRegisterNfc => UsesProductionNfc && CanContinueFromConnection && nfc != null && !deviceRunning &&
            (!UsesCaptureSession || CaptureSession?.HasRecovery == false && !CaptureSession.Interrupted);
        public bool CanSaveNfc => CanRegisterNfc && nfc.Registry.Has(state.CurrentArea?.Id) && !nfc.RegistrationArmed && !replacementConfirmation;
        public bool CanStartNfcTest => CanRegisterNfc && nfc.Available && nfc.Enabled && state.TargetCount > 0 && (UsesCaptureSession ? state.TargetAreas : state.Areas).All(a => nfc.Registry.Has(a.Id));
        public string NfcMessage => replacementConfirmation ? "Register again? Press Register again to confirm. Back cancels and preserves the assigned tag." :
            nfc == null ? "NFC unavailable" : !CanContinueFromConnection ? "Run the connection test before registration." :
            nfc.State == MultiRoomNfcState.Unavailable ? "NFC not supported on this device." :
            nfc.State == MultiRoomNfcState.Disabled ? "Enable NFC in Android settings, then retry." :
            nfc.LastResult == "reader_start_timeout" ? "Unable to start NFC reader" :
            nfc.ReaderStarting ? "Starting NFC reader" :
            nfc.State == MultiRoomNfcState.Failed && nfc.LastReaderErrorCode == "device_locked" ? "Unlock the phone fully, return to CamDetect, then press Register NFC tag again." :
            nfc.State == MultiRoomNfcState.Failed ? "NFC reader error. Check NFC settings and retry." :
            nfc.LastResult == "registration_cancelled" ? "Registration cancelled. Any previously assigned tag is unchanged." :
            nfc.LastResult == "duplicate_tag_rejected" ? "This tag is assigned to another space. Try a different tag." :
            nfc.LastResult == "invalid_tag_rejected" ? "Invalid scan. Try the tag again." :
            nfc.RegistrationArmed && nfc.ReaderEnabled ? "Waiting for NFC tag. Hold it near the phone." :
            nfc.Registry.Has(state.CurrentArea?.Id) ? "Space registered" : "Ready to register";

        public void ConfigureNfcForTests(INfcTagInput input, int repetitions = 1)
        {
            productionStage = MultiRoomProductionStage.NfcDeviceValidation;
            deviceTestRepetitions = Mathf.Clamp(repetitions, 1, 4);
            EnsureInitialized();
            if (RuntimeMode != MultiRoomRuntimeMode.Production) return;
            BindNfc(input);
        }
        private void BindNfc(INfcTagInput input)
        {
            if (nfc != null) { nfc.Changed -= HandleNfc; nfc.Dispose(); }
            nfc = new MultiRoomNfcActionMethodService(input, () => Time.realtimeSinceStartupAsDouble,
                () => (!IsNfcAnalyzedStudy || nfcAppFocused && !nfcAppPaused) && CanContinueFromConnection && (deviceRunning
                    ? state.Screen == PrototypeScreen.ActionReady || state.Screen == PrototypeScreen.ActionActive || state.Screen == PrototypeScreen.WrongTag
                    : state.Screen == PrototypeScreen.Registration && state.CurrentArea?.Id == registrationContext));
            actionMethodService = nfc;
            state.Method = PrototypeActionMethod.NfcTag;
            nfc.Changed += HandleNfc;
            SyncNfcRegistry();
            nfc.Activate();
        }
        public void SyncNfcRegistry(bool destructive = false)
        {
            if (!UsesProductionNfc || nfc == null) return;
            if (destructive) { CancelNfcOperation(); vectors.Stop(Time.realtimeSinceStartupAsDouble); deviceRunning = false; }
            nfc.Registry.Synchronize(state.Areas.Select(a => a.Id), destructive);
            foreach (var area in state.Areas)
            { area.IsRegistered = nfc.Registry.Has(area.Id); area.TagId = area.IsRegistered ? "NFC tag assigned" : ""; }
        }
        public void ArmCurrentNfcRegistration()
        {
            if (!CanRegisterNfc || state.Screen != PrototypeScreen.Registration || state.CurrentArea == null) return;
            SyncNfcRegistry();
            if (nfc.Registry.Has(state.CurrentArea.Id) && !replacementConfirmation)
            { replacementConfirmation = true; DeviceChanged?.Invoke(); return; }
            replacementConfirmation = false;
            registrationContext = state.CurrentArea.Id;
            nfc.ArmRegistration(registrationContext);
        }
        public void CancelNfcOperation(MultiRoomNfcState cancellationState = MultiRoomNfcState.Cancelled)
        {
            replacementConfirmation = false;
            vectors.SetActive(null, Time.realtimeSinceStartupAsDouble);
            bool armed = nfc?.RegistrationArmed == true || nfc?.Machine.WindowOpen == true;
            nfc?.Cancel(cancellationState); registrationContext = null;
            SyncAnalyzedNfcInterception();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (armed) Debug.Log($"[MultiRoomNfc] operation=cancelled reason={cancellationState}", this);
#endif
        }
        private bool StartNfcTest(out string error)
        {
            SyncNfcRegistry();
            if (!CanStartNfcTest) { error = "Pass the connection check and register all space tags before starting."; return false; }
            if (!state.TryBuildGroups(out error)) return false;
            CancelNfcOperation();
            deviceSchedule = state.TargetAreas.OrderBy(a => a.Group).ThenBy(a => a.Id, StringComparer.Ordinal)
                .SelectMany(a => Enumerable.Repeat(a.Id, DeviceRepetitions)).ToArray();
            deviceAction = 0; deviceRunning = true; recoveryPending = false;
            vectors.Freeze(state.TargetAreas, Time.realtimeSinceStartupAsDouble);
            ApplyDeviceProgress(PrototypeScreen.Baseline);
            LogDevice("vector_channels_frozen"); error = ""; return true;
        }
        private void ApplyDeviceProgress(PrototypeScreen screen)
        {
            string id = deviceSchedule[Math.Min(deviceAction, deviceSchedule.Length - 1)];
            state.SetDeviceValidationProgress(id, deviceAction % DeviceRepetitions + 1, deviceAction, screen);
        }
        private void OpenExpectedNfcAction()
        {
            if (!deviceRunning || IsNfcAnalyzedStudy && (!nfcAppFocused || nfcAppPaused) || !CanContinueFromConnection || nfc == null) return;
            if (IsNfcAnalyzedStudy && AdaptiveStudy?.State != AdaptiveStudyState.Ready) return;
            if (!nfc.Machine.WindowOpen && !nfc.OpenAction(state.ActiveArea.Id))
            {
                // OpenAction can synchronously report a native-reader failure.
                // Its interruption callback already selected the recovery view.
                if (UsesCaptureSession && CaptureSession?.Interrupted == true) return;
                state.Screen = PrototypeScreen.Baseline; LogDevice("action_reset");
            }
        }
        public void RetryNfcTag()
        {
            if (!UsesProductionNfc || !CanContinueFromConnection || !deviceRunning) return;
            if (IsNfcAnalyzedStudy) { InvalidateAnalyzedAction("retry_requested"); return; }
            state.Screen = nfc.Machine.Active ? PrototypeScreen.ActionActive : PrototypeScreen.ActionReady;
            if (!nfc.Machine.WindowOpen) OpenExpectedNfcAction();
            DeviceChanged?.Invoke();
        }
        private void HandleNfc(string result)
        {
            if (!UsesProductionNfc) return;
            if (IsNfcAnalyzedStudy && HandleAnalyzedNfc(result)) return;
            if (IsNfcCaptureValidation && HandleCaptureNfc(result)) return;
            if (result == "reader_start_timeout" || result == "nfc_failed" || result == "nfc_disabled" || result == "nfc_unavailable")
            {
                vectors.SetActive(null, Time.realtimeSinceStartupAsDouble); state.ActionActive = false;
                if (deviceRunning) state.Screen = PrototypeScreen.Baseline;
                LogDevice("action_reset");
            }
            if (result == "tag_registered" || result == "tag_replaced") SyncNfcRegistry();
            if (result == "action_started")
            {
                vectors.SetActive(nfc.Machine.ExpectedId, Time.realtimeSinceStartupAsDouble);
                state.ActionActive = true; state.Screen = PrototypeScreen.ActionActive;
                LogDevice("entry_tag_scanned");
            }
            else if (result == "action_finished")
            {
                vectors.SetActive(null, Time.realtimeSinceStartupAsDouble);
                state.ActionActive = false;
                LogDevice("exit_tag_scanned"); LogDevice(result);
                deviceAction++;
                if (deviceAction == deviceSchedule.Length)
                {
                    deviceRunning = false; vectors.Stop(Time.realtimeSinceStartupAsDouble);
                    state.SetDeviceValidationProgress(state.ActiveArea.Id, DeviceRepetitions, deviceAction, PrototypeScreen.Complete);
                    LogDevice("device_test_completed");
                }
                else ApplyDeviceProgress(PrototypeScreen.Baseline);
                DeviceChanged?.Invoke(); return;
            }
            else if (result == "wrong_registered_tag" || result == "unknown_tag")
            {
                state.RecoveryReturnScreen = state.ActionActive ? PrototypeScreen.ActionActive : PrototypeScreen.ActionReady;
                state.Screen = PrototypeScreen.WrongTag;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (result == "registration_armed" || result == "action_window_opened")
                Debug.Log($"[MultiRoomNfc] reader=requested space_id={registrationContext ?? nfc.Machine.ExpectedId} generation={nfc.Generation} state=requested", this);
            if (result == "tag_registered" || result == "tag_replaced" || result == "duplicate_tag_rejected" || result == "invalid_tag_rejected")
            {
                Debug.Log($"[MultiRoomNfc] tag_received fingerprint={nfc.LastFingerprint} generation={nfc.Generation}", this);
                Debug.Log($"[MultiRoomNfc] registration={(result == "tag_registered" || result == "tag_replaced" ? "success" : result == "duplicate_tag_rejected" ? "duplicate" : "rejected")}", this);
            }
            if (result == "reader_enabled") Debug.Log($"[MultiRoomNfc] reader=enabled generation={nfc.Generation}", this);
            if (result == "registration_cancelled") Debug.Log("[MultiRoomNfc] registration=cancelled", this);
#endif
            LogDevice(result); DeviceChanged?.Invoke();
        }
        private void AbortNfc(string reason)
        {
            if (!UsesProductionNfc) return;
            UpdateInterruptionSchedulerSnapshot();
            if (IsNfcAnalyzedStudy) AdaptiveStudy?.Interrupt(reason);
            if (UsesCaptureSession && CaptureSession?.HasRecovery == true)
            { CaptureSession.Interrupt(reason); deviceRunning = false; state.Screen = PrototypeScreen.Readiness; }
            bool affected = deviceRunning || nfc?.State == MultiRoomNfcState.RegistrationArmed;
            CancelNfcOperation(reason == "connection_lost" ? MultiRoomNfcState.ConnectionLost : MultiRoomNfcState.Cancelled); state.ActionActive = false;
            recoveryPending = deviceRunning;
            if (affected) { LogDevice(reason); LogDevice("action_reset"); }
        }
        private void SyncAnalyzedNfcInterception()
        {
            nfc?.SetForegroundInterception(IsNfcAnalyzedStudy && nfcAppFocused && !nfcAppPaused &&
                captureSession?.HasRecovery == true && !captureSession.Interrupted && captureSession.Phase != CapturePhase.Recovery);
        }
        private void OnApplicationFocus(bool focused)
        {
            nfcAppFocused = focused;
            if (initialized) SyncAnalyzedNfcInterception();
        }
        private void OnApplicationPause(bool paused)
        {
            nfcAppPaused = paused;
            if (initialized) SyncAnalyzedNfcInterception();
            if (!paused || !initialized || !UsesProductionNfc) return;
            AbortNfc("app_paused_during_action");
            InvalidateActivePreflight(false);
            ApplyPreflight(MultiRoomPreflightResult.ConnectionLost("Application paused; repeat preflight."), false);
            state.Screen = UsesCaptureSession && (CaptureSession?.HasRecovery == true || CaptureSession?.Interrupted == true) ? PrototypeScreen.Readiness : PrototypeScreen.Connection; DeviceChanged?.Invoke();
        }
        private void TickNfc()
        {
            if (!UsesProductionNfc || nfc == null) return;
            SyncAnalyzedNfcInterception();
            if (registrationContext != null && (state.Screen != PrototypeScreen.Registration || state.CurrentArea?.Id != registrationContext))
                CancelNfcOperation();
            if (UsesCaptureSession) CaptureSession?.Tick(); else vectors.Tick(Time.realtimeSinceStartupAsDouble);
            if (IsNfcAnalyzedStudy) TickAnalyzedStudy();
            SyncAnalyzedNfcInterception();
            if (Time.realtimeSinceStartupAsDouble >= nextNfcHealthCheck)
            { nextNfcHealthCheck = Time.realtimeSinceStartupAsDouble + 1; nfc.CheckReaderHealth(); }
        }
        private void LogDevice(string type)
        {
            lastDeviceEvent = type;
            eventLogger?.Log(new StudyEvent(type, new Dictionary<string, string>
            {
                ["monotonic_timestamp"] = Time.realtimeSinceStartupAsDouble.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                ["runtime_mode"] = RuntimeMode.ToString(), ["production_stage"] = productionStage.ToString(), ["method"] = "nfc_tag",
                ["expected_space_id"] = registrationContext ?? nfc?.Machine.ExpectedId ?? "", ["detected_space_id"] = nfc?.Machine.DetectedId ?? "",
                ["expected_name"] = state.FindArea(registrationContext ?? nfc?.Machine.ExpectedId)?.Name ?? "", ["detected_name"] = state.FindArea(nfc?.Machine.DetectedId)?.Name ?? "",
                ["round_index"] = state.CurrentRound.ToString(), ["repetition_index"] = state.CurrentRepetition.ToString(),
                ["action_index"] = deviceAction.ToString(), ["retry_count"] = state.MistakeCount.ToString(),
                ["nfc_state"] = nfc?.State.ToString() ?? "Unavailable", ["result"] = type,
                ["vector"] = "[" + string.Join(",", vectors.Vector) + "]"
            }));
        }
        private void OnGUI()
        {
            if (!(Debug.isDebugBuild || enableDevelopmentDiagnostics)) return;
            float scale = Mathf.Max(1, Screen.width / 600f);
            Matrix4x4 previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            var identity = MultiRoomBuildIdentity.Current;
            string banner = RuntimeMode == MultiRoomRuntimeMode.Mock ? "MOCK PROTOTYPE" : IsNfcAnalyzedStudy ? "PRODUCTION \u00b7 NFC ANALYZED STUDY" : UsesCaptureSession ? "PRODUCTION \u00b7 NFC CAPTURE VALIDATION" : "PRODUCTION \u00b7 NFC VALIDATION";
            var bannerStyle = new GUIStyle(GUI.skin.button) { fontSize = 9, alignment = TextAnchor.MiddleCenter };
            if (GUI.Button(new Rect(0, 0, Screen.width / scale, 14), banner + " \u00b7 " + identity.build_id, bannerStyle)) diagnosticsOpen = !diagnosticsOpen;
            if (diagnosticsOpen)
            {
                var diagnostics = productionNfcService as IMultiRoomProductionNfcProvider;
                var preflightDiagnostics = productionConnectionService as IMultiRoomPreflightDiagnostics;
                var evidence = preflightDiagnostics?.Evidence;
                GUI.Box(new Rect(8, 44, 560, 650), $"Build: {identity.build_id} / {identity.git_commit}\nVersion: {identity.version_name} ({identity.version_code})\nScene: {gameObject.scene.name}\nSink: {GetType().Name}\nMode: {RuntimeMode} / {productionStage}\nConnection: {ConnectionServiceType}\nNFC service: {productionNfcService?.GetType().Name ?? "missing"}\nNfcBridge count: {NfcBridgeCount}\nAdapter supported / enabled: {nfc?.Available} / {nfc?.Enabled}\nReader active: {diagnostics?.ReaderActive}\nNFC subscriptions: {diagnostics?.SubscriptionCount ?? 0}\nRegistration armed: {nfc?.RegistrationArmed}\nArmed space_id: {nfc?.ArmedSpaceId}\nGeneration: {nfc?.Generation}\nCallback source: {diagnostics?.LastCallbackSource ?? "none"}\nFingerprint: {nfc?.LastFingerprint}\nLast result: {nfc?.LastResult}\nPreflight: {latestPreflight?.State}\nPreflight generation: {preflightGeneration} / forced failure: {preflightDiagnostics?.DevelopmentFailureForced}\nserver_info request / response: {evidence?.ServerInfoRequestId} / {evidence?.ServerInfoResponseId}\nServer: {evidence?.Service} / {evidence?.Protocol}\nUUID: {evidence?.Uuid}\nsniffer.status request / response: {evidence?.SnifferStatusRequestId} / {evidence?.SnifferStatusResponseId}\nRound trip ms: {evidence?.RoundTripMilliseconds:0}\nLast verified UTC: {evidence?.LastVerifiedUtc}\nConfiguration: {configurationError}");
            }
            GUI.matrix = previousMatrix;
        }
    }
}
