using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    internal sealed partial class MultiRoomFlowPresentation
    {
        private Button nfcRecoveryStop;
        private void RefreshNfcView()
        {
            if (screenLookup.Count == 0 || !isActiveAndEnabled) return;
            actionMethodService = coordinator.ActionMethodService;
            BindCurrentScreen();
        }

        private void BindNfcDeviceView()
        {
            PrototypeScreen screen = state.Screen;
            bool localDeviceTest = coordinator.IsNfcDeviceValidation;
            foreach (TMP_Text label in screenLookup[screen].GetComponentsInChildren<TMP_Text>(true))
                if (label.text == "v1 prototype") label.text = localDeviceTest ? "NFC device validation" : "NFC capture validation";
            if (nfcRecoveryStop != null) nfcRecoveryStop.gameObject.SetActive(screen == PrototypeScreen.WrongTag);
            header.BadgeText.text = "NFC DEVICE TEST";
            if (IsLiveScreen(screen))
            {
                header.StepText.text = $"ACTION {Math.Min(coordinator.DeviceCompletedActions + 1, coordinator.DeviceTotalActions)} OF {coordinator.DeviceTotalActions}";
                header.ProgressFill.anchorMax = new Vector2(coordinator.DeviceTotalActions == 0 ? 0 :
                    (float)coordinator.DeviceCompletedActions / coordinator.DeviceTotalActions, 1);
            }
            SetText(screen, "stopSession", "Stop device test");
            SetTarget(screen, "timer", false);
            SetTarget(screen, "wrongTagHint", false);
            SetText(screen, "repetition", $"REPETITION {state.CurrentRepetition} OF {coordinator.DeviceRepetitions}");
            // The handoff hides the repetition line; validation builds keep the counters in Study details.
            SetText(screen, "actionCount", $"ACTION {Math.Min(coordinator.DeviceCompletedActions + 1, coordinator.DeviceTotalActions)} OF {coordinator.DeviceTotalActions}");
            switch (screen)
            {
                case PrototypeScreen.Welcome:
                    if (!localDeviceTest) break;
                    SetText(screen, "body", "Register space tags and validate action timing locally. No network capture or analysis will start.");
                    foreach (TMP_Text text in screenLookup[screen].GetComponentsInChildren<TMP_Text>(true))
                    {
                        if (text.text.IndexOf("prototype", StringComparison.OrdinalIgnoreCase) >= 0)
                            text.text = "NFC device validation";
                        if (text.text == "Action timing and pseudonymized Wi-Fi metadata")
                            text.text = "Local action timing in memory only";
                    }
                    break;
                case PrototypeScreen.Method:
                    foreach (string id in new[] { "ar", "qr" })
                    {
                        if (!TryElement(screen, id, out var method)) continue;
                        method.Button.interactable = false;
                        foreach (var label in method.Target.GetComponentsInChildren<TMP_Text>(true))
                            if (label.name == "Description") label.text = "Coming soon";
                    }
                    SetText(screen, "body", "Use NFC tags for this local device test.");
                    break;
                case PrototypeScreen.Registration:
                {
                    // Redesign v2: one "Register tag" button; the screen stays put while the phone listens.
                    bool armed = coordinator.Nfc?.RegistrationArmed == true;
                    bool listening = armed && coordinator.Nfc.ReaderEnabled;
                    bool starting = coordinator.Nfc?.ReaderStarting == true;
                    SetText(screen, "detail", coordinator.NfcMessage);
                    SetTarget(screen, "detail", !string.IsNullOrEmpty(coordinator.NfcMessage) && !state.CurrentArea.IsRegistered);
                    if (state.CurrentArea.IsRegistered)
                    {
                        Secondary("Register again", RegisterCurrentArea, coordinator.CanRegisterNfc && !armed);
                        Primary("Save & next", SaveAreaAndContinue, coordinator.CanSaveNfc);
                    }
                    else
                    {
                        footer.SecondaryButton.gameObject.SetActive(false);
                        Primary(starting ? "Starting NFC reader" : listening ? "Waiting for tag" : "Register tag",
                            RegisterCurrentArea, coordinator.CanRegisterNfc && !armed);
                    }
                }
                    break;
                case PrototypeScreen.Groups:
                    if (!localDeviceTest) break;
                    SetText(screen, "detail", string.Join("\n", state.TargetAreas.GroupBy(a => a.Group).Select(g =>
                        $"ROUND {g.Key}  {string.Join(" | ", g.Select(a => a.Name))}\n{g.Count() * coordinator.DeviceRepetitions} local actions")));
                    break;
                case PrototypeScreen.Readiness:
                    if (!localDeviceTest) break;
                    SetText(screen, "title", "Ready for NFC device validation");
                    SetText(screen, "body", "This development test validates tag registration and action timing locally. Network capture and detection analysis will not start.");
                    SetText(screen, "detail", $"{(coordinator.CanContinueFromConnection ? "OK" : "WAIT")}  Raspberry Pi connection ready\nDetection service reached: {coordinator.CanContinueFromConnection}\nCapture remains stopped: {coordinator.CanContinueFromConnection}\nNFC available/enabled: {coordinator.Nfc?.Available}/{coordinator.Nfc?.Enabled}\nSpace tags registered: {coordinator.Nfc?.Registry.Count}/{state.Areas.Count}\nTarget channel map prepared: {state.TargetCount} targets");
                    Primary("Start NFC device test", StartPreviewSession, coordinator.CanStartNfcTest);
                    break;
                case PrototypeScreen.ActionReady:
                case PrototypeScreen.ActionActive:
                    SetText(screen, "tag", "Expected tag: " + state.ActiveArea.Name);
                    SetText(screen, "actionStatus", ValidationCounters() + "\nLocal action timing active. After leaving, tap the same tag again.");
                    SetText(screen, "instruction", screen == PrototypeScreen.ActionActive
                        ? "After leaving, tap the same tag again." : "Tap the tag for " + state.ActiveArea.Name + " before entering.");
                    footer.PrimaryButton.gameObject.SetActive(false);
                    footer.SecondaryButton.gameObject.SetActive(false);
                    break;
                case PrototypeScreen.WrongTag:
                    if (nfcRecoveryStop == null)
                    {
                        nfcRecoveryStop = UnityEngine.Object.Instantiate(modalSecondaryButton, modalSecondaryButton.transform.parent);
                        nfcRecoveryStop.name = "StopNfcDeviceTestButton";
                        nfcRecoveryStop.GetComponentInChildren<TMP_Text>().text = "Stop device test";
                        SetButtonAction(nfcRecoveryStop, StopSessionEarly);
                        var modal = (RectTransform)modalSecondaryButton.transform.parent;
                        modal.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 660f);
                    }
                    nfcRecoveryStop.gameObject.SetActive(true);
                    foreach (TMP_Text label in modalSecondaryButton.transform.parent.GetComponentsInChildren<TMP_Text>())
                        if (label.name == "Eyebrow") label.text = "TAG CHECK";
                    bool unknown = coordinator.DetectedNfcSpaceId == null;
                    string detected = state.FindArea(coordinator.DetectedNfcSpaceId)?.Name;
                    modalTitle.text = unknown ? "Unknown tag" : detected + " tag detected";
                    modalBody.text = unknown ? "This tag is not registered to any configured space."
                        : "Expected " + state.ActiveArea.Name + ", detected " + detected + ". The current action is unchanged.";
                    SetText(screen, "detail", modalBody.text);
                    modalPrimaryLabel.text = unknown ? "Retry" : "Try the expected tag again";
                    modalSecondaryLabel.text = "Report mistake & restart step";
                    SetButtonAction(modalPrimaryButton, coordinator.RetryNfcTag);
                    SetButtonAction(modalSecondaryButton, ReportMistake);
                    Primary("Stop device test", StopSessionEarly);
                    break;
                case PrototypeScreen.Complete:
                    if (!localDeviceTest) break;
                    SetText(screen, "eyebrow", "LOCAL TEST COMPLETE");
                    SetText(screen, "title", sessionStoppedEarly ? "NFC device test stopped" : "NFC device validation completed");
                    SetText(screen, "body", "No server session, capture, upload, or analysis occurred. No detection result was produced.");
                    // Redesign v2 layout: the line under the title is what testers read; a local test saved nothing.
                    SetText(screen, "completeLine", "No server session, capture, upload, or analysis occurred. No detection result was produced.");
                    SetTarget(screen, "completeResults", false);
                    SetTarget(screen, "completeNote", false);
                    SetText(screen, "detail", $"{coordinator.Vectors.Channels.Count} target spaces | {coordinator.DeviceCompletedActions} completed local actions\nResults remain in memory only.");
                    Secondary("Restart device test", RestartPrototype);
                    footer.PrimaryButton.gameObject.SetActive(false);
                    break;
            }
        }
    
        // Validation builds: global action and repetition for the Study details dropdown on action screens.
        private string ValidationCounters()
        {
            return $"ACTION {Math.Min(coordinator.DeviceCompletedActions + 1, coordinator.DeviceTotalActions)} OF {coordinator.DeviceTotalActions}" +
                   $" · REPETITION {state.CurrentRepetition} OF {coordinator.DeviceRepetitions}";
        }
    }
}
