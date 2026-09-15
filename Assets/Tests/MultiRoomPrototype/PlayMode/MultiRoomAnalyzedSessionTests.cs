using System;
using System.Collections.Generic;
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
        // Keep the established capture fake untouched. Only the negotiated study
        // capability and background-job wire replies are added at its boundary.
        private sealed class StudyTransport : IMultiRoomCaptureTransport
        {
            public readonly CaptureFakeTransport Capture = new();
            public readonly List<CaptureWireRequest> Requests = new();
            public readonly Dictionary<string, CaptureWireRequest> Analyses = new();
            public Action<JObject> ChangeInfo, ChangeResults;
            public Func<CaptureWireRequest, string> Intercept;
            public string HoldOperation, DropOperation, JobState = "queued", Quality = "valid";
            public Action Release;
            public bool EnableStudy = true;
            public void Cancel() => Capture.Cancel();
            public void SendCleanup(CaptureWireRequest request, Action<string> response) => Send(request, response);
            private JObject Info()
            {
                var info = Capture.Info();
                info["capture_only"] = !EnableStudy; info["analyzed_study"] = EnableStudy;
                info["multiroom_study_profiles"] = new JArray(MultiRoomProtocolV2Validation.StudyProfile);
                info["multiroom_analysis_versions"] = new JArray(MultiRoomProtocolV2Validation.CurrentAnalysisVersion);
                info["multiroom_checkpoint_timing_versions"] = new JArray(1);
                info["multiroom_waiting_policy_versions"] = new JArray(2);
                info["multiroom_network_metrics"] = new JArray(MultiRoomProtocolV2Validation.ByteVolumeMetric);
                info["multiroom_checkpoint_retry_versions"] = new JArray(1);
                info["multiroom_incremental_selection_policies"] = new JArray(MultiRoomProtocolV2Validation.IncrementalSelectionPolicy);
                ((JArray)info["capabilities"]).Add("multiroom.session.analyze");
                ((JArray)info["capabilities"]).Add("multiroom.session.results");
                ((JArray)info["capabilities"]).Add("multiroom.session.checkpoint_state");
                ChangeInfo?.Invoke(info); return info;
            }
            public void Send(CaptureWireRequest request, Action<string> response)
            {
                Requests.Add(request);
                void Deliver(string json)
                {
                    if (DropOperation == request.Operation) { DropOperation = null; response(null); return; }
                    if (HoldOperation == request.Operation) { HoldOperation = null; Release = () => response(json); return; }
                    response(json);
                }
                string intercepted = Intercept?.Invoke(request);
                if (intercepted != null) { Deliver(intercepted); return; }
                if (request.Operation == "server_info") { Deliver(Envelope(request, Info())); return; }
                if (!MultiRoomAnalyzedProtocol.IsAnalysisOperation(request.Operation)) { Capture.Send(request, Deliver); return; }
                var sent = (JObject)JObject.Parse(request.Json)["body"];
                string analysisId = (string)sent["analysis_id"];
                if (request.Operation == "multiroom.session.analyze")
                {
                    if (Analyses.TryGetValue(analysisId, out var existing))
                        Assert.AreEqual(existing.Json, request.Json, "Durable analysis replay changed its original request.");
                    Analyses[analysisId] = request;
                }
                var original = JObject.Parse(Analyses[analysisId].Json)["body"];
                var checkpoint = JObject.Parse(Capture.Checkpoints[(string)original["checkpoint_id"]].Json)["body"];
                var context = checkpoint["study_context"];
                var body = new JObject {
                    ["schema_version"] = 2, ["session_id"] = CaptureFakeTransport.SessionId,
                    ["analysis_id"] = analysisId, ["checkpoint_id"] = checkpoint["checkpoint_id"],
                    ["analysis_version"] = original["analysis_version"], ["state"] = request.Operation == "multiroom.session.analyze" ? "queued" : JobState,
                    ["analysis_profile"] = MultiRoomProtocolV2Validation.StudyProfile,
                    ["implemented_classifiers"] = new JArray("ClfSpike"), ["placeholder_classifiers"] = new JArray("ClfSeq"),
                    ["round_id"] = context["round_id"], ["phase_index"] = context["phase_index"],
                    ["sample_end_index"] = checkpoint["sample_end_index"], ["spaces"] = new JArray(),
                    ["diagnostics"] = new JObject { ["capture_frames"] = 17589, ["eligible_data_frames"] = Quality == "valid" ? 40 : 0,
                        ["parsed_device_series"] = Quality == "valid" ? 1 : 0, ["rejection_reasons"] = new JArray() }
                };
                if (original["network_metric"] != null)
                {
                    body["network_metric"] = original["network_metric"].DeepClone();
                    body["network_units"] = MultiRoomProtocolV2Validation.ByteVolumeUnits;
                    body["network_length_definition"] = MultiRoomProtocolV2Validation.ByteVolumeLengthDefinition;
                }
                if (request.Operation == "multiroom.session.results" && (JobState == "completed" || JobState == "failed"))
                {
                    foreach (var eligible in (JArray)context["eligible_spaces"])
                    {
                        var space = new JObject();
                        foreach (string field in new[] { "session_id", "round_id", "phase_index", "checkpoint_id", "sample_end_index", "analysis_version" })
                            space[field] = body[field].DeepClone();
                        foreach (string field in new[] { "network_metric", "network_units", "network_length_definition" })
                            if (body[field] != null) space[field] = body[field].DeepClone();
                        space["space_id"] = eligible["space_id"]; space["data_quality"] = Quality;
                        space["resolved"] = false; space["tbd_count"] = Quality == "valid" ? 1 : 0;
                        // Mirror analysis.compact_response: the canonical fused
                        // field is monitoring, not the old fake-only classification.
                        space["devices"] = Quality == "valid" ? new JArray(new JObject {
                            ["device_id"] = "observed_device", ["monitoring"] = "TBD",
                            ["clfspike_monitoring"] = "TBD", ["carried_forward"] = false,
                            ["data_quality"] = "valid" }) : new JArray();
                        space["device_count"] = Quality == "valid" ? 1 : 0;
                        space["devices_truncated"] = false;
                        ((JArray)body["spaces"]).Add(space);
                    }
                }
                if (original["incremental_selection_policy"] != null)
                {
                    body["incremental_selection_policy"] = original["incremental_selection_policy"].DeepClone();
                    foreach (var item in (JArray)body["spaces"])
                    {
                        item["incremental_selection_policy"] = body["incremental_selection_policy"].DeepClone();
                        item["predecessor_analysis_id"] = null;
                        item["analyzed_device_count"] = item["device_count"].DeepClone(); item["carried_device_count"] = 0;
                        item["skipped_device_count"] = 0; item["unassessed_device_count"] = 0;
                        item["unresolved_device_count"] = item["tbd_count"].DeepClone();
                        foreach (var device in (JArray)item["devices"]) device["assessed"] = true;
                    }
                    CaptureFakeTransport.AddCohortAnalysisMetadata(body);
                }
                if (request.Operation == "multiroom.session.results") ChangeResults?.Invoke(body);
                Deliver(Envelope(request, body));
            }
            private static string Envelope(CaptureWireRequest request, JObject body) => new JObject {
                ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true,
                ["status"] = 200, ["error"] = null, ["body"] = body
            }.ToString(Formatting.None);
        }

        private StudyTransport wire;
        private CaptureMemoryOutbox disk;
        private MultiRoomCaptureSession session;
        private MultiRoomPrototypeState state;
        private double now;
        private bool cohortPolicy;
        [SetUp] public void Setup()
        {
            now = 0; cohortPolicy = false; wire = new StudyTransport(); disk = new CaptureMemoryOutbox();
            wire.Capture.Utc = () => 1000000L + (long)(now * 1000);
            state = new MultiRoomPrototypeState(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space_01", "First", false, true) { IsRegistered = true, Group = 1 });
            state.Areas.Add(new PrototypeArea("space_02", "Second", false, true) { IsRegistered = true, Group = 2 });
            state.Areas.Add(new PrototypeArea("space_03", "Transit", true) { IsRegistered = true });
            session = NewSession();
        }
        private MultiRoomCaptureSession NewSession() => new(wire, disk, () => now, () => 1000000L + (long)(now * 1000));
        private void Pump(int count = 30) { for (int i = 0; i < count; i++) session.Tick(); }
        private void Advance(int seconds) { for (int i = 0; i < seconds; i++) { now++; Pump(); } }
        private static JObject Study() => new JObject {
            ["profile"] = MultiRoomProtocolV2Validation.StudyProfile, ["initial_interval_seconds"] = 30,
            ["actions_per_phase"] = 4, ["max_interval_seconds"] = 300, ["cooldown_seconds"] = 300,
            ["end_padding_seconds"] = 10, ["post_action_delay_seconds"] = 10,
            ["rounds"] = new JArray(Enumerable.Range(1, 2).Select(index => new JObject {
                ["round_id"] = "round_0" + index, ["target_space_ids"] = new JArray("space_0" + index),
                ["waiting_space_id"] = "space_03", ["return_routes"] = new JObject {
                    ["space_0" + index] = new JArray("space_03", "space_0" + index) }
            }))
        };
        private void Start(bool analyzed = true)
        {
            var study = analyzed ? Study() : null;
            if (study != null && cohortPolicy) study["incremental_selection_policy"] = MultiRoomProtocolV2Validation.IncrementalSelectionPolicy;
            Assert.IsTrue(session.TryStart(state, 4, "study-adapter-test", study: study)); Pump();
        }
        private JObject FourActionsAndTail(bool tail = true)
        {
            Start(); Assert.IsTrue(session.IsActive, session.ErrorCode); Advance(5);
            var windows = new JArray();
            for (int repetition = 1; repetition <= 4; repetition++)
            {
                session.SetContext(1, repetition, repetition, 0, "space_01");
                int begin = session.NextSampleIndex;
                session.SetActive("space_01"); session.Observe("action_started"); Advance(2);
                session.SetActive(null); session.Observe("action_finished");
                windows.Add(new JObject { ["sample_start_index"] = begin, ["sample_end_index"] = session.NextSampleIndex });
                session.ActionCompleted(); Pump();
                if (repetition < 4) Advance(30);
            }
            Assert.IsEmpty(wire.Capture.Checkpoints, "The global smoke-test action ordinal must not schedule analyzed checkpoints.");
            if (tail) Advance(11);
            var context = new JObject { ["round_id"] = "round_01", ["phase_index"] = 1, ["interval_seconds"] = 30,
                ["round_start_sample_index"] = 0, ["phase_start_sample_index"] = 0, ["invalid_windows"] = new JArray(),
                ["eligible_spaces"] = new JArray(new JObject { ["space_id"] = "space_01", ["repetition_index"] = 4,
                    ["global_action_id"] = 4, ["valid_action_count"] = 4, ["valid_windows"] = windows }) };
            if (cohortPolicy) context["incremental_selection_policy"] = MultiRoomProtocolV2Validation.IncrementalSelectionPolicy;
            return context;
        }
        private void QueueCheckpoint(JObject context)
        {
            Assert.IsTrue(session.TryQueueStudyCheckpoint(context, "phase_end", 1, 4, 4, out var checkpointId, out int end));
            Assert.AreEqual("cp_0001", checkpointId); Assert.AreEqual(session.CompletedSampleEndIndex, end);
            Advance(2);
        }
        private void AssertRejectedResultStoppedAndPreservedData()
        {
            Assert.That(session.Phase, Is.EqualTo(CapturePhase.Recovery).Or.EqualTo(CapturePhase.Aborted), session.ErrorCode);
            Assert.IsFalse(session.IsActive); Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.stop"));
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.finalize"));
            Assert.IsNotEmpty(wire.Capture.Uploads); Assert.IsNotEmpty(wire.Capture.Batches);
            Assert.IsTrue(wire.Capture.Checkpoints.ContainsKey("cp_0001"));
            if (session.Phase == CapturePhase.Recovery) Assert.IsNotNull(disk.Json);
            else
            {
                Assert.AreEqual("aborted", wire.Capture.TerminalState);
                Assert.IsNotNull(wire.Capture.Terminal, "Successful abort acknowledgement retains the server's terminal record and uploaded data.");
            }
        }

        [TestCase("analyzed_study")]
        [TestCase("multiroom_study_profiles")]
        [TestCase("multiroom_analysis_versions")]
        [TestCase("multiroom_checkpoint_timing_versions")]
        [TestCase("multiroom_waiting_policy_versions")]
        [TestCase("multiroom_network_metrics")]
        [TestCase("multiroom_checkpoint_retry_versions")]
        [TestCase("multiroom.session.analyze")]
        [TestCase("multiroom.session.results")]
        [TestCase("multiroom.session.checkpoint")]
        public void EveryStudyCapabilityIsRequiredBeforeCreate(string missing)
        {
            wire.ChangeInfo = info => {
                if (missing.StartsWith("multiroom.session."))
                    foreach (var operation in ((JArray)info["capabilities"]).Where(x => (string)x == missing).ToArray()) operation.Remove();
                else info.Remove(missing);
            };
            Start(); Assert.AreEqual(CapturePhase.Failed, session.Phase);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.create" || r.Operation == "sniffer.start"));
        }
        [Test] public void CaptureOnlyDetectorCannotStartAnalyzedStudy()
        {
            wire.EnableStudy = false; Start(); Assert.AreEqual(CapturePhase.Failed, session.Phase);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.create"));
        }
        [Test] public void NewAnalyzedSessionAndEveryCheckpointAnalysisRequestSelectByteVolume()
        {
            var context = FourActionsAndTail(); wire.JobState = "completed";
            Assert.AreEqual(MultiRoomProtocolV2Validation.ByteVolumeMetric, disk.Load().manifest.network_metric);
            QueueCheckpoint(context); Pump();
            foreach (var request in wire.Requests.Where(r => r.Operation == "multiroom.session.create" ||
                r.Operation == "multiroom.session.checkpoint" || MultiRoomAnalyzedProtocol.IsAnalysisOperation(r.Operation)))
                Assert.AreEqual(MultiRoomProtocolV2Validation.ByteVolumeMetric, (string)JObject.Parse(request.Json)["body"]["network_metric"], request.Operation);
            Assert.IsTrue(session.IsActive, session.ErrorCode);
        }
        [Test] public void AnalyzedStartNeverFallsBackToAdvertisedPacketCounts()
        {
            wire.ChangeInfo = info => info["multiroom_network_metrics"] = new JArray("packet_count_v1");
            Start(); Assert.AreEqual(CapturePhase.Failed, session.Phase);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.create"));
        }
        [Test] public void ByteVolumeSessionRejectsOtherwiseValidLegacyCountResult()
        {
            var context = FourActionsAndTail(); wire.JobState = "completed";
            int published = 0; session.StudyAnalysisReceived += _ => published++;
            wire.ChangeResults = result => {
                foreach (var item in ((JArray)result["spaces"]).Cast<JObject>().Append(result))
                    foreach (string field in new[] { "network_metric", "network_units", "network_length_definition" }) item.Remove(field);
            };
            QueueCheckpoint(context); Pump();
            Assert.AreEqual(0, published);
            AssertRejectedResultStoppedAndPreservedData();
        }
        [Test] public void CheckpointSmokeProfileStillRequiresCaptureOnlyAndInvokesNoAnalysis()
        {
            wire.EnableStudy = false; Start(false); Advance(5);
            for (int i = 0; i < 4; i++) session.ActionCompleted();
            Advance(12); session.Finish(false); Pump();
            Assert.AreEqual(CapturePhase.Completed, session.Phase, session.ErrorCode);
            Assert.AreEqual(1, wire.Capture.Checkpoints.Count);
            Assert.IsFalse(wire.Requests.Any(r => MultiRoomAnalyzedProtocol.IsAnalysisOperation(r.Operation)));
        }
        [TestCase("multiroom.session.analyze")]
        [TestCase("multiroom.session.results")]
        public void DefaultWireBoundaryStillForbidsAnalysis(string operation)
        { Assert.Throws<InvalidOperationException>(() => new CaptureWireRequest("request", operation, "{}")); }

        [Test] public void UploadAndCheckpointAcknowledgementsPrecedeAnalysisSubmission()
        {
            var context = FourActionsAndTail();
            wire.HoldOperation = "multiroom.session.upload_action"; QueueCheckpoint(context); Pump();
            Assert.IsNotNull(wire.Release); Assert.IsEmpty(wire.Capture.Checkpoints); Assert.IsEmpty(wire.Analyses);
            wire.Release(); wire.HoldOperation = "multiroom.session.checkpoint"; Pump();
            Assert.AreEqual(1, wire.Capture.Checkpoints.Count); Assert.AreEqual(0, session.CheckpointCount); Assert.IsEmpty(wire.Analyses);
            wire.Release(); Pump();
            Assert.AreEqual(1, session.CheckpointCount); Assert.AreEqual(1, wire.Analyses.Count);
            var operations = wire.Requests.Select(r => r.Operation).ToList();
            Assert.Less(operations.LastIndexOf("multiroom.session.append_events"), operations.IndexOf("multiroom.session.checkpoint"));
            Assert.Less(operations.IndexOf("multiroom.session.checkpoint"), operations.IndexOf("multiroom.session.analyze"));
            Assert.IsTrue(wire.Capture.Running);
        }
        [Test] public void CompleteObservationTailIsRequiredAndTriggerContextIsImmutable()
        {
            var context = FourActionsAndTail(false);
            Assert.IsFalse(session.TryQueueStudyCheckpoint(context, "phase_end", 1, 4, 4, out _, out _));
            Advance(10);
            Assert.IsFalse(session.TryQueueStudyCheckpoint(context, "phase_end", 1, 4, 4, out _, out _));
            Advance(1); QueueCheckpoint(context);
            context["round_id"] = "changed_after_queue"; Pump();
            Assert.AreEqual("round_01", (string)JObject.Parse(wire.Capture.Checkpoints["cp_0001"].Json)["body"]["study_context"]["round_id"]);
        }
        [TestCase("queued")]
        [TestCase("running")]
        public void BackgroundAnalysisPreservesFiveSecondHealthAndImmediateCaptureStop(string jobState)
        {
            var context = FourActionsAndTail(); wire.JobState = jobState; QueueCheckpoint(context); Pump();
            int resultCount = 0; session.StudyAnalysisReceived += _ => resultCount++;
            int healthBefore = wire.Requests.Count(r => r.Operation == "sniffer.status");
            Advance(20);
            Assert.AreEqual(4, wire.Requests.Count(r => r.Operation == "sniffer.status") - healthBefore);
            Assert.AreEqual(0, resultCount); Assert.IsTrue(session.IsActive); Assert.IsTrue(wire.Capture.Running);
            int beforeStop = wire.Requests.Count;
            session.Finish(true); Pump();
            Assert.IsFalse(wire.Capture.Running); Assert.IsTrue(wire.Requests.Skip(beforeStop).Any(r => r.Operation == "sniffer.stop"));
            Assert.AreEqual(CapturePhase.Completed, session.Phase, session.ErrorCode);
        }
        [Test] public void HeldResultsCallbackCannotDelayStopOrReviveStoppedCapture()
        {
            var context = FourActionsAndTail(); wire.HoldOperation = "multiroom.session.results"; QueueCheckpoint(context); Pump();
            Assert.IsNotNull(wire.Release);
            int delivered = 0; session.StudyAnalysisReceived += _ => delivered++;
            session.Finish(true); Pump(); Assert.IsFalse(wire.Capture.Running);
            var stoppedPhase = session.Phase; wire.Release(); Pump();
            Assert.AreEqual(stoppedPhase, session.Phase); Assert.AreEqual(0, delivered);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start"));
        }
        [TestCase("session_id")]
        [TestCase("checkpoint_id")]
        [TestCase("sample_end_index")]
        [TestCase("round_id")]
        [TestCase("phase_index")]
        [TestCase("analysis_version")]
        public void StaleOrForeignResultScopeCannotPublish(string field)
        {
            var context = FourActionsAndTail(); int delivered = 0;
            session.StudyAnalysisReceived += _ => delivered++;
            wire.ChangeResults = result => result[field] = result[field].Type == JTokenType.Integer ? new JValue((int)result[field] + 1) : new JValue("different_scope");
            QueueCheckpoint(context); Pump();
            Assert.AreEqual(0, delivered); AssertRejectedResultStoppedAndPreservedData();
        }
        [Test] public void UntestedRoiCannotPublishThroughOtherwiseMatchingCheckpoint()
        {
            var context = FourActionsAndTail(); int delivered = 0; session.StudyAnalysisReceived += _ => delivered++;
            wire.JobState = "completed";
            wire.ChangeResults = result => result["spaces"][0]["space_id"] = "space_02";
            QueueCheckpoint(context); Pump();
            Assert.AreEqual(0, delivered); AssertRejectedResultStoppedAndPreservedData();
        }
        [TestCase("valid")]
        [TestCase("no_eligible_traffic")]
        public void CompletedResultRetainsScopedQualityAndIsPublishedExactlyOnce(string quality)
        {
            var context = FourActionsAndTail(); wire.JobState = "completed"; wire.Quality = quality;
            var received = new List<JObject>(); session.StudyAnalysisReceived += result => received.Add(result);
            QueueCheckpoint(context); Pump(); Advance(5);
            Assert.AreEqual(1, received.Count);
            var result = received.Single(); Assert.AreEqual("round_01", (string)result["round_id"]);
            Assert.AreEqual("space_01", (string)result["spaces"][0]["space_id"]);
            Assert.AreEqual(quality, (string)result["spaces"][0]["data_quality"]);
            Assert.IsFalse((bool)result["spaces"][0]["resolved"]);
            Assert.IsTrue(session.IsActive); Assert.IsEmpty(disk.Load().pending_analyses);
        }
        [Test] public void CompactResultsRetainFullDeviceCountWithoutTreatingOmittedDetailsAsEmptyTraffic()
        {
            var context = FourActionsAndTail(); wire.JobState = "completed";
            var received = new List<JObject>(); session.StudyAnalysisReceived += result => received.Add(result);
            wire.ChangeResults = result => {
                var space = result["spaces"][0];
                space["devices"] = new JArray(); space["device_count"] = 50; space["devices_truncated"] = true;
                space["resolved"] = true; space["tbd_count"] = 0;
            };
            QueueCheckpoint(context); Pump();
            Assert.AreEqual(1, received.Count, session.ErrorCode);
            var published = received.Single()["spaces"][0];
            Assert.AreEqual(50, (int)published["device_count"]);
            Assert.IsTrue((bool)published["devices_truncated"]); Assert.IsTrue((bool)published["resolved"]);
        }
        [Test] public void DurableAnalysisRequestRequiresStudyProfileAndIsPreservedWithoutReplayAfterLostAck()
        {
            var context = FourActionsAndTail(); wire.DropOperation = "multiroom.session.analyze"; QueueCheckpoint(context); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            var original = wire.Requests.Single(r => r.Operation == "multiroom.session.analyze");
            var pending = disk.Load().pending.Single(r => r.operation == "multiroom.session.analyze");
            Assert.Throws<InvalidOperationException>(() => pending.Request());
            Assert.Throws<InvalidOperationException>(() => pending.Request("wrong_profile"));
            Assert.AreEqual(original.Json, pending.Request(MultiRoomProtocolV2Validation.StudyProfile).Json);
            session = NewSession(); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.IsTrue(session.Recover(false)); Pump();
            var replay = wire.Requests.Where(r => r.Operation == "multiroom.session.analyze").ToArray();
            Assert.AreEqual(1, replay.Length); Assert.AreEqual(original.Id, replay[0].Id);
            Assert.AreEqual(original.Json, disk.Load().pending.Single(p => p.id == original.Id).json);
            Assert.AreEqual(1, wire.Analyses.Count); Assert.AreEqual(1, wire.Capture.Checkpoints.Count);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsTrue(session.Interrupted); Assert.IsFalse(wire.Capture.Running);
        }
        [Test] public void AnalysisRecoveryDoesNotReplayOntoCaptureOnlyGateway()
        {
            var context = FourActionsAndTail(); wire.DropOperation = "multiroom.session.analyze"; QueueCheckpoint(context); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            wire.EnableStudy = false; session = NewSession(); Pump();
            if (session.CanRecover) { session.Recover(false); Pump(); }
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "multiroom.session.analyze"));
            Assert.IsFalse(session.IsActive); Assert.IsNotNull(disk.Json);
        }
        [Test] public void AtomicOutboxPersistsAnalysisReferenceWithoutEnablingCaptureOnlyRequests()
        {
            var context = FourActionsAndTail(); wire.HoldOperation = "multiroom.session.analyze"; QueueCheckpoint(context); Pump();
            string folder = Path.Combine(Application.temporaryCachePath, "study-outbox-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(folder, "outbox.json"); var atomic = new AtomicCaptureOutbox(path);
            try
            {
                atomic.Save(disk.Load()); var restored = atomic.Load();
                Assert.AreEqual(MultiRoomProtocolV2Validation.StudyProfile, (string)restored.manifest.study["profile"]);
                Assert.AreEqual(1, restored.pending_analyses.Count);
                Assert.AreEqual("cp_0001", (string)restored.pending_analyses.Single()["checkpoint_id"]);
                var analysis = restored.pending.Single(r => r.operation == "multiroom.session.analyze");
                Assert.AreEqual(wire.Analyses.Single().Value.Json, analysis.Request((string)restored.manifest.study["profile"]).Json);
                restored.manifest.study = null;
                Assert.AreEqual("CAPTURE_OUTBOX_ANALYSIS_SCOPE", Assert.Throws<InvalidDataException>(() => atomic.Save(restored)).Message);
            }
            finally
            {
                atomic.Delete(); if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
                if (Directory.Exists(folder)) Directory.Delete(folder);
            }
        }
    }
}
