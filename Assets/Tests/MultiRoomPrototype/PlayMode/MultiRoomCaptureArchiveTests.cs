using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomCaptureArchiveTests
    {
        private sealed class ArchiveStore : IArchivableCaptureOutbox
        {
            public readonly CaptureMemoryOutbox Active = new();
            public readonly List<string> Archives = new();
            public bool FailArchive;
            public CaptureRecoveryRecord Load() => Active.Load();
            public void Save(CaptureRecoveryRecord record) => Active.Save(record);
            public void Delete() => Active.Delete();
            public string Archive(CaptureRecoveryRecord record)
            {
                if (FailArchive) throw new IOException("controlled archival failure");
                string path = "archive-" + (Archives.Count + 1);
                if (record.interruption != null) { record.interruption.archived = true; record.interruption.archive_path = path; }
                Archives.Add(JsonConvert.SerializeObject(record)); Active.Json = null;
                return path;
            }
        }
        private sealed class ArchiveTransport : IMultiRoomCaptureTransport
        {
            public readonly CaptureFakeTransport Capture = new();
            public readonly List<Action> DeliveredCleanup = new();
            public string CaptureId = new string('a', 32), SessionId;
            public bool PreservationSupported = true, Preserve = true;
            public string PreservationFailure;
            public bool HoldStoppedCleanup, HoldPreservation;
            public Action ReleaseStoppedCleanup, ReleasePreservation;
            public void Cancel() => Capture.Cancel();
            public void SendCleanup(CaptureWireRequest request, Action<string> response) => Send(request, json =>
            {
                Action delivered = () => response(json); DeliveredCleanup.Add(delivered);
                var body = (JObject)JObject.Parse(json)["body"];
                if (HoldStoppedCleanup && request.Operation == "sniffer.status" && (string)body["status"] == "stopped")
                { HoldStoppedCleanup = false; ReleaseStoppedCleanup = delivered; }
                else delivered();
            });
            public void Send(CaptureWireRequest request, Action<string> response)
            {
                if (request.Operation == "sniffer.preserve_capture")
                {
                    Capture.Requests.Add(request);
                    var requestBody = JObject.Parse(request.Json)["body"];
                    if (PreservationFailure != null)
                    {
                        Capture.Running = true; // A different owner appeared after the independent status response.
                        if (PreservationFailure == "timeout") return;
                        if (PreservationFailure == "null") { response(null); return; }
                        if (PreservationFailure == "malformed") { response("not-json"); return; }
                        response(new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = false,
                            ["status"] = 409, ["error"] = "CAPTURE_OWNER_CHANGED", ["body"] = new JObject() }.ToString());
                        return;
                    }
                    string receipt = new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true, ["status"] = 200,
                        ["error"] = null, ["body"] = new JObject { ["schema_version"] = 2, ["session_id"] = requestBody["session_id"],
                            ["capture_id"] = CaptureId, ["sniffer_t0_unix_ms"] = requestBody["sniffer_t0_unix_ms"],
                            ["capture_preserved"] = Preserve, ["capture_stopped"] = !Capture.Running, ["ownership_verified"] = Capture.OwnershipVerified,
                            ["capture_sha256"] = new string('a', 64), ["capture_path"] = "retained/capture.pcapng", ["capture_byte_count"] = 48 } }.ToString();
                    if (HoldPreservation) ReleasePreservation = () => response(receipt);
                    else response(receipt);
                    return;
                }
                if (request.Operation == "multiroom.session.create")
                {
                    string next = "session_" + (string)JObject.Parse(request.Json)["body"]["client_session_id"];
                    if (next != SessionId) { Capture.Manifest = null; Capture.TerminalState = "created"; Capture.Terminal = null; }
                    SessionId = next;
                }
                string sessionId = SessionId;
                Capture.Send(request, json =>
                {
                    if (json == null) { response(null); return; }
                    var envelope = JObject.Parse(json); var body = (JObject)envelope["body"];
                    if (body["session_id"] != null) body["session_id"] = sessionId;
                    if (request.Operation == "server_info" && PreservationSupported) ((JArray)body["capabilities"]).Add("sniffer.preserve_capture");
                    if (request.Operation == "sniffer.status" || request.Operation == "sniffer.start") body["capture_id"] = CaptureId;
                    response(envelope.ToString());
                });
            }
        }
        private ArchiveStore disk;
        private ArchiveTransport wire;
        private MultiRoomCaptureSession session;
        private MultiRoomPrototypeState state;
        private double now;
        [SetUp] public void Setup()
        {
            now = 0; disk = new ArchiveStore(); wire = new ArchiveTransport();
            state = new MultiRoomPrototypeState(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space1", "First", false, true) { IsRegistered = true, Group = 1 });
            session = NewSession(); wire.Capture.Utc = () => 1000000L + (long)(now * 1000);
        }
        private MultiRoomCaptureSession NewSession() => new(wire, disk, () => now, () => 1000000L + (long)(now * 1000));
        private void Pump(int count = 12) { for (int i = 0; i < count; ++i) session.Tick(); }
        private void Start()
        { Assert.IsTrue(session.TryStart(state, 1, "archive-test")); Pump(); Assert.IsTrue(session.IsActive, session.ErrorCode); }
        private void StoppedInterruptedRecord()
        {
            Start(); wire.Capture.HoldOperation = "multiroom.session.upload_action";
            session.ActionCompleted(); Pump(1);
            Assert.AreEqual(2, session.PendingCount, "Keep one transmitted/unacknowledged upload and one unsent event batch.");
            wire.HoldStoppedCleanup = true; session.Interrupt("clock_alignment_drift");
            Assert.IsFalse(wire.Capture.Running); Assert.IsTrue(session.SafetyCleanupPending);
            Assert.IsTrue(session.Interrupted); Assert.IsNotNull(wire.ReleaseStoppedCleanup);
            Assert.AreEqual(2, session.PendingCount);
        }
        private void CompleteStoppedAcknowledgement()
        {
            var response = wire.ReleaseStoppedCleanup; wire.ReleaseStoppedCleanup = null;
            Assert.IsNotNull(response); response(); Pump();
        }
        private void AssertSecondary(string code)
        {
            Assert.IsTrue(session.Interruption.secondary.Any(item => item.code == code), code);
            Assert.AreEqual("CLOCK_ALIGNMENT_DRIFT", session.ErrorCode, "Cleanup failure cannot replace the initiating cause.");
        }
        private void AssertPendingUnchanged(string before)
        {
            Assert.AreEqual(before, JsonConvert.SerializeObject(disk.Load().pending));
            Assert.IsFalse(wire.Capture.Requests.Any(r => r.Operation.EndsWith("finalize") || r.Operation.EndsWith("abort")));
            Assert.AreEqual(1, wire.Capture.Requests.Count(r => r.Operation == "multiroom.session.upload_action"));
            Assert.IsFalse(wire.Capture.Requests.Any(r => r.Operation == "multiroom.session.append_events"));
        }
        [Test] public void TwoPendingRequestsArchiveUnchangedAndFreshExperimentHasNewIdsAndTimingState()
        {
            StoppedInterruptedRecord(); var original = disk.Load(); int sent = wire.Capture.Requests.Count;
            CompleteStoppedAcknowledgement();
            Assert.AreEqual(CapturePhase.Archived, session.Phase); Assert.IsNull(disk.Load());
            Assert.IsNotEmpty(session.LastArchivePath); Assert.IsTrue(session.SafetyCaptureStopped);
            var archived = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(disk.Archives.Single());
            Assert.AreEqual(original.client_session_id, archived.client_session_id); Assert.AreEqual(original.server_session_id, archived.server_session_id);
            Assert.AreEqual(JsonConvert.SerializeObject(original.pending), JsonConvert.SerializeObject(archived.pending));
            Assert.AreEqual(original.abort_reason, archived.abort_reason); Assert.AreEqual("clock_alignment_drift", archived.archive.failure_reason);
            Assert.IsTrue((bool)archived.archive.capture_source_receipt["capture_preserved"]);
            Assert.IsTrue(archived.interruption.archived); Assert.AreEqual(1, archived.archive.interruption_policy_version);
            CollectionAssert.AreEqual(new[] { "server_info", "sniffer.status", "sniffer.preserve_capture" }, wire.Capture.Requests.Skip(sent).Select(r => r.Operation));
            var old = session; session = old.CreateFreshSession(); Assert.AreSame(session, old.CreateFreshSession());
            Assert.IsFalse(old.TryStart(state, 1, "forbidden")); Assert.IsFalse(old.Recover(false));
            Start(); var fresh = disk.Load();
            Assert.AreNotEqual(original.client_session_id, fresh.client_session_id); Assert.AreNotEqual(original.server_session_id, fresh.server_session_id);
            Assert.IsNull(fresh.clock_sync); Assert.IsNull(fresh.clock_observation); Assert.IsNull(fresh.clock_diagnostics); Assert.IsNull(fresh.archive); Assert.IsNull(fresh.interruption);
            Assert.AreEqual(0, fresh.completed_actions); Assert.AreEqual(1, disk.Archives.Count);
        }
        [Test] public void LateNormalAndCleanupCallbacksCannotAffectFreshCapture()
        {
            Start(); wire.Capture.HoldOperation = "sniffer.status";
            for (int i = 1; i <= 5; ++i) { now = i; session.Tick(); }
            var delayed = wire.Capture.Release; Assert.IsNotNull(delayed);
            wire.HoldStoppedCleanup = true; session.Interrupt("app_paused"); session.Interrupt("app_paused");
            Assert.IsTrue(session.Interrupted); Assert.IsTrue(session.SafetyCleanupPending);
            var cleanup = wire.DeliveredCleanup.ToArray(); Assert.IsNotEmpty(cleanup);
            CompleteStoppedAcknowledgement(); Assert.AreEqual(CapturePhase.Archived, session.Phase);
            var old = session; session = old.CreateFreshSession(); Start();
            string live = disk.Active.Json; int requests = wire.Capture.Requests.Count;
            delayed(); foreach (var callback in cleanup) callback(); old.Tick(); old.Interrupt("app_paused"); old.StopCaptureSafely();
            Assert.IsTrue(session.IsActive); Assert.IsTrue(wire.Capture.Running); Assert.AreEqual(live, disk.Active.Json);
            Assert.AreEqual(requests, wire.Capture.Requests.Count); Assert.AreEqual(CapturePhase.Archived, old.Phase);
        }
        [Test] public void FailedArchivalRetainsPendingDataAndBlocksFreshSession()
        {
            StoppedInterruptedRecord(); string before = JsonConvert.SerializeObject(disk.Load().pending); disk.FailArchive = true;
            CompleteStoppedAcknowledgement();
            AssertSecondary("OUTBOX_ARCHIVE_FAILED"); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            AssertPendingUnchanged(before); Assert.IsEmpty(disk.Archives); Assert.IsTrue(session.InterruptionPreservationFailed);
            Assert.Throws<InvalidOperationException>(() => session.CreateFreshSession()); Assert.IsFalse(session.TryStart(state, 1, "blocked"));
            Assert.AreEqual(1, wire.Capture.Requests.Count(r => r.Operation == "sniffer.start"));
        }
        [TestCase(false, false)] [TestCase(true, true)]
        public void UncertainOwnershipOrRunningCaptureBlocksArchive(bool ownership, bool running)
        {
            StoppedInterruptedRecord(); wire.Capture.OwnershipVerified = ownership; wire.Capture.Running = running;
            string before = JsonConvert.SerializeObject(disk.Load().pending); CompleteStoppedAcknowledgement();
            AssertSecondary("CAPTURE_ARCHIVE_STOP_UNCONFIRMED"); Assert.IsEmpty(disk.Archives); AssertPendingUnchanged(before);
            Assert.IsFalse(wire.Capture.Requests.Any(r => r.Operation == "sniffer.preserve_capture"));
        }
        [TestCase("reject")] [TestCase("null")] [TestCase("malformed")] [TestCase("timeout")]
        public void FailedPreservationNeverFallsBackToStoppingAnotherOwner(string failure)
        {
            StoppedInterruptedRecord(); string before = JsonConvert.SerializeObject(disk.Load().pending);
            int stopRequests = wire.Capture.Requests.Count(r => r.Operation == "sniffer.stop"); wire.PreservationFailure = failure;
            CompleteStoppedAcknowledgement();
            if (failure == "timeout")
            { now += wire.Capture.Requests.Single(r => r.Operation == "sniffer.preserve_capture").TimeoutSeconds + 6; session.Tick(); }
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(wire.Capture.Running);
            Assert.AreEqual(stopRequests, wire.Capture.Requests.Count(r => r.Operation == "sniffer.stop"));
            Assert.IsEmpty(disk.Archives); AssertPendingUnchanged(before); Assert.IsTrue(session.InterruptionPreservationFailed);
        }
        [Test] public void PreservationReplyWithin120SecondsArchivesWithoutReplayingPendingData()
        {
            StoppedInterruptedRecord(); string before = JsonConvert.SerializeObject(disk.Load().pending);
            wire.HoldPreservation = true; CompleteStoppedAcknowledgement();
            var request = wire.Capture.Requests.Single(r => r.Operation == "sniffer.preserve_capture");
            Assert.AreEqual(120f, request.TimeoutSeconds);
            Assert.IsTrue(wire.Capture.Requests.Where(r => r.Operation == "sniffer.status").All(r => r.TimeoutSeconds == 10f));
            Assert.IsNotNull(wire.ReleasePreservation); int sent = wire.Capture.Requests.Count;
            now = 16; session.Tick();
            Assert.AreEqual(CapturePhase.Archiving, session.Phase, "The old 15-second outer deadline must not end preservation.");
            now = 119; session.Tick();
            Assert.AreEqual(CapturePhase.Archiving, session.Phase); Assert.IsFalse(session.InterruptionPreservationFailed);
            AssertPendingUnchanged(before); wire.ReleasePreservation(); Pump();
            Assert.AreEqual(CapturePhase.Archived, session.Phase); Assert.IsFalse(session.IsActive);
            var archived = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(disk.Archives.Single());
            Assert.AreEqual(before, JsonConvert.SerializeObject(archived.pending));
            Assert.AreEqual("CLOCK_ALIGNMENT_DRIFT", archived.archive.error_code);
            Assert.IsTrue((bool)archived.archive.capture_source_receipt["capture_preserved"]);
            Assert.AreEqual(sent, wire.Capture.Requests.Count, "Delayed preservation must not replay or resume experimental work.");
        }
        [Test] public void PreservationOuterDeadlineExpiresAt125SecondsAndLateReplyCannotResumeOrReplay()
        {
            StoppedInterruptedRecord(); string before = JsonConvert.SerializeObject(disk.Load().pending);
            wire.HoldPreservation = true; CompleteStoppedAcknowledgement();
            Assert.AreEqual(120f, wire.Capture.Requests.Single(r => r.Operation == "sniffer.preserve_capture").TimeoutSeconds);
            Assert.IsNotNull(wire.ReleasePreservation); int sent = wire.Capture.Requests.Count;
            now = 124.999; session.Tick();
            Assert.AreEqual(CapturePhase.Archiving, session.Phase); Assert.IsFalse(session.InterruptionPreservationFailed);
            now = 125; session.Tick();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); AssertSecondary("CAPTURE_PRESERVATION_TIMEOUT");
            Assert.IsTrue(session.InterruptionPreservationFailed); Assert.IsEmpty(disk.Archives); AssertPendingUnchanged(before);
            string retained = disk.Active.Json;
            wire.ReleasePreservation(); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsFalse(session.IsActive);
            Assert.AreEqual(retained, disk.Active.Json); Assert.IsEmpty(disk.Archives);
            Assert.AreEqual(sent, wire.Capture.Requests.Count, "An expired preservation reply must not retry, replay or resume work.");
        }
        [Test] public void ArchiveRetryKeepsOriginalFailureReason()
        {
            StoppedInterruptedRecord(); disk.FailArchive = true; CompleteStoppedAcknowledgement();
            AssertSecondary("OUTBOX_ARCHIVE_FAILED"); disk.FailArchive = false;
            Assert.IsTrue(session.RetryInterruptedPreservation()); Pump();
            var archived = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(disk.Archives.Single());
            Assert.AreEqual("clock_alignment_drift", archived.archive.failure_reason);
            Assert.AreEqual("CLOCK_ALIGNMENT_DRIFT", archived.archive.error_code);
            Assert.IsTrue(archived.interruption.secondary.Any(item => item.code == "OUTBOX_ARCHIVE_FAILED"));
        }
        [Test] public void DifferentCaptureOwnerCannotBeArchivedAsTheInterruptedCapture()
        {
            StoppedInterruptedRecord(); wire.CaptureId = new string('b', 32);
            CompleteStoppedAcknowledgement(); AssertSecondary("CAPTURE_ARCHIVE_OWNER_UNCONFIRMED");
            Assert.IsEmpty(disk.Archives); Assert.AreEqual(2, session.PendingCount);
            Assert.IsFalse(wire.Capture.Requests.Any(r => r.Operation == "sniffer.preserve_capture"));
        }
        [TestCase(false, true)] [TestCase(true, false)]
        public void MissingSourcePreservationBlocksFreshCapture(bool supported, bool preserved)
        {
            StoppedInterruptedRecord(); wire.PreservationSupported = supported; wire.Preserve = preserved;
            CompleteStoppedAcknowledgement(); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.IsEmpty(disk.Archives); Assert.AreEqual(2, session.PendingCount); Assert.IsFalse(session.TryStart(state, 1, "blocked"));
            Assert.IsTrue(session.InterruptionPreservationFailed);
        }
        [Test] public void LegacyOutboxWithoutCaptureIdPreservesSourceBeforeArchival()
        {
            StoppedInterruptedRecord(); var saved = disk.Load(); saved.capture_id = null; disk.Save(saved);
            session = NewSession(); Pump(); Assert.AreEqual(CapturePhase.Archived, session.Phase);
            var sent = JObject.Parse(wire.Capture.Requests.Single(r => r.Operation == "sniffer.preserve_capture").Json)["body"];
            Assert.AreEqual(saved.sniffer_t0_unix_ms, (long)sent["sniffer_t0_unix_ms"]); Assert.AreEqual(wire.CaptureId, (string)sent["capture_id"]);
            Assert.AreEqual(wire.CaptureId, JsonConvert.DeserializeObject<CaptureRecoveryRecord>(disk.Archives.Single()).capture_id,
                "Archival binds the independently verified old owner ID without replaying pending data.");
            Assert.AreEqual(1, wire.Capture.Requests.Count(r => r.Operation == "multiroom.session.upload_action"));
        }
        [Test] public void AtomicArchiveRetainsCompleteOriginalOutboxAndAllowsSeparateActiveFile()
        {
            StoppedInterruptedRecord(); CompleteStoppedAcknowledgement();
            var archived = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(disk.Archives.Single());
            string directory = Path.Combine(Application.temporaryCachePath, "capture-archive-test-" + Guid.NewGuid().ToString("N"));
            var atomic = new AtomicCaptureOutbox(Path.Combine(directory, "outbox.json"));
            try
            {
                atomic.Save(archived); var original = JObject.Parse(File.ReadAllText(Path.Combine(directory, "outbox.json")));
                original["interruption"]["archive_path"] = null;
                string path = atomic.Archive(archived); Assert.IsNull(atomic.Load());
                string frozen = File.ReadAllText(path);
                var retained = JObject.Parse(frozen); retained["interruption"]["archive_path"] = null;
                Assert.IsTrue(JToken.DeepEquals(original, retained), "Only the archive's own location may change; all evidence must remain intact.");
                CollectionAssert.AreEqual(new[] { path }, atomic.ArchivedPaths());
                atomic.Save(archived); Assert.AreEqual(frozen, File.ReadAllText(path)); Assert.AreEqual(2, atomic.Load().pending.Count);
                Assert.IsTrue(JsonConvert.DeserializeObject<CaptureRecoveryRecord>(frozen).interruption.archived);
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }
    }
}
