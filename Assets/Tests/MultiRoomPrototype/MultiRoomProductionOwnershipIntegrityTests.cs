using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomProductionOwnershipIntegrityTests
    {
        private Scene scene;
        private MultiRoomStudyCoordinator coordinator;
        private MultiRoomPrototypeController presenter;
        [TearDown] public void Cleanup() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        private void Open(bool initialize = true)
        {
            scene = EditorSceneManager.OpenScene("Assets/Scenes/MultiRoomStudy.unity", OpenSceneMode.Single);
            coordinator = Components<MultiRoomStudyCoordinator>().Single();
            presenter = Components<MultiRoomPrototypeController>().Single();
            if (initialize) { presenter.InitializePresentation(); coordinator.InitializeCommandFlow(); }
        }
        private T[] Components<T>() where T : Component => scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();

        [Test] public void ActualStudyResolvesOneProductionSinkAndNoMockServices()
        {
            int connections = MultiRoomMockConnectionService.TotalPreflightCalls;
            int registrations = MultiRoomActionMethodServiceFactory.TotalRegistrationCalls;
            Open();
            Assert.IsTrue(coordinator.CanAcceptCommands, coordinator.IntegrityCode);
            Assert.AreSame(coordinator, presenter.CommandSink);
            Assert.AreEqual(0, Components<MultiRoomMockFlowController>().Length);
            Assert.AreEqual(1, Components<MonoBehaviour>().OfType<IMultiRoomUiCommandSink>().Count());
            Assert.AreEqual("MultiRoomProductionConnectionService", coordinator.ConnectionServiceType);
            Assert.IsInstanceOf<MultiRoomNfcActionMethodService>(coordinator.ActionMethodService);
            var provider = (IMultiRoomProductionNfcProvider)coordinator.ProductionNfcService;
            Assert.AreEqual("AndroidNfcTagInput", provider.InputTypeName);
            Assert.AreEqual(1, provider.InputCount);
            Assert.IsTrue(provider.InputIsProduction);
            foreach (Button button in Components<Button>())
            {
                Assert.AreEqual(0, button.onClick.GetPersistentEventCount(), button.name);
                Assert.AreEqual(1, presenter.ForwardingListenerCount(button), button.name);
            }
            Assert.AreEqual(connections, MultiRoomMockConnectionService.TotalPreflightCalls);
            Assert.AreEqual(registrations, MultiRoomActionMethodServiceFactory.TotalRegistrationCalls);
        }

        [Test] public void SharedPresenterCannotConstructServicesOrMutateStudyState()
        {
            string source = File.ReadAllText("Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeController.cs");
            foreach (string forbidden in new[] { "MultiRoomActionMethodServiceFactory", "MultiRoomPrototypeAdapterFactory",
                "MultiRoomMockConnectionService", "AndroidJavaObject", "RegisterArea(", ".TagId =", ".Screen =", "new MultiRoomStudyCoordinator" })
                StringAssert.DoesNotContain(forbidden, source);
            string production = File.ReadAllText("Assets/Scripts/MultiRoomPrototype/MultiRoomStudyCoordinator.cs");
            string shared = File.ReadAllText("Assets/Scripts/MultiRoomPrototype/MultiRoomFlowControllerCore.cs");
            foreach (string forbidden in new[] { "new MultiRoomMockConnectionService", "MultiRoomActionMethodServiceFactory.Create", "new MultiRoomMockSessionService" })
            { StringAssert.DoesNotContain(forbidden, production); StringAssert.DoesNotContain(forbidden, shared); }
        }

        [Test] public void BindingSecondCommandSinkFailsVisiblyAndDisablesAllButtons()
        {
            Open();
            Assert.Throws<InvalidOperationException>(() => presenter.ConfigureCommandSink(new SecondSink()));
            Assert.AreEqual("UI_SINK_DUPLICATE", presenter.BlockingCode);
            Assert.IsTrue(Components<Button>().All(b => !b.interactable));
            Assert.AreSame(coordinator, presenter.CommandSink);
        }

        [Test] public void MissingSinkBlocksInsteadOfCreatingAMockCoordinator()
        {
            Open(false);
            UnityEngine.Object.DestroyImmediate(coordinator);
            presenter.GetType().GetMethod("Start", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(presenter, null);
            Assert.AreEqual("UI_SINK_MISSING", presenter.BlockingCode);
            Assert.AreEqual(0, Components<MultiRoomFlowControllerCore>().Length);
            Assert.IsTrue(Components<Button>().All(b => !b.interactable));
        }

        [TestCase("MultiRoomMockFlowController")]
        [TestCase("NfcBridge")]
        public void DuplicateOrMockSceneComponentBlocksProduction(string typeName)
        {
            Open();
            var duplicate = new GameObject("InvalidProductionDependency");
            SceneManager.MoveGameObjectToScene(duplicate, scene);
            Type type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("CamDetect.MultiRoomPrototype." + typeName) ?? a.GetType(typeName)).First(t => t != null);
            duplicate.AddComponent(type);
            coordinator.AuditRuntimeDependencies();
            Assert.IsFalse(coordinator.CanAcceptCommands);
            Assert.IsNotEmpty(coordinator.IntegrityCode);
            Assert.IsTrue(Components<Button>().All(b => !b.interactable));
        }

        [Test] public void ResolvedMockConnectionServiceIsRejectedBeforeParticipantCommands()
        {
            Open();
            typeof(MultiRoomFlowControllerCore).GetField("connectionService", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(coordinator, new MultiRoomMockConnectionService());
            coordinator.AuditRuntimeDependencies();
            Assert.IsFalse(coordinator.CanAcceptCommands);
            Assert.AreEqual("PROD_CONNECTION", coordinator.IntegrityCode);
        }

        [Test] public void ResolvedMockNfcInputIsRejectedBeforeParticipantCommands()
        {
            Open();
            var provider = coordinator.ProductionNfcService;
            provider.GetType().GetField("input", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(provider, new MockInput());
            coordinator.AuditRuntimeDependencies();
            Assert.IsFalse(coordinator.CanAcceptCommands);
            Assert.AreEqual("PROD_NFC_INPUT", coordinator.IntegrityCode);
        }

        [Test] public void PersistentListenerTargetingMockCommandIsRejectedByCentralBinder()
        {
            Open(false);
            var target = new GameObject("ForbiddenMockListenerTarget"); target.SetActive(false);
            SceneManager.MoveGameObjectToScene(target, scene);
            var mock = target.AddComponent<MultiRoomMockFlowController>();
            var button = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connection).Element("runTest").Button;
            UnityEventTools.AddPersistentListener(button.onClick, mock.RunConnectionTest);
            presenter.InitializePresentation();
            Assert.AreEqual("UI_PERSISTENT_COMMAND", presenter.BlockingCode);
            Assert.IsFalse(button.interactable);
        }

        [TestCase("MOCK")]
        [TestCase("Wi-Fi sniffer    Attached")]
        [TestCase("Network capture\nStarts with Detection")]
        public void ActiveProhibitedTextBlocksProductionRegardlessOfWhitespace(string text)
        {
            Open();
            Assert.IsTrue(coordinator.CanAcceptCommands, coordinator.IntegrityCode);
            presenter.Footer.PrimaryLabel.text = text;
            typeof(MultiRoomFlowControllerCore).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(coordinator, null);
            Assert.AreEqual("PROD_PARTICIPANT_TEXT", coordinator.IntegrityCode);
            Assert.IsFalse(coordinator.CanAcceptCommands);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsTrue(Components<Button>().All(b => !b.interactable));
        }

        [TestCase("LOCAL TEST COMPLETE")]
        [TestCase("NFC device validation completed")]
        [TestCase("No server session, capture, upload, or analysis occurred.")]
        [TestCase("Results remain in memory only.")]
        public void CaptureStageRejectsLocalCompletionCopy(string text)
        {
            Open(); Assert.IsTrue(coordinator.IsNfcCaptureValidation);
            presenter.Footer.PrimaryLabel.text = text;
            typeof(MultiRoomFlowControllerCore).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(coordinator, null);
            Assert.AreEqual("PROD_CAPTURE_PARTICIPANT_TEXT", coordinator.IntegrityCode);
            Assert.IsFalse(coordinator.CanAcceptCommands);
        }

        [TestCase(false)] [TestCase(true)]
        public void CheckpointBuildCannotBootOrSwitchToLocalDeviceStage(bool afterBoot)
        {
            Open(afterBoot);
            var identity = coordinator.gameObject.AddComponent<MultiRoomBuildIdentity>();
            identity.ConfigureForBuild(new MultiRoomBuildIdentityData
            {
                build_id = "checkpoint-test", scene = "MultiRoomStudy", mode = "Production",
                stage = "NfcSessionCaptureValidation", checkpoints = true
            });
            typeof(MultiRoomFlowControllerCore).GetField("productionStage", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(coordinator, MultiRoomProductionStage.NfcDeviceValidation);
            if (afterBoot)
            {
                Assert.IsFalse(coordinator.CanAcceptCommands, "The stage mutation must immediately close the command gate.");
                typeof(MultiRoomFlowControllerCore).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(coordinator, null);
            }
            else coordinator.InitializeCommandFlow();
            Assert.AreEqual("PROD_CHECKPOINT_STAGE", coordinator.IntegrityCode);
            Assert.IsFalse(coordinator.CanAcceptCommands);
        }

        [Test] public void CheckpointBuildIdentityAcceptsOnlyCaptureStageWithScheduling()
        {
            Open(false);
            coordinator.gameObject.AddComponent<MultiRoomBuildIdentity>().ConfigureForBuild(new MultiRoomBuildIdentityData
            {
                build_id = "checkpoint-test", scene = "MultiRoomStudy", mode = "Production",
                stage = "NfcSessionCaptureValidation", checkpoints = true
            });
            coordinator.InitializeCommandFlow();
            Assert.IsTrue(coordinator.CanAcceptCommands, coordinator.IntegrityCode);
            Assert.IsTrue(coordinator.IsNfcCaptureValidation); Assert.IsTrue(coordinator.CheckpointSchedulingEnabled);
        }

        private sealed class SecondSink : IMultiRoomUiCommandSink
        {
            public bool CanAcceptCommands => true;
            public void Execute(MultiRoomUiIntent intent) { }
            public void RunConnectionTest() { }
            public void BeginNfcRegistration() { }
        }
        private sealed class MockInput : INfcTagInput
        {
            public bool Available => true;
            public bool Enabled => true;
            public event Action<NfcTagScan> Scanned { add { } remove { } }
            public event Action<long> ReaderEnabled { add { } remove { } }
            public event Action Failed { add { } remove { } }
            public void Begin(long generation) { }
            public void End() { }
            public void Dispose() { }
        }
    }
}
