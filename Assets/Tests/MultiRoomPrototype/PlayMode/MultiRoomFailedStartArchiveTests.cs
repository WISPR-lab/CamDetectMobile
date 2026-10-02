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
    public sealed class MultiRoomFailedStartArchiveTests
    {
        private sealed class FailedStartWire : IMultiRoomCaptureObservedTransport
        {
            public readonly CaptureFakeTransport Capture = new() { FailStart = true };
            public readonly List<CaptureWireRequest> Requests = new();
            public bool OutcomeSupported = true, HoldOutcome, LoseStartReply;
            public Action<JObject> ChangeOutcome;
            public Action ReleaseOutcome;
            public CaptureWireRequest StartRequest;
            private Action<string> observeStart;
            public void Cancel() => Capture.Cancel();
            public void SendCleanup(CaptureWireRequest request, Action<string> response) => Send(request, response);
            public void Send(CaptureWireRequest request, Action<string> response) => SendObserved(request, response, _ => { });
            public void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed)
            {
                Requests.Add(request);
                if (request.Operation == "sniffer.start_outcome")
                {
                    var sent = JObject.Parse(request.Json)["body"];
                    var proof = new JObject { ["schema_version"] = 1, ["request_id"] = sent["request_id"],
                        ["session_id"] = sent["session_id"], ["capture_id"] = new string('a', 32),
                        ["outcome"] = "never_started", ["evidence_verified"] = true, ["recorder_started"] = false,
                        ["capture_source_present"] = false, ["cleanup_confirmed"] = true };
                    ChangeOutcome?.Invoke(proof);
                    string json = Envelope(request, proof);
                    if (HoldOutcome) ReleaseOutcome = () => { observed(json); response(json); };
                    else { observed(json); response(json); }
                    return;
                }
                if (request.Operation == "sniffer.start") { StartRequest = request; observeStart = observed; }
                Capture.Send(request, json =>
                {
                    var reply = JObject.Parse(json);
                    if (request.Operation == "server_info" && OutcomeSupported)
                        ((JArray)reply["body"]["capabilities"]).Add("sniffer.start_outcome");
                    if (request.Operation == "sniffer.start" && LoseStartReply) { response(null); return; }
                    json = reply.ToString(); observed(json); response(json);
                });
            }
            public void ObserveLateStartSuccess() => observeStart(Envelope(StartRequest, new JObject {
                ["status"] = "running", ["ownership_verified"] = true, ["capture_ready"] = true,
                ["capture_id"] = new string('b', 32), ["sniffer_t0_unix_ms"] = 1000000L }));
            private static string Envelope(CaptureWireRequest request, JObject body) => new JObject {
                ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true, ["status"] = 200,
                ["error"] = null, ["body"] = body }.ToString();
        }
        private string directory;
        private AtomicCaptureOutbox disk;
        private FailedStartWire wire;
        private MultiRoomCaptureSession session;
        private MultiRoomPrototypeState state;
        private double now;
        [SetUp] public void Setup()
        {
            directory = Path.Combine(Application.temporaryCachePath, "failed-start-archive-" + Guid.NewGuid().ToString("N"));
            disk = new AtomicCaptureOutbox(Path.Combine(directory, "outbox.json")); wire = new FailedStartWire();
            state = new MultiRoomPrototypeState(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space1", "First", false, true) { IsRegistered = true, Group = 1 });
            now = 0; session = NewSession();
        }
        [TearDown] public void Teardown()
        {
            Assert.IsTrue(Path.GetFullPath(directory).StartsWith(Path.GetFullPath(Application.temporaryCachePath), StringComparison.OrdinalIgnoreCase));
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
        private MultiRoomCaptureSession NewSession() => new(wire, disk, () => now, () => 1000000L + (long)(now * 1000));
        private void Pump() { for (int i = 0; i < 25; i++) session.Tick(); }
        private void FailStart()
        { Assert.IsTrue(session.TryStart(state, 4, "failed-start-test")); Pump(); Assert.IsFalse(wire.Capture.Running); }
        private CaptureRecoveryRecord Archived() => JsonConvert.DeserializeObject<CaptureRecoveryRecord>(File.ReadAllText(disk.ArchivedPaths().Single()));
        private void AssertNoReplay()
        {
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start"));
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "multiroom.session.create"));
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "sniffer.preserve_capture" ||
                (r.Operation.StartsWith("multiroom.session.") && r.Operation != "multiroom.session.create")));
        }
        [Test] public void RejectedStartArchivesVerifiedNoCaptureWithoutFabricatingReceiptOrReplaying()
        {
            FailStart(); Assert.AreEqual(CapturePhase.Archived, session.Phase); Assert.IsNull(disk.Load());
            var saved = Archived();
            Assert.IsTrue(saved.capture_start_attempted); Assert.IsFalse(saved.capture_started); Assert.IsNull(saved.capture_id);
            Assert.AreEqual(0, saved.completed_actions); Assert.IsNull(saved.archive.capture_source_receipt);
            Assert.IsNull(saved.interruption.capture_receipt); Assert.AreEqual("CAPTURE_START_FAILED", saved.interruption.original.code);
            Assert.AreEqual(wire.StartRequest.Id, (string)saved.archive.capture_start_outcome["request_id"]);
            Assert.AreEqual(saved.server_session_id, (string)saved.archive.capture_start_outcome["session_id"]);
            Assert.AreEqual(saved.server_session_id, (string)JObject.Parse(wire.StartRequest.Json)["body"]["session_id"]);
            var retained = saved.interruption.submitted_requests.Single(r => r.request.id == wire.StartRequest.Id);
            Assert.AreEqual(wire.StartRequest.Json, retained.request.json); Assert.AreEqual("rejected", retained.acknowledgement);
            Assert.AreEqual(CapturePhase.Idle, session.CreateFreshSession().Phase); AssertNoReplay();
        }
        [Test] public void ExistingFailedAttemptRecoversAfterCapabilityUpgradeWithoutChangingOldRequestBytes()
        {
            wire.OutcomeSupported = false; FailStart();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.InterruptionPreservationFailed);
            var old = disk.Load(); var start = old.interruption.submitted_requests.Single(x => x.request.operation == "sniffer.start");
            var legacy = JObject.Parse(start.request.json); ((JObject)legacy["body"]).Remove("session_id");
            start.request.json = legacy.ToString(); string exactLegacyRequest = start.request.json; disk.Save(old);
            wire.OutcomeSupported = true; session = NewSession(); Pump();
            if (session.Phase != CapturePhase.Archived) { Assert.IsTrue(session.RetryInterruptedPreservation()); Pump(); }
            Assert.AreEqual(CapturePhase.Archived, session.Phase);
            var saved = Archived();
            Assert.AreEqual(exactLegacyRequest, saved.interruption.submitted_requests.Single(x => x.request.id == start.request.id).request.json);
            Assert.IsTrue(saved.interruption.secondary.Any(x => x.code == "CAPTURE_START_EVIDENCE_UNCONFIRMED")); AssertNoReplay();
        }
        [TestCase("request_id")] [TestCase("session_id")] [TestCase("capture_id")] [TestCase("outcome")]
        [TestCase("schema_version")] [TestCase("evidence_verified")] [TestCase("cleanup_confirmed")]
        [TestCase("recorder_started")] [TestCase("capture_source_present")] [TestCase("missing")]
        [TestCase("string_boolean")]
        public void MissingUnknownUnscopedOrPartialStartEvidenceKeepsPreservationBarrier(string invalid)
        {
            wire.ChangeOutcome = proof =>
            {
                if (invalid == "missing") { proof.Remove("cleanup_confirmed"); return; }
                if (invalid == "string_boolean") { proof["recorder_started"] = "false"; return; }
                if (invalid == "schema_version") proof[invalid] = 2;
                else if (proof[invalid].Type == JTokenType.Boolean) proof[invalid] = !(bool)proof[invalid];
                else proof[invalid] = "different";
            };
            FailStart(); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.IsNotNull(disk.Load()); Assert.IsEmpty(disk.ArchivedPaths()); Assert.IsTrue(session.InterruptionPreservationFailed);
            Assert.Throws<InvalidOperationException>(() => session.CreateFreshSession()); AssertNoReplay();
        }
        [Test] public void LostAcknowledgementRequiresIndependentNeverStartedProof()
        {
            wire.LoseStartReply = true; FailStart(); Assert.AreEqual(CapturePhase.Archived, session.Phase);
            Assert.AreEqual("unknown", Archived().interruption.submitted_requests.Single(x => x.request.id == wire.StartRequest.Id).acknowledgement);
            Assert.IsNull(Archived().archive.capture_source_receipt); AssertNoReplay();
        }
        [Test] public void LateSuccessfulStartEvidencePreventsNoCaptureArchival()
        {
            wire.HoldOutcome = true; FailStart(); Assert.AreEqual(CapturePhase.Archiving, session.Phase);
            wire.ObserveLateStartSuccess(); wire.ReleaseOutcome(); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsEmpty(disk.ArchivedPaths());
            Assert.IsTrue(disk.Load().capture_started); Assert.AreEqual(new string('b', 32), disk.Load().capture_id);
            Assert.IsTrue(session.InterruptionPreservationFailed); AssertNoReplay();
        }
        [Test] public void ExpiredOutcomeReplyCannotDetachOutbox()
        {
            wire.HoldOutcome = true; FailStart(); now += 16; Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); string before = JsonConvert.SerializeObject(disk.Load());
            wire.ReleaseOutcome(); Pump(); Assert.IsEmpty(disk.ArchivedPaths());
            Assert.AreEqual(before, JsonConvert.SerializeObject(disk.Load())); AssertNoReplay();
        }
        [Test] public void StudyDataPreventsNeverStartedQueryOrArchive()
        {
            wire.OutcomeSupported = false; FailStart(); var saved = disk.Load();
            saved.completed_actions = 1; disk.Save(saved); wire.OutcomeSupported = true;
            session = NewSession(); Pump(); session.RetryInterruptedPreservation(); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsEmpty(disk.ArchivedPaths());
            Assert.AreEqual(1, disk.Load().completed_actions);
            Assert.IsFalse(wire.Requests.Any(x => x.Operation == "sniffer.start_outcome")); AssertNoReplay();
        }
        [Test] public void AtomicArchiveIndependentlyRejectsAttemptWithNoServerProof()
        {
            wire.OutcomeSupported = false; FailStart(); var saved = disk.Load();
            saved.archive = new CaptureArchiveMetadata { archived_unix_ms = 1000000L };
            var error = Assert.Throws<InvalidDataException>(() => disk.Archive(saved));
            Assert.AreEqual("CAPTURE_START_EVIDENCE_UNCONFIRMED", error.Message);
            Assert.IsEmpty(disk.ArchivedPaths()); Assert.IsNotNull(disk.Load());
        }
    }
}
