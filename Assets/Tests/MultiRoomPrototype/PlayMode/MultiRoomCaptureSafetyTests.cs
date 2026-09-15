using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomCaptureSafetyTests
    {
        private CaptureFakeTransport wire;
        private CaptureMemoryOutbox disk;
        private MultiRoomCaptureSession session;
        private double now;
        private MultiRoomPrototypeState state;
        [SetUp] public void Setup()
        {
            now = 0; wire = new(); disk = new(); session = NewSession(); state = new(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space1", "First", false, true) { IsRegistered = true, Group = 1 });
            state.Areas.Add(new PrototypeArea("space2", "Second", false, true) { IsRegistered = true, Group = 1 });
        }
        private MultiRoomCaptureSession NewSession() => new(wire, disk, () => now, () => 1000000L + (long)(now * 1000));
        private void Pump(int n = 25) { for (int i = 0; i < n; i++) session.Tick(); }
        private void Start() { Assert.IsTrue(session.TryStart(state, 1, "safety-test")); Pump(); Assert.IsTrue(session.IsActive, session.ErrorCode); }
        [Test] public void CaptureOnlyCapabilityRequiredBeforeSessionCreate()
        { wire.CaptureOnly = false; session.TryStart(state, 1, "test"); Pump(); Assert.AreEqual(CapturePhase.Failed, session.Phase); Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.create")); }
        [Test] public void UnverifiedStoppedStatusCannotAuthorizeCreateOrTerminalCleanup()
        {
            wire.OwnershipVerified = false; session.TryStart(state, 1, "test"); Pump();
            Assert.AreEqual(CapturePhase.Failed, session.Phase); Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("create")));
            wire.OwnershipVerified = true; Start(); wire.OwnershipVerified = false; session.Finish(false); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsNotNull(disk.Json);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("finalize") || r.Operation.EndsWith("abort")));
        }
        [TestCase("launching")] [TestCase("stopping")]
        public void RecoveryStopsUncertainGatewayLaunchAndStopStates(string status)
        {
            Start(); int sent = wire.Requests.Count; session = NewSession(); wire.StatusOverride = status; Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.Interrupted);
            Assert.IsTrue(session.SafetyCaptureStopped); Assert.IsNotNull(disk.Json);
            Assert.IsFalse(session.CanRecover, "Only preservation cleanup is permitted after restart.");
            Assert.IsFalse(wire.Requests.Skip(sent).Any(r => r.Operation.StartsWith("multiroom.session.")));
            Assert.IsFalse(wire.Running); Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start"));
        }
        [Test] public void RestartCannotTrustLegacyUnverifiedStoppedStatus()
        {
            Start(); session = NewSession(); wire.StatusOverride = "stopped"; wire.OwnershipVerified = false; Pump();
            Assert.IsTrue(session.CaptureMayBeRunning); Assert.IsTrue(session.RetryInterruptedPreservation()); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsNotNull(disk.Json);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("finalize") || r.Operation.EndsWith("abort")));
        }
        [Test] public void DeferredEmergencyStopSurvivesOrdinaryCancellationAfterDiskFailure()
        {
            Start(); string saved = disk.Json; wire.DeferCleanup = true; disk.FailSave = true;
            session.SetActive("space1"); session.Observe("action_started");
            Assert.IsTrue(session.SafetyCleanupPending); Assert.IsTrue(wire.Running);
            Assert.GreaterOrEqual(wire.CancelCount, 2); wire.Cancel(); wire.FlushCleanup();
            Assert.IsFalse(wire.Running); Assert.IsTrue(session.SafetyCaptureStopped); Assert.AreEqual(saved, disk.Json);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.stop"));
            Assert.IsFalse(wire.Requests.Any(r => r.Operation.EndsWith("finalize") || r.Operation.EndsWith("abort")));
        }
        [TestCase(true)] [TestCase(false)] public void DelayedFinalOrNonterminalEdgeInterruptsWithoutCompressedSamples(bool final)
        {
            Start(); session.SetActive("space1"); now = 1; session.Tick(); now = 5;
            if (final) session.Finish(false); else session.SetActive(null);
            Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode);
            Assert.IsTrue(session.Interrupted); Assert.IsTrue(session.SafetyCaptureStopped); Assert.IsNotNull(disk.Json);
            Assert.AreEqual(2, session.Vectors.Samples.Count, "No guessed late row or compressed final sentinel.");
            Assert.IsFalse(wire.Requests.Any(r => r.Operation.StartsWith("multiroom.session.") && !r.Operation.EndsWith("create")));
        }
        [Test] public void ActiveBackendDeathDetectedByBoundedHealthCheck()
        {
            Start(); session.SetActive("space1");
            for (int i = 1; i <= 4; i++) { now = i; session.Tick(); }
            wire.BackendFailed = true; now = 5; Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode);
            Assert.IsTrue(session.Interrupted); Assert.IsTrue(session.SafetyCaptureStopped); Assert.IsNotNull(disk.Json);
            CollectionAssert.AreEqual(new[] { 0, 0 }, session.Vectors.Vector);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation.StartsWith("multiroom.session.") && !r.Operation.EndsWith("create")));
        }
        [Test] public void BackendDeathImmediatelyBeforeFinalEdgeCannotFinalizeCompleted()
        {
            Start(); wire.BackendFailed = true; session.Finish(false); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.Interrupted);
            Assert.IsTrue(session.SafetyCaptureStopped); Assert.IsNotNull(disk.Json);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation.StartsWith("multiroom.session.") && !r.Operation.EndsWith("create")));
        }
        [TestCase(true)] [TestCase(false)] public void CorruptOutboxCanStopCaptureWithoutInventingSessionAndPreservesBytes(bool ownershipVerified)
        {
            string path = Path.Combine(Application.temporaryCachePath, "corrupt-capture-" + Guid.NewGuid().ToString("N") + ".json");
            byte[] corrupt = System.Text.Encoding.UTF8.GetBytes("{incomplete recovery"); File.WriteAllBytes(path, corrupt);
            try
            {
                wire.Running = true; wire.DeferCleanup = true; wire.OwnershipVerified = ownershipVerified;
                session = new(wire, new AtomicCaptureOutbox(path), () => now, () => 1000000L);
                Assert.IsTrue(session.CanStopSafely); session.StopCaptureSafely(); wire.FlushCleanup();
                Assert.AreEqual(ownershipVerified, session.SafetyCaptureStopped); Assert.IsFalse(wire.Running);
                if (ownershipVerified) Assert.AreEqual("Capture stopped; session recovery metadata is unreadable.", session.SafetyRecoveryMessage);
                CollectionAssert.AreEqual(corrupt, File.ReadAllBytes(path));
                Assert.IsFalse(wire.Requests.Any(r => r.Operation.StartsWith("multiroom.session.")));
            }
            finally { File.Delete(path); }
        }
        [Test] public void AbruptProcessDeathRetainsPersistedPayloadWithoutReplayOrGracefulInterruption()
        {
            Start(); session.SetActive("space1"); now = 1; session.Tick();
            wire.HoldOperation = "multiroom.session.upload_action"; session.ActionCompleted(); Pump();
            string pending = disk.Load().pending[0].json;
            // Lose the entire old engine without Pause/Interrupt/OnDestroy or final zero.
            int sent = wire.Requests.Count; session = NewSession(); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsTrue(session.Interrupted);
            Assert.IsTrue(session.SafetyCaptureStopped); Assert.IsFalse(session.CanRecover);
            Assert.AreEqual(pending, disk.Load().pending[0].json);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Json == pending));
            Assert.IsFalse(wire.Requests.Skip(sent).Any(r => r.Operation.StartsWith("multiroom.session.")));
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start")); Assert.IsFalse(wire.Running);
        }
    }
}
