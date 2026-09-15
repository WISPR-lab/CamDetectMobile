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
    // Production state machine and atomic files; only the asynchronous wire is controlled.
    public sealed class MultiRoomTerminalInterruptionTests
    {
        private sealed class FaultingOutbox : IArchivableCaptureOutbox, ICaptureInterruptionJournal
        {
            public readonly AtomicCaptureOutbox Atomic;
            public bool FailSave, FailArchive, CrashAfterArchiveSave;
            public FaultingOutbox(string path) { Atomic = new AtomicCaptureOutbox(path); }
            public CaptureRecoveryRecord Load() => Atomic.Load();
            public void Save(CaptureRecoveryRecord record)
            { if (FailSave) throw new IOException("controlled disk write failure"); Atomic.Save(record); }
            public void Delete() => Atomic.Delete();
            public void SaveInterruptedHistory(string archivePath, CaptureInterruptionRecord interruption) => Atomic.SaveInterruptedHistory(archivePath, interruption);
            public string Archive(CaptureRecoveryRecord record)
            {
                if (FailArchive) throw new IOException("controlled archive boundary failure");
                if (CrashAfterArchiveSave) { Save(record); throw new IOException("crash after archive metadata commit"); }
                return Atomic.Archive(record);
            }
        }

        private sealed class AsyncWire : IMultiRoomCaptureObservedTransport
        {
            public readonly CaptureFakeTransport Capture = new();
            public readonly List<CaptureWireRequest> Requests = new();
            public readonly Queue<Action> Cleanup = new();
            public bool HoldCleanup, Disconnected, Analyzed;
            public string HoldOperation, FailOperation, SpecificCode, SessionId, FailedRequestId;
            public string Message = "The original request failed with useful diagnostic detail.";
            public int CancelledNormalCallbacks;
            private int generation;
            private Action release, lateObserved;
            public CaptureWireRequest HeldRequest;
            public void Cancel() { generation++; if (release != null) { CancelledNormalCallbacks++; release = null; } }
            public bool ReleaseNormal() { var action = release; release = null; if (action == null) return false; action(); return true; }
            public void DeliverLateObserved() { var action = lateObserved; lateObserved = null; action?.Invoke(); }
            public void FlushCleanup() { int bound = 100; while (Cleanup.Count > 0 && bound-- > 0) Cleanup.Dequeue()(); Assert.Greater(bound, 0); }
            public void Send(CaptureWireRequest request, Action<string> response) => SendObserved(request, response, _ => { });
            public void SendCleanup(CaptureWireRequest request, Action<string> response)
            {
                Requests.Add(request);
                void Complete() => response(Disconnected ? null : Reply(request));
                if (HoldCleanup) Cleanup.Enqueue(Complete); else Complete();
            }
            public void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed)
            {
                Requests.Add(request);
                int sentGeneration = generation;
                string reply = Disconnected ? null : Reply(request);
                void Deliver() { observed(reply); if (sentGeneration == generation) response(reply); }
                if (HoldOperation == request.Operation)
                {
                    HoldOperation = null; HeldRequest = request;
                    release = Deliver; lateObserved = () => observed(reply); return;
                }
                Deliver();
            }
            private string Reply(CaptureWireRequest request)
            {
                JObject sent = (JObject)JObject.Parse(request.Json)["body"];
                if (FailOperation == request.Operation)
                {
                    FailOperation = null;
                    FailedRequestId = request.Id;
                    return new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = false,
                        ["status"] = 409, ["error"] = Message,
                        ["body"] = new JObject { ["code"] = SpecificCode ?? "CONTROLLED_REQUEST_FAILURE", ["message"] = Message,
                            ["retryable"] = false, ["diagnostic_reason"] = "capture_alignment_unavailable" } }.ToString();
                }
                if (request.Operation == "sniffer.preserve_capture")
                    return Envelope(request, new JObject { ["schema_version"] = 2, ["session_id"] = sent["session_id"],
                        ["capture_id"] = new string('a', 32), ["sniffer_t0_unix_ms"] = sent["sniffer_t0_unix_ms"],
                        ["capture_preserved"] = true, ["capture_stopped"] = !Capture.Running, ["ownership_verified"] = true,
                        ["capture_path"] = "retained/old-capture.pcapng", ["capture_sha256"] = new string('b', 64), ["capture_byte_count"] = 72 });
                if (MultiRoomAnalyzedProtocol.IsAnalysisOperation(request.Operation))
                {
                    var checkpoint = JObject.Parse(Capture.Checkpoints.Values.Last().Json)["body"];
                    var context = checkpoint["study_context"];
                    var body = new JObject { ["schema_version"] = 2, ["session_id"] = SessionId,
                        ["analysis_id"] = sent["analysis_id"], ["checkpoint_id"] = checkpoint["checkpoint_id"],
                        ["analysis_version"] = sent["analysis_version"], ["state"] = "queued",
                        ["analysis_profile"] = MultiRoomProtocolV2Validation.StudyProfile,
                        ["implemented_classifiers"] = new JArray("ClfSpike"), ["placeholder_classifiers"] = new JArray("ClfSeq"),
                        ["round_id"] = context["round_id"], ["phase_index"] = context["phase_index"],
                        ["sample_end_index"] = checkpoint["sample_end_index"], ["spaces"] = new JArray(),
                        ["diagnostics"] = new JObject { ["capture_frames"] = 0, ["eligible_data_frames"] = 0,
                            ["parsed_device_series"] = 0, ["rejection_reasons"] = new JArray() },
                        ["network_metric"] = checkpoint["network_metric"], ["network_units"] = MultiRoomProtocolV2Validation.ByteVolumeUnits,
                        ["network_length_definition"] = MultiRoomProtocolV2Validation.ByteVolumeLengthDefinition };
                    return Envelope(request, body);
                }
                if (request.Operation == "multiroom.session.create")
                {
                    SessionId = "session_" + (string)sent["client_session_id"];
                    Capture.Manifest = null; Capture.Uploads.Clear(); Capture.Batches.Clear(); Capture.Checkpoints.Clear();
                    Capture.Terminal = null; Capture.TerminalState = "created";
                }
                string result = null;
                Capture.Send(request, json => result = json);
                var packet = JObject.Parse(result); var responseBody = (JObject)packet["body"];
                if (responseBody["session_id"] != null) responseBody["session_id"] = SessionId;
                if (request.Operation == "sniffer.status" || request.Operation == "sniffer.start") responseBody["capture_id"] = new string('a', 32);
                if (request.Operation == "server_info")
                {
                    ((JArray)responseBody["capabilities"]).Add("sniffer.preserve_capture");
                    if (Analyzed)
                    {
                        responseBody["capture_only"] = false; responseBody["analyzed_study"] = true;
                        responseBody["multiroom_study_profiles"] = new JArray(MultiRoomProtocolV2Validation.StudyProfile);
                        responseBody["multiroom_analysis_versions"] = new JArray(MultiRoomProtocolV2Validation.CurrentAnalysisVersion);
                        responseBody["multiroom_checkpoint_timing_versions"] = new JArray(1);
                        responseBody["multiroom_waiting_policy_versions"] = new JArray(2);
                        responseBody["multiroom_network_metrics"] = new JArray(MultiRoomProtocolV2Validation.ByteVolumeMetric);
                        responseBody["multiroom_checkpoint_retry_versions"] = new JArray(1);
                        responseBody["multiroom_incremental_selection_policies"] = new JArray(MultiRoomProtocolV2Validation.IncrementalSelectionPolicy);
                        ((JArray)responseBody["capabilities"]).Add("multiroom.session.analyze");
                        ((JArray)responseBody["capabilities"]).Add("multiroom.session.results");
                        ((JArray)responseBody["capabilities"]).Add("multiroom.session.checkpoint_state");
                    }
                }
                return packet.ToString();
            }
            private static string Envelope(CaptureWireRequest request, JObject body) => new JObject {
                ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true, ["status"] = 200,
                ["error"] = null, ["body"] = body }.ToString();
        }

        private string directory, path;
        private FaultingOutbox disk;
        private AsyncWire wire;
        private MultiRoomCaptureSession session;
        private MultiRoomPrototypeState state;
        private double now;
        [SetUp] public void Setup()
        {
            directory = Path.Combine(Application.temporaryCachePath, "terminal-policy-" + Guid.NewGuid().ToString("N"));
            path = Path.Combine(directory, "outbox.json"); disk = new FaultingOutbox(path); wire = new AsyncWire(); now = 0;
            wire.Capture.Utc = () => 1000000L + (long)(now * 1000);
            state = new MultiRoomPrototypeState(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space1", "First", false, true) { IsRegistered = true, Group = 1 });
            state.Areas.Add(new PrototypeArea("safe", "Safe", true) { IsRegistered = true });
            session = NewSession();
        }
        [TearDown] public void Teardown()
        {
            Assert.IsTrue(Path.GetFullPath(directory).StartsWith(Path.GetFullPath(Application.temporaryCachePath), StringComparison.OrdinalIgnoreCase));
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
        private MultiRoomCaptureSession NewSession() => new(wire, disk, () => now, () => 1000000L + (long)(now * 1000));
        private void Pump(int count = 25) { for (int i = 0; i < count; i++) session.Tick(); }
        private void Advance(int seconds) { for (int i = 0; i < seconds; i++) { now++; Pump(); } }
        private static JObject Study() => new JObject { ["profile"] = MultiRoomProtocolV2Validation.StudyProfile,
            ["initial_interval_seconds"] = 30, ["actions_per_phase"] = 4, ["max_interval_seconds"] = 300,
            ["cooldown_seconds"] = 300, ["end_padding_seconds"] = 10, ["post_action_delay_seconds"] = 10,
            ["rounds"] = new JArray(new JObject { ["round_id"] = "round_01", ["target_space_ids"] = new JArray("space1"),
                ["waiting_space_id"] = "safe", ["return_routes"] = new JObject { ["space1"] = new JArray("safe", "space1") } }) };
        private void Start(bool analyzed = false)
        { wire.Analyzed = analyzed; Assert.IsTrue(session.TryStart(state, 4, "terminal-policy-test", study: analyzed ? Study() : null)); Pump(); Assert.IsTrue(session.IsActive, session.ErrorCode); }
        private string[] DataSince(int index) => wire.Requests.Skip(index).Where(x => x.Operation.StartsWith("multiroom.session.")).Select(x => x.Operation).ToArray();
        private CaptureRecoveryRecord Archived() => JsonConvert.DeserializeObject<CaptureRecoveryRecord>(File.ReadAllText(disk.Atomic.ArchivedPaths().Single()));
        private void AssertInactiveNoReplay(int marker)
        {
            Pump(); Assert.IsTrue(session.Interrupted); Assert.IsFalse(session.IsActive);
            Assert.IsFalse(wire.Capture.Running); Assert.IsTrue(session.Vectors.Vector.All(value => value == 0));
            Assert.IsEmpty(DataSince(marker)); Assert.AreNotEqual(CapturePhase.Synchronizing, session.Phase);
        }
        [Test] public void SpecificRequestFailureArchivesWithoutDrainingQueuedDataAndRetainsOriginalDiagnostic()
        {
            Start(); session.SetActive("space1"); Advance(1);
            wire.FailOperation = "multiroom.session.upload_action"; wire.SpecificCode = "CAPTURE_ALIGNMENT_UNAVAILABLE";
            wire.Message = "Capture alignment could not be established. token=secret-value uid=04A1B2C3 MAC=58:CB:52:8F:9A:92";
            session.ActionCompleted(); int marker = wire.Requests.Count; Pump();
            // The first upload was already submitted and failed; no remaining data can dispatch.
            Assert.IsNotNull(wire.FailedRequestId);
            marker = wire.Requests.FindIndex(x => x.Id == wire.FailedRequestId) + 1;
            AssertInactiveNoReplay(marker); Assert.AreEqual(CapturePhase.Archived, session.Phase);
            string archived = File.ReadAllText(disk.Atomic.ArchivedPaths().Single());
            StringAssert.Contains("CAPTURE_ALIGNMENT_UNAVAILABLE", archived);
            StringAssert.Contains("Capture alignment could not be established", archived);
            foreach (string secret in new[] { "secret-value", "04A1B2C3", "58:CB:52:8F:9A:92" }) StringAssert.DoesNotContain(secret, archived);
            Assert.IsNotEmpty(Archived().pending); Assert.IsFalse(Archived().terminal_sent);
        }
        [Test] public void OriginalSpecificFailureSurvivesCleanupFailureAndProcessRestart()
        {
            Start(); disk.FailArchive = true; wire.HoldCleanup = true;
            wire.FailOperation = "multiroom.session.upload_action"; wire.SpecificCode = "ORIGINAL_CAPTURE_FAILURE";
            session.ActionCompleted(); Pump(); long originalTime = session.Interruption.original.occurred_unix_ms;
            wire.FailOperation = "sniffer.stop"; wire.SpecificCode = "LATER_STOP_FAILURE";
            wire.FlushCleanup(); Assert.AreEqual("ORIGINAL_CAPTURE_FAILURE", session.Interruption.original.code);
            Assert.IsTrue(File.Exists(path)); int marker = wire.Requests.Count;
            wire.HoldCleanup = false; now += 1; session = NewSession(); Pump();
            Assert.AreEqual("ORIGINAL_CAPTURE_FAILURE", session.Interruption.original.code);
            Assert.AreEqual(originalTime, session.Interruption.original.occurred_unix_ms);
            Assert.IsNotEmpty(session.Interruption.secondary); Assert.IsEmpty(DataSince(marker));
        }
        [Test] public void PauseAndOrdinaryCancellationDoNotCancelDeferredEmergencyStop()
        {
            Start(); session.SetActive("space1"); Advance(1); wire.HoldCleanup = true;
            int marker = wire.Requests.Count; session.Interrupt("app_paused"); wire.Cancel(); session.Interrupt("readiness_invalidated");
            Assert.IsTrue(session.SafetyCleanupPending); Assert.IsTrue(wire.Capture.Running);
            wire.FlushCleanup(); AssertInactiveNoReplay(marker);
            Assert.AreEqual(1, wire.Requests.Skip(marker).Count(x => x.Operation == "sniffer.stop"));
        }
        [Test] public void TransportLossReconnectOnlyCleansAndPreservesNeverReplays()
        {
            Start(); wire.HoldOperation = "multiroom.session.upload_action"; session.ActionCompleted(); Pump();
            var sent = wire.HeldRequest; wire.Disconnected = true; int marker = wire.Requests.Count;
            session.Interrupt("connection_lost"); Pump(); Assert.IsTrue(session.Interrupted);
            Assert.IsFalse(wire.ReleaseNormal(), "Cancel must actually invalidate the normal callback.");
            wire.Disconnected = false; session.RetryInterruptedPreservation(); Pump();
            AssertInactiveNoReplay(marker); Assert.AreEqual(1, wire.Requests.Count(x => x.Id == sent.Id));
            Assert.IsTrue(Archived().pending.Any(x => x.id == sent.Id));
        }
        [Test] public void ProcessDeathRestoresAsInterruptedAndArchivesOriginalInFlightPayloadWithoutReplay()
        {
            Start(); wire.HoldOperation = "multiroom.session.upload_action"; session.ActionCompleted(); Pump();
            var sent = wire.HeldRequest; string originalJson = sent.Json; byte[] originalBinary = sent.Binary;
            int marker = wire.Requests.Count; wire.Cancel(); session = NewSession(); Pump();
            AssertInactiveNoReplay(marker); var archived = Archived();
            var retained = archived.pending.Single(x => x.id == sent.Id);
            Assert.AreEqual(originalJson, retained.json); CollectionAssert.AreEqual(originalBinary, Convert.FromBase64String(retained.binary_base64));
            StringAssert.Contains("Original cause unavailable", File.ReadAllText(disk.Atomic.ArchivedPaths().Single()));
            Assert.IsNull(disk.Load()); Assert.AreEqual(CapturePhase.Idle, NewSession().Phase);
        }
        [Test] public void DiskFailureDoesNotGateStopOrOverwritePreviousEvidence()
        {
            Start(); session.SetActive("space1"); Advance(1); byte[] sealedBytes = File.ReadAllBytes(path);
            int sampleCount = session.Vectors.Samples.Count; wire.HoldCleanup = true; disk.FailSave = true;
            session.Observe("action_started"); Assert.IsTrue(session.SafetyCleanupPending);
            int marker = wire.Requests.Count; wire.Cancel(); wire.FlushCleanup(); Pump();
            AssertInactiveNoReplay(marker); Assert.IsTrue(session.InterruptionPreservationFailed);
            CollectionAssert.AreEqual(sealedBytes, File.ReadAllBytes(path)); Assert.IsEmpty(disk.Atomic.ArchivedPaths());
            Assert.AreEqual(sampleCount, session.Vectors.Samples.Count, "Sealed samples must not be rewritten by the interrupt.");
        }
        [TestCase(false)] [TestCase(true)] public void ArchiveBoundaryCrashRetainsActiveEvidenceAndRestartOnlyPreserves(bool afterSave)
        {
            Start(); wire.HoldOperation = "multiroom.session.upload_action"; session.ActionCompleted(); Pump();
            var original = wire.HeldRequest; disk.FailArchive = !afterSave; disk.CrashAfterArchiveSave = afterSave;
            session.Interrupt("app_paused"); Pump(); Assert.IsTrue(File.Exists(path)); Assert.IsFalse(wire.Capture.Running);
            Assert.IsEmpty(disk.Atomic.ArchivedPaths()); int marker = wire.Requests.Count;
            disk.FailArchive = disk.CrashAfterArchiveSave = false; session = NewSession(); Pump();
            if (session.Phase != CapturePhase.Archived) { session.RetryInterruptedPreservation(); Pump(); }
            AssertInactiveNoReplay(marker); Assert.IsTrue(Archived().pending.Any(x => x.id == original.Id && x.json == original.Json));
        }
        [Test] public void FreshSessionHasIndependentIdsTimingAndDoesNotModifyImmutableArchive()
        {
            Start(); session.ActionCompleted(); Pump(); session.Interrupt("app_paused"); Pump();
            string archivePath = disk.Atomic.ArchivedPaths().Single(), archiveHash = MultiRoomCaptureProtocol.Hash(File.ReadAllBytes(archivePath));
            var old = Archived(); session = session.CreateFreshSession(); now += 100; Start(); var fresh = disk.Load();
            Assert.AreNotEqual(old.client_session_id, fresh.client_session_id); Assert.AreNotEqual(old.server_session_id, fresh.server_session_id);
            Assert.IsFalse(session.Interrupted); Assert.AreEqual(0, session.CompletedActions); Assert.AreEqual(0, fresh.pending.Count);
            Assert.AreNotEqual(old.client_t0_unix_ms, fresh.client_t0_unix_ms);
            Assert.AreEqual(archiveHash, MultiRoomCaptureProtocol.Hash(File.ReadAllBytes(archivePath)));
        }
        [TestCase(false)] [TestCase(true)] public void NormalCompletionAndDeliberateStopKeepFlushAndFinalization(bool deliberateStop)
        {
            Start(); session.SetActive("space1"); Advance(1); session.Finish(deliberateStop); Pump();
            Assert.AreEqual(CapturePhase.Completed, session.Phase, session.ErrorCode); Assert.IsFalse(session.Interrupted);
            Assert.IsFalse(wire.Capture.Running); Assert.IsNull(disk.Load()); Assert.IsEmpty(disk.Atomic.ArchivedPaths());
            Assert.IsTrue(wire.Requests.Any(x => x.Operation == "multiroom.session.finalize"));
            Assert.AreEqual(deliberateStop ? "stopped" : "completed", (string)wire.Capture.Terminal["outcome"]);
        }
        [TestCase("multiroom.session.upload_action")]
        [TestCase("multiroom.session.checkpoint")]
        [TestCase("multiroom.session.analyze")]
        [TestCase("multiroom.session.results")]
        public void LateObservedReplyCannotRestartOldWorkOrChangeFreshExperiment(string operation)
        {
            Start(operation != "multiroom.session.upload_action"); wire.HoldOperation = operation;
            if (!wire.Analyzed) { session.ActionCompleted(); Pump(); }
            else
            {
                var windows = new JArray(); Advance(5);
                for (int i = 1; i <= 4; i++)
                {
                    session.SetContext(1, i, i, 0, "space1"); int start = session.NextSampleIndex;
                    session.SetActive("space1"); Advance(2); session.SetActive(null);
                    windows.Add(new JObject { ["sample_start_index"] = start, ["sample_end_index"] = session.NextSampleIndex });
                    session.ActionCompleted(); Pump(); if (i < 4) Advance(30);
                }
                Advance(11);
                var context = new JObject { ["round_id"] = "round_01", ["phase_index"] = 1, ["interval_seconds"] = 30,
                    ["round_start_sample_index"] = 0, ["phase_start_sample_index"] = 0, ["invalid_windows"] = new JArray(),
                    ["eligible_spaces"] = new JArray(new JObject { ["space_id"] = "space1", ["repetition_index"] = 4,
                        ["global_action_id"] = 4, ["valid_action_count"] = 4, ["valid_windows"] = windows }) };
                Assert.IsTrue(session.TryQueueStudyCheckpoint(context, "phase_end", 1, 4, 4, out _, out _)); Advance(3);
            }
            Assert.IsNotNull(wire.HeldRequest, operation); Assert.AreEqual(operation, wire.HeldRequest.Operation);
            int marker = wire.Requests.Count; session.Interrupt("app_paused"); Pump(); AssertInactiveNoReplay(marker);
            Assert.IsFalse(wire.ReleaseNormal()); Assert.Greater(wire.CancelledNormalCallbacks, 0);
            string archivePath = disk.Atomic.ArchivedPaths().Single(), hash = MultiRoomCaptureProtocol.Hash(File.ReadAllBytes(archivePath));
            var old = session; session = old.CreateFreshSession(); now += 50; Start(); string freshJson = File.ReadAllText(path);
            marker = wire.Requests.Count; wire.DeliverLateObserved();
            Assert.AreEqual(freshJson, File.ReadAllText(path)); Assert.AreEqual(hash, MultiRoomCaptureProtocol.Hash(File.ReadAllBytes(archivePath)));
            Assert.IsEmpty(wire.Requests.Skip(marker)); Assert.IsTrue(session.IsActive); Assert.AreEqual(0, session.CompletedActions);
            string historyPath = archivePath + ".interruption.json";
            Assert.IsTrue(File.Exists(historyPath), "Late acknowledgements must survive as historical evidence.");
            var history = JsonConvert.DeserializeObject<CaptureInterruptionRecord>(File.ReadAllText(historyPath));
            Assert.AreEqual("acknowledged", history.submitted_requests.Single(x => x.request.id == wire.HeldRequest.Id).acknowledgement);
        }
    }
}
