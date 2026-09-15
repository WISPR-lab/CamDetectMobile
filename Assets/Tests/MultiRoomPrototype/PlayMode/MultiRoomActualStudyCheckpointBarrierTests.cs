using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        [UnityTest]
        public IEnumerator UnqueuedOriginDoesNotBlockReadinessAndMemoryFailureStillPreservesIt()
        {
            // Synthetic layout: two independent ROIs share a represented safe node.
            presenter.State.Connections.Single(c => c.Connects("space_01", "space_02")).DoorOrOpenBoundary = false;
            Assert.IsTrue(presenter.State.TryBuildGroups(out _));
            coordinator.RefreshPresentation();
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            Assert.AreEqual(2, coordinator.AdaptiveStudy.CurrentRound.TargetSpaceIds.Count);
            Advance(300); yield return null;
            for (int repetition = 0; repetition < 4; repetition++)
            {
                AdvanceToDeadline(); yield return new WaitForSeconds(1.1f);
                AckReader(); yield return null; Scan("040001"); yield return null;
                Advance(2); yield return new WaitForSeconds(1.1f);
                Scan("040001"); yield return null;
            }
            Assert.AreEqual(4, coordinator.AdaptiveStudy.CompletedActions.Count);
            Assert.AreEqual(AdaptiveStudyState.ObservationTail, coordinator.AdaptiveStudy.State);
            double deadline = coordinator.AdaptiveStudy.CompletedActions.Last().CompletedAt + 90;

            // Let transport and health polling progress while delaying the coordinator's
            // checkpoint-sealing work. No Unity frame is yielded during this arrangement.
            while (now < deadline)
            { now++; coordinator.CaptureSession.Tick(); }
            var session = coordinator.CaptureSession;
            var queueEvents = typeof(MultiRoomCaptureSession).GetMethod("QueueEvents", BindingFlags.Instance | BindingFlags.NonPublic);
            for (int index = 0; index < AtomicCaptureOutbox.MaximumPendingRequests && session.PendingCount < AtomicCaptureOutbox.MaximumPendingRequests; index++)
            {
                session.Observe("action_reset", "synthetic_transport_backlog");
                queueEvents.Invoke(session, null);
            }
            Assert.AreEqual(AtomicCaptureOutbox.MaximumPendingRequests, session.PendingCount, session.ErrorCode);

            coordinator.AdaptiveStudy.Tick();
            Assert.AreEqual("space_02", coordinator.AdaptiveStudy.CurrentSpaceId);
            Assert.AreEqual(AdaptiveStudyState.Ready, coordinator.AdaptiveStudy.State, "The monotonic deadline elapsed.");
            Assert.AreEqual(1, coordinator.AdaptiveStudy.DueCheckpoints.Count);
            Assert.IsFalse(session.CheckpointPending, "A cutoff has not yet been selected.");
            Assert.IsFalse(coordinator.DeviceRunning);
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            coordinator.NavigateTo(PrototypeScreen.ActionReady);
            Assert.AreEqual(PrototypeScreen.ActionReady, presenter.State.Screen, "Checkpoint processing does not gate an eligible participant action.");
            Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);

            coordinator.TickAdaptiveForTests();
            Assert.IsEmpty(coordinator.AdaptiveStudy.DueCheckpoints,
                "The fixed intent has independent reserved storage even when uploads fill their transport queue.");
            Assert.IsTrue(session.CheckpointPending);
            Assert.AreEqual(1, captureDisk.Load().checkpoint_intents.Count);
            Assert.AreEqual(AtomicCaptureOutbox.MaximumPendingRequests + 1, session.PendingCount);
            Assert.IsTrue(coordinator.DeviceRunning, "Processing the selected checkpoint must not add an action-idle interval.");
            Assert.AreEqual(PrototypeScreen.ActionReady, presenter.State.Screen);
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);

            // A queue this large also reaches the existing 120-request memory safety
            // threshold. The next capture tick must stop before draining; it must not
            // manufacture successful continuation or bypass that independent guard.
            int submittedBeforeInterruption = wire.Inner.Requests.Count(r => r.Operation.StartsWith("multiroom.session."));
            session.Tick();
            Assert.IsFalse(session.IsActive, "Memory-bound safety must stop capture: " + session.Phase + "/" + session.ErrorCode);
            Assert.IsFalse(wire.Inner.Running, "The stopped owned capture is independent of the unsealed checkpoint barrier.");
            Assert.AreEqual(0, Count("multiroom.session.checkpoint"));
            Assert.IsFalse(coordinator.DeviceRunning);
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);
            // Unexpected interruption retains the frozen intent and all queued
            // data locally. It does not drain the queue or restart its grace.
            for (int index = 0; index < 400 && session.Phase != CapturePhase.Recovery; index++) session.Tick();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.Interrupted);
            Assert.AreEqual(1, Count("sniffer.stop"));
            Assert.AreEqual(0, Count("multiroom.session.finalize"));
            Assert.IsFalse(session.SessionFinalized);
            Assert.IsNotNull(captureDisk.Load());
            Assert.AreEqual(1, captureDisk.Load().checkpoint_intents.Count);
            Assert.GreaterOrEqual(captureDisk.Load().next_event_sequence - 1, AtomicCaptureOutbox.MaximumPendingRequests,
                "The real synthetic event backlog survives in retained evidence without replay.");
            Assert.AreEqual(submittedBeforeInterruption, wire.Inner.Requests.Count(r => r.Operation.StartsWith("multiroom.session.")));
            Assert.AreEqual(4, session.CompletedActions);
        }
    }
}
