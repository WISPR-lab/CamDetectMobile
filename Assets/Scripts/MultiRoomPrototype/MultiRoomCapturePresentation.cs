using System;
using System.Linq;
using TMPro;

namespace CamDetect.MultiRoomPrototype
{
    internal sealed partial class MultiRoomFlowPresentation
    {
        private void BindCaptureView()
        {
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
            if (state.Screen == PrototypeScreen.Method) SetText(state.Screen, "body", "Use NFC tags for this capture validation session.");
            if (state.Screen == PrototypeScreen.Groups)
                SetText(state.Screen, "detail", string.Join("\n", state.TargetAreas.GroupBy(a => a.Group).Select(g => $"ROUND {g.Key}  {string.Join(" | ", g.Select(a => a.Name))}\n{g.Count() * coordinator.CaptureRepetitions} actions")));
            if (state.Screen == PrototypeScreen.ActionReady || state.Screen == PrototypeScreen.ActionActive)
                SetText(state.Screen, "actionStatus", capture?.Syncing == true ? "Capture active · Syncing action data" : "Capture active. After leaving, tap the same tag again.");
            if (state.Screen == PrototypeScreen.Readiness)
            {
                bool recovering = phase == CapturePhase.Recovery;
                bool emergency = capture?.CanStopSafely == true;
                bool idle = phase == CapturePhase.Idle || phase == CapturePhase.Failed;
                string status = phase == CapturePhase.CreatingSession ? "Creating session" : phase == CapturePhase.StartingCapture ? "Starting capture" :
                    phase == CapturePhase.StoppingCapture ? "Stopping capture" : phase == CapturePhase.Synchronizing ? "Syncing action data" :
                    phase == CapturePhase.Verifying || phase == CapturePhase.Finalizing || phase == CapturePhase.Aborting ? "Confirming stored data" :
                    phase == CapturePhase.RecoveringServer || phase == CapturePhase.RecoveringSession || phase == CapturePhase.RecoveringCapture ? "Checking recovery state" : "Checking session readiness";
                SetText(state.Screen, "title", recovering ? "Capture session recovery" : idle ? "Ready for NFC capture validation" : status);
                SetText(state.Screen, "body", recovering ? "An unfinished session is saved on this device. Synchronize it or stop capture and abort before starting another session." : "Capture and NFC action data will be stored. Analysis will not run in this validation stage.");
                SetText(state.Screen, "detail", recovering ? $"Capture stopped is unconfirmed: {capture.CaptureMayBeRunning}\nPending uploads: {capture.PendingCount}\nRecovery code: {capture.ErrorCode}\n{capture.SafetyRecoveryMessage}" :
                    $"Real preflight ready: {coordinator.CanContinueFromConnection}\nProtocol v2 supported: {coordinator.CaptureV2Supported}\nCapture without analysis supported: {coordinator.CaptureWithoutAnalysisSupported}\nCapture-only gateway: {coordinator.CaptureOnly}\nNFC available/enabled: {coordinator.Nfc?.Available}/{coordinator.Nfc?.Enabled}\nSelected target tags: {state.TargetAreas.Count(a => coordinator.Nfc?.Registry.Has(a.Id) == true)}/{state.TargetCount}\n{(idle ? "Capture must be stopped before startup" : status)}\nPending uploads: {capture?.PendingCount ?? 0}");
                Primary(emergency ? "Stop capture safely" : recovering ? "Resume synchronization" : idle ? "Start capture session" : status,
                    emergency ? coordinator.StopCaptureSafely : recovering ? coordinator.ResumeCaptureSynchronization : StartPreviewSession, emergency || (recovering && capture.CanRecover) || (idle && coordinator.CanStartCapture));
                if (recovering && !emergency) Secondary("Stop capture and abort", coordinator.AbortCaptureRecovery, capture.CanAbortRecovery);
                else footer.SecondaryButton.gameObject.SetActive(false);
            }
            if (state.Screen == PrototypeScreen.Complete)
            {
                SetText(state.Screen, "eyebrow", "CAPTURE VALIDATION COMPLETE");
                SetText(state.Screen, "title", phase == CapturePhase.Aborted ? "Capture session aborted" : "Capture session completed");
                SetText(state.Screen, "body", "Action data stored successfully\nAnalysis has not been run");
                SetText(state.Screen, "detail", $"{coordinator.DeviceCompletedActions} completed actions · {capture?.AcknowledgedChunks ?? 0} acknowledged chunks");
                footer.PrimaryButton.gameObject.SetActive(false);
                footer.SecondaryButton.gameObject.SetActive(false);
            }
        }
    }
}
