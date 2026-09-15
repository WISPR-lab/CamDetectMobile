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
                SetText(state.Screen, "body", "Register the target-space NFC tags. Follow the round graph while network capture and scoped checkpoint analysis run.");
            if (state.Screen == PrototypeScreen.Method) SetText(state.Screen, "body", "Use NFC doorway taps to mark instructed actions. While waiting, please stay in the safe area.");
            if (state.Screen == PrototypeScreen.Groups)
                SetText(state.Screen, "detail", string.Join("\n", state.TargetAreas.GroupBy(a => a.Group).Select(g =>
                    "ROUND " + g.Key + "  " + string.Join(" | ", g.Select(a => a.Name)) + "\nFour valid actions per unresolved ROI per timing phase. Intervals: 30 / 60 / 120 / 240 seconds.")));
            if (state.Screen == PrototypeScreen.Readiness && (capture?.Phase == CapturePhase.Idle || capture?.Phase == CapturePhase.Failed))
            {
                SetText(state.Screen, "title", "Ready for multi-room study");
                SetText(state.Screen, "body", coordinator.AnalyzedStudySupported ? "Capture begins before the initial 300-second cooldown. Analysis feedback controls the timing phases for each round." : "Analyzed study support unavailable on detector.");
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
                string details = $"ROUND {study.CurrentRound.RoundId}: {string.Join(", ", study.CurrentRound.TargetSpaceIds.Select(Name))}\nTIMING PHASE {study.PhaseIndex} · IDLE {study.IntervalSeconds}s\n" +
                    $"Current / next target: {(target == null ? "Awaiting analysis" : Name(target))}\nREPETITION {Math.Max(1, study.RepetitionIndex)} OF 4\n" +
                    $"Safe area this round: {string.Join(", ", study.CurrentRound.SafeSpaceIds.Select(Name))}\n" +
                    $"Waiting compliance is assumed; exact location is unknown.\n{coordinator.StudyQuality}\n" +
                    (string.IsNullOrEmpty(capture.CheckpointPreparationStatus) ? "" : capture.CheckpointPreparationStatus + "\n") + classifiers;
                if (state.Screen == PrototypeScreen.Readiness)
                {
                    string title = study.State == AdaptiveStudyState.AwaitingAnalysis ? "Waiting for scoped analysis" :
                        study.CurrentRound.RoundId > 1 && study.State == AdaptiveStudyState.Cooldown ? "Round changed: review the safe area" : "Wait in the safe area";
                    SetText(state.Screen, "title", coordinator.StudyResultTitle ?? title);
                    string phaseFeedback = coordinator.LatestStudyResultSummary == null ? "" : coordinator.LatestStudyResultSummary + "\n" + coordinator.StudyResultNextStep + "\n\n";
                    string analysisWait = study.State == AdaptiveStudyState.AwaitingAnalysis && study.AnalysisBlockReason == null ?
                        "Storing the checkpoint and running analysis. Results appear here when ready.\n" : "";
                    SetAnalyzedStudyBody(phaseFeedback + analysisWait +
                        (string.IsNullOrEmpty(capture.CheckpointPreparationStatus) ? "" : capture.CheckpointPreparationStatus + "\n") +
                        (!capture.StudyTimingReady ? "Checking timing\u2014please keep waiting.\n" : "") + $"{Math.Ceiling(study.RemainingSeconds)} seconds remaining.\n" +
                        (study.WaitingReason == "first_roi_clean_baseline" ? "The first action in this ROI requires a clean 90-second baseline.\n" : "") +
                        MultiRoomSpaceGraphModel.WaitingHint + "\n" +
                        (coordinator.StudyRetryRequired ? "The reported mistake remains in the data. Use Retry action to restart the required waiting period from the retry time before another tap." :
                        study.AnalysisBlockReason == null ? "The next action opens automatically when timing and data are ready." : "Analysis needs attention: " + study.AnalysisBlockReason + ". This does not resolve the round."));
                    SetText(state.Screen, "detail", details);
                    if (coordinator.StudyRetryRequired) Primary("Retry action after reported mistake", coordinator.RetryStudyAction);
                    else Primary("View space graph", ShowSpaceGraph);
                    Secondary("Stop study safely", StopSessionEarly, true);
                }
                if (state.Screen == PrototypeScreen.ActionReady || state.Screen == PrototypeScreen.ActionActive)
                {
                    SetText(state.Screen, "actionCount", "ACTION " + study.GlobalActionId);
                    SetText(state.Screen, "repetition", $"REPETITION {study.RepetitionIndex} OF 4 · PHASE {study.PhaseIndex}");
                    SetText(state.Screen, "actionStatus", details);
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
                string completionBody = startupFailed ? CaptureStartFailureMessage : complete ? "Capture, actions and scoped analysis results were stored. Unresolved results at interval exhaustion remain unresolved." :
                    "Recorded data was retained. An interrupted session is not a completed study.";
                SetAnalyzedStudyBody(completionBody + (string.IsNullOrEmpty(coordinator.StudyResultsSummary) ? "" : "\n\n" + coordinator.StudyResultsSummary));
                SetText(state.Screen, "detail", $"Session: {capture?.ServerSessionId}\nCompleted valid actions: {capture?.CompletedActions}\nCheckpoints: {capture?.CheckpointCount}\n" +
                    $"Uploaded samples: {capture?.UploadedActionSampleCount}\nEvents: {capture?.EventCount}\nCapture stopped: {capture?.CaptureStopped}\nSession finalized: {capture?.SessionFinalized}\n" +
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
