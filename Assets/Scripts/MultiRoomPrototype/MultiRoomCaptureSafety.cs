using System;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public sealed partial class MultiRoomCaptureSession
    {
        public const double HealthIntervalSeconds = 5;
        private const double CleanupTimeoutSeconds = 45;
        private bool safetyBusy, metadataUnreadable, safetyResumeSynchronization;
        private int safetyGeneration;
        private double safetyDeadline, nextHealthCheck;
        public bool SafetyCleanupPending => safetyBusy;
        public bool SafetyCaptureStopped { get; private set; }
        public bool CanStopSafely => (loadFailed || Interrupted) && !safetyBusy && Phase != CapturePhase.Archiving && Phase != CapturePhase.Archived;
        public string SafetyRecoveryMessage => SafetyCaptureStopped
            ? metadataUnreadable ? "Capture stopped; session recovery metadata is unreadable." : "Capture stopped; interrupted experiment data retained."
            : "Capture stop is unconfirmed. Recovery evidence is retained.";

        private static bool IsCaptureHealthy(JObject body) => (string)body["status"] == "running" &&
            body["capture_ready"]?.Type == JTokenType.Boolean && (bool)body["capture_ready"] &&
            body["ownership_verified"]?.Type == JTokenType.Boolean && (bool)body["ownership_verified"] &&
            (bool?)body["capture_ended_unexpectedly"] != true;

        private static bool IsCaptureStopped(JObject body) => (string)body["status"] == "stopped" &&
            body["ownership_verified"]?.Type == JTokenType.Boolean && (bool)body["ownership_verified"];

        private bool EnsureSamplingContinuity()
        {
            if (!IsActive) return true;
            bool clockJump = Math.Abs(utc() - record.client_t0_unix_ms - (clock() - recordingStart) * 1000) > 50;
            if (!clockJump && clock() < recordingStart + Vectors.Samples.Count + 1) return true;
            // Do not let the recorder append a late observation with a compressed index.
            LatchInterruption(Failure(clockJump ? "CLOCK_DISCONTINUITY_ABORTED" : "SAMPLING_GAP_ABORTED",
                clockJump ? "clock_discontinuity" : "sampling_gap"));
            return false;
        }

        public void StopCaptureSafely()
        {
            if (Interrupted) { RetryInterruptedPreservation(); return; }
            if (CanStopSafely) BeginSafeStop(true);
        }

        private void BeginSafeStop(bool verifyIdentity, bool verifyRunning = false, bool resumeSynchronization = true)
        {
            if (safetyBusy) return;
            generation++; inFlight = null; checkpointInFlight = null; transport.Cancel();
            safetyBusy = true; safetyResumeSynchronization = resumeSynchronization && !Interrupted;
            SafetyCaptureStopped = false; ++safetyGeneration;
            Vectors.StopWithoutSampling(); SetPhase(CapturePhase.StoppingCapture);
            if (verifyIdentity)
                SafetySend("server_info", body =>
                {
                    if ((string)body["service"] != "CamDetectRfcommDebug" ||
                        (string)body["uuid"] != "8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21" ||
                        (string)body["protocol"] != "uint32_be_json_len + uint32_be_binary_len + json + binary")
                    { SafetyFailed(); return; }
                    SafetyInspect(false);
                });
            else if (verifyRunning) SafetyInspect(true);
            else SafetyStop();
        }
        private void SafetyInspect(bool requireRunning)
        {
            SafetySend("sniffer.status", body =>
            {
                if (requireRunning && !IsCaptureHealthy(body)) CaptureEndedUnexpectedly();
                if (IsCaptureStopped(body)) SafetyStopped();
                else SafetyStop();
            });
        }
        private void SafetyStop()
        {
            SafetySend("sniffer.stop", body =>
            {
                if ((bool?)body["capture_ended_unexpectedly"] == true) CaptureEndedUnexpectedly();
                if ((string)body["status"] != "stopped") { SafetyFailed(); return; }
                // Terminal cleanup requires a second independent reconciled OS status.
                SafetySend("sniffer.status", status =>
                {
                    if ((bool?)status["capture_ended_unexpectedly"] == true) CaptureEndedUnexpectedly();
                    if (IsCaptureStopped(status)) SafetyStopped(); else SafetyFailed();
                });
            });
        }
        private void CaptureEndedUnexpectedly()
        {
            if (record == null || record.terminal_sent || loadFailed) return;
            LatchInterruption(Failure(CaptureStartFailed ? "CAPTURE_START_FAILED" : "CAPTURE_BACKEND_FAILED", "Capture backend ended unexpectedly"));
        }
        private void SafetyStopped()
        {
            safetyBusy = false; SafetyCaptureStopped = true; stopConfirmed = true;
            if (record != null) record.capture_may_be_running = false;
            if (Interrupted) { InterruptedStopVerified(); return; }
            if (loadFailed) { SetPhase(CapturePhase.Recovery); return; }
            ObserveCore("capture_stopped"); Save();
            SetPhase(safetyResumeSynchronization ? CapturePhase.Synchronizing : CapturePhase.Recovery);
        }
        private void SafetyFailed()
        {
            safetyBusy = false; ++safetyGeneration;
            if (Interrupted) { AddInterruptionSecondary("CAPTURE_STOP_UNCONFIRMED"); TryPersistInterruption(); }
            else ErrorCode = "CAPTURE_STOP_UNCONFIRMED";
            SetPhase(CapturePhase.Recovery);
        }
        private void SafetySend(string operation, Action<JObject> completed)
        {
            int current = safetyGeneration;
            var request = CaptureWireRequest.Control(operation, utc(), operation == "sniffer.stop" && !string.IsNullOrEmpty(record?.capture_id)
                ? new JObject { ["expected_capture_id"] = record.capture_id } : null);
            safetyDeadline = clock() + CleanupTimeoutSeconds;
            Diagnostic?.Invoke("cleanup_send op=" + operation + " request_id=" + request.Id);
            try
            {
                transport.SendCleanup(request, json =>
                {
                    if (!safetyBusy || current != safetyGeneration) return;
                    try
                    {
                        if (json == null) { SafetyFailed(); return; }
                        var envelope = JObject.Parse(json);
                        if ((string)envelope["id"] != request.Id || (string)envelope["op"] != operation ||
                            envelope["ok"]?.Type != JTokenType.Boolean || !(bool)envelope["ok"] ||
                            (int?)envelope["status"] != 200 || !(envelope["body"] is JObject body))
                        { SafetyFailed(); return; }
                        Diagnostic?.Invoke("cleanup_ack op=" + operation + " request_id=" + request.Id);
                        completed(body);
                    }
                    catch (Exception) { if (!loadFailed || !safetyBusy) SafetyFailed(); }
                });
            }
            catch (Exception) { SafetyFailed(); }
        }
    }
}
