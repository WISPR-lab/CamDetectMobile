using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Redesign v2, part 2: the live waiting screen (Readiness during the study), its Session details
    /// sheet and the busy button while capture starts. Presentation only: nothing here changes timing,
    /// capture, analysis, NFC matching or what is recorded.
    /// </summary>
    internal sealed partial class MultiRoomFlowPresentation
    {
        private bool sessionSheetOpen;
        private double waitDeadline = double.NaN;
        private double waitTotalSeconds;
        private Color? primaryNormalColor;
        private Color primaryLabelColor = Color.white;
        private ColorBlock? primaryColors;

        private static bool IsCaptureStarting(CapturePhase phase) =>
            phase == CapturePhase.CheckingServer || phase == CapturePhase.CheckingCapture ||
            phase == CapturePhase.CreatingSession || phase == CapturePhase.StartingCapture;

        private bool IsLiveWaiting =>
            coordinator.IsNfcAnalyzedStudy && !coordinator.ShowingInterruptedExperiment &&
            coordinator.CaptureSession?.IsActive == true && coordinator.AdaptiveStudy != null;

        /// <summary>
        /// Suggested waiting room (UI hint only; the scheduler's safe set is unchanged). Rule approved Nov 17:
        /// a safe space directly connected to the next target, lowest space number first; otherwise none.
        /// </summary>
        private PrototypeArea SuggestedWaitingRoom(AdaptiveStudyRound round, string nextTargetId)
        {
            if (round == null)
                return null;
            IEnumerable<string> targets = nextTargetId != null ? new[] { nextTargetId } : round.TargetSpaceIds;
            return state.Areas
                .Where(area => round.SafeSpaceIds.Contains(area.Id))
                .FirstOrDefault(area => targets.Any(target => state.Connections.Any(connection =>
                    connection.IsConnected && connection.Connects(area.Id, target))));
        }

        private string AnalysisPill(MultiRoomAdaptiveStudyScheduler study, string spaceId)
        {
            AdaptiveRoiProgress progress = study.GetProgress(spaceId);
            if (progress == null)
                return "Not yet analyzed";
            if (progress.Retired || progress.Resolved)
                return "Done";
            if (progress.PendingAnalysisJobs > 0)
                return "Analyzing";
            return progress.LastAcceptedDecision != null ? "Analyzed" : "Not yet analyzed";
        }

        private void BindWaitingView(MultiRoomAdaptiveStudyScheduler study, MultiRoomCaptureSession capture,
            string statusText, string classifiers)
        {
            const PrototypeScreen screen = PrototypeScreen.Readiness;
            string Name(string id) => state.FindArea(id)?.Name ?? id;
            AdaptiveStudyRound round = study.CurrentRound;
            string targetId = study.CurrentSpaceId;
            PrototypeArea room = SuggestedWaitingRoom(round, targetId);
            string roomName = room?.Name;
            int rounds = Math.Max(1, state.RoundCount);

            // 16: banner only during the first wait of a new round.
            bool newRound = round.RoundId > 1 && study.State == AdaptiveStudyState.Cooldown && study.PhaseIndex == 1;
            SetTarget(screen, "roundBanner", newRound);
            BindAnalysisDoneBanner(study);
            SetTarget(screen, "waitEyebrow", !newRound);
            // 13 and 17 show "Step 7 of 7" with a full bar; 16 drops the header so the banner sits at the top.
            header.StepText.text = "Step 7 of 7";
            header.ProgressFill.anchorMax = new Vector2(1f, 1f);
            header.gameObject.SetActive(!newRound);
            if (responsiveLayout != null)
                responsiveLayout.SetHeaderSuppressed(newRound);
            SetText(screen, "roundBanner", $"New round: Round {round.RoundId} of {rounds}");
            SetText(screen, "roundBannerLine", targetId == null
                ? "Your waiting spot changed."
                : $"Now testing the {Name(targetId)}. Your waiting spot changed.");

            SetText(screen, "waitSubtitle", roomName == null
                ? "Wait in any space not being tested."
                : $"Wait in the <color=#17794B><b>{roomName}</b></color>.");

            // Timer ring: remaining part of the current wait.
            double remaining = Math.Max(0d, Math.Ceiling(study.RemainingSeconds));
            if (double.IsNaN(waitDeadline) || Math.Abs(study.Deadline - waitDeadline) > 0.01)
            {
                waitDeadline = study.Deadline;
                waitTotalSeconds = Math.Max(1d, remaining);
            }
            if (TryElement(screen, "waitClock", out MultiRoomPrototypeElementReference clock))
            {
                if (clock.Text != null)
                    clock.Text.text = ((int)remaining / 60).ToString() + ":" + ((int)remaining % 60).ToString("D2");
                if (clock.Image != null)
                    clock.Image.fillAmount = Mathf.Clamp01((float)(remaining / waitTotalSeconds));
            }

            // 17: only the timer label and the line under it change.
            // 17d "Almost done" is only the end of the study. The short 10 s tail after an action mid-study
            // gets its own wording so it doesn't look like the study is ending.
            bool tail = study.State == AdaptiveStudyState.ObservationTail && study.WaitingReason == "final_observation_tail";
            bool actionTail = study.State == AdaptiveStudyState.ObservationTail && !tail;
            bool phaseBreak = study.State == AdaptiveStudyState.Cooldown && study.PhaseIndex > 1;
            SetText(screen, "waitTimerLabel", tail ? "Almost done" : actionTail ? "Saving the last action"
                : phaseBreak ? "Break between phases" : $"Phase {study.PhaseIndex} · next action in");
            string line = coordinator.StudyRetryRequired
                ? "Mistake reported. It stays in the data. Tap Retry action to restart this wait."
                : !capture.StudyTimingReady ? "Checking timing. Please keep waiting."
                : tail ? "Last action recorded. Keep waiting while the app finishes."
                : actionTail ? "The app records a few seconds after each action. The next wait starts after this."
                : study.WaitingReason == "first_roi_clean_baseline" && targetId != null
                    ? $"First action in the {Name(targetId)}, so this wait is {MultiRoomAdaptiveStudyScheduler.FirstRoiBaselineSeconds} seconds."
                : phaseBreak ? $"Phase {study.PhaseIndex - 1} is done. Phase {study.PhaseIndex} starts when the timer runs out."
                : "When the timer ends, the app will tell you what to do next.";
            SetText(screen, "waitLine", line);

            SetText(screen, "waitRoom", roomName ?? "Any safe space");
            SetText(screen, "waitTarget", targetId == null ? "Finishing" : Name(targetId));
            SetText(screen, "waitAnalysis", targetId == null
                ? (capture.HasPendingStudyAnalysis ? "Analyzing" : "Not yet analyzed")
                : AnalysisPill(study, targetId));

            SetText(screen, "waitRound", $"Round {round.RoundId} of {rounds}");
            SetText(screen, "miniTarget", targetId == null ? string.Join(", ", round.TargetSpaceIds.Select(Name)) : Name(targetId));
            SetText(screen, "miniRoom", roomName ?? "Any safe space");
            bool linked = room != null;
            SetTarget(screen, "miniLink", linked);

            // 14: Session details sheet content.
            SetText(screen, "sdRound", $"{round.RoundId} of {rounds}");
            SetText(screen, "sdPhase", $"Phase {study.PhaseIndex} · idle {study.IntervalSeconds} s");
            SetText(screen, "sdRepetition", targetId == null ? "-" :
                $"{Math.Max(1, study.RepetitionIndex)} of {MultiRoomAnalyzedStudyBuildProfile.ValidActionsPerRoi}");
            SetText(screen, "sdTarget", targetId == null ? "Finishing recorded data" : Name(targetId));
            List<PrototypeArea> targets = state.TargetAreas.ToList();
            for (int index = 0; index < SpaceRows; index++)
            {
                bool shown = index < targets.Count;
                SetTarget(screen, $"sdSpace{index + 1}", shown);
                if (!shown || !TryElement(screen, $"sdSpace{index + 1}", out MultiRoomPrototypeElementReference row))
                    continue;
                if (row.SelectedCaption != null)
                    row.SelectedCaption.text = targets[index].Name;
                if (row.Text != null)
                    row.Text.text = AnalysisPill(study, targets[index].Id);
            }
            SetText(screen, "sdStatus", statusText);
            // Inline Study details on the waiting screen: the same full testing info as Session details.
            SetText(screen, "waitDetailsBody", statusText);
            BindDisclosure(screen, "waitDetails");
            SetText(screen, "sdNotes", string.Join("\n", new[]
            {
                "•  " + classifiers,
                "•  Waiting location is instructed, not measured.",
                "•  Safe area means outside this round's targets, not verified camera-free.",
                "•  The participant does not run the sniffer."
            }));
        }

        // "{Space} analysis done" banner: shown during the wait after a target space finishes, until the
        // next action opens. Read-only: it uses the same progress and result badge as Session details.
        private readonly HashSet<string> announcedDoneSpaces = new();
        private MultiRoomAdaptiveStudyScheduler announcedStudy;
        private string analysisDoneSpaceId;

        private void BindAnalysisDoneBanner(MultiRoomAdaptiveStudyScheduler study)
        {
            const PrototypeScreen screen = PrototypeScreen.Readiness;
            if (!ReferenceEquals(study, announcedStudy))
            {
                announcedStudy = study;
                announcedDoneSpaces.Clear();
                analysisDoneSpaceId = null;
            }
            foreach (PrototypeArea target in state.TargetAreas)
                if (AnalysisPill(study, target.Id) == "Done" && announcedDoneSpaces.Add(target.Id))
                    analysisDoneSpaceId = target.Id;

            PrototypeArea done = analysisDoneSpaceId == null ? null : state.FindArea(analysisDoneSpaceId);
            SetTarget(screen, "analysisBanner", done != null);
            if (done == null)
                return;
            SetText(screen, "analysisBanner", $"{done.Name} analysis done");
            string line = coordinator.TryGetStudyResultBadge(done.Id, out string status, out _, out _)
                ? $"{status}. More in Session details."
                : "Results are in Session details.";
            SetText(screen, "analysisBannerLine", line);
        }

        // Called when an action opens: the banner belongs to the wait in which the space finished.
        private void ClearAnalysisDoneBanner() => analysisDoneSpaceId = null;

        private void OpenSessionSheet()
        {
            sessionSheetOpen = true;
            BindCurrentScreen();
        }

        private void CloseSessionSheet()
        {
            sessionSheetOpen = false;
            BindCurrentScreen();
        }

        private void BindSessionSheet()
        {
            if (!TryElement(PrototypeScreen.Readiness, "sessionSheet", out MultiRoomPrototypeElementReference sheet) || sheet.Target == null)
                return;
            bool open = sessionSheetOpen && state.Screen == PrototypeScreen.Readiness && IsLiveWaiting;
            if (!open)
                sessionSheetOpen = false;
            if (open)
            {
                Transform host = modalLayer.transform.parent;
                if (sheet.Target.transform.parent != host)
                    sheet.Target.transform.SetParent(host, false);
                sheet.Target.transform.SetAsLastSibling();
            }
            sheet.Target.SetActive(open);
        }

        // 12: while capture starts, the primary button becomes a disabled spinner showing the capture status.
        private void SetPrimaryBusy(bool busy)
        {
            Button button = footer.PrimaryButton;
            if (button == null)
                return;
            Image image = button.GetComponent<Image>();
            if (primaryNormalColor == null && image != null)
            {
                primaryNormalColor = image.color;
                primaryColors = button.colors;
                primaryLabelColor = footer.PrimaryLabel.color;
            }
            Transform spinner = button.transform.Find("Spinner");
            if (spinner != null)
                spinner.gameObject.SetActive(busy);
            if (image != null && primaryNormalColor != null)
                image.color = busy ? new Color32(0xF0, 0xED, 0xFF, 0xFF) : primaryNormalColor.Value;
            if (primaryColors != null)
            {
                ColorBlock colors = primaryColors.Value;
                if (busy)
                    colors.disabledColor = Color.white;
                button.colors = colors;
            }
            footer.PrimaryLabel.color = busy ? new Color32(0x4A, 0x3B, 0xD0, 0xFF) : primaryLabelColor;
            if (busy && spinner is RectTransform spinnerRect)
            {
                footer.PrimaryLabel.ForceMeshUpdate();
                float half = footer.PrimaryLabel.preferredWidth * 0.5f;
                spinnerRect.anchoredPosition = new Vector2(-half, 0f);
                footer.PrimaryLabel.margin = new Vector4(spinnerRect.sizeDelta.x + 24f, 0f, 0f, 0f);
            }
            else
            {
                footer.PrimaryLabel.margin = Vector4.zero;
            }
        }
    }
}
