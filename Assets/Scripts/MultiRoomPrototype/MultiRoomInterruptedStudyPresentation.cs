using System;

namespace CamDetect.MultiRoomPrototype
{
    internal sealed partial class MultiRoomFlowPresentation
    {
        private void BindInterruptedExperimentView()
        {
            var capture = coordinator.DisplayedInterruptedCapture;
            var evidence = capture?.Interruption;
            var failure = evidence?.original;
            bool archived = capture?.Phase == CapturePhase.Archived && evidence?.archived == true;
            bool stopped = capture?.InterruptedCaptureStopped == true;
            bool cleanup = capture?.SafetyCleanupPending == true;
            bool archiving = capture?.Phase == CapturePhase.Archiving;
            bool details = coordinator.InterruptedExperimentDetailsVisible;
            header.BadgeText.text = "EXPERIMENT INTERRUPTED";
            header.BackButton.interactable = false;
            SetText(state.Screen, "title", details ? "Interrupted experiment details" : "Experiment interrupted");
            string reason = string.IsNullOrWhiteSpace(failure?.message) ?
                "Original cause unavailable; last known error: " + (capture?.ErrorCode ?? "unknown") : failure.message;
            string preservation = archived ? "Recorded data has been preserved. This experiment will not resume." :
                stopped ? "Capture stopped. Evidence preservation is incomplete. This experiment will not resume." :
                "Capture shutdown is not yet confirmed. This experiment will not resume.";
            SetAnalyzedStudyBody((capture?.CaptureStartFailed == true ? "Capture could not start. No study actions began.\n" : "") + PlainInterruptionText(reason) + "\n\n" + preservation);
            string status = "Original code: " + PlainInterruptionText(failure?.code ?? "unknown") + "\nCapture stopped: " + (stopped ? "Confirmed" : "Unconfirmed") +
                "\nEvidence archive: " + (archived ? "Verified" : "Incomplete") +
                "\nRetained pending requests: " + (evidence?.pending_request_count ?? capture?.PendingCount ?? 0);
            if (evidence?.secondary.Count > 0)
                status += "\nLatest cleanup code: " + PlainInterruptionText(evidence.secondary[evidence.secondary.Count - 1].code);
            if (details)
                status = "Original code: " + PlainInterruptionText(failure?.code ?? "unknown") +
                    "\nConfirmed cause: " + PlainInterruptionText(failure?.confirmed_cause ?? "Not established") +
                    "\nOperation: " + PlainInterruptionText(failure?.operation ?? "Unavailable") +
                    "\nResponse status: " + (failure?.response_status?.ToString() ?? "Unavailable") +
                    "\nCheckpoint: " + PlainInterruptionText(failure?.checkpoint_id ?? "None") +
                    "\nSession: " + PlainInterruptionText(evidence?.server_session_id ?? "Not created") +
                    "\nLast scheduler state: " + PlainInterruptionText((string)evidence?.scheduler?["scheduler_state"] ?? "Unavailable") +
                    "\nCompleted actions: " + (evidence?.completed_actions ?? 0) +
                    "\nLocal samples / events: " + (evidence?.sample_count ?? 0) + " / " + (evidence?.event_count ?? 0) +
                    "\nCleanup diagnostics: " + (evidence?.secondary.Count ?? 0) + "\n" + status;
            SetText(state.Screen, "detail", status);
            if (details)
            {
                Primary(capture == coordinator.CaptureSession ? "Back to interrupted experiment" : "Back to new experiment", coordinator.CloseInterruptedExperimentDetails);
                footer.SecondaryButton.gameObject.SetActive(false);
            }
            else
            {
                Primary(archived ? "Start new experiment" : cleanup ? "Stopping capture and preserving data" : archiving ? "Preserving recorded data" : stopped ? "Retry preservation" : "Retry safe stop",
                    archived ? coordinator.StartNewExperimentAfterInterruption : coordinator.RetryInterruptedExperimentPreservation,
                    archived ? coordinator.CanStartNewAfterInterruption : !cleanup && !archiving);
                Secondary("View interrupted experiment details", coordinator.ViewInterruptedExperimentDetails, coordinator.HasInterruptedExperimentDetails);
            }
        }

        private static string PlainInterruptionText(string value) => (value ?? "").Replace("<", "\u2039").Replace(">", "\u203a");
    }
}
