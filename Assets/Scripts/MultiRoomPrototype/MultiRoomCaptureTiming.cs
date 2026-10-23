using System;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public sealed partial class MultiRoomCaptureSession
    {
        public const int StudyTimingPolicyVersion = 2;
        public const long StudyClockMaximumUncertaintyMs = 500, StudyClockMaximumObservationAgeMs = 120000;
        public const long LegacyStudyClockMaximumObservationAgeMs = 15000;
        private const long StudyClockInitialCalibrationGraceMs = 15000;
        public int NegotiatedStudyTimingPolicyVersion => record?.study_timing_policy_version ?? 1;
        private long MaximumStudyClockObservationAgeMs => NegotiatedStudyTimingPolicyVersion == 2
            ? StudyClockMaximumObservationAgeMs : LegacyStudyClockMaximumObservationAgeMs;
        public const long StudyClockDriftBudgetPpm = 100;
        public const int StudyClockRetryLimit = 2;
        public const double StudyClockRetryDelaySeconds = 1;
        private int studyClockRetries;
        private double nextStudyClockRetry = double.PositiveInfinity;
        private string lastAcceptedClockRequestId;
        public bool StudyTimingReady
        {
            get
            {
                if (!IsActive || record?.clock_sync == null || record.clock_observation == null) return false;
                long age = utc() - record.clock_observation.client_receive_unix_ms;
                double monotonicAge = (clock() - recordingStart) * 1000 - record.clock_observation.client_sample_zero_elapsed_ms;
                return age >= 0 && age <= MaximumStudyClockObservationAgeMs && Math.Abs(age - monotonicAge) <= 50 &&
                    StudyClockUncertainty(record.clock_observation, age) <= StudyClockMaximumUncertaintyMs;
            }
        }

        private static long ClockOffset(CheckpointClockSync s) => s.server_unix_ms + (s.round_trip_ms + 1) / 2 - s.client_receive_unix_ms;
        private static long ClockUncertainty(CheckpointClockSync s) => (s.round_trip_ms + 1) / 2 + 50;
        // The chosen anchor offset is a fixed point, not another random offset.
        // Current evidence bounds error from that point by its own radius plus
        // the distance between midpoint estimates. Adding the anchor radius
        // again double-counts it; retain the initial and current bounds via max.
        // Keep this calculation identical to the server's aligned_timing.
        private long StudyClockUncertainty(CheckpointClockSync observation, long ageMs) =>
            Math.Max(ClockUncertainty(record.clock_sync), ClockUncertainty(observation) +
            Math.Abs(ClockOffset(observation) - ClockOffset(record.clock_sync)) +
            (Math.Max(0, ageMs) * StudyClockDriftBudgetPpm + 999999) / 1000000);

        private void ObserveStudyClock(JObject body, double sentClock, long sentUtc, string requestId)
        {
            long receivedUtc = utc(), elapsed = (long)Math.Round((clock() - recordingStart) * 1000);
            long rtt = (long)Math.Ceiling((clock() - sentClock) * 1000);
            long continuity = receivedUtc - sentUtc - rtt, axisContinuity = receivedUtc - record.client_t0_unix_ms - elapsed;
            record.clock_diagnostics = new JObject { ["request_id"] = requestId, ["observation_id"] = requestId,
                ["received_unix_ms"] = receivedUtc, ["round_trip_ms"] = rtt, ["client_send_unix_ms"] = sentUtc,
                ["exchange_continuity_residual_ms"] = continuity, ["axis_continuity_residual_ms"] = axisContinuity,
                ["last_accepted_observation_id"] = lastAcceptedClockRequestId, ["maximum_uncertainty_ms"] = StudyClockMaximumUncertaintyMs,
                ["timing_policy_version"] = NegotiatedStudyTimingPolicyVersion, ["maximum_observation_age_ms"] = MaximumStudyClockObservationAgeMs };
            // Delivery quality never suppresses evidence of a local clock jump.
            if (rtt < 0 || Math.Abs(continuity) > 50 || Math.Abs(axisContinuity) > 50)
            { FailStudyTiming("clock_domain_discontinuity"); return; }
            if (!EnsureStudyTimingUsable(true)) return;
            long priorAge = record.clock_observation == null ? 0 : receivedUtc - record.clock_observation.client_receive_unix_ms;
            if (record.clock_observation != null)
            {
                record.clock_diagnostics["last_accepted_age_ms"] = priorAge;
                record.clock_diagnostics["prior_projected_bound_ms"] = StudyClockUncertainty(record.clock_observation, priorAge);
            }
            if (body["server_unix_ms"]?.Type != JTokenType.Integer || (long)body["server_unix_ms"] <= 0)
            { RejectStudyClock("clock_observation_unusable"); return; }
            var observation = new CheckpointClockSync { client_send_unix_ms = sentUtc, client_receive_unix_ms = receivedUtc,
                round_trip_ms = rtt, server_unix_ms = (long)body["server_unix_ms"], client_sample_zero_elapsed_ms = elapsed };
            record.clock_diagnostics["observation_uncertainty_ms"] = ClockUncertainty(observation);
            if (record.clock_sync == null)
            {
                // Reserve startup headroom for later transport jitter and drift.
                if (rtt > 900 || ClockUncertainty(observation) * 2 > StudyClockMaximumUncertaintyMs ||
                    record.client_t0_unix_ms + ClockOffset(observation) < record.sniffer_t0_unix_ms)
                { RejectStudyClock("initial_clock_observation_unusable"); return; }
                record.clock_sync = observation; // This anchor is never replaced.
                Diagnostic?.Invoke("study_clock_alignment=anchored round_trip_ms=" + rtt +
                    " anchor_uncertainty_ms=" + ClockUncertainty(observation));
            }
            long uncertainty = StudyClockUncertainty(observation, 0);
            record.clock_diagnostics["offset_delta_ms"] = ClockOffset(observation) - ClockOffset(record.clock_sync);
            record.clock_diagnostics["anchor_uncertainty_ms"] = ClockUncertainty(record.clock_sync);
            record.clock_diagnostics["observation_age_ms"] = 0;
            record.clock_diagnostics["total_uncertainty_ms"] = uncertainty;
            var prior = record.clock_observation;
            long drift = (Math.Max(0, priorAge) * StudyClockDriftBudgetPpm + 999999) / 1000000;
            bool overlaps = prior != null && Math.Abs(ClockOffset(observation) - ClockOffset(prior)) <=
                ClockUncertainty(observation) + ClockUncertainty(prior) + drift;
            record.clock_diagnostics["overlaps_prior_interval"] = overlaps;
            // A noisy exchange that contradicts prior evidence cannot become
            // acceptable merely because its own midpoint is near the anchor.
            if (prior != null && ClockUncertainty(observation) > ClockUncertainty(prior) && !overlaps)
            { FailStudyTiming("clock_alignment_drift"); return; }
            if (rtt > 900 || uncertainty > StudyClockMaximumUncertaintyMs)
            {
                // Only a broader, compatible interval is a precision outlier.
                // Equally precise evidence of drift still fails against the frozen
                // anchor. Even very slow exchanges can prove a contradictory step.
                if (!overlaps || ClockUncertainty(observation) <= ClockUncertainty(prior))
                { FailStudyTiming("clock_alignment_drift"); return; }
                RejectStudyClock("clock_observation_rejected"); return;
            }
            // A candidate must remain usable while it ages between health polls.
            // Keep the valid prior evidence and retry if the candidate would cross
            // the existing bound during its maximum observation lifetime.
            if (StudyClockUncertainty(observation, MaximumStudyClockObservationAgeMs) > StudyClockMaximumUncertaintyMs)
            { RejectStudyClock("clock_observation_rejected"); return; }
            record.clock_diagnostics["reason"] = "clock_alignment_usable";
            record.clock_observation = observation;
            lastAcceptedClockRequestId = requestId;
            nextStudyClockRetry = double.PositiveInfinity;
            Save();
        }

        private void RejectStudyClock(string reason)
        {
            record.clock_diagnostics["reason"] = reason;
            // No anchor, accepted timestamp, countdown or sample bytes change.
            nextStudyClockRetry = studyClockRetries < StudyClockRetryLimit ? clock() + StudyClockRetryDelaySeconds : double.PositiveInfinity;
            Diagnostic?.Invoke("study_clock_alignment=rejected request_id=" + record.clock_diagnostics["request_id"] +
                " reason=" + reason + " candidate_bound_ms=" + record.clock_diagnostics["total_uncertainty_ms"] +
                " prior_age_ms=" + record.clock_diagnostics["last_accepted_age_ms"] +
                " prior_bound_ms=" + record.clock_diagnostics["prior_projected_bound_ms"] + " retries_used=" + studyClockRetries);
            Save();
        }

        private void SendCaptureHealthObservation(bool timingRetry = false)
        {
            if (timingRetry) studyClockRetries++;
            else { nextHealthCheck = clock() + HealthIntervalSeconds; studyClockRetries = 0; }
            nextStudyClockRetry = double.PositiveInfinity;
            double sentClock = clock(); long sentUtc = utc();
            var request = CaptureWireRequest.Control("sniffer.status", sentUtc);
            if (IsAnalyzedStudy && NegotiatedStudyTimingPolicyVersion == 2 && record.clock_observation != null)
            {
                long ageMs = sentUtc - record.clock_observation.client_receive_unix_ms;
                long baseBound = ClockUncertainty(record.clock_observation) +
                    Math.Abs(ClockOffset(record.clock_observation) - ClockOffset(record.clock_sync));
                long uncertaintyLifetimeMs = Math.Max(0, StudyClockMaximumUncertaintyMs - baseBound) * 1000000 / StudyClockDriftBudgetPpm;
                long remainingMs = Math.Min(MaximumStudyClockObservationAgeMs, uncertaintyLifetimeMs) - ageMs;
                // RFCOMM has a one-second minimum request timeout. Do not launch
                // a new request that cannot fit inside the remaining lifetime;
                // the normal timing guard still enforces the exact expiry.
                if (remainingMs < 1000) return;
                request = CaptureWireRequest.HealthStatus(sentUtc, remainingMs / 1000f);
            }
            Send(request, body =>
            {
                if (!IsCaptureHealthy(body)) { LatchInterruption(Failure("CAPTURE_BACKEND_FAILED", "Capture backend is no longer healthy", request)); return; }
                CalibrateCheckpointClock(body, sentClock, sentUtc, request.Id);
            });
        }

        public bool EnsureStudyTimingUsable(bool allowInitialGrace = false)
        {
            if (!IsAnalyzedStudy || !IsActive) return !IsAnalyzedStudy || IsActive;
            if (record.clock_sync == null || record.clock_observation == null)
            {
                if (allowInitialGrace && clock() - recordingStart <= StudyClockInitialCalibrationGraceMs / 1000.0) return true;
                FailStudyTiming("clock_observation_missing"); return false;
            }
            long ageMs = utc() - record.clock_observation.client_receive_unix_ms;
            double monotonicAgeMs = (clock() - recordingStart) * 1000 - record.clock_observation.client_sample_zero_elapsed_ms;
            if (ageMs < 0 || Math.Abs(ageMs - monotonicAgeMs) > 50)
            { FailStudyTiming("clock_domain_discontinuity"); return false; }
            long uncertainty = StudyClockUncertainty(record.clock_observation, ageMs);
            if (ageMs > MaximumStudyClockObservationAgeMs || uncertainty > StudyClockMaximumUncertaintyMs)
            {
                record.clock_diagnostics ??= new JObject();
                record.clock_diagnostics["observation_age_ms"] = ageMs;
                record.clock_diagnostics["total_uncertainty_ms"] = uncertainty;
                FailStudyTiming(ageMs > MaximumStudyClockObservationAgeMs ? "clock_observation_stale" : "clock_alignment_uncertainty");
                return false;
            }
            return true;
        }

        private void FailStudyTiming(string reason)
        {
            if (!IsActive) return;
            record.clock_diagnostics ??= new JObject();
            record.clock_diagnostics["failure"] = reason;
            record.clock_diagnostics["failure_unix_ms"] = utc();
            Diagnostic?.Invoke("study_clock_alignment=failed reason=" + reason +
                " round_trip_ms=" + record.clock_diagnostics["round_trip_ms"] +
                " anchor_uncertainty_ms=" + record.clock_diagnostics["anchor_uncertainty_ms"] +
                " observation_uncertainty_ms=" + record.clock_diagnostics["observation_uncertainty_ms"] +
                " offset_delta_ms=" + record.clock_diagnostics["offset_delta_ms"] +
                " observation_age_ms=" + record.clock_diagnostics["observation_age_ms"] +
                " total_uncertainty_ms=" + record.clock_diagnostics["total_uncertainty_ms"] +
                " maximum_uncertainty_ms=" + StudyClockMaximumUncertaintyMs);
            // Do not route a late result through the ordinary edge sampler: its
            // callback may itself arrive after a sampling gap. Retain the last
            // observed rows and stop without manufacturing another sample.
            LatchInterruption(Failure("STUDY_CLOCK_ALIGNMENT_FAILED", reason));
        }

        public bool TryApplyObservedNfcEdge(string spaceId, long observedUnixMs, out double observedAt, out int sampleIndex, out string reason)
        {
            observedAt = 0; sampleIndex = -1; reason = "capture_not_active";
            try { return ApplyObservedNfcEdge(spaceId, observedUnixMs, out observedAt, out sampleIndex, out reason); }
            catch (Exception) { reason = "observed_doorway_storage_failed"; PreserveFailure("OUTBOX_OR_CAPTURE_INVALID"); return false; }
        }
        private bool ApplyObservedNfcEdge(string spaceId, long observedUnixMs, out double observedAt, out int sampleIndex, out string reason)
        {
            observedAt = 0; sampleIndex = -1; reason = "capture_not_active";
            if (!IsActive || !IsAnalyzedStudy || !EnsureSamplingContinuity() || !EnsureStudyTimingUsable()) return false;
            double deliveredAt = clock(); long deliveredUnixMs = utc();
            observedAt = recordingStart + (observedUnixMs - record.client_t0_unix_ms) / 1000.0;
            double mapped = Math.Floor(observedAt - recordingStart + 1e-9) + 1;
            int mappedIndex = mapped >= 0 && mapped <= int.MaxValue ? (int)mapped : -1;
            if (observedUnixMs <= 0 || deliveredUnixMs < observedUnixMs || deliveredUnixMs - observedUnixMs > 1000)
            {
                reason = "stale_doorway_scan"; sampleIndex = mappedIndex;
                RecordDoorwayTiming(spaceId, false, reason, observedUnixMs, observedAt, deliveredUnixMs, deliveredAt, sampleIndex);
                return false;
            }
            bool accepted = Vectors.TrySetActiveObserved(spaceId, observedAt, deliveredAt, out sampleIndex, out reason);
            if (sampleIndex < 0) sampleIndex = mappedIndex;
            CollectSamples();
            RecordDoorwayTiming(spaceId, accepted, reason, observedUnixMs, observedAt, deliveredUnixMs, deliveredAt, sampleIndex);
            return accepted;
        }
        private void RecordDoorwayTiming(string spaceId, bool accepted, string reason, long observedUnixMs, double observedAt,
            long deliveredUnixMs, double deliveredAt, int sampleIndex)
        {
            // Event top-level time remains delivery time for compatibility.
            // Explicit observed and delivered clocks document the accepted mapping.
            ObserveCore(accepted ? spaceId == null ? "action_finished" : "action_started" : "action_reset", accepted ? null : reason,
                new JObject {
                    ["observed_unix_ms"] = observedUnixMs, ["observed_monotonic_ms"] = (long)Math.Round(observedAt * 1000),
                    ["delivered_unix_ms"] = deliveredUnixMs, ["delivered_monotonic_ms"] = (long)Math.Round(deliveredAt * 1000),
                    ["sample_edge_index"] = sampleIndex, ["accepted"] = accepted });
        }
    }
}
