using System;
using System.Linq;
using TMPro;

namespace CamDetect.MultiRoomPrototype
{
    internal sealed partial class MultiRoomFlowPresentation
    {
        private void BindCaptureView()
        {
            if (coordinator.ShowingInterruptedExperiment) { BindInterruptedExperimentView(); return; }
            var capture = coordinator.CaptureSession;
            var phase = capture?.Phase ?? CapturePhase.Failed;
            header.BadgeText.text = capture?.IsActive == true ? "CAPTURING · NFC" : "NFC CAPTURE VALIDATION";
            if (capture?.HasRecovery == true) header.BackButton.interactable = false;
            SetText(state.Screen, "stopSession", "Stop capture session");
            if (nfcRecoveryStop != null) nfcRecoveryStop.GetComponentInChildren<TMP_Text>().text = "Stop capture session";
            if (state.Screen == PrototypeScreen.WrongTag) Primary("Stop capture session", StopSessionEarly);
            if (state.Screen == PrototypeScreen.Welcome)
            {
                SetText(state.Screen, "body", "Register target-space tags, record NFC action timing and capture network activity. Analysis has not been run.");
                foreach (var text in screenLookup[state.Screen].GetComponentsInChildren<TMP_Text>(true))
                {
                    if (text.text == "Local action timing in memory only") text.text = "Action timing and capture validation";
                    if (text.text == "NFC device validation") text.text = "NFC capture validation";
                }
            }
            if (state.Screen == PrototypeScreen.Method) SetText(state.Screen, "body", "Use NFC doorway taps to mark instructed actions. While waiting, please stay in the safe area.");
            if (state.Screen == PrototypeScreen.Groups)
                SetText(state.Screen, "detail", string.Join("\n", state.TargetAreas.GroupBy(a => a.Group).Select(g => $"ROUND {g.Key}  {string.Join(" | ", g.Select(a => a.Name))}\n{g.Count() * coordinator.CaptureRepetitions} actions")));
            if (coordinator.CaptureRepetitionOverrideActive)
                header.BadgeText.text += $" | DEVELOPMENT: {coordinator.CaptureRepetitions} REPETITIONS";
            if (state.Screen == PrototypeScreen.Baseline && capture?.CheckpointPending == true)
                Primary("Storing checkpoint", () => { }, false);
            if (state.Screen == PrototypeScreen.ActionReady || state.Screen == PrototypeScreen.ActionActive)
                SetText(state.Screen, "actionStatus", ValidationCounters() + "\n" +
                    (capture?.Syncing == true ? "Capture active · Syncing action data" : "Capture active. After leaving, tap the same tag again."));
            if (state.Screen == PrototypeScreen.Readiness && IsCaptureStarting(phase) && !coordinator.ShowingInterruptedExperiment &&
                capture?.CheckpointPending != true && string.IsNullOrEmpty(coordinator.ConfigurationError))
            {
                // Redesign v2 (screen 12): Ready to start stays as is; the button shows the capture status with a spinner.
                string starting = phase == CapturePhase.CreatingSession ? "Creating session" :
                    phase == CapturePhase.StartingCapture ? "Starting capture" : "Checking session readiness";
                footer.SecondaryButton.gameObject.SetActive(false);
                Primary(starting, () => { }, false);
                SetPrimaryBusy(true);
            }
            else if (state.Screen == PrototypeScreen.Readiness)
            {
                bool recovering = phase == CapturePhase.Recovery;
                bool emergency = capture?.CanStopSafely == true;
                bool idle = phase == CapturePhase.Idle || phase == CapturePhase.Failed;
                bool checkpointPending = capture?.CheckpointPending == true;
                bool configurationFailed = !string.IsNullOrEmpty(coordinator.ConfigurationError);
                string status = checkpointPending ? "Storing checkpoint" : phase == CapturePhase.CreatingSession ? "Creating session" : phase == CapturePhase.StartingCapture ? "Starting capture" :
                    phase == CapturePhase.StoppingCapture ? "Stopping capture" : phase == CapturePhase.Synchronizing ? "Syncing action data" :
                    phase == CapturePhase.Verifying || phase == CapturePhase.Finalizing || phase == CapturePhase.Aborting ? "Confirming stored data" :
                    phase == CapturePhase.Archiving ? "Keeping unfinished experiment" :
                    phase == CapturePhase.RecoveringServer || phase == CapturePhase.RecoveringSession || phase == CapturePhase.RecoveringCapture ? "Checking recovery state" : "Checking session readiness";
                SetText(state.Screen, "title", configurationFailed || recovering ? "Capture session recovery" : idle ? "Ready for NFC capture validation" : status);
                SetText(state.Screen, "body", configurationFailed ? coordinator.ConfigurationError : recovering && capture.CaptureStartFailed ?
                    "Capture startup failed before any study actions began. Confirm capture has stopped and close this failed session before starting a new experiment." :
                    recovering ? "This device holds an interrupted experiment. Keep it and start a new experiment, or explicitly synchronize its retained data. The interrupted recording cannot continue as one study." :
                    checkpointPending ? "Keep the space quiet while the checkpoint is stored. The next action will be available after acknowledgement." :
                    !coordinator.CaptureCheckpointsSupported ? "Checkpoint support unavailable on detector." :
                    "Capture and NFC action data will be stored. Analysis will not run in this validation stage.");
                SetText(state.Screen, "detail", recovering ? $"Capture stopped is unconfirmed: {capture.CaptureMayBeRunning}\nPending uploads: {capture.PendingCount}\nRecovery code: {capture.ErrorCode}\n{capture.SafetyRecoveryMessage}" :
                    $"Real preflight ready: {coordinator.CanContinueFromConnection}\nProtocol v2 supported: {coordinator.CaptureV2Supported}\nCapture without analysis supported: {coordinator.CaptureWithoutAnalysisSupported}\nCapture-only gateway: {coordinator.CaptureOnly}\nNFC available/enabled: {coordinator.Nfc?.Available}/{coordinator.Nfc?.Enabled}\nSelected target tags: {state.TargetAreas.Count(a => coordinator.Nfc?.Registry.Has(a.Id) == true)}/{state.TargetCount}\n{(idle ? "Capture must be stopped before startup" : status)}\nPending uploads: {capture?.PendingCount ?? 0}");
                Primary(emergency ? "Stop capture safely" : recovering ? "Resume synchronization" : idle ? "Start capture session" : status,
                    emergency ? coordinator.StopCaptureSafely : recovering ? coordinator.ResumeCaptureSynchronization : StartPreviewSession, emergency || (recovering && capture.CanRecover) || (idle && !configurationFailed && coordinator.CanStartCapture));
                if (recovering && !emergency && capture.CanKeepUnfinishedAndStartNew)
                    Secondary("Keep unfinished experiment and start new", coordinator.KeepUnfinishedExperimentAndStartNew, true);
                else if (recovering && !emergency) Secondary("Stop capture and abort", coordinator.AbortCaptureRecovery, capture.CanAbortRecovery);
                else footer.SecondaryButton.gameObject.SetActive(false);
            }
            if (state.Screen == PrototypeScreen.Complete)
            {
                bool finalized = phase == CapturePhase.Completed && !string.IsNullOrEmpty(capture?.ServerSessionId) && capture.SessionFinalized && capture.CaptureStopped;
                bool completed = finalized && coordinator.DeviceTotalActions > 0 && capture.CompletedActions == coordinator.DeviceTotalActions &&
                    capture.CheckpointCount > 0 && capture.CheckpointCount == MultiRoomProductionStudySchedule.ExpectedCheckpointCount(coordinator.DeviceTotalActions);
                bool startupFailed = capture?.CaptureStartFailed == true;
                SetText(state.Screen, "eyebrow", startupFailed ? "CAPTURE START FAILED" : completed ? "CAPTURE SESSION COMPLETE" : finalized ? "CAPTURE SESSION STOPPED" : "CAPTURE SESSION RECOVERY");
                SetText(state.Screen, "title", startupFailed ? "Capture could not start" : completed ? "Multi-room capture completed" : finalized ? "Capture session stopped" : phase == CapturePhase.Aborted ? "Capture session aborted" : "Capture completion could not be confirmed");
                SetText(state.Screen, "body", startupFailed ? CaptureStartFailureMessage : completed ? "The network capture and action signals were stored successfully.\nAnalysis has not been run." : finalized ?
                    "Capture stopped and the recorded action data was stored. Analysis has not been run." : "Stored session and capture status must be confirmed before completion. Analysis has not been run.");
                SetText(state.Screen, "detail", $"Target spaces: {capture?.Vectors.Channels.Count ?? 0}\nCompleted actions: {capture?.CompletedActions ?? 0}\nCheckpoints: {capture?.CheckpointCount ?? 0}\nUploaded action samples: {capture?.UploadedActionSampleCount ?? 0}\nEvents: {capture?.EventCount ?? 0}\nCapture stopped: {(capture?.CaptureStopped == true ? "Yes" : "Unconfirmed")}\nSession finalized: {(capture?.SessionFinalized == true ? "Yes" : "Unconfirmed")}");
                footer.PrimaryButton.gameObject.SetActive(false);
                footer.SecondaryButton.gameObject.SetActive(false);
                // Redesign v2 (screen 18c, 19a): validation build shows the summary strip and details, no results.
                BindCompleteView(startupFailed ? StatusKind.Failed : completed ? StatusKind.Success : StatusKind.Stopped,
                    startupFailed ? "Capture couldn't start" : completed ? "Capture complete" : finalized ? "Capture stopped" : "Capture not confirmed",
                    startupFailed ? "No study actions began, so nothing was lost." : completed ? "All data was saved. Analysis has not been run." :
                        finalized ? "The recorded data was saved. Analysis has not been run." : "The stored session and capture still need to be confirmed. Analysis has not been run.",
                    startupFailed ? (int?)null : capture?.Vectors.Channels.Count ?? 0, capture?.CompletedActions ?? 0, state.RoundCount,
                    false, startupFailed, startupFailed ? "Error details" : "Capture details");
                SetTarget(state.Screen, "completeNote", false);
            }
        }
        private const string CaptureStartFailureMessage = "The detector could not start network capture. No study actions began.\nCheck the detector's capture startup error before starting a new experiment.\nError code: CAPTURE_START_FAILED";
    }
}
