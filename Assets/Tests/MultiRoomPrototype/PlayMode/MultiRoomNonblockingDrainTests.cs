using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomAnalyzedSessionTests
    {
        [Test]
        public void SlowFirstRoiAnalysisDoesNotStarveAnotherRoisCompletedResult()
        {
            var first = FourActionsAndTail();
            wire.JobState = "completed";
            wire.ChangeResults = body => {
                if ((string)body["checkpoint_id"] == "cp_0001")
                { body["state"] = "running"; body["spaces"] = new JArray(); }
            };
            var received = new List<JObject>();
            session.StudyAnalysisReceived += received.Add;
            QueueCheckpoint(first); Pump();
            int roundStart = session.NextSampleIndex;
            Advance(300);
            var windows = new JArray();
            for (int repetition = 1; repetition <= 4; repetition++)
            {
                session.SetContext(2, repetition, repetition + 4, 0, "space_02");
                int begin = session.NextSampleIndex;
                session.SetActive("space_02"); session.Observe("action_started"); Advance(2);
                session.SetActive(null); session.Observe("action_finished");
                windows.Add(new JObject { ["sample_start_index"] = begin, ["sample_end_index"] = session.NextSampleIndex });
                session.ActionCompleted(); Pump();
                if (repetition < 4) Advance(30);
            }
            Advance(11);
            var second = new JObject { ["round_id"] = "round_02", ["phase_index"] = 1, ["interval_seconds"] = 30,
                ["round_start_sample_index"] = roundStart, ["phase_start_sample_index"] = roundStart, ["invalid_windows"] = new JArray(),
                ["eligible_spaces"] = new JArray(new JObject { ["space_id"] = "space_02", ["repetition_index"] = 4,
                    ["global_action_id"] = 8, ["valid_action_count"] = 4, ["valid_windows"] = windows }) };
            Assert.IsTrue(session.TryQueueStudyCheckpoint(second, "phase_end", 2, 4, 8, out _, out _));
            Advance(8);
            Assert.AreEqual(1, received.Count, session.ErrorCode);
            Assert.AreEqual("space_02", (string)received[0]["spaces"][0]["space_id"]);
            Assert.AreEqual(1, session.PendingStudyAnalysisCount);
            Assert.AreEqual("running", (string)disk.Load().pending_analyses.Single()["state"]);
            Assert.IsTrue(session.IsActive);
            Assert.AreEqual(0, wire.Requests.Count(r => r.Operation == "sniffer.stop"));
            session.Finish(true); Pump();
        }

        [Test]
        public void FinalPendingAnalysisDoesNotDelayStopAndItsCountIsHonest()
        {
            var context = FourActionsAndTail();
            wire.JobState = "running";
            QueueCheckpoint(context); Pump();
            Assert.AreEqual(1, session.PendingStudyAnalysisCount);
            session.Finish(false); Pump();
            Assert.AreEqual(CapturePhase.Completed, session.Phase, session.ErrorCode);
            Assert.AreEqual(1, session.PendingStudyAnalysisCount);
            Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.stop"));
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "multiroom.session.finalize"));
        }

        [Test]
        public void SelectedOriginAndFixedCutoffSurviveLaterContextMutationAndArchive()
        {
            var context = FourActionsAndTail();
            int fixedEnd = session.CompletedSampleEndIndex;
            session.PreserveStudyCheckpointOrigin(4, context, fixedEnd, now);
            var snapshot = (JObject)context.DeepClone();
            context["phase_index"] = 2;
            Assert.IsTrue(JToken.DeepEquals(snapshot, disk.Load().study_checkpoint_origins.Single()["context"]));
            session.Interrupt("fixture_stop"); Pump();
            Assert.IsTrue(session.Interrupted);
            Assert.AreEqual(fixedEnd, (int)disk.Load().study_checkpoint_origins.Single()["sample_end_index"]);
            Assert.IsTrue(JToken.DeepEquals(snapshot, disk.Load().study_checkpoint_origins.Single()["context"]));
            int sent = wire.Requests.Count;
            session = NewSession(); Pump();
            Assert.IsFalse(session.IsActive);
            Assert.IsFalse(wire.Requests.Skip(sent).Any(r => r.Operation == "multiroom.session.checkpoint" ||
                r.Operation == "multiroom.session.analyze" || r.Operation == "multiroom.session.upload_action"));
        }
    }
}
