using System;
using System.Linq;

namespace CamDetect.MultiRoomPrototype
{
    internal sealed partial class MultiRoomFlowPresentation
    {
        private void BindAnalyzedStudyView()
        {
            if (coordinator.ShowingInterruptedExperiment) return;
            var capture = coordinator.CaptureSession; var study = coordinator.AdaptiveStudy;
            header.BadgeText.text = "MULTI-ROOM STUDY";
            const string classifiers = "Implemented classifier: ClfSpike. ClfSeq is not implemented (neutral placeholder). Analysis policy 2.";
            if (state.Screen == PrototypeScreen.Welcome)
                SetText(state.Screen, "body", "Register the target-space NFC tags. Follow the round graph while network capture and background analysis run.");
            if (state.Screen == PrototypeScreen.Method) SetText(state.Screen, "body", "Use NFC doorway taps to mark instructed actions. While waiting, please stay in the safe area.");
            // Redesign v2: the Rounds screen (Groups) shows its own round list and study details from BindGroups.
            if (state.Screen == PrototypeScreen.Readiness && (capture?.Phase == CapturePhase.Idle || capture?.Phase == CapturePhase.Failed))
            {
                SetText(state.Screen, "title", "Ready to start");
                SetText(state.Screen, "body", coordinator.AnalyzedStudySupported ? ReadyBodyText() : "Analyzed study support unavailable on detector.");
                SetText(state.Screen, "detail", "Timing phases: 30 / 60 / 120 / 240 seconds\nFour valid actions per unresolved ROI per phase\nInitial and inter-phase cooldown: 300 seconds\nReview every round in the graph. Waiting compliance is instructed and assumed; exact location is not measured.");
                Primary("Start study session", StartPreviewSession, coordinator.CanStartAnalyzedStudy);
                if (coordinator.HasInterruptedExperimentDetails)
                    Secondary("View interrupted experiment details", coordinator.ViewInterruptedExperimentDetails, true);
            }
            if (capture?.IsActive == true && study != null)
            {
                header.BackButton.gameObject.SetActive(false);
                string Name(string id) => state.FindArea(id)?.Name ?? id;
                string target = study.CurrentSpaceId;
                // Sentence case, one fact per line (Study details / Session details read these).
                string details = $"Round {study.CurrentRound.RoundId}: {string.Join(", ", study.CurrentRound.TargetSpaceIds.Select(Name))}\nTiming phase {study.PhaseIndex} · idle {study.IntervalSeconds} s\n" +
                    $"Current / next target: {(target == null ? "Finishing recorded data" : Name(target))}\nRepetition {Math.Max(1, study.RepetitionIndex)} of {MultiRoomAnalyzedStudyBuildProfile.ValidActionsPerRoi}\n" +
                    $"Safe area this round: {string.Join(", ", study.CurrentRound.SafeSpaceIds.Select(Name))}\n" +
                    $"Waiting compliance is assumed; exact location is unknown.\n{coordinator.StudyQuality}\n" +
                    (string.IsNullOrEmpty(capture.CheckpointPreparationStatus) ? "" : capture.CheckpointPreparationStatus + "\n") + classifiers;
                if (state.Screen == PrototypeScreen.Readiness)
                {
                    SetText(state.Screen, "title", "Wait in the safe area");
                    bool analysisFailed = coordinator.HasCurrentStudyAnalysisFailure;
                    double remaining = Math.Ceiling(study.RemainingSeconds);
                    string analysisState = capture.HasPendingStudyAnalysis ? "Analysis running" : coordinator.StudyAnalysisStatus;
                    string clockText = ((int)remaining / 60).ToString("D2") + ":" + ((int)remaining % 60).ToString("D2");
                    string timing = study.State == AdaptiveStudyState.ObservationTail ? "Finishing the action observation tail: " + clockText + ".\n" :
                        "Phase " + study.PhaseIndex + " \u2014 next action in " + clockText + "\n";
                    string guidance = coordinator.StudyRetryRequired ?
                        "The reported mistake remains in the data. Use Retry action to restart the required waiting period from the retry time before another tap." :
                        analysisFailed ? "More evidence needed: analysis is unavailable for the affected target. Please stay in the safe area." :
                        study.AnalysisBlockReason != null ? "More evidence needed: " + study.AnalysisBlockReason + ". This does not resolve the round." :
                        "The next action opens automatically at its scheduled time. Analysis continues in the background.";
                    string statusText = MultiRoomSpaceGraphModel.WaitingHint + "\n" + timing +
                        (study.WaitingReason == "first_roi_clean_baseline" ? "The first action in this ROI requires a clean 90-second baseline.\n" : "") +
                        guidance + "\n\n" + analysisState + "\n" +
                        (string.IsNullOrEmpty(capture.CheckpointPreparationStatus) ? "" : capture.CheckpointPreparationStatus + "\n") +
                        (!capture.StudyTimingReady ? "Checking timing\u2014please keep waiting.\n" : "") +
                        coordinator.StudyResultsWaitingSummary +
                        (string.IsNullOrEmpty(coordinator.StudyResultNextStep) ? "" : "\n" + coordinator.StudyResultNextStep);
                    // Redesign v2 (part 2): the full status text stays in "detail" (kept for diagnostics and tests);
                    // participants see the waiting view and the Session details sheet.
                    SetText(state.Screen, "detail", statusText + "\n\n" + details);
                    // Session details (14) carries the full testing info: status, counters and round details.
                    string sessionInfo = statusText + "\n\n" +
                        $"Global action {study.GlobalActionId}\nCompleted valid actions {capture.CompletedActions}\n" +
                        $"Checkpoints {capture.CheckpointCount}\nSession {capture.ServerSessionId}\n\n" + details;
                    BindWaitingView(study, capture, sessionInfo, classifiers);
                    if (coordinator.StudyRetryRequired) Primary("Retry action", coordinator.RetryStudyAction);
                    // "View space graph" removed: the round map and its own toggle already show the graph.
                    else footer.PrimaryButton.gameObject.SetActive(false);
                    Secondary("Stop study safely", StopSessionEarly, true);
                }
                if (state.Screen == PrototypeScreen.ActionReady || state.Screen == PrototypeScreen.ActionActive)
                {
                    // Redesign v2 (screen 15): the top bar shows "Action N of 4" (set in BindActionScreen);
                    // testing values (global action, phase, repetition) go in the collapsed Study details.
                    SetText(state.Screen, "repetition", $"REPETITION {study.RepetitionIndex} OF {MultiRoomAnalyzedStudyBuildProfile.ValidActionsPerRoi} · PHASE {study.PhaseIndex}");
                    SetText(state.Screen, "actionStatus", $"Global action {study.GlobalActionId}\n" + details);
                    SetText(state.Screen, "stopSession", "Stop study safely");
                    SetText(state.Screen, "actionCount", $"Action {Math.Max(1, study.RepetitionIndex)} of {MultiRoomAnalyzedStudyBuildProfile.ValidActionsPerRoi}");
                    SetText(state.Screen, "instruction", state.Screen == PrototypeScreen.ActionActive ?
                        "Leave this ROI and tap the same doorway tag. " + MultiRoomSpaceGraphModel.WaitingHint :
                        "Use a configured doorway from the safe area; do not cross another current-round ROI. Tap this ROI's doorway tag before entering.");
                }
            }
            if (state.Screen == PrototypeScreen.Complete)
            {
                bool complete = capture?.SessionFinalized == true && study?.State == AdaptiveStudyState.Complete;
                bool startupFailed = capture?.CaptureStartFailed == true;
                SetText(state.Screen, "eyebrow", startupFailed ? "CAPTURE START FAILED" : complete ? "STUDY SESSION COMPLETE" : "STUDY SESSION STOPPED");
                SetText(state.Screen, "title", startupFailed ? "Capture could not start" : complete ? "Multi-room study completed" : "Study interrupted");
                string completionBody = startupFailed ? CaptureStartFailureMessage : complete ? "Capture and actions were stored. Assessment completion applies to each ROI's eligible phase-1 cohort; it does not establish absence of cameras. Pending or unresolved outcomes remain unresolved." :
                    "Recorded data was retained. An interrupted session is not a completed study.";
                SetAnalyzedStudyBody(completionBody + (string.IsNullOrEmpty(coordinator.StudyResultsSummary) ? "" : "\n\n" + coordinator.StudyResultsSummary));
                // Redesign v2 (screens 18a, 18b, 19a): summary strip, one results card, details collapsed, no button.
                BindCompleteView(startupFailed ? StatusKind.Failed : complete ? StatusKind.Success : StatusKind.Stopped,
                    startupFailed ? "Capture couldn't start" : complete ? "Study complete" : "Study stopped",
                    startupFailed ? "No study actions began, so nothing was lost." : complete ? "Thank you. Everything was saved." :
                        "Your data was saved.\nA stopped study is not a complete study.",
                    // After an interruption the capture record can read 0; the study keeps its own completed list.
                    startupFailed ? (int?)null : state.TargetCount, Math.Max(capture?.CompletedActions ?? 0, study?.CompletedActions.Count ?? 0), state.RoundCount,
                    !startupFailed, startupFailed, startupFailed ? "Error details" : "Study details");
                footer.SecondaryButton.gameObject.SetActive(false);
                footer.PrimaryButton.gameObject.SetActive(startupFailed);
                if (startupFailed)
                {
                    bool archived = capture?.Phase == CapturePhase.Archived;
                    Primary(archived ? "Close session and start over" : "Saving recorded data",
                        coordinator.StartNewExperimentAfterInterruption, archived);
                }
                SetText(state.Screen, "detail", $"Session: {capture?.ServerSessionId}\nCompleted valid actions: {capture?.CompletedActions}\nCheckpoints: {capture?.CheckpointCount}\n" +
                    $"Uploaded samples: {capture?.UploadedActionSampleCount}\nEvents: {capture?.EventCount}\nCapture stopped: {capture?.CaptureStopped}\nSession finalized: {capture?.SessionFinalized}\n" +
                    $"Analysis jobs still pending at completion: {capture?.PendingStudyAnalysisCount}\n" +
                    $"Rounds with unresolved results at interval exhaustion: {string.Join(", ", study?.ExhaustedRoundIds ?? Array.Empty<int>())}");
            }
        }

        private void SetAnalyzedStudyBody(string value)
        {
            SetText(state.Screen, "body", value);
            if (!TryElement(state.Screen, "body", out var element) || element.Text == null) return;
            float width = UnityEngine.Mathf.Max(200f, element.Text.rectTransform.rect.width);
            SetElementHeight(state.Screen, "body", UnityEngine.Mathf.Max(92f,
                element.Text.GetPreferredValues(value, width, 0).y + 16f));
        }
    }
}
