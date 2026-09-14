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
        public IEnumerator UnqueuedDueCheckpointBlocksRealReadinessWithoutMovingDeadline()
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
            Assert.AreEqual("space_02", coordinator.AdaptiveStudy.CurrentSpaceId);
            double deadline = coordinator.AdaptiveStudy.Deadline;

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

            coordinator.TickAdaptiveForTests();
            Assert.AreEqual(AdaptiveStudyState.Ready, coordinator.AdaptiveStudy.State, "The monotonic deadline elapsed.");
            Assert.AreEqual(1, coordinator.AdaptiveStudy.DueCheckpoints.Count);
            Assert.IsFalse(session.CheckpointPending, "The full upload/event queue still prevents checkpoint materialization.");
            Assert.IsFalse(coordinator.DeviceRunning);
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen);
            coordinator.NavigateTo(PrototypeScreen.ActionReady);
            Assert.AreEqual(PrototypeScreen.Readiness, presenter.State.Screen, "Navigation cannot bypass the unsealed checkpoint barrier.");
            Assert.IsFalse(coordinator.Nfc.ReaderEnabled);
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);

            // A queue this large also reaches the existing 120-request memory safety
            // threshold. The next capture tick must stop before draining; it must not
            // manufacture successful continuation or bypass that independent guard.
            session.Tick();
            Assert.IsFalse(session.IsActive, "Memory-bound safety must stop capture: " + session.Phase + "/" + session.ErrorCode);
            Assert.IsFalse(wire.Inner.Running, "The stopped owned capture is independent of the unsealed checkpoint barrier.");
            Assert.AreEqual(0, Count("multiroom.session.checkpoint"));
            Assert.IsFalse(coordinator.DeviceRunning);
            Assert.AreEqual(deadline, coordinator.AdaptiveStudy.Deadline);
            // The normal stop/recovery machinery now uploads those retained requests
            // while capture is stopped and records an aborted study, never completion.
            for (int index = 0; index < 400 && session.Phase != CapturePhase.Aborted && session.Phase != CapturePhase.Recovery; index++) session.Tick();
            yield return AwaitPhase(CapturePhase.Aborted);
            Assert.AreEqual(1, Count("sniffer.stop"));
            Assert.AreEqual(0, Count("multiroom.session.finalize"));
            Assert.GreaterOrEqual(session.EventCount, AtomicCaptureOutbox.MaximumPendingRequests,
                "The real synthetic event backlog must survive safe-stop synchronization.");
            Assert.AreEqual(4, session.CompletedActions);
        }
    }
}
