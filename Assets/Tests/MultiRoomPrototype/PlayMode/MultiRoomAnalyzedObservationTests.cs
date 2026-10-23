using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomAnalyzedSessionTests
    {
        private void UseHoldoverPolicy() => wire.ChangeInfo = info => info["multiroom_checkpoint_timing_versions"] = new JArray(1, 2);

        [TestCase(1)] [TestCase(2)]
        public void NegotiatedClockPolicyIsPersistedAndUsedByCheckpointWithAnalysisTwo(int version)
        {
            wire.ChangeInfo = info => info["multiroom_checkpoint_timing_versions"] = new JArray(version);
            var context = FourActionsAndTail(); QueueCheckpoint(context); Pump();
            Assert.AreEqual(version, session.NegotiatedStudyTimingPolicyVersion);
            Assert.AreEqual(version, disk.Load().study_timing_policy_version);
            var checkpoint = JObject.Parse(wire.Capture.Checkpoints["cp_0001"].Json)["body"];
            Assert.AreEqual(version, (int)checkpoint["timing_policy_version"]);
            Assert.IsTrue(wire.Analyses.ContainsKey("an_cp_0001_v2"));
        }

        [Test] public void UnknownTimingPolicyRejectsStartBeforeCreatingOrCapturing()
        {
            wire.ChangeInfo = info => info["multiroom_checkpoint_timing_versions"] = new JArray(3);
            Start();
            Assert.AreEqual(CapturePhase.Failed, session.Phase);
            Assert.AreEqual("STUDY_TIMING_POLICY_UNSUPPORTED", session.ErrorCode);
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "multiroom.session.create" || request.Operation == "sniffer.start"));
        }

        [TestCase(1, 15)] [TestCase(2, 120)]
        public void NegotiatedClockEvidenceHasInclusiveAgeBoundaryAndCannotSurviveExpiry(int version, int ageSeconds)
        {
            wire.ChangeInfo = info => info["multiroom_checkpoint_timing_versions"] = new JArray(version);
            Start(); Advance(5);
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);
            wire.Capture.ClockTimestamp = false;
            AdvanceTo(5 + ageSeconds);
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.IsTrue(session.StudyTimingReady);
            Assert.IsTrue(session.EnsureStudyTimingUsable());
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            now += .002; session.Tick();
            Assert.IsFalse(session.IsActive);
            Assert.AreEqual("clock_observation_stale", (string)disk.Load().clock_diagnostics["failure"]);
            Assert.IsFalse(wire.Capture.Running);
        }

        [Test] public void HoldoverStatusWaitSurvivesOrdinaryTimeoutAndRejectedReplyNeverRenewsEvidence()
        {
            UseHoldoverPolicy(); Start(); Advance(5);
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);
            wire.HoldOperation = "sniffer.status"; AdvanceTo(10);
            var health = wire.Requests.Last(request => request.Operation == "sniffer.status");
            Assert.AreEqual(115, health.TimeoutSeconds);
            Assert.AreEqual(115, health.WatchdogTimeoutSeconds);
            AdvanceTo(30);
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.IsTrue(session.StudyTimingReady);
            Action delayed = wire.Release; wire.Release = null;
            delayed();
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.AreEqual("clock_observation_rejected", (string)disk.Load().clock_diagnostics["reason"]);
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Pump(); // A precise reply refreshes evidence on the unchanged anchor.
            Assert.Greater(disk.Load().clock_observation.client_receive_unix_ms, 1005000);
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
        }

        [Test] public void HoldoverMissingInitialCalibrationKeepsFifteenSecondStartupGrace()
        {
            UseHoldoverPolicy(); wire.Capture.ClockTimestamp = false; Start();
            AdvanceTo(15); Assert.IsTrue(session.IsActive, session.ErrorCode);
            now += .002; session.Tick();
            Assert.IsFalse(session.IsActive);
            Assert.AreEqual("clock_observation_missing", (string)disk.Load().clock_diagnostics["failure"]);
        }

        [TestCase(438, true)] [TestCase(439, false)]
        public void HoldoverCandidateMustReserveTwelveMillisecondsOfDriftMargin(int offset, bool accepted)
        {
            UseHoldoverPolicy(); Start(); Advance(5);
            string prior = JsonConvert.SerializeObject(disk.Load().clock_observation);
            wire.Capture.Utc = () => 1000000L + (long)(now * 1000) + offset;
            AdvanceTo(10);
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.AreEqual(accepted ? "clock_alignment_usable" : "clock_observation_rejected", (string)disk.Load().clock_diagnostics["reason"]);
            if (accepted)
            {
                wire.Capture.ClockTimestamp = false;
                AdvanceTo(130);
                Assert.IsTrue(session.StudyTimingReady);
                Assert.IsTrue(session.EnsureStudyTimingUsable());
            }
            else Assert.AreEqual(prior, JsonConvert.SerializeObject(disk.Load().clock_observation));
        }

        [TestCase(451)] [TestCase(-451)]
        public void HoldoverStillRejectsEvidenceBeyondFiveHundredMillisecondBound(int offset)
        {
            UseHoldoverPolicy(); Start(); Advance(5);
            wire.Capture.Utc = () => 1000000L + (long)(now * 1000) + offset;
            AdvanceTo(10);
            Assert.IsFalse(session.IsActive);
            Assert.AreEqual("clock_alignment_drift", (string)disk.Load().clock_diagnostics["failure"]);
            Assert.IsFalse(wire.Capture.Running);
        }

        [TestCase(51)] [TestCase(-51)]
        public void HoldoverStillRejectsPhoneClockJump(int step)
        {
            long wallStep = 0;
            session = new MultiRoomCaptureSession(wire, disk, () => now, () => 1000000L + (long)(now * 1000) + wallStep);
            UseHoldoverPolicy(); Start(); Advance(5); wallStep = step;
            session.Tick();
            Assert.IsFalse(session.IsActive);
            // Tick's sampling-continuity guard latches this before the later
            // clock-observation guard; inspect the preserved original cause.
            Assert.AreEqual("CLOCK_DISCONTINUITY_ABORTED", session.ErrorCode);
            Assert.AreEqual("CLOCK_DISCONTINUITY_ABORTED", disk.Load().interruption.original.code);
            Assert.AreEqual("clock_discontinuity", disk.Load().interruption.original.message);
            Assert.IsFalse(wire.Capture.Running);
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "multiroom.session.finalize"));
        }

        [Test] public void HoldoverCannotHideDisconnectionOrApplyLateStatusAfterInterruption()
        {
            UseHoldoverPolicy(); Start(); Advance(5);
            wire.HoldOperation = "sniffer.status"; AdvanceTo(10);
            Action late = wire.Release; wire.Release = null;
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);
            session.Interrupt("connection_lost"); Pump();
            Assert.IsTrue(session.Interrupted);
            Assert.IsFalse(wire.Capture.Running);
            var phase = session.Phase;
            int requests = wire.Requests.Count;
            late(); Pump();
            Assert.AreEqual(phase, session.Phase);
            Assert.AreEqual(requests, wire.Requests.Count);
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.AreEqual("CONNECTION_LOST_CAPTURE_UNCONFIRMED", session.ErrorCode);
        }

        private void StartWithIncidentClockEvidence()
        {
            Start();
            // The existing fake's fixed server offset is 2000 ms. These
            // asymmetric exchanges reproduce the saved +94/+38 ms midpoints
            // relative to that fixed offset without altering the sample axis.
            ObserveDelayedClock(5, 187, 187);
            ObserveDelayedClock(10, 84, 80);
        }

        private void RejectIncidentClockObservation()
        {
            // 608 ms RTT, 108 ms outbound => midpoint -196 ms relative to
            // the same fixed offset: 354 + abs(-196 - 94) = 644 ms.
            // Floating monotonic clock rounding can add one millisecond.
            ObserveDelayedClock(15, 608, 108);
        }

        private void ObserveAgingMarginClock(double requestAt, int rttMs, int outboundMs)
        {
            // A constant true offset permits the incident's asymmetric exchanges.
            // The tiny receipt epsilon avoids Ceiling manufacturing an extra RTT
            // millisecond; rounded UTC still records the exact integer times.
            wire.Capture.Utc = () => 1002092L + (long)Math.Round(now * 1000) + outboundMs;
            wire.HoldOperation = "sniffer.status";
            AdvanceTo(requestAt); Assert.IsNotNull(wire.Release, session.ErrorCode);
            AdvanceTo(requestAt + (rttMs - .000001) / 1000.0);
            wire.Release(); wire.Release = null;
            wire.Capture.Utc = () => 1002092L + (long)Math.Round(now * 1000);
            Pump();
        }

        private void StartWithAgingMarginClockEvidence()
        {
            session = new MultiRoomCaptureSession(wire, disk, () => now, () => 1000000L + (long)Math.Round(now * 1000));
            Start();
            ObserveAgingMarginClock(5, 92, 46); // Anchor: offset +92, radius 96, relative to the fake's 2000 ms axis.
            ObserveAgingMarginClock(10, 79, 29); // Prior bound 100 ms, growing to 101 ms before the next reply.
        }

        [Test] public void FiveHundredMillisecondIncidentCandidateKeepsValidEvidenceAfterFiftyFourMilliseconds()
        {
            StartWithAgingMarginClockEvidence();
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);
            long zero = disk.Load().client_t0_unix_ms;
            ObserveAgingMarginClock(15, 506, 56);

            var diagnostic = disk.Load().clock_diagnostics;
            Assert.AreEqual(506, (long)diagnostic["round_trip_ms"]);
            Assert.AreEqual(96, (long)diagnostic["anchor_uncertainty_ms"]);
            Assert.AreEqual(303, (long)diagnostic["observation_uncertainty_ms"]);
            Assert.AreEqual(-197, (long)diagnostic["offset_delta_ms"]);
            Assert.AreEqual(500, (long)diagnostic["total_uncertainty_ms"]);
            Assert.AreEqual(5427, (long)diagnostic["last_accepted_age_ms"]);
            Assert.AreEqual(101, (long)diagnostic["prior_projected_bound_ms"]);
            Assert.IsTrue((bool)diagnostic["overlaps_prior_interval"]);
            Assert.AreEqual("clock_observation_rejected", (string)diagnostic["reason"]);

            AdvanceTo(15.560);
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.IsTrue(session.EnsureStudyTimingUsable());
            Assert.IsTrue(wire.Capture.Running);
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.AreEqual(zero, disk.Load().client_t0_unix_ms);
            Assert.AreEqual(16, session.NextSampleIndex);
            Assert.IsTrue(session.Vectors.Samples.All(sample => sample.Vector.All(value => value == 0)));
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "sniffer.stop"));
        }

        [Test] public void AgingMarginRejectionUsesExistingRetryToRefreshEvidenceWithoutReanchoring()
        {
            StartWithAgingMarginClockEvidence();
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            long acceptedAt = disk.Load().clock_observation.client_receive_unix_ms;
            ObserveAgingMarginClock(15, 506, 56);
            int beforeRetry = wire.Requests.Count(request => request.Operation == "sniffer.status");

            ObserveAgingMarginClock(16.507, 79, 29);

            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.IsTrue(session.EnsureStudyTimingUsable());
            Assert.AreEqual(beforeRetry + 1, wire.Requests.Count(request => request.Operation == "sniffer.status"));
            Assert.Greater(disk.Load().clock_observation.client_receive_unix_ms, acceptedAt);
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.AreEqual("clock_alignment_usable", (string)disk.Load().clock_diagnostics["reason"]);
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "sniffer.stop"));
        }

        [Test] public void AgingMarginRejectionDoesNotRenewEvidenceAndRetriesRemainBoundedUntilExpiry()
        {
            StartWithAgingMarginClockEvidence();
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);
            ObserveAgingMarginClock(15, 506, 56);
            var pollTimes = new List<double>();
            session.Diagnostic += message => {
                if (message.StartsWith("send op=sniffer.status ", StringComparison.Ordinal)) pollTimes.Add(now);
            };
            wire.Capture.ClockTimestamp = false;
            AdvanceTo(25.080);

            Assert.IsFalse(session.IsActive);
            Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("STUDY_CLOCK_ALIGNMENT_FAILED", session.ErrorCode);
            Assert.AreEqual("clock_observation_stale", (string)disk.Load().clock_diagnostics["failure"]);
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.AreEqual(15001, (long)disk.Load().clock_diagnostics["observation_age_ms"]);
            Assert.AreEqual(2, pollTimes.Count(time => time >= 15 && time < 20));
            Assert.AreEqual(3, pollTimes.Count(time => time >= 20 && time < 25));
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "multiroom.session.finalize"));
        }

        [Test] public void SixHundredFortyFourMillisecondCandidateKeepsValidCooldownEvidenceAndFrozenAxis()
        {
            StartWithIncidentClockEvidence();
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);
            long zero = disk.Load().client_t0_unix_ms;
            RejectIncidentClockObservation();

            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.IsTrue(wire.Capture.Running);
            Assert.IsTrue(session.EnsureStudyTimingUsable());
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.AreEqual(zero, disk.Load().client_t0_unix_ms);
            Assert.IsTrue(session.Vectors.Samples.All(sample => sample.Vector.All(value => value == 0)));
            Assert.AreEqual(16, session.NextSampleIndex, "A rejected poll must not restart the recording's monotonic grid.");
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "sniffer.stop"));

            var diagnostic = disk.Load().clock_diagnostics;
            Assert.AreEqual("clock_observation_rejected", (string)diagnostic["reason"]);
            Assert.That((long)diagnostic["round_trip_ms"], Is.InRange(608, 609));
            Assert.That((long)diagnostic["observation_uncertainty_ms"], Is.InRange(354, 355));
            Assert.That((long)diagnostic["total_uncertainty_ms"], Is.InRange(642, 646));
            string requestId = wire.Requests.Last(request => request.Operation == "sniffer.status").Id;
            Assert.AreEqual(requestId, (string)diagnostic["request_id"]);
            Assert.AreEqual(requestId, (string)diagnostic["observation_id"]);
        }

        [Test] public void GoodRetryRefreshesObservationWithoutReplacingTheOriginalCalibration()
        {
            StartWithIncidentClockEvidence();
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            long acceptedAt = disk.Load().clock_observation.client_receive_unix_ms;
            RejectIncidentClockObservation();
            int beforeRetry = wire.Requests.Count(request => request.Operation == "sniffer.status");

            ObserveDelayedClock(16.610, 84, 80);

            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.IsTrue(session.EnsureStudyTimingUsable());
            Assert.AreEqual(beforeRetry + 1, wire.Requests.Count(request => request.Operation == "sniffer.status"));
            Assert.Greater(disk.Load().clock_observation.client_receive_unix_ms, acceptedAt);
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.AreEqual("clock_alignment_usable", (string)disk.Load().clock_diagnostics["reason"]);
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "sniffer.stop"));
        }

        [Test] public void RepeatedPoorObservationsHaveBoundedRetriesAndEventuallyExpireLastGoodEvidence()
        {
            StartWithIncidentClockEvidence();
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);
            var pollTimes = new List<double>();
            session.Diagnostic += message => {
                if (message.StartsWith("send op=sniffer.status ", StringComparison.Ordinal)) pollTimes.Add(now);
            };
            RejectIncidentClockObservation();
            wire.Capture.Utc = () => 1002000L + (long)Math.Round(now * 1000) + 108;
            double releaseAt = double.PositiveInfinity;
            for (int tick = 0; tick < 190 && session.IsActive; tick++)
            {
                wire.HoldOperation = "sniffer.status";
                now = Math.Round(now + .050, 6); Pump();
                if (wire.Release != null && double.IsPositiveInfinity(releaseAt)) releaseAt = now + .650;
                if (wire.Release != null && now >= releaseAt)
                {
                    Action release = wire.Release; wire.Release = null; releaseAt = double.PositiveInfinity;
                    release(); Pump();
                    if (session.IsActive)
                    {
                        Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
                        Assert.AreEqual("clock_observation_rejected", (string)disk.Load().clock_diagnostics["reason"]);
                    }
                }
            }
            wire.HoldOperation = null;
            if (session.IsActive) AdvanceTo(25.200);

            Assert.IsFalse(session.IsActive);
            Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("STUDY_CLOCK_ALIGNMENT_FAILED", session.ErrorCode);
            Assert.AreEqual("clock_observation_stale", (string)disk.Load().clock_diagnostics["failure"]);
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.Greater((long)disk.Load().clock_diagnostics["observation_age_ms"], 15000);
            Assert.That(pollTimes.Count(time => time >= 15 && time < 20), Is.InRange(2, 3));
            Assert.That(pollTimes.Count(time => time >= 20 && time < 25), Is.InRange(2, 3));
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "multiroom.session.finalize"));
        }

        [TestCase(5000)] [TestCase(-5000)]
        public void HighRttCannotHideDisjointServerClockStep(int serverStepMs)
        {
            Start(); Advance(5);
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);
            wire.Capture.Utc = () => 1000000L + (long)Math.Round(now * 1000) + serverStepMs;
            wire.HoldOperation = "sniffer.status";
            AdvanceTo(10); Assert.IsNotNull(wire.Release);
            AdvanceTo(11.200); wire.Release(); wire.Release = null; Pump();

            Assert.IsFalse(session.IsActive);
            Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("STUDY_CLOCK_ALIGNMENT_FAILED", session.ErrorCode);
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "multiroom.session.finalize"));
        }

        [Test] public void BroaderContradictoryObservationFailsEvenWithinFrozenAxisBudget()
        {
            Start(); Advance(5);
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            // The existing frozen-axis policy permits this precise 400 ms
            // discrepancy: its bound is 450 ms and the anchor remains fixed.
            wire.Capture.Utc = () => 1000000L + (long)Math.Round(now * 1000) + 400;
            AdvanceTo(10); Assert.IsTrue(session.IsActive, session.ErrorCode);
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);

            // A 608 ms exchange with this timestamp estimates -100 +/-354 ms.
            // Its 454 ms frozen-axis bound passes, but its interval contradicts
            // the retained +400 +/-51 ms interval. RTT cannot hide that step.
            wire.Capture.Utc = () => 1000000L + (long)Math.Round(now * 1000) + 204;
            wire.HoldOperation = "sniffer.status";
            AdvanceTo(15); Assert.IsNotNull(wire.Release);
            AdvanceTo(15.608); wire.Release(); wire.Release = null; Pump();

            Assert.IsFalse(session.IsActive);
            Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("STUDY_CLOCK_ALIGNMENT_FAILED", session.ErrorCode);
            Assert.AreEqual("clock_alignment_drift", (string)disk.Load().clock_diagnostics["failure"]);
            Assert.That((long)disk.Load().clock_diagnostics["total_uncertainty_ms"], Is.InRange(452, 456));
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "multiroom.session.finalize"));
        }

        [Test] public void HeldTimingRetryCannotStarveEmergencyStopOrApplyItsLateCallback()
        {
            StartWithIncidentClockEvidence(); RejectIncidentClockObservation();
            wire.HoldOperation = "sniffer.status";
            AdvanceTo(16.610); Assert.IsNotNull(wire.Release);
            Action late = wire.Release; wire.Release = null;
            int beforeStop = wire.Requests.Count;

            session.Finish(true); Pump();

            Assert.IsFalse(wire.Capture.Running);
            // Emergency cleanup independently inspects capture ownership and
            // then stops it before the held ordinary timing callback arrives.
            CollectionAssert.AreEqual(new[] { "sniffer.status", "sniffer.stop", "sniffer.status" },
                wire.Requests.Skip(beforeStop).Take(3).Select(request => request.Operation));
            Assert.AreEqual(1, wire.Requests.Count(request => request.Operation == "sniffer.stop"));
            var stopped = session.Phase;
            int requestsAfterStop = wire.Requests.Count;
            late(); Pump();
            Assert.AreEqual(stopped, session.Phase);
            Assert.AreEqual(requestsAfterStop, wire.Requests.Count);
            Assert.IsFalse(session.IsActive);
        }

        [Test] public void RejectedStatusDuringActionPreservesObservedNfcSampleBoundaries()
        {
            StartWithIncidentClockEvidence(); AdvanceTo(14.900);
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            Assert.IsTrue(session.TryApplyObservedNfcEdge("space_01", 1014850, out double entry, out int begin, out string reason), reason);
            Assert.AreEqual(14.850, entry, 1e-7); Assert.AreEqual(15, begin);

            RejectIncidentClockObservation();
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            AdvanceTo(16.100);
            Assert.IsTrue(session.TryApplyObservedNfcEdge(null, 1015850, out double exit, out int end, out reason), reason);
            Assert.AreEqual(15.850, exit, 1e-7); Assert.AreEqual(16, end);
            CollectionAssert.AreEqual(new[] { 15 }, session.Vectors.Samples.Where(sample => sample.Vector[0] == 1).Select(sample => sample.Index));
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.AreEqual(1000000, disk.Load().client_t0_unix_ms);
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "sniffer.stop"));
        }

        [Test] public void BackendDeathAfterRejectedObservationStillStopsCapture()
        {
            StartWithIncidentClockEvidence(); RejectIncidentClockObservation();
            wire.Capture.BackendFailed = true;
            AdvanceTo(16.610);
            Assert.IsFalse(session.IsActive);
            Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual(1, wire.Requests.Count(request => request.Operation == "sniffer.stop"));
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "multiroom.session.finalize"));
        }

        [Test] public void MissingInitialCalibrationNeverStartsObservedRoiAction()
        {
            wire.Capture.ClockTimestamp = false; Start(); Advance(5);
            Assert.IsNull(disk.Load().clock_sync);
            Assert.IsFalse(session.TryApplyObservedNfcEdge("space_01", 1005000, out _, out _, out _));
            Assert.IsTrue(session.Vectors.Samples.All(sample => sample.Vector.All(value => value == 0)));
            Assert.IsTrue(session.Vectors.Vector.All(value => value == 0));
            Assert.AreEqual(0, session.CompletedActions);
        }
    }
}
