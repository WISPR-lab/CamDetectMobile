using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Redesign v2, part 2: End of study (screen 18a, b, c), capture failure (19a) and recovery (19b).
    /// Presentation only; every action wired here already existed (approved Nov 17).
    /// </summary>
    internal sealed partial class MultiRoomFlowPresentation
    {
        private enum StatusKind { Success, Stopped, Failed, Recovery }
        private readonly HashSet<int> openResultRows = new();

        private void SetStatusIcon(PrototypeScreen screen, string prefix, StatusKind kind)
        {
            if (TryElement(screen, prefix + "Icon", out MultiRoomPrototypeElementReference icon))
            {
                if (icon.Image != null)
                    icon.Image.color = kind == StatusKind.Success ? Hex("E7F6EF") : kind == StatusKind.Failed ? Hex("FFEDEF") : Hex("FFF4E0");
                if (icon.FillImage != null)
                    icon.FillImage.color = kind == StatusKind.Success ? Hex("1F9D63") : kind == StatusKind.Failed ? Hex("E5656F") : Hex("E9A23B");
            }
            SetTarget(screen, prefix + "Glyph_check", kind == StatusKind.Success);
            SetTarget(screen, prefix + "Glyph_close", kind == StatusKind.Failed);
            SetTarget(screen, prefix + "Glyph_stop", kind == StatusKind.Stopped);
            SetTarget(screen, prefix + "Glyph_refresh", kind == StatusKind.Recovery);
        }

        private void BindCompleteView(StatusKind kind, string title, string line, int? spaces, int? actions, int? rounds,
            bool results, bool errorSteps, string detailsTitle)
        {
            const PrototypeScreen screen = PrototypeScreen.Complete;
            SetStatusIcon(screen, "complete", kind);
            SetText(screen, "title", title);
            SetText(screen, "completeLine", line);
            bool stats = spaces.HasValue;
            SetTarget(screen, "completeStats", stats);
            SetText(screen, "statSpaces", spaces?.ToString() ?? "0");
            SetText(screen, "statActions", actions?.ToString() ?? "0");
            SetText(screen, "statRounds", rounds?.ToString() ?? "0");
            SetTarget(screen, "completeResults", results);
            SetTarget(screen, "completeSteps", errorSteps);
            SetTarget(screen, "completeNote", !errorSteps);
            SetText(screen, "completeDetails", detailsTitle);
            BindDisclosure(screen, "completeDetails");
            if (results)
                BindResultRows();
        }

        private void BindResultRows()
        {
            const PrototypeScreen screen = PrototypeScreen.Complete;
            List<PrototypeArea> targets = state.TargetAreas.ToList();
            for (int row = 0; row < SpaceRows; row++)
            {
                bool shown = row < targets.Count;
                SetTarget(screen, $"resultRow{row + 1}", shown);
                SetTarget(screen, $"resultDivider{row + 1}", shown && row > 0);
                if (!shown || !TryElement(screen, $"resultRow{row + 1}", out MultiRoomPrototypeElementReference element))
                    continue;
                PrototypeArea area = targets[row];
                bool found = coordinator.TryGetStudyResultBadge(area.Id, out string status, out IReadOnlyList<string> tails, out string detail);
                status = found ? status : "Unresolved";
                bool flagged = status.EndsWith("flagged", StringComparison.Ordinal) && status != "Nothing flagged";
                if (element.Text != null)
                    element.Text.text = area.Name;
                if (element.SelectedCaption != null)
                {
                    element.SelectedCaption.text = status;
                    element.SelectedCaption.color = flagged ? Hex("8A3B12") : status == "Nothing flagged" ? Hex("17794B") : Hex("6E4708");
                }
                if (element.Image != null)
                    element.Image.color = flagged ? Hex("FFF1E6") : status == "Nothing flagged" ? Hex("E7F6EF") : Hex("FFF6E5");
                if (element.FillImage != null)
                {
                    TMP_Text number = element.FillImage.GetComponentInChildren<TMP_Text>(true);
                    if (number != null)
                        number.text = (state.Areas.IndexOf(area) + 1).ToString();
                }
                for (int chip = 0; chip < 6; chip++)
                {
                    bool chipShown = chip < tails.Count;
                    SetTarget(screen, $"resultMac{row + 1}_{chip + 1}", chipShown);
                    if (chipShown)
                        SetText(screen, $"resultMac{row + 1}_{chip + 1}", tails[chip]);
                }
                SetTarget(screen, $"resultMacs{row + 1}", tails.Count > 0);
                bool open = openResultRows.Contains(row);
                SetTarget(screen, $"resultDetail{row + 1}", open);
                SetText(screen, $"resultDetail{row + 1}", string.IsNullOrEmpty(detail) ? "No result was received for this space." : detail);
                if (element.SelectedIndicator != null)
                    element.SelectedIndicator.transform.localRotation = Quaternion.Euler(0f, 0f, open ? 180f : 0f);
            }
        }

        private void ToggleResultRow(int row)
        {
            if (!openResultRows.Remove(row))
                openResultRows.Add(row);
            BindCurrentScreen();
        }

        // 19a and 19b on the Ready screen's status layout. Runs after the capture and interrupted views.
        private void BindReadinessStatus()
        {
            const PrototypeScreen screen = PrototypeScreen.Readiness;
            if (state.Screen != screen)
                return;
            MultiRoomCaptureSession capture = coordinator.CaptureSession;
            bool statusMode = TryElement(screen, "liveDetail", out MultiRoomPrototypeElementReference card) &&
                              card.Target != null && card.Target.activeSelf;
            bool interrupted = coordinator.ShowingInterruptedExperiment;
            bool startFailed = capture?.CaptureStartFailed == true && (interrupted || capture.Phase == CapturePhase.Recovery);
            bool recovery = !startFailed && capture?.Phase == CapturePhase.Recovery && !interrupted;
            SetTarget(screen, "statusIcon", statusMode);
            SetTarget(screen, "recoveryOptions", statusMode && recovery);
            SetTarget(screen, "statusSteps", statusMode && startFailed);
            if (!statusMode)
                return;
            SetStatusIcon(screen, "status", startFailed ? StatusKind.Failed : recovery || interrupted ? StatusKind.Recovery : StatusKind.Stopped);

            if ((startFailed && !coordinator.InterruptedExperimentDetailsVisible) || recovery)
            {
                // 19a / 19b: centred status layout; the status text moves into a collapsed details dropdown.
                foreach (string id in new[] { "title", "body" })
                    if (TryElement(screen, id, out MultiRoomPrototypeElementReference text) && text.Text != null)
                        text.Text.alignment = TextAlignmentOptions.Top;
                card.Target.SetActive(false);
                SetTarget(screen, "statusDetails", true);
                SetText(screen, "statusDetails", startFailed ? "Error details" : "Recovery details");
                if (TryElement(screen, "detail", out MultiRoomPrototypeElementReference detail) && detail.Text != null)
                    SetText(screen, "statusDetailsBody", detail.Text.text);
                BindDisclosure(screen, "statusDetails");
            }

            if (startFailed && !coordinator.InterruptedExperimentDetailsVisible)
            {
                SetText(screen, "title", "Capture couldn't start");
                SetText(screen, "body", "No study actions began, so nothing was lost.");
                if (footer.PrimaryLabel.text == "Start new experiment")
                    footer.PrimaryLabel.text = "Close session and start over";
            }
            else if (recovery)
            {
                SetText(screen, "title", "Unfinished experiment found");
                SetText(screen, "body", "An experiment on this phone was interrupted. It can't continue as one study. Choose what to do with it.");
                bool emergency = capture.CanStopSafely;
                BindRecoveryOption("optionSync", "Sync the saved data",
                    "Sends what was already recorded. The old session stays as an unfinished experiment.",
                    coordinator.ResumeCaptureSynchronization, !emergency && capture.CanRecover);
                if (capture.CanKeepUnfinishedAndStartNew)
                    BindRecoveryOption("optionNew", "Start a new experiment", "Keeps the old data on this phone and starts fresh.",
                        coordinator.KeepUnfinishedExperimentAndStartNew, !emergency);
                else
                    BindRecoveryOption("optionNew", "Stop capture and abort", "Stops the unfinished capture so a new experiment can start.",
                        coordinator.AbortCaptureRecovery, !emergency && capture.CanAbortRecovery);
                // The option cards replace the footer choices; "Stop capture safely" stays when it is needed.
                footer.SecondaryButton.gameObject.SetActive(false);
                footer.PrimaryButton.gameObject.SetActive(emergency);
            }
        }

        private void BindRecoveryOption(string id, string title, string line, UnityEngine.Events.UnityAction action, bool enabled)
        {
            const PrototypeScreen screen = PrototypeScreen.Readiness;
            if (!TryElement(screen, id, out MultiRoomPrototypeElementReference option) || option.Button == null)
                return;
            Transform titleText = option.Target.transform.Find("Copy/Title");
            if (titleText != null && titleText.TryGetComponent(out TMP_Text titleLabel))
                titleLabel.text = title;
            if (option.Text != null)
                option.Text.text = line;
            option.Button.interactable = enabled;
            if (option.Image != null)
                option.Image.color = id == "optionSync" && enabled ? Hex("5B4BE0") : Hex("E5E7F0");
            SetButtonAction(option.Button, action);
        }
    }
}
