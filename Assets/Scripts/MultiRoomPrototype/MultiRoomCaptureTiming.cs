using System;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public sealed partial class MultiRoomCaptureSession
    {
        public const int StudyTimingPolicyVersion = 1;
        public const long StudyClockMaximumUncertaintyMs = 500, StudyClockMaximumObservationAgeMs = 15000;
        public const long StudyClockDriftBudgetPpm = 100;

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

        private void ObserveStudyClock(JObject body, double sentClock, long sentUtc)
        {
            long receivedUtc = utc(), elapsed = (long)Math.Round((clock() - recordingStart) * 1000);
            long rtt = (long)Math.Ceiling((clock() - sentClock) * 1000);
            if (body["server_unix_ms"]?.Type != JTokenType.Integer || (long)body["server_unix_ms"] <= 0 || rtt < 0 || rtt > 900)
            {
                record.clock_diagnostics = new JObject { ["reason"] = "clock_observation_unusable", ["received_unix_ms"] = receivedUtc, ["round_trip_ms"] = rtt };
                Save(); return; // Never refresh the usable evidence age with a failed observation.
            }
            if (Math.Abs(receivedUtc - sentUtc - rtt) > 50 || Math.Abs(receivedUtc - record.client_t0_unix_ms - elapsed) > 50)
            { FailStudyTiming("clock_domain_discontinuity"); return; }
            var observation = new CheckpointClockSync { client_send_unix_ms = sentUtc, client_receive_unix_ms = receivedUtc,
                round_trip_ms = rtt, server_unix_ms = (long)body["server_unix_ms"], client_sample_zero_elapsed_ms = elapsed };
            if (record.clock_sync == null)
            {
                // Reserve startup headroom for later transport jitter and drift.
                if (ClockUncertainty(observation) * 2 > StudyClockMaximumUncertaintyMs ||
                    record.client_t0_unix_ms + ClockOffset(observation) < record.sniffer_t0_unix_ms)
                {
                    record.clock_diagnostics = new JObject { ["reason"] = "initial_clock_observation_unusable", ["received_unix_ms"] = receivedUtc, ["round_trip_ms"] = rtt };
                    Save(); return;
                }
                record.clock_sync = observation; // This anchor is never replaced.
                Diagnostic?.Invoke("study_clock_alignment=anchored round_trip_ms=" + rtt +
                    " anchor_uncertainty_ms=" + ClockUncertainty(observation));
            }
            long uncertainty = StudyClockUncertainty(observation, 0);
            record.clock_diagnostics = new JObject { ["reason"] = uncertainty <= StudyClockMaximumUncertaintyMs ? "clock_alignment_usable" : "clock_alignment_drift",
                ["received_unix_ms"] = receivedUtc, ["round_trip_ms"] = rtt, ["offset_delta_ms"] = ClockOffset(observation) - ClockOffset(record.clock_sync),
                ["anchor_uncertainty_ms"] = ClockUncertainty(record.clock_sync), ["observation_uncertainty_ms"] = ClockUncertainty(observation),
                ["observation_age_ms"] = 0,
                ["total_uncertainty_ms"] = uncertainty, ["maximum_uncertainty_ms"] = StudyClockMaximumUncertaintyMs };
            if (uncertainty > StudyClockMaximumUncertaintyMs) { FailStudyTiming("clock_alignment_drift"); return; }
            record.clock_observation = observation;
            Save();
        }

        public bool EnsureStudyTimingUsable(bool allowInitialGrace = false)
        {
            if (!IsAnalyzedStudy || !IsActive) return !IsAnalyzedStudy || IsActive;
            if (record.clock_sync == null || record.clock_observation == null)
            {
                if (allowInitialGrace && clock() - recordingStart <= StudyClockMaximumObservationAgeMs / 1000.0) return true;
                FailStudyTiming("clock_observation_missing"); return false;
            }
            long ageMs = utc() - record.clock_observation.client_receive_unix_ms;
            double monotonicAgeMs = (clock() - recordingStart) * 1000 - record.clock_observation.client_sample_zero_elapsed_ms;
            if (ageMs < 0 || Math.Abs(ageMs - monotonicAgeMs) > 50)
            { FailStudyTiming("clock_domain_discontinuity"); return false; }
            long uncertainty = StudyClockUncertainty(record.clock_observation, ageMs);
            if (ageMs > StudyClockMaximumObservationAgeMs || uncertainty > StudyClockMaximumUncertaintyMs)
            {
                record.clock_diagnostics ??= new JObject();
                record.clock_diagnostics["observation_age_ms"] = ageMs;
                record.clock_diagnostics["total_uncertainty_ms"] = uncertainty;
                FailStudyTiming(ageMs > StudyClockMaximumObservationAgeMs ? "clock_observation_stale" : "clock_alignment_uncertainty");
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
            Vectors.StopWithoutSampling(); CollectSamples();
            record.terminal_intent = "aborted"; record.abort_reason = "capture_error"; record.terminal_unix_ms = utc();
            ObserveCore("action_reset", reason); QueueAll(); Save();
            BeginSafeStop(false, resumeSynchronization: false);
            ErrorCode = "STUDY_CLOCK_ALIGNMENT_FAILED";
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
