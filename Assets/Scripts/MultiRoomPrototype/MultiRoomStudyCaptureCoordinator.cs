using System;
using System.Linq;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    public abstract partial class MultiRoomFlowControllerCore
    {
        [SerializeField] private MonoBehaviour productionSessionService;
        [SerializeField, Range(1, 4)] private int captureValidationRepetitions = 1;
        [SerializeField, Min(0)] private float endPadding = StudyCheckpointTiming.PhaseEndDelaySeconds;
        [SerializeField, Min(0)] private float postActionAlgoDelay = StudyCheckpointTiming.PostActionDelaySeconds;
        private MultiRoomCaptureSession captureSession;
        private string captureDetectedSpace, captureTransitSpace;
        public bool IsNfcCaptureValidation => RuntimeMode == MultiRoomRuntimeMode.Production && productionStage == MultiRoomProductionStage.NfcSessionCaptureValidation;
        public MultiRoomCaptureSession CaptureSession => captureSession;
        public MonoBehaviour ProductionSessionService => productionSessionService;
        public int CaptureRepetitions => Mathf.Clamp(captureValidationRepetitions, 1, 4);
        public bool CaptureV2Supported => (productionConnectionService as IMultiRoomPreflightDiagnostics)?.Evidence.ProtocolV2Supported == true;
        public bool CaptureWithoutAnalysisSupported => (productionConnectionService as IMultiRoomPreflightDiagnostics)?.Evidence.CaptureWithoutAnalysisSupported == true;
        public bool CaptureOnly => (productionConnectionService as IMultiRoomPreflightDiagnostics)?.Evidence.CaptureOnly == true;
        public bool CanStartCapture => IsNfcCaptureValidation && CanStartNfcTest && CaptureV2Supported && CaptureWithoutAnalysisSupported && CaptureOnly && !state.ActionActive && CaptureSession != null && !CaptureSession.HasRecovery;
        public string DetectedNfcSpaceId => IsNfcCaptureValidation && state.Screen == PrototypeScreen.WrongTag ? captureDetectedSpace : nfc?.Machine.DetectedId;

        public void ConfigureCaptureValidation(MonoBehaviour service, int repetitions = 1)
        {
            if (RuntimeMode != MultiRoomRuntimeMode.Production) throw new InvalidOperationException("CAPTURE_REQUIRES_PRODUCTION");
            productionStage = MultiRoomProductionStage.NfcSessionCaptureValidation;
            productionSessionService = service; captureValidationRepetitions = Mathf.Clamp(repetitions, 1, 4);
            if (initialized) { sessionService = CreateSessionService(); BindCaptureService(); }
        }
        private void BindCaptureService()
        {
            if (!IsNfcCaptureValidation) return;
            if (captureSession != null) captureSession.Changed -= HandleCaptureState;
            if (!(sessionService is IMultiRoomCaptureSessionService service)) { configurationError = "Missing production capture session service."; return; }
            captureSession = service.Session;
            captureSession.Changed += HandleCaptureState;
            if (captureSession.HasRecovery) state.Screen = PrototypeScreen.Readiness;
        }
        private bool StartCaptureValidation(out string error)
        {
            SyncNfcRegistry();
            if (!CanStartCapture) { error = "Pass real v2 preflight and register every selected target tag before starting."; return false; }
            if (!state.TryBuildGroups(out error)) return false;
            deviceSchedule = state.TargetAreas.OrderBy(a => a.Group).ThenBy(a => a.Id, StringComparer.Ordinal)
                .SelectMany(a => Enumerable.Repeat(a.Id, CaptureRepetitions)).ToArray();
            deviceAction = 0; captureDetectedSpace = captureTransitSpace = null;
            CancelNfcOperation();
            captureSession.ConfigureCheckpointTiming(endPadding, postActionAlgoDelay);
            if (!captureSession.TryStart(state, CaptureRepetitions, MultiRoomBuildIdentity.Current.build_id, MultiRoomBuildIdentity.Current.git_commit)) { error = "Session startup is unavailable."; return false; }
            error = ""; DeviceChanged?.Invoke(); return true;
        }
        private void HandleCaptureState()
        {
            if (!IsNfcCaptureValidation) return;
            if (captureSession.Phase == CapturePhase.Active && !deviceRunning && !captureSession.IsCompleting)
            { deviceRunning = true; recoveryPending = false; ApplyCaptureProgress(PrototypeScreen.Baseline); }
            else if (captureSession.Phase == CapturePhase.Completed || captureSession.Phase == CapturePhase.Aborted)
            { deviceRunning = false; state.ActionActive = false; state.Screen = PrototypeScreen.Complete; }
            else if (captureSession.Phase != CapturePhase.Active || captureSession.IsCompleting)
            {
                deviceRunning = false; state.ActionActive = false;
                state.Screen = PrototypeScreen.Readiness;
                nfc?.Cancel();
            }
            DeviceChanged?.Invoke();
        }
        private void ApplyCaptureProgress(PrototypeScreen screen)
        {
            string id = deviceSchedule[Math.Min(deviceAction, deviceSchedule.Length - 1)];
            state.SetDeviceValidationProgress(id, deviceAction % CaptureRepetitions + 1, deviceAction, screen);
            CaptureContext();
        }
        private void CaptureContext()
        { captureSession?.SetContext(state.CurrentRound, state.CurrentRepetition, deviceAction + 1, state.MistakeCount, state.ActiveArea?.Id, nfc?.Machine.DetectedId); }
        private bool HandleCaptureNfc(string result)
        {
            if (!deviceRunning || captureSession == null) return false;
            CaptureContext();
            if (result == "action_started")
            {
                captureSession.SetActive(nfc.Machine.ExpectedId); captureSession.Observe(result);
                if (!captureSession.IsActive) return true;
                state.ActionActive = true; state.Screen = PrototypeScreen.ActionActive;
            }
            else if (result == "action_finished")
            {
                // A legacy phase maps to a graph-assigned target group (round): all
                // target spaces in that group, each with its configured repetitions.
                // First block: only its final completion. Later blocks: every action.
                bool phaseEnd = deviceAction + 1 == deviceSchedule.Length ||
                    state.FindArea(deviceSchedule[deviceAction + 1]).Group != state.CurrentRound;
                bool firstPhase = state.CurrentRound == state.FindArea(deviceSchedule[0]).Group;
                string checkpointType = phaseEnd ? "phase_end" : firstPhase ? null : "post_action";
                captureSession.SetActive(null); captureSession.Observe(result); captureSession.ActionCompleted(checkpointType);
                if (!captureSession.IsActive) return true;
                state.ActionActive = false; deviceAction++;
                if (deviceAction == deviceSchedule.Length)
                { deviceRunning = false; captureSession.Finish(false); }
                else ApplyCaptureProgress(PrototypeScreen.Baseline);
            }
            else if (result == "wrong_registered_tag" || result == "unknown_tag")
            {
                captureDetectedSpace = nfc.Machine.DetectedId;
                captureSession.SetActive(null); captureSession.Observe(result);
                if (state.FindArea(captureDetectedSpace)?.IsTransit == true)
                { captureSession.Observe(captureTransitSpace == captureDetectedSpace ? "transit_finished" : "transit_started"); captureTransitSpace = captureTransitSpace == captureDetectedSpace ? null : captureDetectedSpace; }
                nfc.Cancel(); state.ActionActive = false; state.Screen = PrototypeScreen.WrongTag;
            }
            else if (result == "nfc_failed" || result == "nfc_disabled" || result == "nfc_unavailable" || result == "reader_start_timeout")
            { captureSession.Interrupt(result); }
            else if (result == "action_window_opened" || result == "duplicate_scan_ignored") captureSession.Observe(result);
            else return false;
            LogDevice(result); DeviceChanged?.Invoke(); return true;
        }
        private void ReportCaptureMistake()
        {
            if (!deviceRunning) return;
            CaptureContext(); captureSession.SetActive(null); captureSession.Observe("mistake_reported");
            CancelNfcOperation(MultiRoomNfcState.MistakeRecovery); state.ReportMistake();
            CaptureContext(); captureSession.Observe("action_reset"); state.Screen = PrototypeScreen.ActionReady;
            OpenExpectedNfcAction(); DeviceChanged?.Invoke();
        }
        private void StopCaptureValidation()
        {
            if (captureSession == null) return;
            if (captureSession.IsActive)
            { CaptureContext(); CancelNfcOperation(); deviceRunning = false; state.ActionActive = false; captureSession.Finish(true); }
            else if (captureSession.Phase == CapturePhase.Recovery) captureSession.Recover(true);
        }
        public void StopCaptureSafely() { captureSession?.StopCaptureSafely(); RefreshPresentation(); }
        public void ResumeCaptureSynchronization() { captureSession?.Recover(false); RefreshPresentation(); }
        public void AbortCaptureRecovery() { captureSession?.Recover(true); RefreshPresentation(); }
        private bool AllowCaptureNavigation(PrototypeScreen destination)
        {
            if (captureSession == null || !captureSession.HasRecovery) return true;
            if (captureSession.IsActive && !captureSession.IsCompleting && (destination == PrototypeScreen.Baseline || destination == PrototypeScreen.ActionReady || destination == PrototypeScreen.ActionActive || destination == PrototypeScreen.WrongTag)) return true;
            return false;
        }
    }
}
