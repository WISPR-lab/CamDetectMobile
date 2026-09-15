using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public abstract partial class MultiRoomFlowControllerCore
    {
        private MultiRoomCaptureSession lastInterruptedCapture;
        private bool interruptedDetailsVisible;
        private string lastInterruptionSchedulerSnapshot;
        public bool ShowingInterruptedExperiment => UsesCaptureSession &&
            (captureSession?.Interrupted == true || interruptedDetailsVisible);
        public bool HasInterruptedExperimentDetails => lastInterruptedCapture?.Interruption != null;
        public bool InterruptedExperimentDetailsVisible => interruptedDetailsVisible;
        public MultiRoomCaptureSession DisplayedInterruptedCapture => captureSession?.Interrupted == true ? captureSession : lastInterruptedCapture;
        public bool CanStartNewAfterInterruption => captureSession?.Interrupted == true &&
            captureSession.Phase == CapturePhase.Archived && captureSession.InterruptedCaptureStopped &&
            !captureSession.InterruptionPreservationFailed && !string.IsNullOrEmpty(captureSession.Interruption?.archive_path);

        private void HandleInterruptedCaptureState()
        {
            lastInterruptedCapture = captureSession;
            deviceRunning = false; recoveryPending = false; checkpointAdvancePending = false;
            state.ActionActive = false;
            AdaptiveStudy?.Interrupt(captureSession.Interruption?.original?.code ?? captureSession.ErrorCode);
            CancelNfcOperation();
            state.Screen = PrototypeScreen.Readiness;
            DeviceChanged?.Invoke();
        }

        public void RetryInterruptedExperimentPreservation()
        {
            // A stale serialized/programmatic recovery command may only request
            // independent cleanup. It can never reopen ordinary dispatch.
            if (captureSession?.Interrupted == true && captureSession.Phase != CapturePhase.Archived)
                captureSession.RetryInterruptedPreservation();
            RefreshPresentation();
        }

        public void StartNewExperimentAfterInterruption()
        {
            if (!CanStartNewAfterInterruption) return;
            lastInterruptedCapture = captureSession;
            interruptedDetailsVisible = false;
            CancelNfcOperation(); deviceRunning = recoveryPending = checkpointAdvancePending = false;
            state.ResetArchivedExperimentProgress(); deviceAction = 0; deviceSchedule = Array.Empty<string>();
            AdaptiveStudy = null; adaptiveRounds = null; lastStudyViewKey = null;
            studyRound = studyPhase = studyRoundStart = studyPhaseStart = 0;
            activeStudyStart = uncertainStudyStart = -1; recordedStudyContinuations = 0;
            validStudyWindows.Clear(); invalidStudyWindows = new JArray();
            lastInterruptionSchedulerSnapshot = null; studyQuality = "No analysis yet";
            ClearStudyResults();
            // Only this explicit action obtains the service's fresh Idle object.
            // A separate normal Start creates new IDs and new timing anchors.
            BindCaptureService();
            state.Screen = CanContinueFromConnection ? PrototypeScreen.Readiness : PrototypeScreen.Connection;
            RefreshPresentation(); DeviceChanged?.Invoke();
        }

        public void ViewInterruptedExperimentDetails()
        {
            if (!HasInterruptedExperimentDetails || (captureSession?.IsActive == true)) return;
            interruptedDetailsVisible = true; state.Screen = PrototypeScreen.Readiness;
            RefreshPresentation();
        }

        public void CloseInterruptedExperimentDetails()
        {
            interruptedDetailsVisible = false;
            state.Screen = captureSession?.Interrupted == true || CanContinueFromConnection ? PrototypeScreen.Readiness : PrototypeScreen.Connection;
            RefreshPresentation();
        }

        private void UpdateInterruptionSchedulerSnapshot()
        {
            if (!UsesCaptureSession || captureSession == null || captureSession.Interrupted) return;
            var study = AdaptiveStudy;
            if (study?.State == AdaptiveStudyState.Interrupted) return; // Retain the last useful state.
            var snapshot = new JObject {
                ["scheduler_state"] = study?.State.ToString() ?? captureSession.Phase.ToString(),
                ["round_index"] = study?.CurrentRound.RoundId ?? state.CurrentRound,
                ["phase_index"] = study?.PhaseIndex ?? 0,
                ["repetition_index"] = study?.RepetitionIndex ?? state.CurrentRepetition,
                ["global_action_id"] = study?.GlobalActionId ?? deviceAction + 1,
                ["space_id"] = study?.CurrentSpaceId ?? state.ActiveArea?.Id,
                ["active_space_id"] = study?.ActiveSpaceId,
                ["interval_seconds"] = study?.IntervalSeconds ?? 0,
                ["completed_actions"] = study?.CompletedActions.Count ?? deviceAction,
                ["retry_required"] = study?.RetryRequired ?? false,
                ["scoped_partial_results"] = new JArray(scopedStudyResults.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value.DeepClone())) };
            if (study != null && !double.IsNaN(study.Deadline) && !double.IsInfinity(study.Deadline))
                snapshot["deadline_monotonic_ms"] = (long)(study.Deadline * 1000);
            string serialized = snapshot.ToString(Formatting.None);
            if (serialized == lastInterruptionSchedulerSnapshot) return;
            lastInterruptionSchedulerSnapshot = serialized;
            snapshot["observed_unix_ms"] = StudyUtc;
            captureSession.SetInterruptionSchedulerSnapshot(snapshot);
        }
    }
}
