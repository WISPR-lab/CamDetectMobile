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
                Archives.Add(JsonConvert.SerializeObject(record)); Active.Json = null;
                return "archive-" + Archives.Count;
            }
        }
        private sealed class ArchiveTransport : IMultiRoomCaptureTransport
        {
            public readonly CaptureFakeTransport Capture = new();
            public readonly List<Action> DeliveredCleanup = new();
            public string CaptureId = new string('a', 32), SessionId;
            public bool PreservationSupported = true, Preserve = true;
            public string PreservationFailure;
            public void Cancel() => Capture.Cancel();
            public void SendCleanup(CaptureWireRequest request, Action<string> response) => Send(request, json =>
            { DeliveredCleanup.Add(() => response(json)); response(json); });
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
                    response(new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true, ["status"] = 200,
                        ["error"] = null, ["body"] = new JObject { ["schema_version"] = 2, ["session_id"] = requestBody["session_id"],
                            ["capture_id"] = CaptureId, ["sniffer_t0_unix_ms"] = requestBody["sniffer_t0_unix_ms"],
                            ["capture_preserved"] = Preserve, ["capture_stopped"] = !Capture.Running, ["ownership_verified"] = Capture.OwnershipVerified,
                            ["capture_sha256"] = new string('a', 64), ["capture_path"] = "retained/capture.pcapng", ["capture_byte_count"] = 48 } }.ToString());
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
            Start(); session.Interrupt("app_paused");
            Assert.IsFalse(wire.Capture.Running); Assert.IsTrue(session.SafetyCaptureStopped);
            Assert.AreEqual(2, session.PendingCount);
            var saved = disk.Load(); saved.clock_diagnostics = new JObject { ["reason"] = "clock_alignment_drift", ["total_uncertainty_ms"] = 644 };
            disk.Save(saved);
            session = NewSession(); Pump(); // Startup inspection never replays pending data.
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.AreEqual(2, session.PendingCount);
        }
        [Test] public void TwoPendingRequestsArchiveUnchangedAndFreshExperimentHasNewIdsAndTimingState()
        {
            StoppedInterruptedRecord(); var original = disk.Load(); int sent = wire.Capture.Requests.Count;
            bool completed = false;
            Assert.IsTrue(session.TryKeepUnfinishedAndStartNew(() => completed = true));
            Assert.IsTrue(completed); Assert.AreEqual(CapturePhase.Archived, session.Phase); Assert.IsNull(disk.Load());
            var archived = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(disk.Archives.Single());
            Assert.AreEqual(original.client_session_id, archived.client_session_id); Assert.AreEqual(original.server_session_id, archived.server_session_id);
            Assert.AreEqual(JsonConvert.SerializeObject(original.pending), JsonConvert.SerializeObject(archived.pending));
            Assert.AreEqual(original.abort_reason, archived.abort_reason); Assert.AreEqual("clock_alignment_drift", archived.archive.failure_reason);
            Assert.IsTrue((bool)archived.archive.capture_source_receipt["capture_preserved"]);
            CollectionAssert.AreEqual(new[] { "server_info", "sniffer.status", "sniffer.preserve_capture" }, wire.Capture.Requests.Skip(sent).Select(r => r.Operation));
            var old = session; session = old.CreateFreshSession(); Assert.AreSame(session, old.CreateFreshSession());
            Assert.IsFalse(old.TryStart(state, 1, "forbidden")); Assert.IsFalse(old.Recover(false));
            Start(); var fresh = disk.Load();
            Assert.AreNotEqual(original.client_session_id, fresh.client_session_id); Assert.AreNotEqual(original.server_session_id, fresh.server_session_id);
            Assert.IsNull(fresh.clock_sync); Assert.IsNull(fresh.clock_observation); Assert.IsNull(fresh.clock_diagnostics); Assert.IsNull(fresh.archive);
            Assert.AreEqual(0, fresh.completed_actions); Assert.AreEqual(1, disk.Archives.Count);
        }
        [Test] public void LateNormalAndCleanupCallbacksCannotAffectFreshCapture()
        {
            Start(); wire.Capture.HoldOperation = "sniffer.status";
            for (int i = 1; i <= 5; ++i) { now = i; session.Tick(); }
            var delayed = wire.Capture.Release; Assert.IsNotNull(delayed);
            session.Interrupt("app_paused"); session.Interrupt("app_paused");
            Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            var cleanup = wire.DeliveredCleanup.ToArray(); Assert.IsNotEmpty(cleanup);
            Assert.IsTrue(session.TryKeepUnfinishedAndStartNew());
            var old = session; session = old.CreateFreshSession(); Start();
            string live = disk.Active.Json; int requests = wire.Capture.Requests.Count;
            delayed(); foreach (var callback in cleanup) callback(); old.Tick(); old.Interrupt("app_paused"); old.StopCaptureSafely();
            Assert.IsTrue(session.IsActive); Assert.IsTrue(wire.Capture.Running); Assert.AreEqual(live, disk.Active.Json);
            Assert.AreEqual(requests, wire.Capture.Requests.Count); Assert.AreEqual(CapturePhase.Archived, old.Phase);
        }
        [Test] public void FailedArchivalRetainsPendingDataAndBlocksFreshSession()
        {
            StoppedInterruptedRecord(); string before = JsonConvert.SerializeObject(disk.Load().pending); disk.FailArchive = true;
            Assert.IsTrue(session.TryKeepUnfinishedAndStartNew());
            Assert.AreEqual("OUTBOX_ARCHIVE_FAILED", session.ErrorCode); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.AreEqual(before, JsonConvert.SerializeObject(disk.Load().pending)); Assert.IsEmpty(disk.Archives);
            Assert.Throws<InvalidOperationException>(() => session.CreateFreshSession()); Assert.IsFalse(session.TryStart(state, 1, "blocked"));
            Assert.AreEqual(1, wire.Capture.Requests.Count(r => r.Operation == "sniffer.start"));
        }
        [TestCase(false, false)] [TestCase(true, true)]
        public void UncertainOwnershipOrRunningCaptureBlocksArchive(bool ownership, bool running)
        {
            StoppedInterruptedRecord(); wire.Capture.OwnershipVerified = ownership; wire.Capture.Running = running;
            string before = disk.Active.Json; Assert.IsTrue(session.TryKeepUnfinishedAndStartNew());
            Assert.AreEqual("CAPTURE_ARCHIVE_STOP_UNCONFIRMED", session.ErrorCode); Assert.IsEmpty(disk.Archives); Assert.AreEqual(before, disk.Active.Json);
            Assert.IsFalse(wire.Capture.Requests.Any(r => r.Operation == "sniffer.preserve_capture"));
        }
        [TestCase("reject")] [TestCase("null")] [TestCase("malformed")] [TestCase("timeout")]
        public void FailedPreservationNeverFallsBackToStoppingAnotherOwner(string failure)
        {
            StoppedInterruptedRecord(); string before = disk.Active.Json;
            int stopRequests = wire.Capture.Requests.Count(r => r.Operation == "sniffer.stop"); wire.PreservationFailure = failure;
            Assert.IsTrue(session.TryKeepUnfinishedAndStartNew());
            if (failure == "timeout") { now += MultiRoomCaptureSession.RequestTimeoutSeconds + 1; session.Tick(); }
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(wire.Capture.Running);
            Assert.AreEqual(stopRequests, wire.Capture.Requests.Count(r => r.Operation == "sniffer.stop"));
            Assert.IsEmpty(disk.Archives); Assert.AreEqual(before, disk.Active.Json);
        }
        [Test] public void ArchiveRetryKeepsOriginalFailureReason()
        {
            StoppedInterruptedRecord(); disk.FailArchive = true; Assert.IsTrue(session.TryKeepUnfinishedAndStartNew());
            Assert.AreEqual("OUTBOX_ARCHIVE_FAILED", session.ErrorCode); disk.FailArchive = false;
            Assert.IsTrue(session.TryKeepUnfinishedAndStartNew());
            var archived = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(disk.Archives.Single());
            Assert.AreEqual("clock_alignment_drift", archived.archive.failure_reason);
            Assert.AreNotEqual("OUTBOX_ARCHIVE_FAILED", archived.archive.error_code);
        }
        [Test] public void DifferentCaptureOwnerCannotBeArchivedAsTheInterruptedCapture()
        {
            StoppedInterruptedRecord(); var saved = disk.Load(); saved.capture_id = new string('b', 32); disk.Save(saved); session = NewSession(); Pump();
            Assert.IsTrue(session.TryKeepUnfinishedAndStartNew()); Assert.AreEqual("CAPTURE_ARCHIVE_OWNER_UNCONFIRMED", session.ErrorCode);
            Assert.IsEmpty(disk.Archives); Assert.AreEqual(2, session.PendingCount);
        }
        [TestCase(false, true)] [TestCase(true, false)]
        public void MissingSourcePreservationBlocksFreshCapture(bool supported, bool preserved)
        {
            StoppedInterruptedRecord(); wire.PreservationSupported = supported; wire.Preserve = preserved;
            Assert.IsTrue(session.TryKeepUnfinishedAndStartNew()); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.IsEmpty(disk.Archives); Assert.AreEqual(2, session.PendingCount); Assert.IsFalse(session.TryStart(state, 1, "blocked"));
        }
        [Test] public void LegacyOutboxWithoutCaptureIdPreservesSourceBeforeArchival()
        {
            StoppedInterruptedRecord(); var saved = disk.Load(); saved.capture_id = null; disk.Save(saved); session = NewSession(); Pump();
            Assert.IsTrue(session.TryKeepUnfinishedAndStartNew()); Assert.AreEqual(CapturePhase.Archived, session.Phase);
            var sent = JObject.Parse(wire.Capture.Requests.Single(r => r.Operation == "sniffer.preserve_capture").Json)["body"];
            Assert.AreEqual(saved.sniffer_t0_unix_ms, (long)sent["sniffer_t0_unix_ms"]); Assert.AreEqual(wire.CaptureId, (string)sent["capture_id"]);
            Assert.AreEqual(wire.CaptureId, JsonConvert.DeserializeObject<CaptureRecoveryRecord>(disk.Archives.Single()).capture_id,
                "Later explicit archive cleanup must carry the old owner ID, never an unscoped stop.");
        }
        [Test] public void AtomicArchiveRetainsCompleteOriginalOutboxAndAllowsSeparateActiveFile()
        {
            StoppedInterruptedRecord(); Assert.IsTrue(session.TryKeepUnfinishedAndStartNew());
            var archived = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(disk.Archives.Single());
            string directory = Path.Combine(Application.temporaryCachePath, "capture-archive-test-" + Guid.NewGuid().ToString("N"));
            var atomic = new AtomicCaptureOutbox(Path.Combine(directory, "outbox.json"));
            try
            {
                atomic.Save(archived); string original = File.ReadAllText(Path.Combine(directory, "outbox.json"));
                string path = atomic.Archive(archived); Assert.IsNull(atomic.Load()); Assert.AreEqual(original, File.ReadAllText(path));
                CollectionAssert.AreEqual(new[] { path }, atomic.ArchivedPaths());
                atomic.Save(archived); Assert.AreEqual(original, File.ReadAllText(path)); Assert.AreEqual(2, atomic.Load().pending.Count);
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }
    }
}
