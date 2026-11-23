using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Redesign v2, part 2, screen 15: one action layout for ActionReady and ActionActive, plus the approved
    /// done state. The done state is presentation only: when an action is recorded (the second tag tap, unchanged)
    /// the coordinator moves on as before, and the ActionActive view is drawn over that screen until Continue.
    /// It clears itself if the screen underneath changes (for example the next action opens).
    /// </summary>
    internal sealed partial class MultiRoomFlowPresentation
    {
        private enum ActionCardState { Tap, Walk, Done }

        private bool actionDoneVisible;
        private PrototypeScreen actionDoneHost;
        private string lastActionSpaceName;
        private string lastActionSpaceId;
        private int lastActionNumber = 1;
        private int lastActionCompletedCount = -1;
        private bool mistakeJustReported;
        // Mock only: after "Report a mistake" the mock wait pauses until Retry action, like 17c in the study.
        private bool mockRetryRequired;

        private void RetryMockAction()
        {
            mockRetryRequired = false;
            baselineEndsAt = -1f; // restarts the wait
            BindCurrentScreen();
        }
        private float baselineEndsAt = -1f;
        private float baselineTotal = 1f;

        private int CompletedActionsSoFar() =>
            coordinator.UsesCaptureSession && coordinator.CaptureSession != null
                ? coordinator.CaptureSession.CompletedActions
                : state.CompletedActionCount;

        private void TrackActionDoneOverlay()
        {
            if (state.Screen == PrototypeScreen.ActionActive)
            {
                lastActionCompletedCount = CompletedActionsSoFar();
                actionDoneVisible = false;
                return;
            }
            bool host = state.Screen == PrototypeScreen.Readiness || state.Screen == PrototypeScreen.ActionReady ||
                        state.Screen == PrototypeScreen.Baseline;
            if (hasBoundScreen && lastBoundScreen == PrototypeScreen.ActionActive && host &&
                lastActionCompletedCount >= 0 && CompletedActionsSoFar() > lastActionCompletedCount)
            {
                actionDoneVisible = true;
                actionDoneHost = state.Screen;
            }
            else if (actionDoneVisible && state.Screen != actionDoneHost)
            {
                actionDoneVisible = false;
            }
            if (state.Screen != PrototypeScreen.ActionActive && !actionDoneVisible)
                lastActionCompletedCount = -1;
        }

        private void ContinueFromActionDone()
        {
            actionDoneVisible = false;
            resetScrollToTopRequested = true;
            BindCurrentScreen();
        }

        private string ActionDisplayName(PrototypeScreen screen)
        {
            string id = coordinator.AdaptiveStudy?.ActiveSpaceId ?? coordinator.AdaptiveStudy?.CurrentSpaceId;
            return (id != null ? state.FindArea(id)?.Name : null) ?? state.ActiveArea?.Name ?? "the space";
        }

        private void BindActionView(PrototypeScreen screen, ActionCardState card, string spaceName, int actionNumber)
        {
            int perSpace = coordinator.IsNfcAnalyzedStudy
                ? MultiRoomAnalyzedStudyBuildProfile.ValidActionsPerRoi
                : MultiRoomPrototypeState.RepetitionsPerArea;
            actionNumber = Mathf.Clamp(actionNumber, 1, perSpace);
            int round = coordinator.AdaptiveStudy?.CurrentRound.RoundId ?? state.CurrentRound;
            SetText(screen, "round", $"Round {round} of {Math.Max(1, state.RoundCount)}");
            SetText(screen, "actionCount", $"Action {actionNumber} of {perSpace}");
            for (int dot = 1; dot <= MultiRoomAnalyzedStudyBuildProfile.ValidActionsPerRoi; dot++)
            {
                if (!TryElement(screen, $"actionDot{dot}", out MultiRoomPrototypeElementReference element) || element.Target == null)
                    continue;
                element.Target.SetActive(dot <= perSpace);
                bool current = dot == actionNumber;
                bool finished = dot < actionNumber || (card == ActionCardState.Done && current);
                if (element.Image != null)
                    element.Image.color = current || finished ? Hex("5B4BE0") : Hex("E5E7F0");
                LayoutElement layout = element.Target.GetComponent<LayoutElement>();
                if (layout != null)
                {
                    float width = (current ? 28f : 10f) * 2.77f;
                    layout.minWidth = width;
                    layout.preferredWidth = width;
                }
            }

            SetText(screen, "area", spaceName);
            SetTarget(screen, "actionStateReady", card == ActionCardState.Tap);
            SetTarget(screen, "actionStateWalk", card == ActionCardState.Walk);
            SetTarget(screen, "actionStateDone", card == ActionCardState.Done);
            SetText(screen, "actionStateWalk", $"Walk around the entire {spaceName}");
            if (TryElement(screen, "actionCard", out MultiRoomPrototypeElementReference cardElement) && cardElement.Image != null)
                cardElement.Image.color = card == ActionCardState.Done ? Hex("7FD1AE") : Hex("5B4BE0");

            string[] labels =
            {
                $"Tap the tag outside the {spaceName} door",
                $"Walk around the entire {spaceName}",
                "Leave and tap the tag again"
            };
            int currentStep = card == ActionCardState.Tap ? 1 : card == ActionCardState.Walk ? 2 : 4;
            for (int step = 1; step <= labels.Length; step++)
            {
                if (!TryElement(screen, $"actionStep{step}", out MultiRoomPrototypeElementReference row))
                    continue;
                bool done = step < currentStep;
                bool current = step == currentStep;
                if (row.Text != null)
                {
                    row.Text.text = labels[step - 1];
                    row.Text.fontStyle = current ? FontStyles.Bold : FontStyles.Normal;
                    row.Text.color = current ? Hex("17192B") : done ? Hex("646A7E") : Hex("454B5E");
                }
                if (row.Image != null)
                    row.Image.color = done ? Hex("1F9D63") : current ? Hex("5B4BE0") : Hex("ECEEF4");
                if (row.SelectedIndicator != null)
                    row.SelectedIndicator.SetActive(done);
                if (row.SelectedCaption != null)
                {
                    row.SelectedCaption.gameObject.SetActive(!done);
                    row.SelectedCaption.color = current ? Color.white : Hex("454B5E");
                }
            }

            // More than one target this round: name the others so the participant avoids them.
            IEnumerable<string> others = coordinator.AdaptiveStudy != null
                ? coordinator.AdaptiveStudy.CurrentRound.TargetSpaceIds.Select(id => state.FindArea(id)?.Name ?? id)
                : state.Areas.Where(area => area.Group > 0 && area.Group == state.CurrentRound).Select(area => area.Name);
            List<string> avoid = others.Where(name => name != spaceName).ToList();
            SetTarget(screen, "avoidLine", avoid.Count > 0 && card != ActionCardState.Done);
            SetText(screen, "avoidLine", $"Don't walk through the {string.Join(" or the ", avoid)} on the way.");

            SetTarget(screen, "actionContinue", card == ActionCardState.Done);
            BindDisclosure(screen, "actionDetails");
        }

        private void BindActionScreen(PrototypeScreen screen)
        {
            ClearAnalysisDoneBanner();
            string name = ActionDisplayName(screen);
            int number = coordinator.AdaptiveStudy != null
                ? Math.Max(1, coordinator.AdaptiveStudy.RepetitionIndex)
                : state.CurrentRepetition;
            if (screen == PrototypeScreen.ActionActive)
            {
                lastActionSpaceName = name;
                lastActionSpaceId = coordinator.AdaptiveStudy?.ActiveSpaceId ?? state.ActiveArea?.Id;
                lastActionNumber = number;
            }
            BindActionView(screen, screen == PrototypeScreen.ActionActive ? ActionCardState.Walk : ActionCardState.Tap, name, number);
            // Feedback after "Report a mistake": the step restarts at tapping the tag.
            if (screen != PrototypeScreen.ActionReady)
                mistakeJustReported = false;
            // Make the reset obvious: the card title and line both change, and the line turns red.
            SetText(screen, "actionStateReady", mistakeJustReported ? "Mistake reported" : "Tap the tag to start");
            SetText(screen, "readyLine", mistakeJustReported
                ? $"This action restarts. Go back outside the {name} door and tap the tag again."
                : "Stand outside the door first.");
            if (TryElement(screen, "readyLine", out MultiRoomPrototypeElementReference readyLine) && readyLine.Text != null)
                readyLine.Text.color = mistakeJustReported ? Hex("C2264B") : Hex("646A7E");
            if (!coordinator.IsNfcAnalyzedStudy)
                SetText(screen, "actionStatus", LocalStudyDetails(state.ActiveArea));
        }

        // Testing info for mock and validation builds (the study build fills these from the scheduler instead).
        private string LocalStudyDetails(PrototypeArea target)
        {
            if (target == null)
                return "No active space";
            var roundTargets = state.TargetAreas.Where(area => area.Group == target.Group).ToList();
            var safe = state.Areas.Where(area => !roundTargets.Contains(area)).Select(area => area.Name).ToList();
            return $"Action {Math.Min(state.CompletedActionCount + 1, Math.Max(1, state.TotalActionCount))} of {Math.Max(1, state.TotalActionCount)} in this session\n" +
                   $"Round {target.Group} of {Math.Max(1, state.RoundCount)}: {string.Join(", ", roundTargets.Select(area => area.Name))}\n" +
                   $"Current / next target: {target.Name}\n" +
                   $"Repetition {state.CurrentRepetition} of {MultiRoomPrototypeState.RepetitionsPerArea}\n" +
                   $"Safe area this round: {(safe.Count == 0 ? "None" : string.Join(", ", safe))}\n" +
                   (string.IsNullOrEmpty(target.TagId) ? "Expected tag not registered" : $"Expected tag: {target.TagId}") + "\n" +
                   (RuntimeMode == MultiRoomRuntimeMode.Mock ? "Mock session. No capture or analysis runs." : "Waiting compliance is assumed; exact location is unknown.");
        }

        // Mock and validation builds: the wait before each action, shown like the study waiting screen.
        private void BindBaselineWait()
        {
            const PrototypeScreen screen = PrototypeScreen.Baseline;
            PrototypeArea target = state.ActiveArea;
            if (target == null)
                return;
            BindActionView(screen, ActionCardState.Tap, target.Name, state.CurrentRepetition);
            var roundTargets = state.TargetAreas.Where(area => area.Group == target.Group).Select(area => area.Id).ToList();
            PrototypeArea room = state.Areas
                .Where(area => !roundTargets.Contains(area.Id))
                .FirstOrDefault(area => state.Connections.Any(connection => connection.IsConnected && connection.Connects(area.Id, target.Id)));
            SetText(screen, "title", "Wait in the safe area");
            SetText(screen, "waitSubtitle", room == null
                ? "Wait in any space not being tested."
                : $"Wait in the <color=#17794B><b>{room.Name}</b></color>.");
            SetText(screen, "waitRoom", room?.Name ?? "Any safe space");
            SetText(screen, "waitTarget", target.Name);
            // Study details and Analysis row on the mock / validation wait, like the study waiting screen.
            SetText(screen, "baselineDetailsBody", LocalStudyDetails(target));
            SetText(screen, "waitAnalysis", RuntimeMode == MultiRoomRuntimeMode.Mock ? "Not run (mock)" : "Not run");
            BindDisclosure(screen, "baselineDetails");
            bool first = state.CurrentRepetition <= 1;
            SetText(screen, "baselineLabel", first ? "Phase 1 \u00B7 next action in" : "Next action in");
            SetText(screen, "body", mockRetryRequired
                ? "Mistake reported. It stays in the data. Tap Retry action to restart this wait."
                : "When the timer ends, the app will tell you what to do next.");
            if (RuntimeMode == MultiRoomRuntimeMode.Mock && mockRetryRequired)
            {
                // Paused at a full ring until Retry action.
                baselineEndsAt = -1f;
                baselineTotal = first ? MultiRoomAnalyzedStudyBuildProfile.CooldownSeconds : MultiRoomAdaptiveStudyScheduler.DefaultIntervalSeconds;
                if (TryElement(screen, "baselineClock", out MultiRoomPrototypeElementReference paused))
                {
                    int total = Mathf.CeilToInt(baselineTotal);
                    if (paused.Text != null)
                        paused.Text.text = (total / 60).ToString() + ":" + (total % 60).ToString("D2");
                    if (paused.Image != null)
                        paused.Image.fillAmount = 1f;
                }
            }
            else if (RuntimeMode == MultiRoomRuntimeMode.Mock)
            {
                // Same waits as the study: the cooldown before a space's first action, then the first phase interval.
                if (lastBoundScreen != PrototypeScreen.Baseline || !hasBoundScreen || baselineEndsAt < 0f)
                {
                    baselineTotal = first ? MultiRoomAnalyzedStudyBuildProfile.CooldownSeconds : MultiRoomAdaptiveStudyScheduler.DefaultIntervalSeconds;
                    baselineEndsAt = Time.unscaledTime + baselineTotal;
                }
                TickBaselineClock();
            }
            else
            {
                SetText(screen, "baselineClock", "");
            }
        }

        private void TickBaselineClock()
        {
            if (state == null || state.Screen != PrototypeScreen.Baseline || RuntimeMode != MultiRoomRuntimeMode.Mock || baselineEndsAt < 0f)
            {
                if (state != null && state.Screen != PrototypeScreen.Baseline)
                    baselineEndsAt = -1f;
                return;
            }
            float remaining = Mathf.Max(0f, baselineEndsAt - Time.unscaledTime);
            int seconds = Mathf.CeilToInt(remaining);
            if (TryElement(PrototypeScreen.Baseline, "baselineClock", out MultiRoomPrototypeElementReference clock))
            {
                if (clock.Text != null)
                    clock.Text.text = (seconds / 60).ToString() + ":" + (seconds % 60).ToString("D2");
                if (clock.Image != null)
                    clock.Image.fillAmount = Mathf.Clamp01(remaining / Mathf.Max(1f, baselineTotal));
            }
            if (remaining <= 0f && !actionDoneVisible)
            {
                baselineEndsAt = -1f;
                Navigate(PrototypeScreen.ActionReady); // like the study, the action opens when the timer ends
            }
        }

        // Called at the end of BindCurrentScreen so it wins over the screen underneath.
        private void BindActionDoneOverlay()
        {
            if (!actionDoneVisible || !screenLookup.TryGetValue(PrototypeScreen.ActionActive, out MultiRoomPrototypeScreenView view))
                return;
            view.gameObject.SetActive(true);
            view.transform.SetAsLastSibling();
            const PrototypeScreen screen = PrototypeScreen.ActionActive;
            BindActionView(screen, ActionCardState.Done, lastActionSpaceName ?? "the space", lastActionNumber);
            SetText(screen, "actionStateDone", $"Action {lastActionNumber} done");
            string room = null;
            MultiRoomAdaptiveStudyScheduler study = coordinator.AdaptiveStudy;
            if (study != null)
                room = SuggestedWaitingRoom(study.CurrentRound, study.CurrentSpaceId ?? lastActionSpaceId)?.Name;
            SetText(screen, "doneLine", room != null ? $"Go back to the {room}." : "Go back to a space that isn't being tested.");
            footer.gameObject.SetActive(false);
            header.gameObject.SetActive(false);
            if (responsiveLayout != null)
                responsiveLayout.SetHeaderSuppressed(true);
        }
    }
}
