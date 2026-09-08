using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class FakeNfcTagInput : INfcTagInput
    {
        private Action<NfcTagScan> handler;
        public bool Available { get; set; } = true;
        public bool Enabled { get; set; } = true;
        public int ListenerCount { get; private set; }
        public long Generation { get; private set; }
        public bool AutoAcknowledge { get; set; } = true;
        public int EndCount { get; private set; }
        public event Action<long> ReaderEnabled;
        public event Action Failed;
        public void Fail() { Failed?.Invoke(); }
        public event Action<NfcTagScan> Scanned
        { add { handler += value; ListenerCount++; } remove { handler -= value; ListenerCount--; } }
        public void Begin(long generation) { Generation = generation; if (AutoAcknowledge) Acknowledge(); }
        public void Acknowledge(long? generation = null) { ReaderEnabled?.Invoke(generation ?? Generation); }
        public void End() { EndCount++; }
        public void Dispose() { }
        public void Scan(string uid, long? generation = null, long delivery = 0)
        { handler?.Invoke(new NfcTagScan(uid, generation ?? Generation, delivery)); }
    }

    public sealed class MultiRoomNfcTests
    {
        private MultiRoomNfcTagRegistry registry;
        private MultiRoomNfcActionStateMachine machine;
        [Test] public void RegistrationWaitsForAcknowledgementAndRejectsEarlyTag()
        {
            var input = new FakeNfcTagInput { AutoAcknowledge = false };
            using var service = new MultiRoomNfcActionMethodService(input, () => 0);
            service.Registry.Synchronize(new[] { "space_01" });
            Assert.IsTrue(service.ArmRegistration("space_01"));
            Assert.IsTrue(service.ReaderStarting); Assert.IsFalse(service.ReaderEnabled);
            input.Scan("AABB"); Assert.AreEqual(0, service.Registry.Count);
            input.Acknowledge(); Assert.AreEqual(MultiRoomNfcState.RegistrationArmed, service.State);
            Assert.IsTrue(service.ReaderEnabled);
            int stopsBeforeScan = input.EndCount;
            input.Scan("AABB"); Assert.IsTrue(service.Registry.Has("space_01"));
            Assert.AreEqual(stopsBeforeScan + 1, input.EndCount);
            Assert.IsFalse(service.ReaderEnabled);
        }
        [Test] public void MissingReaderAcknowledgementTimesOutAndStopsInput()
        {
            var input = new FakeNfcTagInput { AutoAcknowledge = false }; double now = 0;
            using var service = new MultiRoomNfcActionMethodService(input, () => now);
            service.Registry.Synchronize(new[] { "space_01" }); service.ArmRegistration("space_01");
            int previousEnds = input.EndCount; now = MultiRoomNfcActionMethodService.ReaderAcknowledgementTimeoutSeconds;
            service.CheckReaderHealth(); Assert.AreEqual("reader_start_timeout", service.LastResult);
            Assert.AreEqual(MultiRoomNfcState.Failed, service.State); Assert.IsFalse(service.RegistrationArmed);
            Assert.AreEqual(previousEnds + 1, input.EndCount);
            input.Acknowledge(); input.Scan("AABB"); Assert.AreEqual(0, service.Registry.Count);
        }
        [Test] public void LateAcknowledgementCannotBeatTheDeadlineBeforeHealthTick()
        {
            var input = new FakeNfcTagInput { AutoAcknowledge = false }; double now = 0;
            using var service = new MultiRoomNfcActionMethodService(input, () => now);
            service.Registry.Synchronize(new[] { "space_01" }); service.ArmRegistration("space_01");
            now = 4; input.Acknowledge(); Assert.AreEqual("reader_start_timeout", service.LastResult);
            Assert.IsFalse(service.ReaderEnabled); Assert.IsFalse(service.RegistrationArmed);
        }
        [Test] public void PreviousGenerationAcknowledgementCannotEnableNewRegistration()
        {
            var input = new FakeNfcTagInput { AutoAcknowledge = false };
            using var service = new MultiRoomNfcActionMethodService(input, () => 0);
            service.Registry.Synchronize(new[] { "space_01", "space_02" }); service.ArmRegistration("space_01");
            long old = input.Generation; service.ArmRegistration("space_02");
            input.Acknowledge(old); Assert.IsTrue(service.ReaderStarting); Assert.IsFalse(service.ReaderEnabled);
            input.Acknowledge(); input.Scan("CCDD"); Assert.AreEqual("space_02", service.Registry.FindSpace("CCDD"));
        }
        [Test] public void CancelledAcknowledgementCannotRearmReader()
        {
            var input = new FakeNfcTagInput { AutoAcknowledge = false };
            using var service = new MultiRoomNfcActionMethodService(input, () => 0);
            service.Registry.Synchronize(new[] { "space_01" }); service.ArmRegistration("space_01");
            service.Cancel(); input.Acknowledge(); Assert.IsFalse(service.ReaderEnabled);
            Assert.AreEqual(MultiRoomNfcState.Cancelled, service.State);
        }
        [Test] public void NativeReaderFailureBeforeAcknowledgementClosesRegistration()
        {
            var input = new FakeNfcTagInput { AutoAcknowledge = false };
            using var service = new MultiRoomNfcActionMethodService(input, () => 0);
            service.Registry.Synchronize(new[] { "space_01" }); service.ArmRegistration("space_01");
            input.Fail(); input.Acknowledge(); Assert.AreEqual(MultiRoomNfcState.Failed, service.State);
            Assert.IsFalse(service.ReaderEnabled); Assert.IsFalse(service.RegistrationArmed);
        }
        [SetUp] public void Setup()
        {
            registry = new MultiRoomNfcTagRegistry(); registry.Synchronize(new[] { "space_01", "space_02" });
            registry.Assign("space_01", "AA:BB"); registry.Assign("space_02", "CC:DD");
            machine = new MultiRoomNfcActionStateMachine(registry);
        }
        [TestCase(" aA:bb\t", "AABB")]
        [TestCase("aa-bb", "AABB")]
        [TestCase("AA BB", "AABB")]
        [TestCase("AA\u2003bb", "AABB")]
        [TestCase("", "")]
        [TestCase("A", "")]
        [TestCase("0xAA", "")]
        [TestCase("GG", "")]
        public void UidMatchesOneRoomTryNormalizeSemantics(string uid, string expected)
        {
            Assert.AreEqual(expected, MultiRoomNfcUidNormalizer.Normalize(uid));
            var oneRoom = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("NfcActionStateMachine")).First(t => t != null);
            object[] arguments = { uid, null };
            bool valid = (bool)oneRoom.GetMethod("TryNormalizeUid").Invoke(null, arguments);
            Assert.AreEqual(expected, valid ? (string)arguments[1] : "");
        }
        [Test] public void TwoStableSpacesHaveDistinctNormalizedMappings()
        { Assert.AreEqual("AABB", registry.Snapshot["space_01"]); Assert.AreEqual("space_02", registry.FindSpace("cc-dd")); }
        [Test] public void DuplicateRejectedAtomically()
        { Assert.AreEqual("duplicate_tag_rejected", registry.Assign("space_02", "aa:bb")); Assert.AreEqual("CCDD", registry.Snapshot["space_02"]); }
        [Test] public void RenameAndReorderPreserveStableIdentity()
        { registry.Synchronize(new[] { "space_02", "space_01" }); Assert.AreEqual("AABB", registry.Snapshot["space_01"]); }
        [Test] public void RemovingSpaceRemovesReverseLookup()
        { registry.Synchronize(new[] { "space_02" }); Assert.IsNull(registry.FindSpace("AABB")); }
        [Test] public void IncreasingCountPreservesMapping()
        { registry.Synchronize(new[] { "space_01", "space_02", "space_03" }); Assert.AreEqual(2, registry.Count); }
        [Test] public void DestructiveResetClearsSameStableIds()
        { registry.Synchronize(new[] { "space_01", "space_02" }, true); Assert.AreEqual(0, registry.Count); }
        [Test] public void SuccessfulReplacementRemovesOldReverseLookup()
        { Assert.AreEqual("tag_replaced", registry.Assign("space_01", "1122")); Assert.IsNull(registry.FindSpace("AABB")); Assert.AreEqual("space_01", registry.FindSpace("1122")); }
        [Test] public void InvalidReplacementPreservesOldMapping()
        { registry.Assign("space_01", "invalid"); Assert.AreEqual("space_01", registry.FindSpace("AABB")); }
        [Test] public void RegistrySnapshotsCannotMutateService()
        { var snapshot = registry.Snapshot; registry.Assign("space_01", "1122"); Assert.AreEqual("AABB", snapshot["space_01"]); }
        [Test] public void FirstAndSecondExpectedScansStartAndFinish()
        { machine.Open("space_01"); Assert.AreEqual("action_started", Scan("AABB", 1)); Assert.AreEqual("action_finished", Scan("AABB", 2)); Assert.IsFalse(machine.WindowOpen); }
        [Test] public void WrongTagReportsBothStableIds()
        { machine.Open("space_01"); Assert.AreEqual("wrong_registered_tag", Scan("CCDD", 1)); Assert.AreEqual("space_01", machine.ExpectedId); Assert.AreEqual("space_02", machine.DetectedId); Assert.IsFalse(machine.Active); }
        [Test] public void UnknownTagHasNoInventedSpace()
        { machine.Open("space_01"); Assert.AreEqual("unknown_tag", Scan("1122", 1)); Assert.IsNull(machine.DetectedId); }
        [Test] public void OutsideWindowDoesNotChangeState()
        { Assert.AreEqual("scan_outside_window", Scan("AABB", 1)); Assert.IsFalse(machine.Active); }
        [Test] public void DebounceCannotImmediatelyFinish()
        { machine.Open("space_01"); Scan("AABB", 1); Assert.AreEqual("duplicate_scan_ignored", Scan("AABB", 1.74)); Assert.IsTrue(machine.Active); Assert.AreEqual("action_finished", Scan("AABB", 1.75)); }
        [Test] public void DuplicateNativeDeliveryIdIsRejectedEvenAfterDelay()
        { machine.Open("space_01"); machine.Scan(new NfcTagScan("AABB", 1, 123), 1); Assert.AreEqual("duplicate_scan_ignored", machine.Scan(new NfcTagScan("AABB", 1, 123), 5)); }
        [Test] public void OnlyOneWindowCanOpen()
        { machine.Open("space_01"); Assert.IsFalse(machine.Open("space_02")); Assert.AreEqual("space_01", machine.ExpectedId); }
        [Test] public void ResetRequiresFreshEntryAndRetainsDebounceHistory()
        { machine.Open("space_01"); Scan("AABB", 1); machine.Reset(); machine.Open("space_01"); Assert.AreEqual("duplicate_scan_ignored", Scan("AABB", 1.1)); Assert.AreEqual("action_started", Scan("AABB", 2)); }
        [Test]
        public void ResetClosesActiveWindow()
        { machine.Open("space_01"); Scan("AABB", 1); machine.Reset(); Assert.IsFalse(machine.Active); Assert.IsFalse(machine.WindowOpen); }
        [TestCase("CCDD", "wrong_registered_tag")][TestCase("1122", "unknown_tag")]
        public void WrongAndUnknownTagsPreserveActiveAction(string uid, string result)
        { machine.Open("space_01"); Scan("AABB", 1); Assert.AreEqual(result, Scan(uid, 2)); Assert.IsTrue(machine.Active); }
        [Test] public void CancelledReregistrationPreservesOldMappingAndListenerCount()
        {
            var input = new FakeNfcTagInput(); double now = 0;
            using var service = new MultiRoomNfcActionMethodService(input, () => now);
            service.Registry.Synchronize(new[] { "space_01", "space_02" }); service.Registry.Assign("space_01", "AABB");
            service.ArmRegistration("space_01"); service.ArmRegistration("space_01"); Assert.AreEqual(1, input.ListenerCount);
            service.Cancel(); input.Scan("1122"); Assert.AreEqual("AABB", service.Registry.Snapshot["space_01"]);
        }
        [Test] public void LateGenerationCannotRegisterNewSpace()
        {
            var input = new FakeNfcTagInput(); using var service = new MultiRoomNfcActionMethodService(input, () => 0);
            service.Registry.Synchronize(new[] { "space_01", "space_02" }); service.ArmRegistration("space_01"); long old = input.Generation;
            service.Cancel(); service.ArmRegistration("space_02"); input.Scan("AABB", old); Assert.AreEqual(0, service.Registry.Count);
            input.Scan("CCDD"); Assert.AreEqual("space_02", service.Registry.FindSpace("CCDD"));
        }
        [Test] public void ScanWithoutArmCannotRegister()
        { var input = new FakeNfcTagInput(); using var service = new MultiRoomNfcActionMethodService(input, () => 0); service.Activate(); input.Scan("AABB"); Assert.AreEqual(0, service.Registry.Count); }
        [Test] public void ChangedContextRejectsScanBeforeNextFrame()
        {
            bool context = true; var input = new FakeNfcTagInput();
            using var service = new MultiRoomNfcActionMethodService(input, () => 0, () => context);
            service.Registry.Synchronize(new[] { "space_01" }); service.ArmRegistration("space_01"); context = false;
            input.Scan("AABB"); Assert.AreEqual(0, service.Registry.Count); Assert.AreEqual("scan_outside_window", service.LastResult);
        }
        [Test] public void InputFailureAbortsActiveWindow()
        {
            var input = new FakeNfcTagInput(); using var service = new MultiRoomNfcActionMethodService(input, () => 0);
            service.Registry.Synchronize(new[] { "space_01" }); service.Registry.Assign("space_01", "AABB");
            service.OpenAction("space_01"); input.Scan("AABB"); input.Fail();
            Assert.AreEqual(MultiRoomNfcState.Failed, service.State); Assert.IsFalse(service.Machine.Active); Assert.IsFalse(service.Machine.WindowOpen);
        }
        [Test] public void LocalNfcSliceHasNoTransportOrPersistenceCapability()
        {
            foreach (string file in new[] { "MultiRoomNfcCore.cs", "MultiRoomStudyNfcCoordinator.cs", "MultiRoomNfcPresenter.cs" })
            {
                string source = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "Scripts/MultiRoomPrototype", file));
                foreach (string forbidden in new[] { "session.create", "sniffer.start", "sniffer.stop", "session.upload_action", "session.analyze", "session.results", "session.debug_files", "analysis.warmup", "BluetoothMonitorServerClient", "PlayerPrefs", "File.Write", "StartCapture(" })
                    StringAssert.DoesNotContain(forbidden, source, file);
            }
        }
        [Test] public void DisposeRemovesListenersAndCanRearmOnce()
        { var input = new FakeNfcTagInput(); var service = new MultiRoomNfcActionMethodService(input, () => 0); service.Activate(); service.Dispose(); Assert.AreEqual(0, input.ListenerCount); service.Activate(); Assert.AreEqual(1, input.ListenerCount); service.Dispose(); }
        [TestCase(false, true, MultiRoomNfcState.Unavailable)][TestCase(true, false, MultiRoomNfcState.Disabled)]
        public void AvailabilityBlocksArming(bool available, bool enabled, MultiRoomNfcState expected)
        { var input = new FakeNfcTagInput { Available = available, Enabled = enabled }; using var service = new MultiRoomNfcActionMethodService(input, () => 0); Assert.IsFalse(service.ArmRegistration("space_01")); Assert.AreEqual(expected, service.State); }
        [Test] public void FrozenChannelMapExcludesTransitAndIgnoresDisplayOrder()
        {
            var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(3); state.WholeHome = true; state.Areas[1].IsTransit = true;
            state.Areas.Reverse(); var vectors = new MultiRoomActionVectorRecorder(); vectors.Freeze(state.TargetAreas, 0);
            CollectionAssert.AreEqual(new[] { "space_01", "space_03" }, vectors.Channels);
            state.Areas[0].Name = "renamed"; state.Areas.Reverse(); CollectionAssert.AreEqual(new[] { "space_01", "space_03" }, vectors.Channels);
        }
        [Test] public void VectorsAreOneHotAndTransitIsZero()
        {
            var vectors = Recorder(); vectors.SetActive("space_01", 0.1); CollectionAssert.AreEqual(new[] { 1, 0 }, vectors.Vector);
            vectors.SetActive("space_02", 0.2); CollectionAssert.AreEqual(new[] { 0, 1 }, vectors.Vector);
            vectors.SetActive("transit", 0.3); CollectionAssert.AreEqual(new[] { 0, 0 }, vectors.Vector);
        }
        [Test] public void OneHzSamplesAreCopiesAndLongFrameUsesActualTimestamp()
        {
            var vectors = Recorder(); vectors.SetActive("space_01", 0.1); vectors.Tick(1); vectors.Tick(1.5);
            Assert.AreEqual(2, vectors.Samples.Count); vectors.SetActive(null, 1.6);
            CollectionAssert.AreEqual(new[] { 1, 0 }, vectors.Samples[1].Vector);
            vectors.Tick(9.7); Assert.AreEqual(9.7, vectors.Samples.Last().Timestamp); Assert.AreEqual(3, vectors.Samples.Count);
        }
        [Test]
        public void StopClearsVectorAndStopsSampling()
        { var vectors = Recorder(); vectors.SetActive("space_01", 0.1); vectors.Stop(0.2); vectors.Tick(2); CollectionAssert.AreEqual(new[] { 0, 0 }, vectors.Vector); Assert.AreEqual(1, vectors.Samples.Count); }
        [TestCase("AABB")][TestCase("AABBCCDDEE")]
        public void FingerprintNeverContainsFullUid(string uid)
        { StringAssert.DoesNotContain(uid, MultiRoomNfcUidNormalizer.Fingerprint(uid)); }
        private string Scan(string uid, double time) => machine.Scan(new NfcTagScan(uid, 1), time);
        private static MultiRoomActionVectorRecorder Recorder()
        { var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(2); state.WholeHome = true; var recorder = new MultiRoomActionVectorRecorder(); recorder.Freeze(state.TargetAreas, 0); return recorder; }
    }
}
