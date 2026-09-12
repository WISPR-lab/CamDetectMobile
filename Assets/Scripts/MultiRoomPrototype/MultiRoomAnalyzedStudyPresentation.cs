using System;
using System.Linq;

namespace CamDetect.MultiRoomPrototype
{
    internal sealed partial class MultiRoomFlowPresentation
    {
        private void BindAnalyzedStudyView()
        {
            var capture = coordinator.CaptureSession; var study = coordinator.AdaptiveStudy;
            header.BadgeText.text = "MULTI-ROOM STUDY";
            const string classifiers = "Implemented classifier: ClfSpike. ClfSeq is not implemented (neutral placeholder). Analysis policy 2.";
            if (state.Screen == PrototypeScreen.Welcome)
                SetText(state.Screen, "body", "Register the target-space NFC tags. Follow the approved waiting routes while network capture and scoped checkpoint analysis run.");
            if (state.Screen == PrototypeScreen.Method) SetText(state.Screen, "body", "Use NFC doorway taps to mark instructed actions. Waiting location is confirmed by self-report.");
            if (state.Screen == PrototypeScreen.Groups)
                SetText(state.Screen, "detail", string.Join("\n", state.TargetAreas.GroupBy(a => a.Group).Select(g =>
                    "ROUND " + g.Key + "  " + string.Join(" | ", g.Select(a => a.Name)) + "\nFour valid actions per unresolved ROI per timing phase. Intervals: 30 / 60 / 120 / 240 seconds.")));
            if (state.Screen == PrototypeScreen.Readiness && (capture?.Phase == CapturePhase.Idle || capture?.Phase == CapturePhase.Failed))
            {
                SetText(state.Screen, "title", "Ready for multi-room study");
                SetText(state.Screen, "body", coordinator.AnalyzedStudySupported ? "Capture begins before the initial 300-second cooldown. Analysis feedback controls the timing phases for each round." : "Analyzed study support unavailable on detector.");
                SetText(state.Screen, "detail", "Timing phases: 30 / 60 / 120 / 240 seconds\nFour valid actions per unresolved ROI per phase\nInitial and inter-phase cooldown: 300 seconds\nNFC confirms door events; waiting confirmation is self-report.");
                Primary("Start study session", StartPreviewSession, coordinator.CanStartAnalyzedStudy);
            }
            if (capture?.IsActive == true && study != null)
            {
                string Name(string id) => state.FindArea(id)?.Name ?? id;
                string target = study.CurrentSpaceId;
                string routeTarget = target ?? study.CurrentRound.TargetSpaceIds.Last();
                string route = string.Join(" → ", study.CurrentRound.Routes[routeTarget].Select(Name));
                string returnTarget = study.ActiveSpaceId ?? study.CompletedActions.LastOrDefault(a => a.RoundId == study.CurrentRound.RoundId)?.SpaceId ?? routeTarget;
                string reverse = string.Join(" → ", study.CurrentRound.Routes[returnTarget].Reverse().Select(Name));
                string details = $"ROUND {study.CurrentRound.RoundId}: {string.Join(", ", study.CurrentRound.TargetSpaceIds.Select(Name))}\nTIMING PHASE {study.PhaseIndex} · IDLE {study.IntervalSeconds}s\n" +
                    $"Current / next target: {(target == null ? "Awaiting analysis" : Name(target))}\nREPETITION {Math.Max(1, study.RepetitionIndex)} OF 4\n" +
                    $"Approved waiting space: {Name(study.CurrentRound.WaitingSpaceId)}\nReturn after exit: {reverse}\nNext route after countdown: {route}\n" +
                    $"Waiting confirmation: {(study.WaitingConfirmed ? "Self-reported" : "Not confirmed")}\n{coordinator.StudyQuality}\n" + classifiers;
                if (state.Screen == PrototypeScreen.Readiness)
                {
                    string title = study.State == AdaptiveStudyState.AwaitingAnalysis ? "Waiting for scoped analysis" : "Wait in the approved space";
                    SetText(state.Screen, "title", title);
                    SetText(state.Screen, "body", $"{Math.Ceiling(study.RemainingSeconds)} seconds remaining.\n" +
                        (study.WaitingReason == "first_roi_clean_baseline" ? "The first action in this ROI requires a clean 90-second baseline.\n" : "") +
                        (study.AnalysisBlockReason == null ? "Keep all target actions inactive while waiting or moving." : "Analysis needs attention: " + study.AnalysisBlockReason + ". This does not resolve the round."));
                    SetText(state.Screen, "detail", details);
                    Primary(study.WaitingConfirmed ? "Waiting location self-reported" : "I am in the waiting space (self-report)",
                        coordinator.ConfirmStudyWaitingLocation, !study.WaitingConfirmed);
                    Secondary("Stop study safely", StopSessionEarly, true);
                }
                if (state.Screen == PrototypeScreen.ActionReady || state.Screen == PrototypeScreen.ActionActive)
                {
                    SetText(state.Screen, "actionCount", "ACTION " + study.GlobalActionId);
                    SetText(state.Screen, "repetition", $"REPETITION {study.RepetitionIndex} OF 4 · PHASE {study.PhaseIndex}");
                    SetText(state.Screen, "actionStatus", details);
                    SetText(state.Screen, "instruction", state.Screen == PrototypeScreen.ActionActive ?
                        "Leave this ROI and tap the same doorway tag. Return to the approved waiting space." : "Follow the approved route and tap this ROI's doorway tag before entering.");
                }
            }
            if (state.Screen == PrototypeScreen.Complete)
            {
                bool complete = capture?.SessionFinalized == true && study?.State == AdaptiveStudyState.Complete;
                SetText(state.Screen, "eyebrow", complete ? "STUDY SESSION COMPLETE" : "STUDY SESSION STOPPED");
                SetText(state.Screen, "title", complete ? "Multi-room study completed" : "Study interrupted");
                SetText(state.Screen, "body", complete ? "Capture, actions and scoped analysis results were stored. Unresolved results at interval exhaustion remain unresolved." :
                    "Recorded data was retained. An interrupted session is not a completed study.");
                SetText(state.Screen, "detail", $"Session: {capture?.ServerSessionId}\nCompleted valid actions: {capture?.CompletedActions}\nCheckpoints: {capture?.CheckpointCount}\n" +
                    $"Uploaded samples: {capture?.UploadedActionSampleCount}\nEvents: {capture?.EventCount}\nCapture stopped: {capture?.CaptureStopped}\nSession finalized: {capture?.SessionFinalized}\n" +
                    $"Rounds with unresolved results at interval exhaustion: {string.Join(", ", study?.ExhaustedRoundIds ?? Array.Empty<int>())}");
            }
        }
    }
}
