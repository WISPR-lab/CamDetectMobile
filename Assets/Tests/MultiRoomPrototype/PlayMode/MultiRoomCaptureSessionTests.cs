using System;
using System.IO;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomCaptureSessionTests
    {
        private CaptureFakeTransport wire;
        private CaptureMemoryOutbox disk;
        private MultiRoomCaptureSession session;
        private MultiRoomPrototypeState state;
        private double now;
        [SetUp] public void Setup()
        {
            now = 0; wire = new(); disk = new(); session = NewSession();
            state = new(); state.Areas.Clear();
            state.Areas.Add(new PrototypeArea("space2", "Second", false, true) { IsRegistered = true, TagId = "04a1b2c3d4e5", Group = 1 });
            state.Areas.Add(new PrototypeArea("space1", "First", false, true) { IsRegistered = true, Group = 1 });
            state.Areas.Add(new PrototypeArea("hall", "Hall", true) { IsRegistered = true });
        }
        private MultiRoomCaptureSession NewSession() => new(wire, disk, () => now, () => 1000000L + (long)(now * 1000));
        private void Pump(int ticks = 30) { for (int i = 0; i < ticks; i++) session.Tick(); }
        private void Start() { Assert.IsTrue(session.TryStart(state, 1, "test-build")); Pump(); Assert.AreEqual(CapturePhase.Active, session.Phase, session.ErrorCode); }
        [TestCase(false, true)] [TestCase(true, false)]
        public void MissingRequiredCapabilityBlocksBeforeCreate(bool v2, bool noAnalysis)
        { wire.V2 = v2; wire.WithoutAnalysis = noAnalysis; Assert.IsTrue(session.TryStart(state, 1, "test")); Pump(); Assert.AreEqual(CapturePhase.Failed, session.Phase); CollectionAssert.AreEqual(new[] { "server_info" }, wire.Requests.Select(r => r.Operation)); }
        [Test] public void StartRequiresBothAcknowledgementsAndRejectsDoubleStart()
        {
            wire.HoldOperation = "multiroom.session.create"; Assert.IsTrue(session.TryStart(state, 1, "test")); Pump();
            Assert.AreEqual(CapturePhase.CreatingSession, session.Phase); Assert.IsFalse(session.IsActive); Assert.IsFalse(session.TryStart(state, 1, "test"));
            wire.Release(); wire.HoldOperation = "sniffer.start"; Pump(); Assert.IsFalse(session.IsActive);
            wire.Release(); Assert.IsTrue(session.IsActive);
            CollectionAssert.AreEqual(new[] { "server_info", "sniffer.status", "multiroom.session.create", "sniffer.start" }, wire.Requests.Select(r => r.Operation));
        }
        [TestCase(false)] [TestCase(true)] public void StartFailureStopsAndRetainsIncompleteEvidenceWithoutEnteringActive(bool backendReportsFailed)
        {
            wire.FailStart = true; wire.BackendFailed = backendReportsFailed;
            Assert.IsTrue(session.TryStart(state, 1, "test")); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsNotNull(disk.Json); Assert.IsFalse(wire.Running);
            Assert.IsTrue(session.Interrupted); Assert.IsNull(wire.Terminal);
            Assert.IsTrue(session.CaptureStartFailed); Assert.AreEqual("CAPTURE_START_FAILED", session.ErrorCode);
            Assert.AreEqual(0, session.CompletedActions); Assert.AreEqual(0, session.UploadedActionSampleCount); Assert.AreEqual(0, session.CheckpointCount);
            Assert.IsFalse(wire.Requests.Any(r => r.Operation == "multiroom.session.upload_action" || r.Operation == "multiroom.session.checkpoint"));
        }
        [Test] public void StartFailureRetainsCauseWhenCleanupNeedsRecoveryAndAfterReload()
        {
            wire.FailStart = true; wire.DropOperation = "sniffer.stop";
            Assert.IsTrue(session.TryStart(state, 1, "test")); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.CaptureStartFailed);
            Assert.AreEqual("CAPTURE_START_FAILED", session.ErrorCode, "Cleanup must not replace the initiating failure.");
            Assert.IsTrue(session.Interruption.secondary.Any(x => x.code == "CAPTURE_STOP_UNCONFIRMED"));
            Assert.IsNotNull(disk.Json);
            session = NewSession(); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.CaptureStartFailed);
            Assert.AreEqual("CAPTURE_START_FAILED", session.ErrorCode);
            Assert.IsTrue(session.Recover(false)); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.CaptureStartFailed);
            Assert.AreEqual("CAPTURE_START_FAILED", session.ErrorCode); Assert.IsNotNull(disk.Json); Assert.IsNull(wire.Terminal);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start"), "Recovery must not restart capture.");
        }
        [Test] public void StoppingAfterConfirmedStartupDoesNotReportStartupFailure()
        {
            Start(); session.Finish(true); Pump();
            Assert.AreEqual(CapturePhase.Completed, session.Phase); Assert.IsFalse(session.CaptureStartFailed);
            Assert.AreNotEqual("CAPTURE_START_FAILED", session.ErrorCode);
        }
        [Test] public void CreateFailureStaysRecoverableWithoutStartingCapture()
        { wire.FailCreate = true; Assert.IsTrue(session.TryStart(state, 1, "test")); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsFalse(wire.Requests.Any(r => r.Operation == "sniffer.start")); }
        [Test] public void ChannelMapIsFrozenAndContainsStableTargetIdsOnly()
        {
            Assert.IsTrue(session.TryStart(state, 1, "test")); state.Areas[0].Name = "Renamed"; state.Areas.Reverse(); Pump();
            CollectionAssert.AreEqual(new[] { "space1", "space2" }, session.Vectors.Channels);
            Assert.AreEqual("Second", (string)((JArray)wire.Manifest["spaces"]).Single(s => (string)s["space_id"] == "space2")["display_name"]);
            Assert.AreEqual(1, (int)wire.Manifest["schedule"]["repetitions_per_target"]);
            Assert.AreEqual(4, MultiRoomPrototypeState.RepetitionsPerArea);
        }
        [Test] public void SamplesAreOneHertzOneHotAndPayloadUsesFixtureCodec()
        {
            Start(); now = .2; session.SetActive("space1"); now = 1; session.Tick(); now = 1.2; session.SetActive(null); now = 2; session.Tick();
            session.ActionCompleted(); Pump(); var upload = wire.Uploads.Values.Single();
            var expected = MultiRoomActionMatrixCodec.EncodeFloat32LittleEndian(new[] { new[] { 0f, 0f }, new[] { 1f, 0f }, new[] { 0f, 0f } }, 2);
            CollectionAssert.AreEqual(expected, upload.Binary);
            var fixture = CaptureFakeTransport.Fixture("upload_request"); var manifest = CaptureFakeTransport.Fixture("create_request")["body"].ToObject<CreateManifest>();
            var fixtureRequest = MultiRoomProtocolV2Requests.FromBody((string)fixture["op"], (JObject)fixture["body"], null, (string)fixture["id"], (long)fixture["sent_unix_ms"], File.ReadAllBytes(Path.Combine(Application.dataPath, "Tests/Fixtures/MultiRoomProtocolV2/action.f32")), JObject.FromObject(manifest));
            CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(Application.dataPath, "Tests/Fixtures/MultiRoomProtocolV2/action.f32")), CaptureWireRequest.From(fixtureRequest).Binary);
        }
        [TestCase(false)] [TestCase(true)] public void CompletionAndStopStoreBeforeTerminalAndDeleteOnlyAfterAck(bool stop)
        {
            Start(); session.SetActive("space1"); now = 1; session.Tick(); wire.HoldOperation = "multiroom.session.finalize"; session.Finish(stop); Pump();
            Assert.IsNotNull(disk.Json); Assert.AreEqual(CapturePhase.Finalizing, session.Phase, session.ErrorCode); Assert.IsFalse(wire.Running);
            var operations = wire.Requests.Select(r => r.Operation).ToList(); Assert.Less(operations.IndexOf("sniffer.stop"), operations.IndexOf("multiroom.session.finalize"));
            CollectionAssert.AreEqual(new[] { 0, 0 }, session.Vectors.Vector); Assert.AreEqual(stop ? "stopped" : "completed", (string)wire.Terminal["outcome"]);
            wire.Release(); Assert.AreEqual(CapturePhase.Completed, session.Phase); Assert.IsNull(disk.Json);
        }
        [TestCase("multiroom.session.upload_action")] [TestCase("multiroom.session.append_events")]
        public void LostAcknowledgementRetainsIdenticalPayloadWithoutAutomaticReplay(string operation)
        {
            Start(); wire.DropOperation = operation; session.ActionCompleted(); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.Interrupted);
            var original = wire.Requests.Last(r => r.Operation == operation); session = NewSession(); Pump();
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsFalse(wire.Running, "Restart performs safe cleanup without replay.");
            Assert.IsTrue(session.Recover(false)); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode);
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == operation && r.Id == original.Id));
            var retained = disk.Load().pending.Single(x => x.id == original.Id);
            Assert.AreEqual(original.Json, retained.json); CollectionAssert.AreEqual(original.Binary, Convert.FromBase64String(retained.binary_base64));
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "sniffer.start")); Assert.IsNull(wire.Terminal);
        }
        [Test] public void LateStartupCallbackCannotReviveLostGeneration()
        {
            wire.HoldOperation = "sniffer.start"; Assert.IsTrue(session.TryStart(state, 1, "test")); Pump();
            session.Interrupt("connection_lost"); wire.Release(); Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsFalse(session.IsActive);
        }
        [Test] public void LostFinalizationAcknowledgementIsRetainedAsUnknownWithoutRepeatingTerminalWork()
        {
            Start(); wire.DropOperation = "multiroom.session.finalize"; session.Finish(false); Pump();
            session.Interrupt("app_paused"); int before = wire.Requests.Count;
            session = NewSession(); Pump(); Assert.IsTrue(session.Recover(false)); Pump();
            Assert.IsTrue(session.Interrupted); Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsNotNull(disk.Json);
            Assert.AreEqual("unknown", session.Interruption.remote_terminal_state);
            Assert.IsFalse(wire.Requests.Skip(before).Any(r => r.Operation.StartsWith("multiroom.session.")));
            Assert.AreEqual(1, wire.Requests.Count(r => r.Operation == "multiroom.session.finalize"));
        }
        [Test] public void OutboxIsAtomicPrivateAndDoesNotContainCredentialsOrRawUids()
        {
            Start(); session.ActionCompleted(); string json = disk.Json;
            foreach (string secret in new[] { "04a1b2c3d4e5", "token", "mac_address", "participant" }) StringAssert.DoesNotContain(secret, json.ToLowerInvariant());
            Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(json, @"\b(?:uid|raw_uid|nfc_uid)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
                "Raw NFC UID fields are private; the detector's public service UUID is protocol metadata.");
            string root = Path.Combine(Application.temporaryCachePath, "capture-test-" + Guid.NewGuid().ToString("N"));
            var atomic = new AtomicCaptureOutbox(Path.Combine(root, "outbox.json"));
            try { atomic.Save(disk.Load()); atomic.Save(disk.Load()); Assert.AreEqual(disk.Load().client_session_id, atomic.Load().client_session_id); Assert.IsFalse(File.Exists(Path.Combine(root, "outbox.json.tmp"))); atomic.Delete(); Assert.IsNull(atomic.Load()); }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
        [Test] public void DiskFailureCannotStartCapture()
        { disk.FailSave = true; Assert.IsTrue(session.TryStart(state, 1, "test")); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsFalse(wire.Requests.Any(r => r.Operation == "sniffer.start")); }
        [Test] public void DiskFailureWhileActiveZerosAndAttemptsStopWithoutDiscardingLastRecord()
        { Start(); session.SetActive("space1"); string saved = disk.Json; disk.FailSave = true; Assert.DoesNotThrow(() => session.Observe("action_started")); Assert.AreEqual(CapturePhase.Recovery, session.Phase); CollectionAssert.AreEqual(new[] { 0, 0 }, session.Vectors.Vector); Assert.AreEqual(saved, disk.Json); Assert.IsFalse(wire.Running); Assert.IsFalse(session.CanRecover); }
        [Test] public void LongSamplingGapAbortsInsteadOfClaimingRegularSampling()
        { Start(); now = 10; Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode); Assert.IsTrue(session.Interrupted); Assert.IsNotNull(disk.Json); Assert.IsFalse(wire.Running); }
        [TestCase("session.create")] [TestCase("session.upload_action")] [TestCase("session.analyze")] [TestCase("session.results")]
        [TestCase("multiroom.session.analyze")] [TestCase("multiroom.session.results")] [TestCase("analysis.warmup")]
        public void ForbiddenOperationsCannotCrossRuntimeBoundary(string operation)
        { Assert.Throws<InvalidOperationException>(() => CaptureWireRequest.Control(operation, 1)); }
    }
}
