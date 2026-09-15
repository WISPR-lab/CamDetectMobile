using System;
using System.IO;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomCaptureCheckpointTests
    {
        private CaptureFakeTransport wire;
        private CaptureMemoryOutbox disk;
        private MultiRoomCaptureSession session;
        private double now;
        private long utcOffset;
        [SetUp] public void Setup()
        {
            now = 0; utcOffset = 0; wire = new() { Utc = () => 1000000L + (long)(now * 1000) }; disk = new(); session = NewSession();
        }
        private MultiRoomCaptureSession NewSession() => new(wire, disk, () => now, () => 1000000L + (long)(now * 1000) + utcOffset);
        private void Pump(int n = 30) { for (int i = 0; i < n; i++) session.Tick(); }
        private void CompleteInitialFourActions() { for (int i = 0; i < 4; i++) session.ActionCompleted(); }
        private void Advance(int seconds) { for (int i = 0; i < seconds; i++) { now++; Pump(); } }
        private void Start(double phaseEnd = 10, double postAction = 10)
        {
            var state = new MultiRoomPrototypeState(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space_01", "First", false, true) { IsRegistered = true, Group = 1 });
            state.Areas.Add(new PrototypeArea("space_02", "Second", false, true) { IsRegistered = true, Group = 2 });
            state.Areas.Add(new PrototypeArea("space_03", "Transit", true) { IsRegistered = true });
            session.ConfigureCheckpointTiming(phaseEnd, postAction);
            Assert.IsTrue(session.TryStart(state, 2, "checkpoint-test")); Pump();
        }
        [Test] public void NewCaptureRequiresCheckpointCapabilityBeforeCreate()
        { wire.CheckpointSupported = false; Start(); Assert.AreEqual(CapturePhase.Failed, session.Phase); Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("create"))); }
        [TestCase("multiroom.session.create")] [TestCase("multiroom.session.upload_action")]
        [TestCase("multiroom.session.append_events")] [TestCase("multiroom.session.checkpoint")]
        [TestCase("multiroom.session.status")] [TestCase("multiroom.session.finalize")] [TestCase("multiroom.session.abort")]
        public void EveryCheckpointWorkflowOperationIsRequired(string missing)
        {
            var info = wire.Info(); Assert.IsTrue(MultiRoomCaptureProtocol.SupportsCheckpoints(info));
            foreach (var value in ((JArray)info["capabilities"]).Where(c => (string)c == missing).ToArray()) value.Remove();
            Assert.IsFalse(MultiRoomCaptureProtocol.SupportsCheckpoints(info));
        }
        [TestCase(1, 4, 1)] [TestCase(2, 8, 5)] [TestCase(3, 12, 9)]
        public void DefaultScheduleHasFourRepetitionsPerTargetAndExcludesSafeTransit(int targets, int actions, int checkpoints)
        {
            var state = new MultiRoomPrototypeState(); state.Areas.Clear();
            for (int i = targets; i > 0; i--) state.Areas.Add(new PrototypeArea("space_0" + i, "Target", false, true) { Group = 1 });
            state.Areas.Add(new PrototypeArea("transit", "Transit", true) { Group = 1 });
            state.Areas.Add(new PrototypeArea("safe", "Safe") { Group = 1 });
            var schedule = MultiRoomProductionStudySchedule.TargetOrder(state);
            Assert.AreEqual(actions, schedule.Length);
            Assert.AreEqual(checkpoints, schedule.Select((_, i) => MultiRoomProductionStudySchedule.CheckpointType(i + 1)).Count(t => t != null));
            Assert.AreEqual(checkpoints, MultiRoomProductionStudySchedule.ExpectedCheckpointCount(actions));
            for (int i = 0; i < targets; i++)
                CollectionAssert.AreEqual(Enumerable.Repeat("space_0" + (i + 1), 4), schedule.Skip(i * 4).Take(4));
        }
        [Test] public void GraphGroupChangesOnlyTargetOrderNotGlobalCheckpointEligibility()
        {
            var state = new MultiRoomPrototypeState(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space_01", "First", false, true) { Group = 2 });
            state.Areas.Add(new PrototypeArea("space_02", "Second", false, true) { Group = 1 });
            CollectionAssert.AreEqual(Enumerable.Repeat("space_02", 4).Concat(Enumerable.Repeat("space_01", 4)), MultiRoomProductionStudySchedule.TargetOrder(state));
            for (int ordinal = 1; ordinal <= 8; ordinal++)
                Assert.AreEqual(ordinal < 4 ? null : ordinal == 4 ? "phase_end" : "post_action", MultiRoomProductionStudySchedule.CheckpointType(ordinal));
        }
        [Test] public void TwoTargetsRunEightActionsFiveCumulativeCheckpointsAndAckFinalBeforeStop()
        {
            var state = new MultiRoomPrototypeState(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space_01", "First", false, true) { IsRegistered = true, Group = 1 });
            state.Areas.Add(new PrototypeArea("space_02", "Second", false, true) { IsRegistered = true, Group = 1 });
            state.Areas.Add(new PrototypeArea("transit", "Transit", true));
            Assert.IsTrue(session.TryStart(state, MultiRoomProductionStudySchedule.DefaultActionsPerTarget, "eight-actions")); Pump();
            var schedule = MultiRoomProductionStudySchedule.TargetOrder(state);
            CollectionAssert.AreEqual(new[] { "server_info", "sniffer.status", "multiroom.session.create", "sniffer.start" }, wire.Requests.Select(r => r.Operation));
            for (int ordinal = 1; ordinal <= 8; ordinal++)
            {
                Assert.IsFalse(session.CheckpointPending, "The next action waits for the preceding checkpoint acknowledgement.");
                session.SetContext(1, (ordinal - 1) % 4 + 1, ordinal, 0, schedule[ordinal - 1]);
                session.SetActive(schedule[ordinal - 1]); session.Observe("action_started"); Advance(1);
                session.SetActive(null); session.Observe("action_finished"); session.ActionCompleted(); Pump();
                if (ordinal <= 3) { Assert.IsEmpty(wire.Checkpoints); continue; }
                Assert.IsTrue(session.CheckpointPending);
                int prior = ordinal - 4;
                Advance(9); Assert.AreEqual(prior, wire.Checkpoints.Count);
                wire.HoldOperation = "multiroom.session.checkpoint";
                if (ordinal == 8) session.Finish(false);
                Advance(1);
                Assert.AreEqual(prior, wire.Checkpoints.Count, "The cutoff is fixed before the two-second snapshot grace.");
                Advance(2);
                Assert.AreEqual(prior + 1, wire.Checkpoints.Count);
                Assert.AreEqual(prior, session.CheckpointCount, "Server receipt alone must not count as client acknowledgement.");
                Assert.IsTrue(session.CheckpointPending); Assert.IsTrue(wire.Running);
                Assert.IsFalse(wire.Requests.Any(r => r.Operation == "sniffer.stop"));
                var cp = JObject.Parse(wire.Checkpoints["cp_" + (ordinal - 3).ToString("D4")].Json)["body"];
                Assert.AreEqual(ordinal == 4 ? "phase_end" : "post_action", (string)cp["checkpoint_type"]);
                Assert.AreEqual(ordinal, (int)cp["action_index"]);
                Assert.AreEqual(ordinal <= 4 ? ordinal : ordinal - 4, (int)cp["repetition_index"]);
                Assert.AreEqual((int)now - 3, (int)cp["sample_end_index"]);
                if (ordinal == 4)
                {
                    foreach (var upload in wire.Uploads.Values)
                        for (int offset = sizeof(float); offset < upload.Binary.Length; offset += sizeof(float) * 2)
                            Assert.AreEqual(0f, BitConverter.ToSingle(upload.Binary, offset), "Target two has no action history at the first checkpoint.");
                }
                wire.Release(); Pump(); Assert.IsFalse(session.CheckpointPending);
                Assert.AreEqual(ordinal - 3, session.CheckpointCount);
            }
            Assert.AreEqual(CapturePhase.Completed, session.Phase, session.ErrorCode);
            Assert.AreEqual(8, session.CompletedActions); Assert.AreEqual(5, session.CheckpointCount);
            Assert.IsTrue(session.CaptureStopped); Assert.IsTrue(session.SessionFinalized);
            Assert.AreEqual(CaptureFakeTransport.SessionId, session.ServerSessionId);
            Assert.Greater(session.UploadedActionSampleCount, 0); Assert.Greater(session.EventCount, 0);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "multiroom.session.create"));
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start"));
            var operations = wire.Requests.Select(r => r.Operation).ToList();
            Assert.Less(operations.LastIndexOf("multiroom.session.checkpoint"), operations.IndexOf("sniffer.stop"));
            Assert.Less(operations.IndexOf("sniffer.stop"), operations.IndexOf("multiroom.session.finalize"));
        }
        [Test] public void TransitEventsAndNonTargetCompletionsDoNotIncrementTargetOrdinal()
        {
            Start(); session.SetContext(1, 1, 1, 0, "space_03");
            session.Observe("transit_started"); session.Observe("transit_finished"); session.ActionCompleted();
            Assert.AreEqual(0, session.CompletedActions); Assert.IsFalse(session.CheckpointPending);
        }
        [Test] public void UploadChunksDoNotScheduleCheckpointAndHealthPollContinues()
        {
            Start(); session.ActionCompleted(); Pump(); Advance(12);
            Assert.AreEqual(0, wire.Checkpoints.Count);
            Assert.AreEqual(3, wire.Requests.Count(r => r.Operation == "sniffer.status"));
            Assert.IsTrue(session.IsActive);
        }
        [Test] public void DelayedCheckpointUsesCompletedBinsAndOriginalScheduleContext()
        {
            Start(12, 7); session.SetContext(1, 2, 4, 0, "space_01"); CompleteInitialFourActions();
            session.SetContext(2, 1, 5, 0, "space_02"); Advance(11); Assert.IsEmpty(wire.Checkpoints);
            Advance(1); Assert.IsEmpty(wire.Checkpoints); Advance(2); var cp = JObject.Parse(wire.Checkpoints.Values.Single().Json)["body"];
            Assert.AreEqual("cp_0001", (string)cp["checkpoint_id"]); Assert.AreEqual("phase_end", (string)cp["checkpoint_type"]);
            Assert.AreEqual(11, (int)cp["sample_end_index"]); Assert.AreEqual(1, (int)cp["round_index"]);
            Assert.AreEqual(2, (int)cp["repetition_index"]); Assert.AreEqual(4, (int)cp["action_index"]);
            Assert.AreEqual(1005000L, (long)cp["clock_sync"]["server_unix_ms"]);
            session.ActionCompleted(); Advance(6); Assert.AreEqual(1, wire.Checkpoints.Count);
            Advance(1); Assert.AreEqual(1, wire.Checkpoints.Count); Advance(2); Assert.AreEqual(2, wire.Checkpoints.Count);
            Assert.IsTrue(JToken.DeepEquals(cp["clock_sync"], JObject.Parse(wire.Checkpoints.Values.Last().Json)["body"]["clock_sync"]), "Cumulative checkpoints freeze one calibrated time axis.");
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start")); Assert.IsTrue(wire.Running);
        }
        [TestCase("multiroom.session.upload_action")] [TestCase("multiroom.session.append_events")]
        public void CheckpointCannotPrecedeRequiredAcknowledgements(string heldOperation)
        {
            Start(); CompleteInitialFourActions(); Pump(); Advance(9);
            session.Observe("action_finished"); wire.HoldOperation = heldOperation; Advance(1);
            Assert.IsEmpty(wire.Checkpoints, "Stored server bytes alone are not an acknowledgement.");
            Assert.IsNotNull(wire.Release); wire.Release(); Pump(); Assert.IsEmpty(wire.Checkpoints); Advance(2); Assert.AreEqual(1, wire.Checkpoints.Count);
            var cp = JObject.Parse(wire.Checkpoints.Values.Single().Json)["body"];
            Assert.AreEqual(9, (int)cp["sample_end_index"]);
            Assert.IsTrue(wire.Uploads.Values.Select(r => JObject.Parse(r.Json)["body"]).Any(b => (int)b["sample_start_index"] + (int)b["sample_count"] > 9));
        }
        [Test] public void FinalCheckpointIsAcknowledgedWhileCaptureRunsBeforeStopAndFinalize()
        {
            Start(); CompleteInitialFourActions(); session.Finish(false); wire.HoldOperation = "multiroom.session.checkpoint";
            Advance(12); Assert.IsTrue(wire.Running); Assert.IsTrue(session.IsCompleting); Assert.IsFalse(wire.Requests.Any(r => r.Operation == "sniffer.stop"));
            wire.Release(); Pump(); Assert.AreEqual(CapturePhase.Completed, session.Phase, session.ErrorCode);
            var ops = wire.Requests.Select(r => r.Operation).ToList(); Assert.Less(ops.IndexOf("multiroom.session.checkpoint"), ops.IndexOf("sniffer.stop"));
            Assert.Less(ops.IndexOf("sniffer.stop"), ops.IndexOf("multiroom.session.finalize"));
            Assert.AreEqual(1, wire.Checkpoints.Count); Assert.IsNull(disk.Json);
        }
        [Test] public void LostCheckpointAcknowledgementRetainsDurableRequestWithoutReplay()
        {
            Start(); CompleteInitialFourActions(); wire.DropOperation = "multiroom.session.checkpoint"; Advance(12);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); string original = wire.Checkpoints.Values.Single().Json;
            Assert.IsTrue(disk.Load().checkpoint_intents.Any(p => p.request.json == original));
            session = NewSession(); Pump(); Assert.IsTrue(session.Recover(false)); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsTrue(session.Interrupted);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Json == original)); Assert.AreEqual(1, wire.Checkpoints.Count);
            Assert.AreEqual(original, disk.Load().checkpoint_intents.Single().request.json); Assert.IsFalse(wire.Running);
        }
        [Test] public void RestartDuringFinalDelayCannotFinalizeWithoutFinalCheckpoint()
        {
            Start(); CompleteInitialFourActions(); session.Finish(false); Advance(4);
            Assert.IsTrue(disk.Load().checkpoint_tail_pending);
            session = NewSession(); Pump(); Assert.IsTrue(session.Recover(false)); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsTrue(session.Interrupted); Assert.IsNotNull(disk.Json);
            Assert.IsEmpty(wire.Checkpoints); Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("finalize")));
        }
        [Test] public void StaleAbortControlCannotDiscardRejectedCheckpointOrReplayInterruptedData()
        {
            Start(); CompleteInitialFourActions(); wire.FailCheckpoint = true; Advance(12);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsNotNull(disk.Json);
            string original = disk.Load().checkpoint_intents.Single().request.json; int sent = wire.Requests.Count;
            Assert.IsTrue(session.Recover(true)); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode);
            Assert.IsNotEmpty(wire.Uploads); Assert.IsNotEmpty(wire.Batches); Assert.IsNotNull(disk.Json);
            Assert.AreEqual(original, disk.Load().checkpoint_intents.Single().request.json);
            Assert.IsFalse(wire.Requests.Skip(sent).Any(r => r.Operation.StartsWith("multiroom.session.")));
        }
        [TestCase(false)] [TestCase(true)]
        public void RejectedCheckpointStopsOnceAndPreservationRetryNeverResubmitsCheckpoint(bool deferredCleanup)
        {
            Start(); CompleteInitialFourActions();
            wire.FailCheckpoint = true; wire.DeferCleanup = deferredCleanup; Advance(12);
            if (deferredCleanup)
            {
                Assert.AreEqual(CapturePhase.StoppingCapture, session.Phase);
                Assert.IsTrue(session.SafetyCleanupPending);
                Pump(100); Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "multiroom.session.checkpoint"));
                wire.FlushCleanup();
            }
            Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.IsTrue(session.CaptureStopped); Assert.IsFalse(wire.Running);
            string retained = disk.Json;
            string checkpoint = disk.Load().checkpoint_intents.Single().request.json;
            Pump(300);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.AreEqual(retained, disk.Json, "Idle recovery must not append reset/stop events or retry rejected requests.");
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "multiroom.session.checkpoint"));
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.stop"));

            Assert.IsTrue(session.Recover(false)); Pump(); if (deferredCleanup) { wire.FlushCleanup(); Pump(); }
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, "An explicit unsuccessful retry must settle again.");
            Assert.AreEqual(1, wire.Requests.Count(r => r.Json == checkpoint));
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.stop"), "Verified stopped capture needs no repeated stop.");
            retained = disk.Json; Pump(300); Assert.AreEqual(retained, disk.Json);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("finalize") || r.Operation.EndsWith("abort")));

            Assert.IsTrue(session.Recover(true)); Pump(); if (deferredCleanup) { wire.FlushCleanup(); Pump(); }
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.Interrupted);
            Assert.IsNotEmpty(wire.Uploads); Assert.IsNotEmpty(wire.Batches);
            Assert.AreEqual(checkpoint, disk.Load().checkpoint_intents.Single().request.json);
        }
        [TestCase("CHECKPOINT_ALIGNMENT_FAILED: capture timestamp coverage is short 04:a1:b2:c3:d4:e5", "CHECKPOINT_ALIGNMENT_FAILED: capture timestamp coverage is short [redacted]")]
        [TestCase("Capture has no timestamped frame at the requested end; token=dev123 uid=04a1b2c3d4e5f6", "Capture has no timestamped frame at the requested end; token=[redacted] uid=[redacted]")]
        [TestCase("Capture rejected {\"token\":\"dev123\"}; Bearer short-secret", "Capture rejected {\"token\":[redacted]}; Bearer [redacted]")]
        [TestCase("04:a1:b2:c3:d4:e5", "server_error")]
        [TestCase("deadbeef", "server_error")]
        public void RejectedCheckpointReportsBoundedUsefulReasonWithoutSecretsOrHardwareIdentifiers(string failure, string reason)
        {
            var diagnostics = new System.Collections.Generic.List<string>();
            session.Diagnostic += diagnostics.Add;
            Start(); CompleteInitialFourActions(); wire.FailCheckpoint = true; wire.FailureReason = failure;
            wire.DeferCleanup = true; Advance(12); wire.FlushCleanup(); Pump(300);
            var rejection = diagnostics.Single(d => d.StartsWith("reject op="));
            StringAssert.Contains("op=multiroom.session.checkpoint", rejection);
            StringAssert.Contains("status=500 reason=" + reason, rejection);
            StringAssert.DoesNotContain("04:a1:b2:c3:d4:e5", rejection);
            StringAssert.DoesNotContain("04a1b2c3d4e5f6", rejection);
            StringAssert.DoesNotContain("dev123", rejection);
            StringAssert.DoesNotContain("deadbeef", rejection);
            Assert.Less(rejection.Length, 350);
        }
        [Test] public void FullDurableInterruptedQueueRetainsEveryRequestSampleAndEventWithoutDraining()
        {
            Start(); session.ActionCompleted(); Pump();
            var record = disk.Load();
            var template = (JObject)JObject.Parse(wire.Batches.Values.First().Json)["body"]["events"][0];
            ProtocolEvent NextEvent()
            {
                var value = (JObject)template.DeepClone(); long sequence = record.next_event_sequence++;
                value["event_id"] = "retained_event_" + sequence; value["sequence"] = sequence;
                return value.ToObject<ProtocolEvent>();
            }
            for (int i = 0; i < AtomicCaptureOutbox.MaximumPendingRequests; i++)
            {
                var request = MultiRoomProtocolV2Requests.AppendEvents(record.server_session_id, "retained_batch_" + i,
                    new[] { NextEvent() }, record.manifest, null, "retained_request_" + i, 1000000L);
                record.pending.Add(CapturePending.From(CaptureWireRequest.From(request)));
            }
            string[] originalRequests = record.pending.Select(p => p.json).ToArray();
            var originalIds = new System.Collections.Generic.HashSet<string>(record.pending.Select(p => p.id));
            record.samples.Add(new CaptureSample { index = record.next_sample_index++, values = new[] { 0f, 0f } });
            record.events.Add(NextEvent());
            record.terminal_intent = "aborted"; record.abort_reason = "app_error"; record.terminal_unix_ms = 1000000L;
            record.capture_may_be_running = false; wire.Running = false;
            long expectedEvents = record.next_event_sequence - 1;
            int expectedSamples = record.next_sample_index;
            string path = Path.Combine(Application.temporaryCachePath, "full-capture-recovery-" + Guid.NewGuid().ToString("N") + ".json");
            var atomic = new AtomicCaptureOutbox(path);
            try
            {
                atomic.Save(record);
                session = new MultiRoomCaptureSession(wire, atomic, () => now, () => 1000000L + (long)(now * 1000));
                Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
                int before = wire.Requests.Count;
                Assert.IsTrue(session.Recover(false)); Pump();
                Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsTrue(session.Interrupted);
                Assert.AreEqual(128, atomic.Load().pending.Count, "No 129th request may be appended before acknowledgement.");
                Assert.AreEqual(1, atomic.Load().samples.Count); Assert.AreEqual(1, atomic.Load().events.Count);
                Pump(200);
                Assert.AreEqual(expectedSamples, atomic.Load().next_sample_index);
                Assert.AreEqual(expectedEvents, atomic.Load().next_event_sequence - 1);
                CollectionAssert.AreEqual(originalRequests, atomic.Load().pending.Select(p => p.json));
                Assert.IsFalse(wire.Requests.Skip(before).Any(r => r.Operation.StartsWith("multiroom.session.")));
                Assert.IsFalse(wire.Requests.Any(r => r.Operation == "sniffer.stop"));
                Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start"));
                Assert.IsTrue(File.Exists(path));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }
        [Test] public void DifferentlyConfiguredDelaysStillDispatchEachCheckpointWhenDue()
        {
            Start(15, 7); session.SetContext(1, 2, 4, 0, "space_01"); CompleteInitialFourActions(); Advance(1);
            session.SetContext(2, 1, 5, 0, "space_02"); session.ActionCompleted(); Advance(9);
            Assert.AreEqual("post_action", (string)JObject.Parse(wire.Checkpoints.Values.Single().Json)["body"]["checkpoint_type"]);
            Advance(7); Assert.AreEqual(2, wire.Checkpoints.Count);
        }
        [TestCase(false)] [TestCase(true)] public void MissingOrDiscontinuousClockFailsClosed(bool wallJump)
        {
            Start(); CompleteInitialFourActions(); session.Finish(false);
            if (wallJump) utcOffset = 1000; else wire.ClockTimestamp = false;
            Advance(10); Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsTrue(session.Interrupted);
            Assert.IsEmpty(wire.Checkpoints); Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("finalize")));
        }
        [Test] public void BackendFailureStillDetectedDuringFinalCheckpointDelay()
        {
            Start(); CompleteInitialFourActions(); session.Finish(false); Advance(4); wire.BackendFailed = true; Advance(1);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.Interrupted); Assert.IsEmpty(wire.Checkpoints); Assert.IsFalse(wire.Running);
        }
    }
}
