using System;
using System.Linq;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    public abstract partial class MultiRoomFlowControllerCore
    {
        [SerializeField] private MonoBehaviour productionSessionService;
        [SerializeField, Range(1, 4)] private int captureValidationRepetitions = MultiRoomProductionStudySchedule.DefaultActionsPerTarget;
        [SerializeField] private bool allowCaptureRepetitionOverride;
        [SerializeField, Min(0)] private float endPadding = StudyCheckpointTiming.PhaseEndDelaySeconds;
        [SerializeField, Min(0)] private float postActionAlgoDelay = StudyCheckpointTiming.PostActionDelaySeconds;
        private MultiRoomCaptureSession captureSession;
        private string captureDetectedSpace, captureTransitSpace;
        private bool checkpointAdvancePending;
        public bool IsNfcCaptureValidation => RuntimeMode == MultiRoomRuntimeMode.Production && productionStage == MultiRoomProductionStage.NfcSessionCaptureValidation;
        public MultiRoomCaptureSession CaptureSession => captureSession;
        public MonoBehaviour ProductionSessionService => productionSessionService;
        public bool CaptureRepetitionOverrideActive => (Application.isEditor || Debug.isDebugBuild) && allowCaptureRepetitionOverride &&
            captureValidationRepetitions != MultiRoomProductionStudySchedule.DefaultActionsPerTarget;
        public int CaptureRepetitions => CaptureRepetitionOverrideActive ? Mathf.Clamp(captureValidationRepetitions, 1, 4) : MultiRoomProductionStudySchedule.DefaultActionsPerTarget;
        public bool CheckpointSchedulingEnabled => UsesCaptureSession;
        public bool CaptureV2Supported => (productionConnectionService as IMultiRoomPreflightDiagnostics)?.Evidence.ProtocolV2Supported == true;
        public bool CaptureCheckpointsSupported => (productionConnectionService as IMultiRoomPreflightDiagnostics)?.Evidence.CheckpointsSupported == true;
        public bool CaptureWithoutAnalysisSupported => (productionConnectionService as IMultiRoomPreflightDiagnostics)?.Evidence.CaptureWithoutAnalysisSupported == true;
        public bool CaptureOnly => (productionConnectionService as IMultiRoomPreflightDiagnostics)?.Evidence.CaptureOnly == true;
        public bool CanStartCapture => IsNfcCaptureValidation && CanStartNfcTest && CaptureV2Supported && CaptureCheckpointsSupported && CaptureWithoutAnalysisSupported && CaptureOnly && !state.ActionActive && CaptureSession != null && !CaptureSession.HasRecovery && !CaptureSession.Interrupted;
        public string DetectedNfcSpaceId => IsNfcCaptureValidation && state.Screen == PrototypeScreen.WrongTag ? captureDetectedSpace : nfc?.Machine.DetectedId;

        public void ConfigureCaptureValidation(MonoBehaviour service, int repetitions = MultiRoomProductionStudySchedule.DefaultActionsPerTarget)
        {
            if (RuntimeMode != MultiRoomRuntimeMode.Production) throw new InvalidOperationException("CAPTURE_REQUIRES_PRODUCTION");
            productionStage = MultiRoomProductionStage.NfcSessionCaptureValidation;
            productionSessionService = service; captureValidationRepetitions = Mathf.Clamp(repetitions, 1, 4);
            allowCaptureRepetitionOverride = captureValidationRepetitions != MultiRoomProductionStudySchedule.DefaultActionsPerTarget;
            if (initialized) { sessionService = CreateSessionService(); BindCaptureService(); }
        }
        private void BindCaptureService()
        {
            if (!UsesCaptureSession) return;
            if (captureSession != null)
            { captureSession.Changed -= HandleCaptureState; captureSession.StudyAnalysisReceived -= HandleStudyAnalysis; captureSession.CheckpointDeferred -= HandleStudyCheckpointDeferred; }
            if (!(sessionService is IMultiRoomCaptureSessionService service)) { configurationError = "Missing production capture session service."; return; }
            captureSession = service.Session;
            captureSession.Changed += HandleCaptureState;
            if (IsNfcAnalyzedStudy) BindAnalyzedCapture();
            if (captureSession.Interrupted) HandleInterruptedCaptureState();
            else if (captureSession.HasRecovery) state.Screen = PrototypeScreen.Readiness;
        }
        private bool StartCaptureValidation(out string error)
        {
            SyncNfcRegistry();
            if (!CanStartCapture) { error = !CaptureCheckpointsSupported ? "Checkpoint support unavailable on detector." : "Pass real v2 preflight and register every selected target tag before starting."; return false; }
            if (!state.TryBuildGroups(out error)) return false;
            deviceSchedule = MultiRoomProductionStudySchedule.TargetOrder(state, CaptureRepetitions);
            deviceAction = 0; checkpointAdvancePending = false; captureDetectedSpace = captureTransitSpace = null;
            CancelNfcOperation();
            captureSession.ConfigureCheckpointTiming(endPadding, postActionAlgoDelay);
            if (!captureSession.TryStart(state, CaptureRepetitions, MultiRoomBuildIdentity.Current.build_id, MultiRoomBuildIdentity.Current.git_commit)) { error = "Session startup is unavailable."; return false; }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[MultiRoomSchedule] targets={state.TargetCount} repetitions_per_target={CaptureRepetitions} total_actions={deviceSchedule.Length} expected_checkpoints={MultiRoomProductionStudySchedule.ExpectedCheckpointCount(deviceSchedule.Length)}", this);
#endif
            error = ""; DeviceChanged?.Invoke(); return true;
        }
        private void HandleCaptureState()
        {
            if (captureSession?.Interrupted == true) { HandleInterruptedCaptureState(); return; }
            if (IsNfcAnalyzedStudy) { HandleAnalyzedCaptureState(); return; }
            if (!IsNfcCaptureValidation) return;
            if (captureSession.IsActive && checkpointAdvancePending && captureSession.CheckpointPending)
            { deviceRunning = false; state.ActionActive = false; state.Screen = PrototypeScreen.Readiness; }
            else if (captureSession.Phase == CapturePhase.Active && !deviceRunning && !captureSession.IsCompleting)
            { checkpointAdvancePending = false; deviceRunning = true; recoveryPending = false; ApplyCaptureProgress(PrototypeScreen.Baseline); }
            else if (captureSession.Phase == CapturePhase.Completed || captureSession.Phase == CapturePhase.Aborted)
            {
                deviceRunning = false; state.ActionActive = false;
                if (string.IsNullOrWhiteSpace(captureSession.ServerSessionId))
                { configurationError = "Capture completion requires a server session. Return to readiness and retry."; state.Screen = PrototypeScreen.Readiness; }
                else state.Screen = PrototypeScreen.Complete;
            }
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
        {
            captureSession?.SetContext(state.CurrentRound, state.CurrentRepetition, deviceAction + 1, state.MistakeCount, state.ActiveArea?.Id, nfc?.Machine.DetectedId);
            UpdateInterruptionSchedulerSnapshot();
        }
        private bool HandleCaptureNfc(string result)
        {
            // Stale action callbacks during startup, checkpoint waits, or cleanup
            // must never fall through into the local device-validation completion path.
            if (!deviceRunning || captureSession == null || captureSession.Interrupted) return result == "action_started" || result == "action_finished";
            CaptureContext();
            if (result == "action_started")
            {
                captureSession.SetActive(nfc.Machine.ExpectedId); captureSession.Observe(result);
                if (!captureSession.IsActive) return true;
                state.ActionActive = true; state.Screen = PrototypeScreen.ActionActive;
            }
            else if (result == "action_finished")
            {
                // Only successful target exits increment the global action ordinal.
                // Groups retain their target order but never determine eligibility.
                string checkpointType = MultiRoomProductionStudySchedule.CheckpointType(deviceAction + 1);
                captureSession.SetActive(null); captureSession.Observe(result); captureSession.ActionCompleted();
                if (!captureSession.IsActive) return true;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                float delay = checkpointType == "phase_end" ? endPadding : checkpointType == "post_action" ? postActionAlgoDelay : 0;
                Debug.Log($"[MultiRoomSchedule] completed_action={deviceAction + 1}/{deviceSchedule.Length} space_id={state.ActiveArea.Id} repetition={state.CurrentRepetition}/{CaptureRepetitions} checkpoint_due={(checkpointType != null ? "true" : "false")} delay={delay.ToString(System.Globalization.CultureInfo.InvariantCulture)}", this);
#endif
                state.ActionActive = false; deviceAction++;
                if (deviceAction == deviceSchedule.Length)
                { deviceRunning = false; captureSession.Finish(false); }
                else if (captureSession.CheckpointPending)
                {
                    checkpointAdvancePending = true; deviceRunning = false;
                    CancelNfcOperation(); state.Screen = PrototypeScreen.Readiness;
                }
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
            if (captureSession.Interrupted) { RetryInterruptedExperimentPreservation(); return; }
            if (captureSession.IsActive)
            { CaptureContext(); CancelNfcOperation(); deviceRunning = false; state.ActionActive = false; captureSession.Finish(true); }
            else if (captureSession.Phase == CapturePhase.Recovery) captureSession.Recover(true);
        }
        public void StopCaptureSafely() { captureSession?.StopCaptureSafely(); RefreshPresentation(); }
        public void ResumeCaptureSynchronization()
        { if (captureSession?.Interrupted == true) RetryInterruptedExperimentPreservation(); else captureSession?.Recover(false); RefreshPresentation(); }
        public void AbortCaptureRecovery()
        { if (captureSession?.Interrupted == true) RetryInterruptedExperimentPreservation(); else captureSession?.Recover(true); RefreshPresentation(); }
        public void KeepUnfinishedExperimentAndStartNew()
        {
            if (captureSession?.Interrupted == true) { StartNewExperimentAfterInterruption(); return; }
            captureSession?.TryKeepUnfinishedAndStartNew(() =>
            {
                CancelNfcOperation(); deviceRunning = false; state.ActionActive = false;
                AdaptiveStudy = null; adaptiveRounds = null; checkpointAdvancePending = false;
                BindCaptureService(); state.Screen = PrototypeScreen.Readiness;
                // Return to fresh readiness: the ordinary Start button creates
                // distinct client/server IDs and starts a full new cooldown.
                RefreshPresentation(); DeviceChanged?.Invoke();
            });
            RefreshPresentation();
        }
        private bool AllowCaptureNavigation(PrototypeScreen destination)
        {
            if (captureSession?.Interrupted == true) return false;
            if (destination == PrototypeScreen.Complete && string.IsNullOrWhiteSpace(captureSession?.ServerSessionId))
            {
                configurationError = "Capture completion requires a server session. Return to readiness and retry.";
                state.Screen = PrototypeScreen.Readiness; DeviceChanged?.Invoke(); return false;
            }
            if (captureSession == null || !captureSession.HasRecovery) return true;
            if (checkpointAdvancePending || captureSession.CheckpointPending) return false;
            if (captureSession.IsActive && !captureSession.IsCompleting && (destination == PrototypeScreen.Baseline || destination == PrototypeScreen.ActionReady || destination == PrototypeScreen.ActionActive || destination == PrototypeScreen.WrongTag)) return true;
            return false;
        }
    }
}
