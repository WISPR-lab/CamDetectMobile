using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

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
        [Test] public void UploadChunksDoNotScheduleCheckpointAndHealthPollContinues()
        {
            Start(); session.ActionCompleted(); Pump(); Advance(12);
            Assert.AreEqual(0, wire.Checkpoints.Count);
            Assert.AreEqual(3, wire.Requests.Count(r => r.Operation == "sniffer.status"));
            Assert.IsTrue(session.IsActive);
        }
        [Test] public void DelayedCheckpointUsesCompletedBinsAndOriginalScheduleContext()
        {
            Start(12, 7); session.SetContext(1, 2, 4, 0, "space_01"); session.ActionCompleted("phase_end");
            session.SetContext(2, 1, 5, 0, "space_02"); Advance(11); Assert.IsEmpty(wire.Checkpoints);
            Advance(1); var cp = JObject.Parse(wire.Checkpoints.Values.Single().Json)["body"];
            Assert.AreEqual("cp_0001", (string)cp["checkpoint_id"]); Assert.AreEqual("phase_end", (string)cp["checkpoint_type"]);
            Assert.AreEqual(11, (int)cp["sample_end_index"]); Assert.AreEqual(1, (int)cp["round_index"]);
            Assert.AreEqual(2, (int)cp["repetition_index"]); Assert.AreEqual(4, (int)cp["action_index"]);
            Assert.AreEqual(1005000L, (long)cp["clock_sync"]["server_unix_ms"]);
            session.ActionCompleted("post_action"); Advance(6); Assert.AreEqual(1, wire.Checkpoints.Count);
            Advance(1); Assert.AreEqual(2, wire.Checkpoints.Count);
            Assert.IsTrue(JToken.DeepEquals(cp["clock_sync"], JObject.Parse(wire.Checkpoints.Values.Last().Json)["body"]["clock_sync"]), "Cumulative checkpoints freeze one calibrated time axis.");
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start")); Assert.IsTrue(wire.Running);
        }
        [TestCase("multiroom.session.upload_action")] [TestCase("multiroom.session.append_events")]
        public void CheckpointCannotPrecedeRequiredAcknowledgements(string heldOperation)
        {
            Start(); session.ActionCompleted("phase_end"); Pump(); Advance(9);
            session.Observe("action_finished"); wire.HoldOperation = heldOperation; Advance(1);
            Assert.IsEmpty(wire.Checkpoints, "Stored server bytes alone are not an acknowledgement.");
            Assert.IsNotNull(wire.Release); wire.Release(); Pump(); Assert.AreEqual(1, wire.Checkpoints.Count);
            var cp = JObject.Parse(wire.Checkpoints.Values.Single().Json)["body"];
            Assert.AreEqual(9, (int)cp["sample_end_index"]);
            Assert.IsTrue(wire.Uploads.Values.Select(r => JObject.Parse(r.Json)["body"]).Any(b => (int)b["sample_start_index"] + (int)b["sample_count"] > 9));
        }
        [Test] public void FinalCheckpointIsAcknowledgedWhileCaptureRunsBeforeStopAndFinalize()
        {
            Start(); session.ActionCompleted("phase_end"); session.Finish(false); wire.HoldOperation = "multiroom.session.checkpoint";
            Advance(10); Assert.IsTrue(wire.Running); Assert.IsTrue(session.IsCompleting); Assert.IsFalse(wire.Requests.Any(r => r.Operation == "sniffer.stop"));
            wire.Release(); Pump(); Assert.AreEqual(CapturePhase.Completed, session.Phase, session.ErrorCode);
            var ops = wire.Requests.Select(r => r.Operation).ToList(); Assert.Less(ops.IndexOf("multiroom.session.checkpoint"), ops.IndexOf("sniffer.stop"));
            Assert.Less(ops.IndexOf("sniffer.stop"), ops.IndexOf("multiroom.session.finalize"));
            Assert.AreEqual(1, wire.Checkpoints.Count); Assert.IsNull(disk.Json);
        }
        [Test] public void LostCheckpointAcknowledgementReplaysDurableIdenticalRequest()
        {
            Start(); session.ActionCompleted("phase_end"); wire.DropOperation = "multiroom.session.checkpoint"; Advance(10);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); string original = wire.Checkpoints.Values.Single().Json;
            Assert.IsTrue(disk.Load().pending.Any(p => p.json == original));
            session = NewSession(); Pump(); Assert.IsTrue(session.Recover(false)); Pump();
            Assert.AreEqual(CapturePhase.Aborted, session.Phase, session.ErrorCode);
            Assert.AreEqual(2, wire.Requests.Count(r => r.Json == original)); Assert.AreEqual(1, wire.Checkpoints.Count);
        }
        [Test] public void RestartDuringFinalDelayCannotFinalizeWithoutFinalCheckpoint()
        {
            Start(); session.ActionCompleted("phase_end"); session.Finish(false); Advance(4);
            Assert.IsTrue(disk.Load().checkpoint_tail_pending);
            session = NewSession(); Pump(); Assert.IsTrue(session.Recover(false)); Pump();
            Assert.AreEqual(CapturePhase.Aborted, session.Phase, session.ErrorCode);
            Assert.IsEmpty(wire.Checkpoints); Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("finalize")));
        }
        [Test] public void ExplicitAbortCanDiscardRejectedDerivedCheckpointAndRetainActionEventUploads()
        {
            Start(); session.ActionCompleted("phase_end"); wire.FailCheckpoint = true; Advance(10);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsNotNull(disk.Json);
            Assert.IsTrue(session.Recover(true)); Pump(); Assert.AreEqual(CapturePhase.Aborted, session.Phase, session.ErrorCode);
            Assert.IsNotEmpty(wire.Uploads); Assert.IsNotEmpty(wire.Batches); Assert.IsNull(disk.Json);
        }
        [Test] public void DifferentlyConfiguredDelaysStillDispatchEachCheckpointWhenDue()
        {
            Start(15, 7); session.SetContext(1, 2, 2, 0, "space_01"); session.ActionCompleted("phase_end"); Advance(1);
            session.SetContext(2, 1, 3, 0, "space_02"); session.ActionCompleted("post_action"); Advance(7);
            Assert.AreEqual("post_action", (string)JObject.Parse(wire.Checkpoints.Values.Single().Json)["body"]["checkpoint_type"]);
            Advance(7); Assert.AreEqual(2, wire.Checkpoints.Count);
        }
        [TestCase(false)] [TestCase(true)] public void MissingOrDiscontinuousClockFailsClosed(bool wallJump)
        {
            Start(); session.ActionCompleted("phase_end"); session.Finish(false);
            if (wallJump) utcOffset = 1000; else wire.ClockTimestamp = false;
            Advance(10); Assert.AreEqual(CapturePhase.Aborted, session.Phase, session.ErrorCode);
            Assert.IsEmpty(wire.Checkpoints); Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("finalize")));
        }
        [Test] public void BackendFailureStillDetectedDuringFinalCheckpointDelay()
        {
            Start(); session.ActionCompleted("phase_end"); session.Finish(false); Advance(4); wire.BackendFailed = true; Advance(1);
            Assert.AreEqual(CapturePhase.Aborted, session.Phase); Assert.IsEmpty(wire.Checkpoints);
        }
    }
}
