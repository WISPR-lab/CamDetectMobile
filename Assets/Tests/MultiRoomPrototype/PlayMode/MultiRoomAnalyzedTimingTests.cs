using System;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomAnalyzedSessionTests
    {
        private sealed class ObservedTagInput : INfcTagInput
        {
            public bool Available => true; public bool Enabled => true; public long Generation;
            public event Action<NfcTagScan> Scanned; public event Action<long> ReaderEnabled;
            public event Action Failed { add { } remove { } }
            public void Begin(long generation) { Generation = generation; ReaderEnabled?.Invoke(generation); }
            public void End() { } public void Dispose() { }
            public void Scan(long generation, long observed) => Scanned?.Invoke(new NfcTagScan("040001", generation, observed, observed));
        }
        private void AdvanceTo(double target)
        {
            while (now + 1 < target) { now += 1; Pump(); }
            now = target; Pump();
        }

        [TestCase(0.0, 0.850)] [TestCase(0.2, 0.850)] [TestCase(0.999, 0.850)]
        [TestCase(0.0, 0.0)] [TestCase(0.2, 0.0)] [TestCase(0.999, 0.0)]
        public void ObservedDoorwayEdgesKeepIdenticalGridWithAcceptedDeliveryLatency(double latency, double fraction)
        {
            Start(); AdvanceTo(300 + fraction + latency);
            long entryUtc = 1000000 + (long)Math.Round((300 + fraction) * 1000);
            Assert.IsTrue(session.TryApplyObservedNfcEdge("space_01", entryUtc, out double entry, out int begin, out string error), error);
            Assert.AreEqual(300 + fraction, entry, 1e-7); Assert.AreEqual(301, begin);
            AdvanceTo(310 + fraction + latency);
            long exitUtc = 1000000 + (long)Math.Round((310 + fraction) * 1000);
            Assert.IsTrue(session.TryApplyObservedNfcEdge(null, exitUtc, out double exit, out int end, out error), error);
            Assert.AreEqual(310 + fraction, exit, 1e-7); Assert.AreEqual(311, end);
            CollectionAssert.AreEqual(Enumerable.Range(301, 10), session.Vectors.Samples.Where(s => s.Vector[0] == 1).Select(s => s.Index));
            Assert.IsTrue(session.Vectors.Samples.All(s => s.Vector[1] == 0));
            var events = disk.Load().events.Where(e => e.details["doorway_timing"] != null).ToArray();
            Assert.AreEqual(2, events.Length);
            Assert.AreEqual(entryUtc, (long)events[0].details["doorway_timing"]["observed_unix_ms"]);
            Assert.AreEqual((long)Math.Round(latency * 1000), (long)events[0].details["doorway_timing"]["delivered_unix_ms"] - entryUtc);
            // The final raw action bin remains in the durable unpublished tail
            // until the supported lateness window closes.
            AdvanceTo(312 + fraction + latency); session.ActionCompleted(); Pump();
            var stored = wire.Capture.Uploads.Values.OrderBy(r => (int)JObject.Parse(r.Json)["body"]["sample_start_index"])
                .SelectMany(r => Enumerable.Range(0, (int)JObject.Parse(r.Json)["body"]["sample_count"]).Where(i => BitConverter.ToSingle(r.Binary, i * 8) == 1)
                    .Select(i => i + (int)JObject.Parse(r.Json)["body"]["sample_start_index"]));
            CollectionAssert.AreEqual(Enumerable.Range(301, 10), stored);
        }

        [Test] public void SealedSamplesRejectCorrectionAndKeepImmutableBytes()
        {
            var recorder = new MultiRoomActionVectorRecorder();
            recorder.Freeze(new[] { new PrototypeArea("space_01", "First") }, 0); recorder.Tick(1); recorder.SealSamples(2);
            var before = recorder.Samples.SelectMany(s => s.Vector).ToArray();
            Assert.IsFalse(recorder.TrySetActiveObserved("space_01", .850, 1.050, out _, out string reason));
            Assert.AreEqual("doorway_scan_crosses_sealed_samples", reason);
            CollectionAssert.AreEqual(before, recorder.Samples.SelectMany(s => s.Vector));
        }

        [Test] public void DuplicateOutOfOrderAndStaleEdgesDoNotAdvanceOrRewriteAndStopClearsImmediately()
        {
            Start(); AdvanceTo(300.9);
            Assert.IsTrue(session.TryApplyObservedNfcEdge("space_01", 1300850, out _, out _, out _));
            Assert.IsFalse(session.TryApplyObservedNfcEdge(null, 1300850, out _, out _, out string duplicate));
            Assert.AreEqual("out_of_order_doorway_scan", duplicate);
            Assert.IsFalse(session.TryApplyObservedNfcEdge(null, 1300800, out _, out _, out string order));
            Assert.AreEqual("out_of_order_doorway_scan", order);
            AdvanceTo(302.1);
            Assert.IsFalse(session.TryApplyObservedNfcEdge(null, 1300850, out _, out _, out string stale));
            Assert.AreEqual("stale_doorway_scan", stale);
            var rejectedTiming = disk.Load().events.Last(e => e.details["doorway_timing"] != null).details["doorway_timing"];
            Assert.IsFalse((bool)rejectedTiming["accepted"]); Assert.AreEqual(1300850, (long)rejectedTiming["observed_unix_ms"]);
            Assert.AreEqual(1302100, (long)rejectedTiming["delivered_unix_ms"]); Assert.AreEqual(301, (int)rejectedTiming["sample_edge_index"]);
            Assert.AreEqual(0, session.CompletedActions);
            Assert.AreEqual(1, session.Vectors.Vector[0], "Rejected timing is retained as activity, not silently zeroed.");
            var payloads = wire.Requests.Select(r => Tuple.Create(r.Json, Convert.ToBase64String(r.Binary))).ToArray();
            wire.HoldOperation = "sniffer.stop"; session.Finish(true);
            CollectionAssert.AreEqual(new[] { 0, 0 }, session.Vectors.Vector);
            CollectionAssert.AreEqual(payloads, wire.Requests.Take(payloads.Length).Select(r => Tuple.Create(r.Json, Convert.ToBase64String(r.Binary))));
        }

        [Test] public void RetiredNativeOperationCannotReachObservedSampleCorrection()
        {
            Start(); AdvanceTo(300.9); var input = new ObservedTagInput();
            using var nfc = new MultiRoomNfcActionMethodService(input, () => now);
            nfc.Registry.Synchronize(new[] { "space_01" }); nfc.Registry.Assign("space_01", "040001");
            Assert.IsTrue(nfc.OpenAction("space_01")); long old = input.Generation;
            nfc.Cancel(); Assert.IsTrue(nfc.OpenAction("space_01")); int accepted = 0;
            nfc.Changed += result => { if (result == "action_started" && session.TryApplyObservedNfcEdge("space_01", nfc.LastScanUnixMs, out _, out _, out _)) accepted++; };
            input.Scan(old, 1300850); Assert.AreEqual(0, accepted); Assert.IsTrue(session.Vectors.Vector.All(v => v == 0));
            input.Scan(input.Generation, 1300850); Assert.AreEqual(1, accepted); Assert.AreEqual(1, session.Vectors.Vector[0]);
        }

        [Test] public void LocalClockDiscontinuityCannotContinueAnalyzedSampling()
        {
            long step = 0;
            session = new MultiRoomCaptureSession(wire, disk, () => now, () => 1000000L + (long)(now * 1000) + step);
            Start(); Advance(5); step = 1000; session.Tick();
            Assert.IsFalse(session.IsActive); Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("CLOCK_DISCONTINUITY_ABORTED", session.ErrorCode);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.finalize"));
        }

        private void ObserveDelayedClock(double requestAt, int rttMs, int outboundMs)
        {
            // Separate outbound and return delay with a constant true Pi offset.
            // The fake captures the server timestamp when the request is sent;
            // adding outboundMs places that timestamp inside the exchange.
            wire.Capture.Utc = () => 1002000L + (long)Math.Round(now * 1000) + outboundMs;
            wire.HoldOperation = "sniffer.status";
            AdvanceTo(requestAt);
            Assert.IsNotNull(wire.Release, session.ErrorCode);
            AdvanceTo(requestAt + rttMs / 1000.0);
            wire.Release(); wire.Release = null;
            wire.Capture.Utc = () => 1002000L + (long)Math.Round(now * 1000);
            Pump();
        }

        [Test] public void LabStatusLatenciesDoNotDoubleCountImmutableAnchorUncertainty()
        {
            Start();
            // Saved phone log exchanges were approximately 366, 55 and 325ms.
            // Raw server timestamps were omitted, so this is a stable-clock
            // asymmetric-delay reproduction, not a claim of exact clock replay.
            ObserveDelayedClock(5, 366, 20);
            var anchor = disk.Load().clock_sync;
            Assert.IsNotNull(anchor);
            string original = JsonConvert.SerializeObject(anchor);
            ObserveDelayedClock(10, 55, 28);
            ObserveDelayedClock(15, 325, 160);
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.IsTrue(wire.Capture.Running);
            Assert.AreEqual(original, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.That((long)disk.Load().clock_diagnostics["total_uncertainty_ms"], Is.InRange(370, 378));
            Assert.AreEqual(4, wire.Requests.Count(r => r.Operation == "sniffer.status"), "Preflight plus three health polls.");
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "sniffer.stop"));
        }

        [TestCase(448, true)] [TestCase(449, true)] [TestCase(450, true)] [TestCase(451, false)]
        [TestCase(-448, true)] [TestCase(-449, true)] [TestCase(-450, true)] [TestCase(-451, false)]
        public void ImmutableAxisKeepsFiveHundredMillisecondBoundary(int offsetStepMs, bool accepted)
        {
            var diagnostics = new System.Collections.Generic.List<string>();
            session.Diagnostic += diagnostics.Add;
            Start(); Advance(5);
            string original = JsonConvert.SerializeObject(disk.Load().clock_sync);
            string acceptedObservation = JsonConvert.SerializeObject(disk.Load().clock_observation);
            wire.Capture.Utc = () => 1000000L + (long)(now * 1000) + offsetStepMs;
            Advance(4);
            // One tick observes the exact boundary before any evidence aging.
            now = 10; session.Tick();
            Assert.AreEqual(accepted, session.IsActive, session.ErrorCode);
            Assert.AreEqual(original, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.AreEqual(50 + Math.Abs(offsetStepMs), (long)disk.Load().clock_diagnostics["total_uncertainty_ms"]);
            if (accepted)
            {
                bool hasAgingMargin = 50 + Math.Abs(offsetStepMs) <= 498;
                Assert.AreEqual(hasAgingMargin ? "clock_alignment_usable" : "clock_observation_rejected",
                    (string)disk.Load().clock_diagnostics["reason"]);
                if (hasAgingMargin) Assert.AreEqual(1010000, disk.Load().clock_observation.client_receive_unix_ms);
                else Assert.AreEqual(acceptedObservation, JsonConvert.SerializeObject(disk.Load().clock_observation));
                now = 10.054; session.Tick();
                Assert.IsTrue(session.IsActive, session.ErrorCode);
                Assert.IsTrue(session.EnsureStudyTimingUsable());
            }
            if (!accepted)
            {
                Assert.AreEqual("STUDY_CLOCK_ALIGNMENT_FAILED", session.ErrorCode);
                Assert.IsFalse(wire.Capture.Running);
                StringAssert.Contains("total_uncertainty_ms=501", diagnostics.Single(x => x.StartsWith("study_clock_alignment=failed")));
            }
            Assert.AreEqual(1, diagnostics.Count(x => x.StartsWith("study_clock_alignment=anchored")));
        }

        [Test] public void AcceptedFourHundredNinetyEightMillisecondEvidenceSurvivesItsFullLifetimeThenExpires()
        {
            Start(); Advance(5);
            string anchor = JsonConvert.SerializeObject(disk.Load().clock_sync);
            wire.Capture.Utc = () => 1000000L + (long)(now * 1000) + 448;
            AdvanceTo(10);
            Assert.AreEqual("clock_alignment_usable", (string)disk.Load().clock_diagnostics["reason"]);
            Assert.AreEqual(498, (long)disk.Load().clock_diagnostics["total_uncertainty_ms"]);
            string accepted = JsonConvert.SerializeObject(disk.Load().clock_observation);
            wire.Capture.ClockTimestamp = false;

            AdvanceTo(25);
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.IsTrue(session.EnsureStudyTimingUsable());
            Assert.IsTrue(session.StudyTimingReady);
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "sniffer.stop"));

            now = 25.002; session.Tick();
            Assert.IsFalse(session.IsActive);
            Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("clock_observation_stale", (string)disk.Load().clock_diagnostics["failure"]);
            Assert.AreEqual(accepted, JsonConvert.SerializeObject(disk.Load().clock_observation));
            Assert.AreEqual(anchor, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.IsFalse(wire.Requests.Any(request => request.Operation == "multiroom.session.finalize"));
        }

        [Test] public void SixHourFiftyPpmReviewCaseStopsBeforeClockBudgetExceeded()
        {
            Start(); Advance(5); string original = JsonConvert.SerializeObject(disk.Load().clock_sync);
            wire.Capture.Utc = () => 1000000L + (long)(now * 1000) + (long)(now * .05);
            for (int second = 0; second < 21600 && session.IsActive; second++) { now++; session.Tick(); }
            Assert.IsFalse(session.IsActive); Assert.Less(now, 10000, "Fail before actual drift reaches 500ms, not at the 24-hour guard.");
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.AreEqual("STUDY_CLOCK_ALIGNMENT_FAILED", session.ErrorCode);
            Assert.IsFalse(wire.Capture.Running); Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.stop"));
            Assert.AreEqual(original, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.IsNotNull(disk.Load().clock_diagnostics["failure"]);
        }

        [Test] public void HealthySixHourRunRetainsAnchorAndRefreshesEvidence()
        {
            Start(); Advance(5); string original = JsonConvert.SerializeObject(disk.Load().clock_sync);
            int polls = wire.Requests.Count(r => r.Operation == "sniffer.status");
            for (int second = 0; second < 21600; second++) { now++; session.Tick(); }
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.AreEqual(4320, wire.Requests.Count(r => r.Operation == "sniffer.status") - polls);
            Assert.AreEqual(original, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.Greater(disk.Load().clock_observation.client_receive_unix_ms, disk.Load().clock_sync.client_receive_unix_ms);
        }

        [TestCase(1000)] [TestCase(-1000)] public void ServerClockStepCannotRebaseOrComplete(int step)
        {
            Start(); Advance(5); string original = JsonConvert.SerializeObject(disk.Load().clock_sync);
            wire.Capture.Utc = () => 1000000L + (long)(now * 1000) + step; Advance(5);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("STUDY_CLOCK_ALIGNMENT_FAILED", session.ErrorCode);
            Assert.AreEqual(original, JsonConvert.SerializeObject(disk.Load().clock_sync));
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.finalize"));
        }

        [Test] public void HighRttAndMissingObservationsDoNotRefreshEvidenceAge()
        {
            Start(); Advance(5); long originalEvidence = disk.Load().clock_observation.client_receive_unix_ms;
            wire.HoldOperation = "sniffer.status"; Advance(5); Assert.IsNotNull(wire.Release);
            now++; session.Tick(); wire.Release(); wire.Capture.ClockTimestamp = false;
            Assert.AreEqual(originalEvidence, disk.Load().clock_observation.client_receive_unix_ms);
            Advance(10);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.AreEqual("STUDY_CLOCK_ALIGNMENT_FAILED", session.ErrorCode);
            Assert.AreEqual("clock_observation_stale", (string)disk.Load().clock_diagnostics["failure"]);
        }

        [Test] public void MissingInitialClockEvidenceFailsAfterBoundedStartupGrace()
        {
            wire.Capture.ClockTimestamp = false; Start(); Advance(16);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("clock_observation_missing", (string)disk.Load().clock_diagnostics["failure"]);
        }

        [Test] public void StaleTimingBeforeResultCallbackCannotPublishDecision()
        {
            var context = FourActionsAndTail(); wire.JobState = "completed";
            wire.HoldOperation = "multiroom.session.results"; int received = 0;
            session.StudyAnalysisReceived += _ => received++;
            QueueCheckpoint(context); Pump(); Assert.IsNotNull(wire.Release);
            now += 16; wire.Release();
            Assert.AreEqual(0, received); Assert.IsFalse(session.IsActive); Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("STUDY_CLOCK_ALIGNMENT_FAILED", session.ErrorCode);
        }

        [Test] public void HistoricalVersionOneOutboxRetainsOriginalBytesAndStopsWithoutReplay()
        {
            var context = FourActionsAndTail(); wire.DropOperation = "multiroom.session.analyze";
            QueueCheckpoint(context); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            // Construct the earlier on-disk wire shape: version 1, its original
            // analysis ID, and a pending reference without the additive version.
            var retained = disk.Load(); var pending = retained.pending.Single(p => p.operation == "multiroom.session.analyze");
            var envelope = JObject.Parse(pending.json); envelope["body"]["analysis_version"] = 1;
            envelope["body"]["analysis_id"] = "an_cp_0001_v1"; pending.json = envelope.ToString(Formatting.None);
            retained.pending_analyses.Single()["analysis_id"] = "an_cp_0001_v1";
            retained.pending_analyses.Single().Remove("analysis_version");
            string original = pending.json, originalId = pending.id;
            wire.Analyses.Clear(); wire.Analyses["an_cp_0001_v1"] = pending.Request(MultiRoomProtocolV2Validation.StudyProfile);
            disk.Save(retained);
            int before = wire.Requests.Count; session = NewSession(); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.IsTrue(session.Recover(false)); Pump();
            var preserved = disk.Load().pending.Single(r => r.id == originalId);
            Assert.AreEqual(original, preserved.json);
            Assert.IsFalse(wire.Requests.Skip(before).Any(r => r.Operation.StartsWith("multiroom.session.")));
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsTrue(session.Interrupted);
            Assert.IsFalse(wire.Capture.Running); Assert.IsNotNull(disk.Json);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.finalize"));
        }

        [Test] public void HistoricalCheckpointOnlyRecoveryDoesNotStartNewVersionOneAnalysis()
        {
            var context = FourActionsAndTail(); wire.DropOperation = "multiroom.session.checkpoint";
            QueueCheckpoint(context); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            var retained = disk.Load();
            // Reconstruct the real historical FIFO layout; this test deliberately
            // exercises the old pending-request recovery path, not new retry intents.
            retained.pending.Add(retained.checkpoint_intents.Single().request);
            retained.checkpoint_intents.Clear();
            var pending = retained.pending.Single(p => p.operation == "multiroom.session.checkpoint");
            var envelope = JObject.Parse(pending.json); ((JObject)envelope["body"]).Remove("timing_policy_version");
            ((JObject)envelope["body"]).Remove("clock_observation"); pending.json = envelope.ToString(Formatting.None);
            string original = pending.json, originalId = pending.id;
            wire.Capture.Checkpoints["cp_0001"] = pending.Request(MultiRoomProtocolV2Validation.StudyProfile); disk.Save(retained);
            int before = wire.Requests.Count; session = NewSession(); Pump(); Assert.IsTrue(session.Recover(false)); Pump();
            var preserved = disk.Load().pending.Single(r => r.id == originalId);
            Assert.AreEqual(original, preserved.json);
            Assert.IsFalse(wire.Requests.Skip(before).Any(r => r.Operation.StartsWith("multiroom.session.")));
            Assert.IsEmpty(wire.Analyses); Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.analyze"));
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsTrue(session.Interrupted); Assert.IsFalse(wire.Capture.Running); Assert.IsNotNull(disk.Json);
        }
    }
}
