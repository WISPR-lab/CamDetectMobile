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
    public sealed class MultiRoomUncertainStartTests
    {
        private sealed class DeferredStartWire : IMultiRoomCaptureObservedTransport
        {
            public readonly CaptureFakeTransport Capture = new();
            public readonly List<CaptureWireRequest> Requests = new();
            public CaptureWireRequest StartRequest;
            private Action normalStart, observedStart;
            private int generation;
            public void Cancel() { generation++; normalStart = null; }
            public bool ReleaseNormalStart()
            { var callback = normalStart; normalStart = null; if (callback == null) return false; callback(); return true; }
            public void ObserveLateStart() => observedStart?.Invoke();
            public void Send(CaptureWireRequest request, Action<string> response) => SendObserved(request, response, _ => { });
            public void SendCleanup(CaptureWireRequest request, Action<string> response)
            { Requests.Add(request); response(Reply(request)); }
            public void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed)
            {
                Requests.Add(request);
                int sentGeneration = generation;
                string reply = Reply(request); // The capture starts before its acknowledgement is delivered.
                if (request.Operation == "sniffer.start")
                {
                    StartRequest = request;
                    normalStart = () => { observed(reply); if (sentGeneration == generation) response(reply); };
                    observedStart = () => observed(reply);
                }
                else { observed(reply); if (sentGeneration == generation) response(reply); }
            }
            private string Reply(CaptureWireRequest request)
            {
                JObject body;
                if (request.Operation == "sniffer.preserve_capture")
                {
                    var sent = JObject.Parse(request.Json)["body"];
                    body = new JObject { ["schema_version"] = 2, ["session_id"] = sent["session_id"],
                        ["capture_id"] = new string('a', 32), ["sniffer_t0_unix_ms"] = sent["sniffer_t0_unix_ms"],
                        ["capture_preserved"] = true, ["capture_stopped"] = !Capture.Running, ["ownership_verified"] = true,
                        ["capture_path"] = "retained/uncertain-start.pcapng", ["capture_sha256"] = new string('b', 64), ["capture_byte_count"] = 72 };
                }
                else
                {
                    string reply = null; Capture.Send(request, value => reply = value);
                    body = (JObject)JObject.Parse(reply)["body"];
                    if (request.Operation == "server_info") ((JArray)body["capabilities"]).Add("sniffer.preserve_capture");
                    if (request.Operation == "sniffer.start" || request.Operation == "sniffer.status") body["capture_id"] = new string('a', 32);
                }
                return new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = true,
                    ["status"] = 200, ["error"] = null, ["body"] = body }.ToString();
            }
        }
        private string directory, path;
        private AtomicCaptureOutbox disk;
        private DeferredStartWire wire;
        private MultiRoomCaptureSession session;
        private MultiRoomPrototypeState state;
        [SetUp] public void Setup()
        {
            directory = Path.Combine(Application.temporaryCachePath, "uncertain-start-" + Guid.NewGuid().ToString("N"));
            path = Path.Combine(directory, "outbox.json"); disk = new AtomicCaptureOutbox(path); wire = new DeferredStartWire();
            state = new MultiRoomPrototypeState(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space1", "First", false, true) { IsRegistered = true, Group = 1 });
            session = NewSession();
        }
        [TearDown] public void Teardown()
        {
            Assert.IsTrue(Path.GetFullPath(directory).StartsWith(Path.GetFullPath(Application.temporaryCachePath), StringComparison.OrdinalIgnoreCase));
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
        private MultiRoomCaptureSession NewSession() => new(wire, disk, () => 0, () => 1000000L);
        private void Pump() { for (int i = 0; i < 25; i++) session.Tick(); }
        private void StartWithoutAcknowledgement()
        {
            Assert.IsTrue(session.TryStart(state, 4, "uncertain-start-test")); Pump();
            Assert.AreEqual(CapturePhase.StartingCapture, session.Phase);
            Assert.IsTrue(wire.Capture.Running); Assert.IsFalse(session.IsActive); Assert.AreEqual(0, session.CompletedActions);
            Assert.IsTrue(disk.Load().capture_start_attempted); Assert.IsFalse(disk.Load().capture_started);
        }
        private static void AssertSameRequest(CapturePending saved, CaptureWireRequest request)
        {
            Assert.AreEqual(request.Id, saved.id); Assert.AreEqual(request.Operation, saved.operation);
            Assert.AreEqual(request.Json, saved.json); CollectionAssert.AreEqual(request.Binary, Convert.FromBase64String(saved.binary_base64));
        }
        [Test] public void ProcessDeathRetainsOriginalStartRequestAndStopsWithoutReplayOrUnverifiedArchive()
        {
            StartWithoutAcknowledgement();
            AssertSameRequest(disk.Load().submitted_requests.Single(x => x.request.id == wire.StartRequest.Id).request, wire.StartRequest);
            int marker = wire.Requests.Count;
            session = NewSession(); Pump(); // No graceful interruption from the discarded engine.
            Assert.IsTrue(session.Interrupted); Assert.IsFalse(session.IsActive); Assert.IsFalse(wire.Capture.Running);
            Assert.IsTrue(session.InterruptedCaptureStopped); Assert.IsTrue(session.InterruptionPreservationFailed);
            Assert.IsEmpty(disk.ArchivedPaths()); Assert.IsNotNull(disk.Load());
            AssertSameRequest(session.Interruption.submitted_requests.Single(x => x.request.id == wire.StartRequest.Id).request, wire.StartRequest);
            Assert.IsFalse(wire.Requests.Skip(marker).Any(x => x.Operation.StartsWith("multiroom.session.") || x.Operation == "sniffer.start" || x.Operation == "sniffer.preserve_capture"));
            Assert.IsFalse(wire.ReleaseNormalStart(), "Restart cancellation must invalidate the old ordinary callback.");
            Assert.Throws<InvalidOperationException>(() => session.CreateFreshSession());
            StringAssert.Contains("Original cause unavailable", session.Interruption.original.message);
        }
        [Test] public void LateStartSuccessIsHistoricalUntilExplicitVerifiedPreservationThenFreshSessionRemainsIdle()
        {
            StartWithoutAcknowledgement(); session.Interrupt("app_paused"); Pump();
            Assert.IsFalse(wire.Capture.Running); Assert.IsFalse(wire.ReleaseNormalStart());
            Assert.IsTrue(session.InterruptionPreservationFailed); Assert.IsEmpty(disk.ArchivedPaths());
            string originalCode = session.Interruption.original.code; int marker = wire.Requests.Count;
            wire.ObserveLateStart(); Pump();
            Assert.AreEqual(marker, wire.Requests.Count, "A late native acknowledgement cannot initiate any request.");
            Assert.IsFalse(session.IsActive); Assert.AreEqual(0, session.CompletedActions); Assert.IsEmpty(session.Vectors.Samples);
            Assert.AreEqual(originalCode, session.Interruption.original.code);
            var observed = session.Interruption.submitted_requests.Single(x => x.request.id == wire.StartRequest.Id);
            Assert.AreEqual("acknowledged", observed.acknowledgement); AssertSameRequest(observed.request, wire.StartRequest);
            Assert.AreEqual(new string('a', 32), disk.Load().capture_id); Assert.IsTrue(disk.Load().capture_started);
            Assert.IsTrue(session.RetryInterruptedPreservation()); Pump();
            Assert.AreEqual(CapturePhase.Archived, session.Phase); Assert.IsTrue(session.InterruptedCaptureStopped);
            Assert.AreEqual(1, wire.Requests.Count(x => x.Operation == "sniffer.preserve_capture"));
            Assert.AreEqual(1, wire.Requests.Count(x => x.Operation == "sniffer.start"));
            string archive = disk.ArchivedPaths().Single();
            var saved = JsonConvert.DeserializeObject<CaptureRecoveryRecord>(File.ReadAllText(archive));
            AssertSameRequest(saved.interruption.submitted_requests.Single(x => x.request.id == wire.StartRequest.Id).request, wire.StartRequest);
            Assert.IsTrue((bool)saved.archive.capture_source_receipt["capture_stopped"]); Assert.IsNull(disk.Load());
            var fresh = session.CreateFreshSession();
            Assert.AreEqual(CapturePhase.Idle, fresh.Phase); Assert.IsFalse(fresh.Interrupted); Assert.IsFalse(fresh.IsActive);
            Assert.AreEqual(1, wire.Requests.Count(x => x.Operation == "sniffer.start"), "Fresh setup cannot automatically record.");
        }
    }
}
