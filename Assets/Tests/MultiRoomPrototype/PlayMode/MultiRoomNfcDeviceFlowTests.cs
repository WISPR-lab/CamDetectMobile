using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CamDetect.MultiRoomPrototype.NfcPlayTests
{
    public sealed class FakeNfcTagInput : INfcTagInput
    {
        private Action<NfcTagScan> handlers;
        public bool Available => true;
        public bool Enabled => true;
        public int Listeners { get; private set; }
        public long Generation { get; private set; }
        public bool ReaderActive { get; private set; }
        public int BeginCount { get; private set; }
        public event Action<long> ReaderEnabled;
        public event Action Failed;
        public void Fail() { Failed?.Invoke(); }
        public event Action<NfcTagScan> Scanned
        { add { handlers += value; Listeners++; } remove { handlers -= value; Listeners--; } }
        public void Begin(long generation) { Generation = generation; ReaderActive = true; BeginCount++; ReaderEnabled?.Invoke(generation); }
        public void End() { ReaderActive = false; }
        public void Dispose() { }
        public void Scan(string uid, long? generation = null) { handlers?.Invoke(new NfcTagScan(uid, generation ?? Generation)); }
    }

    public sealed class MultiRoomNfcDeviceFlowTests
    {
        private MultiRoomStudyCoordinator coordinator;
        private MultiRoomPrototypeController presenter;
        private FakeNfcTagInput input;
        private FakeProductionConnection connection;
        private SessionSpy session;
        private InMemoryStudyEventLogger logger;
        private MultiRoomPrototypeState State => coordinator.State;

        [UnitySetUp] public IEnumerator Setup()
        {
            yield return LoadScene("MultiRoomStudy");
            yield return null;
            presenter = UnityEngine.Object.FindObjectOfType<MultiRoomPrototypeController>();
            coordinator = UnityEngine.Object.FindObjectOfType<MultiRoomStudyCoordinator>();
            input = new FakeNfcTagInput(); connection = new FakeProductionConnection(); session = new SessionSpy(); logger = new InMemoryStudyEventLogger();
            // The authored scene defaults to capture/checkpoints. This fixture tests
            // the separate local NFC stage, so select it before rebinding services.
            typeof(MultiRoomFlowControllerCore).GetField("productionStage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(coordinator, MultiRoomProductionStage.NfcDeviceValidation);
            coordinator.ConfigureForTests(MultiRoomRuntimeMode.Production, connection, session, logger: logger, authoritativeState: presenter.State);
            coordinator.ConfigureNfcForTests(input);
            Assert.IsTrue(coordinator.IsNfcDeviceValidation);
            Assert.IsEmpty(coordinator.ConfigurationError);
            State.ConfigureSpaces(2); coordinator.SyncNfcRegistry(true);
            yield return null;
        }

        [UnityTearDown] public IEnumerator TearDown()
        {
            // Every scenario asserts the forbidden session/capture boundary, including stop and recovery.
            Assert.AreEqual(0, session.Calls);
            yield return LoadScene("MultiRoomPrototype");
            yield return null;
            Assert.AreEqual(0, input.Listeners);
        }

        private static IEnumerator LoadScene(string scene)
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/Scenes/" + scene + ".unity", new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync(scene);
#endif
        }

        private void Preflight()
        { coordinator.NavigateTo(PrototypeScreen.Connection); Assert.IsTrue(coordinator.TryRunConnectionPreflight()); Assert.IsTrue(coordinator.CanContinueFromConnection); }
        private void RegisterBoth()
        {
            Preflight(); coordinator.NavigateTo(PrototypeScreen.Registration);
            coordinator.ArmCurrentNfcRegistration(); input.Scan("AABB"); Assert.IsTrue(coordinator.CanSaveNfc);
            coordinator.CancelNfcOperation(); State.RegistrationIndex = 1;
            coordinator.ArmCurrentNfcRegistration(); input.Scan("CCDD"); Assert.IsTrue(coordinator.CanSaveNfc);
        }
        private void Start()
        {
            RegisterBoth(); State.WholeHome = true; coordinator.NavigateTo(PrototypeScreen.Readiness);
            Assert.IsTrue(coordinator.TryStartPreviewSession(out var error), error);
            coordinator.NavigateTo(PrototypeScreen.ActionReady);
        }
        private void Vector(params int[] values) { CollectionAssert.AreEqual(values, coordinator.Vectors.Vector); }
        private string VisibleText() => string.Join("\n", presenter.GetComponentsInChildren<TMP_Text>().Select(t => t.text));

        [UnityTest] public IEnumerator PassedPreflightAllowsRegistration()
        { Preflight(); coordinator.NavigateTo(PrototypeScreen.Registration); Assert.IsTrue(coordinator.CanRegisterNfc); yield return null; }
        [UnityTest] public IEnumerator MissingOrLostPreflightBlocksRegistration()
        { coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.ArmCurrentNfcRegistration(); input.Scan("AABB"); Assert.AreEqual(0, coordinator.Nfc.Registry.Count); Preflight(); connection.SimulateConnectionLoss("test"); Assert.IsFalse(coordinator.CanRegisterNfc); yield return null; }
        [UnityTest] public IEnumerator TwoSpacesRegisterDifferentTags()
        { RegisterBoth(); Assert.AreEqual(2, coordinator.Nfc.Registry.Count); Assert.IsTrue(State.Areas.All(a => a.IsRegistered)); yield return null; }
        [UnityTest] public IEnumerator DuplicateSecondTagKeepsArmOpen()
        {
            Preflight(); coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.ArmCurrentNfcRegistration(); input.Scan("AABB");
            coordinator.CancelNfcOperation(); State.RegistrationIndex = 1; coordinator.ArmCurrentNfcRegistration(); input.Scan("aa:bb");
            Assert.AreEqual("duplicate_tag_rejected", coordinator.Nfc.LastResult); Assert.IsFalse(coordinator.CanSaveNfc); input.Scan("CCDD"); Assert.IsTrue(coordinator.CanSaveNfc); yield return null;
        }
        [UnityTest] public IEnumerator TwoPhysicalActionPairsProduceOrderedVectorsAndLocalCompletion()
        {
            Start(); input.Scan("AABB"); Vector(1, 0); Assert.AreEqual(PrototypeScreen.ActionActive, State.Screen);
            yield return new WaitForSecondsRealtime(0.8f); input.Scan("AABB"); Vector(0, 0); Assert.AreEqual(1, coordinator.DeviceCompletedActions);
            coordinator.NavigateTo(PrototypeScreen.ActionReady); input.Scan("CCDD"); Vector(0, 1);
            yield return new WaitForSecondsRealtime(0.8f); input.Scan("CCDD"); Vector(0, 0);
            Assert.AreEqual(2, coordinator.DeviceCompletedActions); Assert.AreEqual(PrototypeScreen.Complete, State.Screen);
            StringAssert.Contains("NFC device validation completed", VisibleText());
            StringAssert.Contains("No server session, capture, upload, or analysis occurred", VisibleText());
        }
        [UnityTest] public IEnumerator WrongRegisteredTagOpensRecoveryWithoutAction()
        { Start(); input.Scan("CCDD"); Assert.AreEqual(PrototypeScreen.WrongTag, State.Screen); Vector(0, 0); Assert.AreEqual("space_02", coordinator.Nfc.Machine.DetectedId); yield return null; }
        [UnityTest] public IEnumerator UnknownTagHasDistinctRecoveryMessage()
        { Start(); input.Scan("1122"); Assert.AreEqual(MultiRoomNfcState.UnknownTag, coordinator.Nfc.State); StringAssert.Contains("This tag is not registered", VisibleText()); Vector(0, 0); yield return null; }
        [UnityTest] public IEnumerator MistakeClearsVectorAndDoesNotAdvanceCounters()
        { Start(); input.Scan("AABB"); coordinator.ReportPreviewMistake(); Vector(0, 0); Assert.AreEqual(0, coordinator.DeviceCompletedActions); Assert.AreEqual(1, State.MistakeCount); Assert.AreEqual(PrototypeScreen.ActionReady, State.Screen); input.Scan("AABB"); Vector(0, 0); yield return null; }
        [UnityTest] public IEnumerator ConnectionLossWhileWaitingRequiresPreflightAndFreshEntry()
        { Start(); connection.SimulateConnectionLoss("test"); Assert.AreEqual(PrototypeScreen.Connection, State.Screen); Assert.IsFalse(coordinator.Nfc.Machine.WindowOpen); Vector(0, 0); Preflight(); coordinator.NavigateTo(PrototypeScreen.SpaceCount); Assert.AreEqual(PrototypeScreen.ActionReady, State.Screen); input.Scan("AABB"); Vector(1, 0); yield return null; }
        [UnityTest] public IEnumerator ConnectionLossWhileActivePreservesCountersAndMappings()
        { Start(); input.Scan("AABB"); connection.SimulateConnectionLoss("test"); Vector(0, 0); Assert.AreEqual(0, coordinator.DeviceCompletedActions); Assert.AreEqual(2, coordinator.Nfc.Registry.Count); Assert.IsFalse(State.ActionActive); yield return null; }
        [UnityTest] public IEnumerator LeavingRegistrationCancelsArm()
        { Preflight(); coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.ArmCurrentNfcRegistration(); long old = input.Generation; coordinator.NavigateTo(PrototypeScreen.SpaceCount); input.Scan("AABB", old); Assert.AreEqual(0, coordinator.Nfc.Registry.Count); yield return null; }
        [UnityTest] public IEnumerator LateCallbackCannotRegisterAnotherScreenOrSpace()
        { Preflight(); coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.ArmCurrentNfcRegistration(); long old = input.Generation; coordinator.CancelNfcOperation(); State.RegistrationIndex = 1; coordinator.ArmCurrentNfcRegistration(); input.Scan("AABB", old); Assert.AreEqual(0, coordinator.Nfc.Registry.Count); yield return null; }
        [UnityTest] public IEnumerator ProductionRegistrationAndLiveUiContainNoSimulationCopy()
        { Start(); foreach (string word in new[] { "mock", "simulate", "capturing", "UI prototype" }) StringAssert.DoesNotContain(word, VisibleText().ToLowerInvariant()); Assert.IsFalse(presenter.Footer.PrimaryButton.gameObject.activeSelf); Assert.IsFalse(presenter.Footer.SecondaryButton.gameObject.activeSelf); yield return null; }
        [UnityTest] public IEnumerator ArAndQrCannotBeSelectedInProduction()
        { coordinator.SelectMethod(PrototypeActionMethod.ArButton); Assert.AreEqual(PrototypeActionMethod.NfcTag, State.Method); coordinator.SelectMethod(PrototypeActionMethod.QrCode); Assert.AreEqual(PrototypeActionMethod.NfcTag, State.Method); yield return null; }
        [UnityTest] public IEnumerator StopAlwaysClearsVectorWithoutCallingSessionSpy()
        { Start(); input.Scan("AABB"); coordinator.StopPreviewSession(); Vector(0, 0); Assert.IsFalse(coordinator.DeviceRunning); Assert.AreEqual(0, coordinator.DeviceCompletedActions); yield return null; }
        [UnityTest] public IEnumerator NativeReaderFailureAbortsWithoutCountingAction()
        { Start(); input.Scan("AABB"); input.Fail(); Vector(0, 0); Assert.AreEqual(0, coordinator.DeviceCompletedActions); Assert.AreEqual(PrototypeScreen.Baseline, State.Screen); yield return null; }
        [UnityTest] public IEnumerator RecoveryModalHasUsableStopControl()
        {
            Start(); input.Scan("1122");
            var stop = presenter.GetComponentsInChildren<UnityEngine.UI.Button>().Single(b => b.name == "StopNfcDeviceTestButton");
            Assert.IsTrue(stop.interactable); stop.onClick.Invoke(); Vector(0, 0); Assert.AreEqual(PrototypeScreen.Complete, State.Screen); yield return null;
        }
        [UnityTest] public IEnumerator WrongAndUnknownScansDuringActiveActionPreserveVectorAndHideUids()
        {
            Start(); input.Scan("AABB"); input.Scan("CCDD"); Vector(1, 0); coordinator.RetryNfcTag();
            input.Scan("1122"); Vector(1, 0); Assert.AreEqual(0, coordinator.DeviceCompletedActions);
            foreach (string uid in new[] { "AABB", "CCDD", "1122" }) StringAssert.DoesNotContain(uid, VisibleText());
            yield return null;
        }
        [UnityTest] public IEnumerator MockModeNeverSubscribesToRealInput()
        {
            yield return LoadScene("MultiRoomPrototype"); yield return null;
            var mock = UnityEngine.Object.FindObjectOfType<MultiRoomMockFlowController>();
            Assert.IsNotNull(mock); Assert.IsNull(UnityEngine.Object.FindObjectOfType<MultiRoomStudyCoordinator>());
            var unused = new FakeNfcTagInput(); mock.ConfigureNfcForTests(unused);
            Assert.AreEqual(0, unused.Listeners); yield return null;
        }
        [UnityTest] public IEnumerator AppPauseInvalidatesGenerationAndRequiresPreflight()
        { Start(); input.Scan("AABB"); long old = input.Generation; coordinator.SendMessage("OnApplicationPause", true); Vector(0, 0); Assert.IsFalse(coordinator.CanContinueFromConnection); input.Scan("AABB", old); Assert.AreEqual(0, coordinator.DeviceCompletedActions); yield return null; }
        [UnityTest] public IEnumerator SceneHasExactlyOneBridgeAndOneNfcProvider()
        {
            var behaviours = coordinator.gameObject.scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)).Where(b => b != null).ToList();
            Assert.AreEqual(1, behaviours.Count(b => b.GetType().Name == "NfcBridge"));
            Assert.AreEqual(1, behaviours.Count(b => b is IMultiRoomNfcProvider)); yield return null;
        }
        [UnityTest] public IEnumerator ReloadRemovesOldListenersAndPrototypeStaysMock()
        { Start(); yield return LoadScene("MultiRoomPrototype"); yield return null; Assert.AreEqual(0, input.Listeners); Assert.IsTrue(UnityEngine.Object.FindObjectOfType<MultiRoomMockFlowController>().IsModeLockedToMock); Assert.IsNull(UnityEngine.Object.FindObjectOfType<MultiRoomStudyCoordinator>()); }
        [UnityTest] public IEnumerator EventsHaveUniqueIdsDeterministicEdgesAndVectorSnapshots()
        {
            Start(); input.Scan("AABB"); yield return new WaitForSecondsRealtime(0.8f); input.Scan("AABB");
            var events = logger.Events; Assert.AreEqual(events.Count, events.Select(e => e.EventId).Distinct().Count());
            var edges = events.Where(e => e.EventType == "action_started" || e.EventType == "action_finished").ToArray();
            CollectionAssert.AreEqual(new[] { "action_started", "action_finished" }, edges.Select(e => e.EventType));
            Assert.AreEqual("[1,0]", edges[0].Fields["vector"]); Assert.AreEqual("[0,0]", edges[1].Fields["vector"]);
        }
        [UnityTest] public IEnumerator ReregistrationRequiresConfirmationAndCancelPreservesOldTag()
        { RegisterBoth(); coordinator.ArmCurrentNfcRegistration(); Assert.AreNotEqual(MultiRoomNfcState.RegistrationArmed, coordinator.Nfc.State); coordinator.ArmCurrentNfcRegistration(); Assert.AreEqual(MultiRoomNfcState.RegistrationArmed, coordinator.Nfc.State); coordinator.NavigateTo(PrototypeScreen.SpaceCount); Assert.AreEqual("space_02", coordinator.Nfc.Registry.FindSpace("CCDD")); yield return null; }
        [UnityTest] public IEnumerator RegistrationIsExplicitAndStopsReaderAfterUidOnlySuccess()
        {
            Preflight(); coordinator.NavigateTo(PrototypeScreen.Registration);
            Assert.IsFalse(input.ReaderActive); Assert.AreEqual(0, input.BeginCount);
            Assert.IsFalse(coordinator.CanSaveNfc);
            coordinator.ArmCurrentNfcRegistration(); Assert.IsTrue(input.ReaderActive); Assert.AreEqual(1, input.BeginCount);
            input.Scan("04:A1:B2:C3:D4:E5:80"); Assert.IsFalse(input.ReaderActive); Assert.IsTrue(coordinator.CanSaveNfc);
            Assert.AreEqual(1, coordinator.Nfc.Registry.Count); input.Scan("04:A1:B2:C3:D4:E5:80"); Assert.AreEqual(1, coordinator.Nfc.Registry.Count);
            yield return null;
            StringAssert.DoesNotContain("04A1B2C3D4E580", VisibleText());
        }
        [UnityTest] public IEnumerator BackCancelsReaderAndOldGenerationCannotRegisterNextSpace()
        {
            Preflight(); coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.ArmCurrentNfcRegistration(); long old = input.Generation;
            coordinator.NavigateTo(PrototypeScreen.SpaceCount); Assert.IsFalse(input.ReaderActive);
            State.RegistrationIndex = 1; coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.ArmCurrentNfcRegistration();
            input.Scan("AABB", old); Assert.AreEqual(0, coordinator.Nfc.Registry.Count); yield return null;
        }
        [UnityTest] public IEnumerator PauseDuringRegistrationDisarmsReader()
        {
            Preflight(); coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.ArmCurrentNfcRegistration();
            coordinator.SendMessage("OnApplicationPause", true); Assert.IsFalse(input.ReaderActive); Assert.IsFalse(coordinator.CanSaveNfc);
            coordinator.SendMessage("OnApplicationPause", false); Assert.IsFalse(input.ReaderActive); yield return null;
        }
        [UnityTest] public IEnumerator ConnectionLossDuringRegistrationDisarmsReader()
        {
            Preflight(); coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.ArmCurrentNfcRegistration();
            connection.SimulateConnectionLoss("offline"); Assert.IsFalse(input.ReaderActive); Assert.IsFalse(coordinator.CanSaveNfc); yield return null;
        }
        [UnityTest] public IEnumerator FailedProductionCallbackClearsPreviousSuccessAndIsVisible()
        {
            Preflight(); connection.Next = new MultiRoomPreflightResult(MultiRoomPreflightState.Failed, Array.Empty<MultiRoomPreflightComponentResult>(), "Failed. Gateway unavailable.");
            coordinator.TryRunConnectionPreflight(); Assert.IsFalse(coordinator.CanContinueFromConnection);
            yield return null; StringAssert.DoesNotContain("Attached", VisibleText()); StringAssert.Contains("Failed", VisibleText());
        }
        [UnityTest] public IEnumerator DeferredProductionSuccessIsRequiredForProgress()
        {
            connection.Defer = true; coordinator.NavigateTo(PrototypeScreen.Connection); coordinator.TryRunConnectionPreflight();
            Assert.IsFalse(coordinator.CanContinueFromConnection); Assert.AreEqual(MultiRoomPreflightState.Checking, coordinator.LatestPreflight.State);
            connection.Deliver(); Assert.IsTrue(coordinator.CanContinueFromConnection);
            coordinator.NavigateTo(PrototypeScreen.SpaceCount); Assert.AreEqual(PrototypeScreen.SpaceCount, State.Screen); yield return null;
        }
        [UnityTest] public IEnumerator LeavingConnectionRejectsLateProductionSuccess()
        {
            connection.Defer = true; coordinator.NavigateTo(PrototypeScreen.Connection); coordinator.TryRunConnectionPreflight();
            coordinator.NavigateTo(PrototypeScreen.Method); connection.Deliver(); Assert.IsFalse(coordinator.CanContinueFromConnection); yield return null;
        }
        private sealed class FakeProductionConnection : IMultiRoomConnectionService
        {
            public bool Defer;
            private Action<MultiRoomPreflightResult> callback;
            public MultiRoomPreflightResult Next;
            public MultiRoomPreflightResult CurrentResult { get; private set; } = MultiRoomPreflightResult.NotChecked();
            public bool IsPreflightRunning { get; private set; }
            public event Action<MultiRoomPreflightResult> StateChanged;
            public event Action<string> ConnectionLost;
            public bool TryRunPreflight(float timeout, Action<MultiRoomPreflightResult> completed)
            {
                IsPreflightRunning = true; callback = completed;
                CurrentResult = MultiRoomPreflightResult.Checking(); StateChanged?.Invoke(CurrentResult);
                if (!Defer) Deliver(); return true;
            }
            public void Deliver()
            {
                CurrentResult = Next ?? new MultiRoomPreflightResult(MultiRoomPreflightState.Ready,
                    new[] { MultiRoomPreflightComponent.AndroidBluetooth, MultiRoomPreflightComponent.RfcommConnection, MultiRoomPreflightComponent.DetectionServer, MultiRoomPreflightComponent.CaptureState }
                    .Select(c => MultiRoomPreflightResult.Check(c, c.ToString(), MultiRoomPreflightComponentState.Ready, true, "Verified by fake production callback"))
                    .Concat(new[] { MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.SnifferReadiness, "Sniffer hardware", MultiRoomPreflightComponentState.NotExposed, false, "Not exposed") }).ToArray(), "Ready", "test callback");
                IsPreflightRunning = false; callback?.Invoke(CurrentResult);
            }
            public void CancelPreflight() { IsPreflightRunning = false; }
            public void SimulateConnectionLoss(string reason) { ConnectionLost?.Invoke(reason); }
        }
        private sealed class SessionSpy : IMultiRoomSessionService
        {
            public int Calls;
            public void StartSession(MultiRoomPrototypeState state) { Calls++; }
            public void StartCapture(MultiRoomPrototypeState state) { Calls++; }
            public void StopCapture(MultiRoomPrototypeState state) { Calls++; }
            public void StopOrFinalizeSession(MultiRoomPrototypeState state) { Calls++; }
        }
    }
}
