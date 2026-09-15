using System;
using System.IO;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomAnalyzedSessionTests
    {
        private sealed class AvailabilityArchive : IArchivableCaptureOutbox
        {
            private readonly CaptureMemoryOutbox inner;
            public string ArchivedJson;
            public AvailabilityArchive(CaptureMemoryOutbox inner) { this.inner = inner; }
            public CaptureRecoveryRecord Load() => inner.Load();
            public void Save(CaptureRecoveryRecord value) => inner.Save(value);
            public void Delete() => inner.Delete();
            public string Archive(CaptureRecoveryRecord value)
            { ArchivedJson = JsonConvert.SerializeObject(value); inner.Delete(); return "fixture/archive.json"; }
        }

        private static string AvailabilityReply(CaptureWireRequest request, string state)
        {
            var body = CaptureFakeTransport.CheckpointStateReply((JObject)JObject.Parse(request.Json)["body"], state);
            if (state == "ready") { body["predecessor_checkpoint_id"] = "cp_0001"; body["predecessor_analysis_id"] = "an_cp_0001_v2"; }
            if (state == "baseline_unavailable") body["dependency_candidates"] = new JArray(new JObject {
                ["checkpoint_id"] = "cp_0001", ["analysis_id"] = "an_cp_0001_v2", ["reason"] = "assessment_failed" });
            return new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true,
                ["status"] = 200, ["error"] = null, ["body"] = body }.ToString(Formatting.None);
        }
        private static string AvailabilityEnvelope(CaptureWireRequest request, JObject body) =>
            new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true,
                ["status"] = 200, ["error"] = null, ["body"] = body }.ToString(Formatting.None);

        private JObject AddCumulativeAction(JObject prior, int ordinal)
        {
            Advance(60);
            var context = (JObject)prior.DeepClone(); var eligible = context["eligible_spaces"].Single();
            int begin = session.NextSampleIndex;
            session.SetActive("space_01"); session.Observe("action_started"); Advance(2);
            session.SetActive(null); session.Observe("action_finished");
            ((JArray)eligible["valid_windows"]).Add(new JObject { ["sample_start_index"] = begin, ["sample_end_index"] = session.NextSampleIndex });
            session.ActionCompleted(); Pump(); Advance(11);
            context["phase_index"] = 2; context["interval_seconds"] = 60;
            eligible["repetition_index"] = ordinal - 4; eligible["global_action_id"] = ordinal; eligible["valid_action_count"] = ordinal;
            return context;
        }

        [Test]
        public void CohortCheckpointPendingControlAcknowledgementPrecedesArtifactDispatch()
        {
            cohortPolicy = true; var context = At480Bins();
            wire.HoldOperation = "multiroom.session.checkpoint_state";
            Select480(context); Pump(); Advance(3);
            Assert.IsNotNull(wire.Release); Assert.IsEmpty(wire.Capture.Checkpoints);
            Assert.IsTrue(session.IsActive); Assert.IsTrue(wire.Capture.Running);
            var intent = disk.Load().checkpoint_intents.Single();
            Assert.IsNotNull(intent.availability_pending);
            Assert.AreEqual("preparation_pending", (string)JObject.Parse(intent.availability_pending.json)["body"]["checkpoint_state"]);
            wire.Release(); Pump();
            Assert.AreEqual(1, session.CheckpointCount);
            Assert.Less(wire.Requests.FindIndex(r => r.Operation == "multiroom.session.checkpoint_state"),
                wire.Requests.FindIndex(r => r.Operation == "multiroom.session.checkpoint"));
        }

        [Test]
        public void CohortAvailabilitySurvivesAtomicReloadWithoutControlOrCheckpointReplay()
        {
            cohortPolicy = true; var context = At480Bins();
            wire.HoldOperation = "multiroom.session.checkpoint_state";
            Select480(context); Pump();
            string originalControl = disk.Load().checkpoint_intents.Single().availability_pending.json;
            string originalCheckpoint = disk.Load().checkpoint_intents.Single().request.json;
            string path = Path.Combine(Application.temporaryCachePath, "cohort-control-" + Guid.NewGuid().ToString("N") + ".json");
            var atomic = new AtomicCaptureOutbox(path);
            try
            {
                atomic.Save(disk.Load());
                Assert.AreEqual(originalControl, atomic.Load().checkpoint_intents.Single().availability_pending.json);
                int requests = wire.Requests.Count;
                session = new MultiRoomCaptureSession(wire, atomic, () => now, () => 1000000L + (long)(now * 1000));
                Pump();
                Assert.IsTrue(session.Interrupted); Assert.IsFalse(session.IsActive);
                Assert.IsFalse(wire.Requests.Skip(requests).Any(r => r.Operation.StartsWith("multiroom.session.")));
                Assert.AreEqual(originalControl, atomic.Load().checkpoint_intents.Single().availability_pending.json);
                Assert.AreEqual(originalCheckpoint, atomic.Load().checkpoint_intents.Single().request.json);
            }
            finally { atomic.Delete(); }
        }

        [Test]
        public void CohortInitialCheckpointDeferralImmediatelyStopsArchivesAndNeverReplays()
        {
            cohortPolicy = true; var archive = new AvailabilityArchive(disk);
            session = new MultiRoomCaptureSession(wire, archive, () => now, () => 1000000L + (long)(now * 1000));
            var context = At480Bins();
            wire.ChangeInfo = info => ((JArray)info["capabilities"]).Add("sniffer.preserve_capture");
            wire.Intercept = request => {
                if (request.Operation == "multiroom.session.checkpoint") return NotReady(request);
                if (request.Operation == "sniffer.status") return AvailabilityEnvelope(request, new JObject {
                    ["status"] = wire.Capture.Running ? "running" : "stopped", ["capture_ready"] = wire.Capture.Running,
                    ["ownership_verified"] = true, ["capture_ended_unexpectedly"] = false,
                    ["capture_id"] = "owned_fixture_capture", ["server_unix_ms"] = 1000000L + (long)(now * 1000) });
                if (request.Operation == "sniffer.preserve_capture") return AvailabilityEnvelope(request, new JObject {
                    ["schema_version"] = 2, ["session_id"] = session.ServerSessionId, ["capture_id"] = "owned_fixture_capture",
                    ["sniffer_t0_unix_ms"] = 1000000L, ["capture_preserved"] = true, ["capture_stopped"] = !wire.Capture.Running,
                    ["ownership_verified"] = true, ["capture_byte_count"] = 72, ["capture_path"] = "fixture/capture.pcapng",
                    ["capture_sha256"] = new string('a', 64) });
                return null;
            };
            Select480(context); Advance(2);
            string original = disk.Load().checkpoint_intents.Single().request.json;
            Advance(20);
            wire.HoldOperation = "multiroom.session.append_events";
            for (int i = 0; i < 32; i++) session.Observe("transit_started");
            Pump(); Assert.IsNotNull(wire.Release);
            Advance(10); Pump();
            Assert.IsTrue(session.Interrupted); Assert.IsFalse(session.IsActive); Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual("CHECKPOINT_BASELINE_UNAVAILABLE", session.ErrorCode);
            Assert.AreEqual(CapturePhase.Archived, session.Phase);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.stop"));
            Assert.IsFalse(session.SessionFinalized);
            var retained = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(archive.ArchivedJson);
            Assert.AreEqual(original, retained.checkpoint_intents.Single().request.json);
            Assert.AreEqual("deferred", (string)JObject.Parse(retained.checkpoint_intents.Single().availability_pending.json)["body"]["checkpoint_state"]);
            Assert.AreEqual(4, (int)retained.interruption.original.diagnostics["valid_action_count"]);
            Assert.AreEqual("space_01", (string)retained.interruption.original.diagnostics["space_id"]);
            Assert.IsNotEmpty(retained.pending); Assert.IsNotEmpty(retained.samples);
            int count = wire.Requests.Count;
            wire.Release(); Pump();
            Assert.IsFalse(wire.Requests.Skip(count).Any(r => r.Operation.StartsWith("multiroom.session.")));
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start"));
        }

        [TestCase(false)] [TestCase(true)]
        public void DeferredIntermediateCheckpointWaitsForEarlierAssessmentThenUsesDeclaredOutcome(bool baselineFails)
        {
            cohortPolicy = true; var context = At480Bins(); Select480(context); Advance(2);
            Assert.AreEqual(1, session.CheckpointCount); Assert.IsTrue(session.HasPendingStudyAnalysis);
            var fifth = AddCumulativeAction(context, 5);
            string dependency = "pending";
            wire.Intercept = request => {
                var body = JObject.Parse(request.Json)["body"];
                if (request.Operation == "multiroom.session.checkpoint" && (string)body["checkpoint_id"] == "cp_0002") return NotReady(request);
                if (request.Operation == "multiroom.session.checkpoint_state" && (string)body["checkpoint_state"] == "deferred")
                    return AvailabilityReply(request, dependency);
                return null;
            };
            Assert.IsTrue(session.TryQueueStudyCheckpoint(fifth, "post_action", 1, 1, 5, out var checkpoint, out _));
            Advance(32); Assert.AreEqual("cp_0002", checkpoint);
            Assert.IsTrue(session.IsActive); Assert.IsTrue(session.IsCheckpointDeferred(checkpoint));
            Assert.AreEqual("pending", (string)disk.Load().checkpoint_intents.Last().availability_response["dependency_state"]);
            Assert.IsFalse(wire.Capture.Checkpoints.ContainsKey(checkpoint));
            dependency = baselineFails ? "baseline_unavailable" : "ready";
            Advance(2);
            if (baselineFails)
            {
                Assert.IsTrue(session.Interrupted); Assert.IsFalse(wire.Capture.Running);
                Assert.AreEqual("CHECKPOINT_BASELINE_UNAVAILABLE", session.ErrorCode);
                Assert.AreEqual(5, (int)session.Interruption.original.diagnostics["valid_action_count"]);
                Assert.AreEqual("assessment_failed", (string)session.Interruption.original.diagnostics["dependency_candidates"][0]["reason"]);
            }
            else
            {
                Assert.IsTrue(session.IsActive); Assert.IsTrue(wire.Capture.Running);
                var sixth = AddCumulativeAction(fifth, 6);
                Assert.IsTrue(session.TryQueueStudyCheckpoint(sixth, "post_action", 1, 2, 6, out _, out _)); Advance(2);
                var stored = JObject.Parse(wire.Capture.Checkpoints["cp_0003"].Json)["body"];
                Assert.AreEqual(6, (int)stored["study_context"]["eligible_spaces"][0]["valid_action_count"]);
                Assert.AreEqual(6, ((JArray)stored["study_context"]["eligible_spaces"][0]["valid_windows"]).Count);
                Assert.AreEqual(6, session.CompletedActions); Assert.AreEqual(2, session.CheckpointCount);
                Assert.AreEqual("deferred", disk.Load().checkpoint_intents[1].state);
            }
        }
    }
}
