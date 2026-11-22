using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    /// <summary>
    /// Loads authored scenes and presses their real UI buttons. Only RFCOMM hardware
    /// and the native reader platform are injected; every production orchestration
    /// object, AndroidNfcTagInput, bridge and renderer remains the real implementation.
    /// </summary>
    public sealed partial class MultiRoomActualProductionButtonsTests
    {
        private MultiRoomPrototypeController presenter;
        private MultiRoomStudyCoordinator coordinator;
        private MonoBehaviour service;
        private MonoBehaviour bridge;
        private ControlledTransport transport;
        private NativeReaderPlatform native;
        private int mockPreflightCalls, mockRegistrationCalls;
        private bool assertProductionCounters;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            mockPreflightCalls = MultiRoomMockConnectionService.TotalPreflightCalls;
            mockRegistrationCalls = MultiRoomActionMethodServiceFactory.TotalRegistrationCalls;
            assertProductionCounters = true;
            yield return Load("MultiRoomStudy");
            BindBoundaries();
            Assert.AreEqual("MultiRoomStudyCoordinator", presenter.CommandSink.GetType().Name);
            Assert.AreSame(coordinator, presenter.CommandSink);
            Assert.AreEqual("MultiRoomProductionConnectionService", coordinator.ConnectionServiceType);
            Assert.AreEqual(1, Behaviours().Count(b => b is MultiRoomStudyCoordinator));
            Assert.AreEqual(0, Behaviours().Count(b => b.isActiveAndEnabled && b.GetType().Name == "MultiRoomMockFlowController"));
            Assert.AreEqual(1, Behaviours().Count(b => b.GetType().Name == "NfcBridge"));
            Assert.AreEqual(1, Behaviours().Count(b => b.GetType().Name == "MultiRoomNfcServiceProvider"));
            Assert.IsFalse(coordinator.CanContinueFromConnection);
        }

        [TearDown]
        public void NoMockServiceWasCalledFromProduction()
        {
            if (!assertProductionCounters) return;
            Assert.AreEqual(mockPreflightCalls, MultiRoomMockConnectionService.TotalPreflightCalls);
            Assert.AreEqual(mockRegistrationCalls, MultiRoomActionMethodServiceFactory.TotalRegistrationCalls);
        }

        private void BindBoundaries()
        {
            presenter = UnityEngine.Object.FindObjectOfType<MultiRoomPrototypeController>();
            coordinator = UnityEngine.Object.FindObjectOfType<MultiRoomStudyCoordinator>();
            service = Behaviours().Single(b => b.GetType().Name == "MultiRoomProductionConnectionService");
            bridge = Behaviours().Single(b => b.GetType().Name == "NfcBridge");
            transport = new ControlledTransport(); native = new NativeReaderPlatform();
            Invoke(service, "ConfigureTransportForTests", transport);
            Invoke(bridge, "ConfigureUidReaderForTests", native);
        }

        [UnityTest]
        public IEnumerator ActualConnectionButtonCallsRealServiceOnceAndFailureRemainsFailed()
        {
            yield return ReachConnection();
            Click(ConnectionButton());
            Assert.AreEqual(1, Property<int>(service, "ServiceInvocationCount"));
            Assert.AreEqual(1, transport.ConnectCalls);
            Assert.AreEqual(MultiRoomPreflightState.Checking, coordinator.LatestPreflight.State);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            transport.Connect(false);
            yield return AwaitPreflight();
            Assert.AreEqual(MultiRoomPreflightState.Failed, coordinator.LatestPreflight.State);
            yield return null; yield return null;
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            StringAssert.Contains("Failed", VisibleText());
            Assert.AreEqual(0, transport.Requests.Count);
            AssertNoProductionMockText();
        }

        [UnityTest]
        public IEnumerator ActualConnectionSuccessRequiresBothMatchingResponsesAndRetestClearsReadiness()
        {
            yield return ReachConnection();
            yield return PassPreflight();
            CollectionAssert.AreEqual(new[] { "server_info", "sniffer.status" }, transport.Requests);
            Assert.AreEqual(1, Property<int>(service, "ServiceInvocationCount"));
            var evidence = Property<MultiRoomPreflightEvidence>(service, "Evidence");
            Assert.AreEqual(evidence.ServerInfoRequestId, evidence.ServerInfoResponseId);
            Assert.AreEqual(evidence.SnifferStatusRequestId, evidence.SnifferStatusResponseId);
            Assert.AreNotEqual(evidence.ServerInfoRequestId, evidence.SnifferStatusRequestId);
            Assert.IsNotEmpty(evidence.LastVerifiedUtc);
            StringAssert.Contains("Bluetooth RFCOMM", VisibleText());
            StringAssert.Contains("Capture process", VisibleText());
            StringAssert.Contains("Stopped", VisibleText());
            StringAssert.Contains("Not checked by this preflight", VisibleText());
            StringAssert.Contains("Not started", VisibleText());
            AssertNoProductionMockText();
            transport.AutoConnect = false;
            Click(ConnectionButton());
            Assert.AreEqual(MultiRoomPreflightState.Checking, coordinator.LatestPreflight.State);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            Assert.IsEmpty(Property<MultiRoomPreflightEvidence>(service, "Evidence").LastVerifiedUtc);
            transport.Connect(false);
            yield return AwaitPreflight();
            Assert.IsFalse(coordinator.CanContinueFromConnection);
        }

        [UnityTest]
        public IEnumerator MismatchedResponseIdentityCannotPassActualButtonPreflight()
        {
            yield return ReachConnection();
            transport.AutoConnect = true; transport.MismatchId = true;
            Click(ConnectionButton());
            yield return AwaitPreflight();
            Assert.AreEqual(MultiRoomPreflightState.Failed, coordinator.LatestPreflight.State);
            CollectionAssert.AreEqual(new[] { "server_info" }, transport.Requests);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
        }

        [UnityTest]
        public IEnumerator UnexpectedCaptureStateCannotPassActualButtonPreflight()
        {
            yield return ReachConnection();
            transport.AutoConnect = true; transport.CaptureState = "running";
            Click(ConnectionButton());
            yield return AwaitPreflight();
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            StringAssert.Contains("Unexpected state", VisibleText());
        }

        [UnityTest]
        public IEnumerator MismatchedSnifferResponseCannotReuseVerifiedServerInfo()
        {
            yield return ReachConnection();
            transport.AutoConnect = true; transport.MismatchIdForOperation = "sniffer.status";
            Click(ConnectionButton()); yield return AwaitPreflight();
            Assert.AreEqual(MultiRoomPreflightState.Failed, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            var evidence = Property<MultiRoomPreflightEvidence>(service, "Evidence");
            Assert.AreEqual(evidence.ServerInfoRequestId, evidence.ServerInfoResponseId);
            Assert.AreNotEqual(evidence.SnifferStatusRequestId, evidence.SnifferStatusResponseId);
            Assert.IsEmpty(evidence.LastVerifiedUtc);
        }

        [UnityTest]
        public IEnumerator DisconnectInvalidatesSuccessAndCannotBeOverwrittenByAStaleCallback()
        {
            yield return ReachConnection(); yield return PassPreflight();
            Action<bool, string> staleConnect = transport.ConnectionCallback;
            transport.Disconnect(); yield return null;
            Assert.AreEqual(MultiRoomPreflightState.ConnectionLost, coordinator.LatestPreflight.State);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            staleConnect(true, "late transport callback"); yield return null;
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            AssertNoProductionMockText();
        }

        [UnityTest]
        public IEnumerator NonReturningHardwareTimesOutAndOldCallbackCannotRestoreSuccess()
        {
            yield return ReachConnection();
            SetField(coordinator, "preflightTimeoutSeconds", 1f);
            Click(ConnectionButton());
            Action<bool, string> oldCallback = transport.ConnectionCallback;
            yield return AwaitPreflight(2.5f);
            Assert.AreEqual(MultiRoomPreflightState.TimedOut, coordinator.LatestPreflight.State);
            oldCallback(true, "late transport callback");
            yield return null;
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
            Assert.AreEqual(0, transport.Requests.Count);
        }

        [UnityTest]
        public IEnumerator ForcedProductionFailureUsesActualButtonAndSendsNoRequest()
        {
            yield return ReachConnection();
            Assert.IsFalse(Property<bool>(service, "ForcePreflightFailureForDevelopment"));
            service.GetType().GetProperty("ForcePreflightFailureForDevelopment").SetValue(service, true);
            Click(ConnectionButton());
            yield return null;
            Assert.AreEqual(1, Property<int>(service, "ServiceInvocationCount"));
            Assert.AreEqual(0, transport.ConnectCalls);
            Assert.AreEqual(0, transport.Requests.Count);
            Assert.AreEqual(MultiRoomPreflightState.Failed, coordinator.LatestPreflight.State);
            Assert.IsFalse(presenter.Footer.PrimaryButton.interactable);
        }

        [UnityTest]
        public IEnumerator ActualRegistrationButtonUsesAndroidInputOnceAndWaitsForNativeAcknowledgement()
        {
            yield return ReachRegistration();
            string stableId = coordinator.State.CurrentArea.Id;
            Assert.IsFalse(coordinator.State.CurrentArea.IsRegistered);
            // The reader started by itself when the screen opened, exactly once.
            Assert.AreEqual(1, native.Starts);
            var provider = (IMultiRoomProductionNfcProvider)Behaviours().Single(b => b is IMultiRoomProductionNfcProvider);
            Assert.AreEqual(1, provider.InputCount);
            Assert.AreEqual("AndroidNfcTagInput", provider.InputTypeName);
            Assert.IsTrue(provider.InputIsProduction);
            Assert.IsFalse(coordinator.State.CurrentArea.IsRegistered);
            Assert.AreEqual(MultiRoomNfcState.ReaderStarting, coordinator.Nfc.State);
            StringAssert.DoesNotContain("Waiting for tag", VisibleText());
            AcknowledgeNative();
            yield return null;
            StringAssert.Contains("Waiting for tag", VisibleText());
            ScanUid();
            yield return null;
            Assert.IsTrue(coordinator.State.CurrentArea.IsRegistered);
            Assert.AreEqual(stableId, coordinator.State.CurrentArea.Id);
            Assert.IsTrue(coordinator.CanSaveNfc);
            Assert.IsTrue(native.Stops > 0);
            Assert.IsFalse(Property<bool>(bridge, "IsReaderActive"));
            Assert.AreEqual("android_reader_mode", Property<string>(
                Behaviours().Single(b => b.GetType().Name == "MultiRoomNfcServiceProvider"), "LastCallbackSource"));
            StringAssert.DoesNotContain("mock_tag_", coordinator.State.CurrentArea.TagId ?? "");
            StringAssert.DoesNotContain("04A1B2C3D4E580", VisibleText());
            AssertNoProductionMockText();
        }

        [UnityTest]
        public IEnumerator ActualBackButtonDisablesReaderAndRejectsQueuedNativeCallback()
        {
            yield return ReachRegistration();
            AcknowledgeNative(); // reader already started by itself
            string oldOperation = native.Operation;
            int stopsBefore = native.Stops;
            Click(presenter.Header.BackButton);
            yield return null;
            Assert.IsTrue(native.Stops > stopsBefore);
            Assert.IsFalse(Property<bool>(bridge, "IsReaderActive"));
            ScanUid(oldOperation);
            Assert.AreEqual(0, coordinator.Nfc.Registry.Count);
        }

        [UnityTest]
        public IEnumerator AppPauseDisablesRealReaderAndInvalidatesPreflight()
        {
            yield return ReachRegistration();
            AcknowledgeNative(); // reader already started by itself
            int stopsBefore = native.Stops;
            coordinator.SendMessage("OnApplicationPause", true);
            yield return null;
            Assert.IsTrue(native.Stops > stopsBefore);
            Assert.IsFalse(Property<bool>(bridge, "IsReaderActive"));
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.AreEqual(0, coordinator.Nfc.Registry.Count);
        }

        [UnityTest]
        public IEnumerator ReloadKeepsExactlyOneEffectiveConnectionListenerAndClearsOldSuccess()
        {
            yield return ReachConnection(); yield return PassPreflight();
            yield return Load("MultiRoomStudy"); BindBoundaries();
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            yield return ReachConnection();
            Click(ConnectionButton());
            Assert.AreEqual(1, Property<int>(service, "ServiceInvocationCount"));
            Assert.AreEqual(1, transport.ConnectCalls);
            Assert.AreEqual(0, ConnectionButton().onClick.GetPersistentEventCount());
            Assert.AreEqual("MultiRoomStudyCoordinator", presenter.CommandSink.GetType().Name);
        }

        [UnityTest]
        public IEnumerator ActualPrototypeSceneHasOnlyMockSinkAndRetainsMockRegistrationFlow()
        {
            assertProductionCounters = false;
            yield return Load("MultiRoomPrototype");
            presenter = UnityEngine.Object.FindObjectOfType<MultiRoomPrototypeController>();
            Assert.AreEqual("MultiRoomMockFlowController", presenter.CommandSink.GetType().Name);
            Assert.AreEqual(0, Behaviours().Count(b => b is MultiRoomStudyCoordinator));
            Assert.AreEqual(0, Behaviours().Count(b => b.GetType().Name == "NfcBridge" || b.GetType().Name == "MultiRoomNfcServiceProvider"));
            Click(presenter.Footer.PrimaryButton); yield return null;
            Click(presenter.Screens.Single(s => s.Screen == PrototypeScreen.Method).Element("nfc").Button);
            Click(presenter.Footer.PrimaryButton); yield return null;
            Click(ConnectionButton()); yield return null;
            Assert.IsTrue(presenter.Footer.PrimaryButton.interactable);
            Click(presenter.Footer.PrimaryButton); yield return null; // map guide
            Click(presenter.Footer.PrimaryButton); yield return null; // how many spaces
            FillSpaceNames();
            Click(presenter.Footer.PrimaryButton); yield return null; // connections
            // Done needs every space connected to at least one other.
            for (int index = 1; index < presenter.State.Areas.Count; index++)
                presenter.State.SetLinked(presenter.State.Areas[index - 1].Id, presenter.State.Areas[index].Id, true);
            presenter.Coordinator.RefreshPresentation(); yield return null;
            Click(presenter.Footer.PrimaryButton); yield return null; // Done -> registration
            StringAssert.Contains("Tap the back of your phone", VisibleText());
            Click(presenter.Footer.PrimaryButton); yield return null; // Register tag
            Assert.IsTrue(presenter.State.CurrentArea.IsRegistered);
        }

        private IEnumerator ReachConnection()
        {
            Assert.AreEqual(PrototypeScreen.Welcome, presenter.State.Screen);
            Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.AreEqual(PrototypeScreen.Method, presenter.State.Screen);
            Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.AreEqual(PrototypeScreen.Connection, presenter.State.Screen);
        }
        private IEnumerator ReachRegistration()
        {
            yield return ReachConnection(); yield return PassPreflight();
            Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.AreEqual(PrototypeScreen.MapGuide, presenter.State.Screen);
            Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.AreEqual(PrototypeScreen.SpaceCount, presenter.State.Screen);
            FillSpaceNames();
            Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.AreEqual(PrototypeScreen.Connections, presenter.State.Screen);
            // Done needs every space connected to at least one other.
            for (int index = 1; index < presenter.State.Areas.Count; index++)
                presenter.State.SetLinked(presenter.State.Areas[index - 1].Id, presenter.State.Areas[index].Id, true);
            presenter.Coordinator.RefreshPresentation(); yield return null;
            Click(presenter.Footer.PrimaryButton); yield return null; // Done
            Assert.AreEqual(PrototypeScreen.Registration, presenter.State.Screen);
            // Redesign: the reader starts by itself on the registration screen (no "Register tag" press).
            Assert.AreEqual("Starting NFC reader", presenter.Footer.PrimaryLabel.text);
            Assert.AreEqual(1, native.Starts);
            Assert.IsFalse(presenter.Footer.SecondaryButton.gameObject.activeSelf);
        }
        private void FillSpaceNames()
        {
            var count = presenter.Screens.Single(s => s.Screen == PrototypeScreen.SpaceCount);
            for (int index = 1; index <= presenter.State.Areas.Count; index++)
                count.Element($"spaceName{index}").Input.text = "Space " + index;
        }
        private IEnumerator PassPreflight()
        {
            transport.AutoConnect = true;
            Click(ConnectionButton());
            Assert.AreEqual(MultiRoomPreflightState.Checking, coordinator.LatestPreflight.State);
            yield return AwaitPreflight();
            Assert.IsTrue(coordinator.CanContinueFromConnection, coordinator.LatestPreflight.DiagnosticMessage);
        }
        private IEnumerator AwaitPreflight(float timeout = 2f)
        {
            double end = Time.realtimeSinceStartupAsDouble + timeout;
            while (coordinator.IsPreflightRunning && Time.realtimeSinceStartupAsDouble < end) yield return null;
            Assert.IsFalse(coordinator.IsPreflightRunning, "Real production preflight did not complete in the test deadline.");
        }
        private void AcknowledgeNative() => Invoke(bridge, "OnNativeUidReaderState",
            "{\"operation\":\"" + native.Operation + "\",\"active\":true}");
        private void ScanUid(string operation = null) => Invoke(bridge, "OnNativeTagScanned",
            "{\"uidHex\":\"04A1B2C3D4E580\",\"readerOperationId\":\"" + (operation ?? native.Operation) +
            "\",\"callbackSource\":\"android_reader_mode\",\"hasNdef\":false}");
        private Button ConnectionButton() => presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connection).Element("runTest").Button;
        private static void Click(Button button)
        {
            Assert.IsTrue(button.gameObject.activeInHierarchy, button.name + " must be visible.");
            Assert.IsTrue(button.interactable, button.name + " must accept participant input.");
            Assert.AreEqual(0, button.onClick.GetPersistentEventCount(), "Participant buttons use only the central runtime binder.");
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current)
                { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
        }
        private string VisibleText() => string.Join("\n", presenter.GetComponentsInChildren<TMP_Text>().Select(t => t.text));
        private void AssertNoProductionMockText()
        {
            string visible = VisibleText().ToLowerInvariant();
            foreach (string banned in new[] { "waiting for mock tag", "tap mock", "simulate", "mock connection", "mock_tag_", "wi-fi sniffer", "starts with detection", "capturing  |  mock" })
                StringAssert.DoesNotContain(banned, visible);
        }
        private static IEnumerable<MonoBehaviour> Behaviours() => SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)).Where(b => b != null);
        private static T Property<T>(object target, string name) => (T)target.GetType().GetProperty(name).GetValue(target);
        private static void Invoke(object target, string method, params object[] args) => target.GetType().GetMethod(method).Invoke(target, args);
        private static void SetField(object target, string name, object value)
        {
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (field != null) { field.SetValue(target, value); return; }
            }
            Assert.Fail("Missing field " + name);
        }
        private static IEnumerator Load(string scene)
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/Scenes/" + scene + ".unity", new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync(scene);
#endif
            yield return null; yield return null;
        }

        private sealed class NativeReaderPlatform : INfcUidReaderPlatform
        {
            public bool Available => true;
            public bool Enabled => true;
            public int Starts, Stops;
            public string Operation;
            public bool StartUidReader(string operation) { Starts++; Operation = operation; return true; }
            public void StopUidReader() { Stops++; }
        }
        private sealed class ControlledTransport : IMultiRoomPreflightTransport
        {
            public bool Configured => true;
            public bool HasBluetoothSupport => true;
            public bool HasRequiredPermissions => true;
            public string ServiceUuid => "8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21";
            public event Action<string> Disconnected;
            public bool AutoConnect, MismatchId, AdvertiseCapture = true, AdvertiseCheckpoints = true;
            public string MismatchIdForOperation;
            public string CaptureState = "stopped";
            public int ConnectCalls;
            public Action<bool, string> ConnectionCallback;
            public readonly List<string> Requests = new List<string>();
            public IEnumerator EnsureConnected(Action<bool, string> completed)
            {
                ConnectCalls++; ConnectionCallback = completed;
                yield return null;
                if (AutoConnect) completed(true, "controlled RFCOMM boundary");
            }
            public void Connect(bool success) => ConnectionCallback(success, "controlled RFCOMM boundary");
            public IEnumerator ServerInfo(Action<string> requestCreated, Action<MultiRoomPreflightReply> completed) =>
                Reply("server_info", AdvertiseCapture ? CaptureInfo() : "{\"service\":\"CamDetectRfcommDebug\",\"uuid\":\"" + ServiceUuid +
                    "\",\"protocol\":\"uint32_be_json_len + uint32_be_binary_len + json + binary\"}", requestCreated, completed);
            private string CaptureInfo()
            {
                var info = new CaptureFakeTransport().Info();
                if (!AdvertiseCheckpoints)
                    foreach (var operation in info.Descendants().OfType<Newtonsoft.Json.Linq.JValue>()
                        .Where(value => (string)value == "multiroom.session.checkpoint").ToArray()) operation.Remove();
                return info.ToString();
            }
            public IEnumerator SnifferStatus(Action<string> requestCreated, Action<MultiRoomPreflightReply> completed) =>
                Reply("sniffer.status", "{\"status\":\"" + CaptureState + "\"}", requestCreated, completed);
            private IEnumerator Reply(string operation, string body, Action<string> requestCreated, Action<MultiRoomPreflightReply> completed)
            {
                Requests.Add(operation); string id = Guid.NewGuid().ToString("N"); requestCreated(id);
                yield return null;
                completed(new MultiRoomPreflightReply(true, body,
                    MismatchId || MismatchIdForOperation == operation ? "unrelated" : id, operation));
            }
            public void Disconnect() => Disconnected?.Invoke("controlled disconnect");
        }
    }
}
