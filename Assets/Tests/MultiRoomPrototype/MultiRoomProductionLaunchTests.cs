using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomProductionLaunchTests
    {
        private sealed class UidReaderPlatform : INfcUidReaderPlatform
        {
            public bool Available => true;
            public bool Enabled => true;
            public bool AcceptStart = true;
            public int Starts;
            public int Stops;
            public string Operation;
            public bool StartUidReader(string operation) { Operation = operation; Starts++; return AcceptStart; }
            public void StopUidReader() { Stops++; }
        }
        private const string Study = "Assets/Scenes/MultiRoomStudy.unity";
        private static Type TypeNamed(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
        private static object Validator(string method, params object[] args) => TypeNamed("MultiRoomNfcValidationBuild").GetMethod(method).Invoke(null, args);
        private Scene scene;
        [TearDown] public void Cleanup() { if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true); }
        private MultiRoomStudyCoordinator Open()
        {
            scene = EditorSceneManager.OpenScene(Study, OpenSceneMode.Additive);
            return scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MultiRoomStudyCoordinator>(true)).Single();
        }
        [Test] public void StudyDefaultsToProductionNfcCheckpointValidation()
        {
            var c = Open(); Assert.AreEqual(MultiRoomRuntimeMode.Production, c.RuntimeMode);
            Assert.AreEqual(MultiRoomProductionStage.NfcSessionCaptureValidation, c.ProductionStage);
            Assert.AreEqual(4, c.CaptureRepetitions);
        }
        [Test] public void DedicatedBuildRejectsPrototypeStartup()
        { Assert.IsNotEmpty((List<string>)Validator("ValidatePath", "Assets/Scenes/MultiRoomPrototype.unity")); }
        [Test] public void ProductionValidatorAcceptsStudy()
        { Assert.IsEmpty((List<string>)Validator("ValidatePath", Study)); }
        [Test] public void ValidatorRejectsMockMode()
        {
            var c = Open(); var serialized = new SerializedObject(c); serialized.FindProperty("runtimeMode").enumValueIndex = 0; serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.IsTrue(((List<string>)Validator("ValidateScene", scene)).Any(e => e.Contains("Runtime Mode")));
        }
        [Test] public void ValidatorRejectsDuplicateBridge()
        {
            var c = Open(); var duplicate = new GameObject("DuplicateBridge"); SceneManager.MoveGameObjectToScene(duplicate, scene); duplicate.AddComponent(TypeNamed("NfcBridge"));
            Assert.IsTrue(((List<string>)Validator("ValidateScene", scene)).Any(e => e.Contains("NfcBridge")));
        }
        [Test] public void MissingNfcServiceFailsClosed()
        {
            var c = Open(); var serialized = new SerializedObject(c); serialized.FindProperty("productionNfcService").objectReferenceValue = null; serialized.ApplyModifiedPropertiesWithoutUndo();
            c.NavigateTo(PrototypeScreen.Connection); c.TryRunConnectionPreflight();
            Assert.IsFalse(c.CanContinueFromConnection); Assert.IsNotEmpty(c.ConfigurationError);
            Assert.IsInstanceOf<MultiRoomUnavailableActionMethodService>(c.ActionMethodService); Assert.AreEqual(1, c.NfcBridgeCount);
        }
        [Test] public void InvalidNfcProviderCannotBecomeAMockActionService()
        {
            var c = Open(); var serialized = new SerializedObject(c); serialized.FindProperty("productionNfcService").objectReferenceValue = c; serialized.ApplyModifiedPropertiesWithoutUndo();
            c.NavigateTo(PrototypeScreen.Connection); c.TryRunConnectionPreflight(); Assert.IsNull(c.Nfc); Assert.IsFalse(c.CanContinueFromConnection);
            Assert.IsInstanceOf<MultiRoomUnavailableActionMethodService>(c.ActionMethodService);
        }
        [TestCase("WAITING FOR MOCK TAG")]
        [TestCase("Tap mock NFC")]
        [TestCase("Simulate tag")]
        [TestCase("Mock connection")]
        [TestCase("UI PROTOTYPE")]
        public void ValidatorRejectsParticipantMockPhrases(string phrase)
        { Assert.IsTrue((bool)Validator("IsForbiddenParticipantText", phrase)); }
        [Test] public void UidInputUsesReaderOperationIdentityAndNoNdefRequirement()
        {
            var root = new GameObject("NfcBridgeReceiver");
            try
            {
                Component bridge = root.AddComponent(TypeNamed("NfcBridge"));
                var platform = new UidReaderPlatform();
                bridge.GetType().GetMethod("ConfigureUidReaderForTests").Invoke(bridge, new object[] { platform });
                var input = (INfcTagInput)Activator.CreateInstance(TypeNamed("AndroidNfcTagInput"), new object[] { bridge });
                int received = 0; int acknowledgements = 0;
                input.ReaderEnabled += generation => { acknowledgements++; Assert.AreEqual(7, generation); };
                input.Scanned += scan => { received++; Assert.AreEqual("04A1B2C3", scan.Uid); };
                input.Begin(7);
                string operation = platform.Operation;
                Action<string> deliver = id => bridge.GetType().GetMethod("OnNativeTagScanned").Invoke(bridge, new object[] { "{\"uidHex\":\"04:A1:B2:C3\",\"readerOperationId\":\"" + id + "\",\"callbackSource\":\"android_reader_mode\",\"hasNdef\":false}" });
                Action<string> acknowledge = id => bridge.GetType().GetMethod("OnNativeUidReaderState").Invoke(bridge, new object[] { "{\"operation\":\"" + id + "\",\"active\":true}" });
                Assert.AreEqual(1, platform.Starts); Assert.AreEqual(0, acknowledgements);
                deliver(operation); Assert.AreEqual(0, received);
                acknowledge("stale"); Assert.AreEqual(0, acknowledgements);
                acknowledge(operation); acknowledge(operation); Assert.AreEqual(1, acknowledgements);
                deliver("stale"); Assert.AreEqual(0, received);
                deliver(operation); Assert.AreEqual(1, received);
                input.End(); deliver(operation); Assert.AreEqual(1, received); input.Dispose();
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
        [Test] public void RejectedNativeReaderStartCannotAcceptQueuedAcknowledgementOrTag()
        {
            var root = new GameObject("NfcBridgeReceiver");
            try
            {
                Component bridge = root.AddComponent(TypeNamed("NfcBridge"));
                var platform = new UidReaderPlatform { AcceptStart = false };
                bridge.GetType().GetMethod("ConfigureUidReaderForTests").Invoke(bridge, new object[] { platform });
                using var input = (INfcTagInput)Activator.CreateInstance(TypeNamed("AndroidNfcTagInput"), new object[] { bridge });
                int failed = 0, enabled = 0, scans = 0;
                input.Failed += () => failed++; input.ReaderEnabled += _ => enabled++; input.Scanned += _ => scans++;
                input.Begin(4); Assert.AreEqual(1, failed);
                bridge.GetType().GetMethod("OnNativeUidReaderState").Invoke(bridge, new object[] { "{\"operation\":\"" + platform.Operation + "\",\"active\":true}" });
                bridge.GetType().GetMethod("OnNativeTagScanned").Invoke(bridge, new object[] { "{\"uidHex\":\"AABB\",\"readerOperationId\":\"" + platform.Operation + "\",\"callbackSource\":\"android_reader_mode\"}" });
                Assert.AreEqual(0, enabled); Assert.AreEqual(0, scans);
                Assert.IsFalse((bool)bridge.GetType().GetProperty("IsReaderActive").GetValue(bridge));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
        [Test] public void PluginKeepsOneRoomReaderAndUsesUidOnlyForegroundMode()
        {
            string java = File.ReadAllText("Assets/Plugins/Android/NfcUnityBridge.java");
            StringAssert.Contains("public boolean startReader()", java);
            StringAssert.Contains("FLAG_READER_SKIP_NDEF_CHECK", java);
            StringAssert.Contains("onActivityPaused", java);
            StringAssert.DoesNotContain("enableForegroundDispatch", java);
            StringAssert.Contains("byte[] id = tag.getId()", java);
            string input = File.ReadAllText("Assets/Scripts/MultiRoomStudy/AndroidNfcTagInput.cs");
            StringAssert.DoesNotContain("textRecords", input); StringAssert.DoesNotContain("hasNdef", input);
        }
        [TestCase("device_locked", "device_locked")]
        [TestCase("untrusted_native_error", "reader_failed")]
        public void NativeStartFailureIsBoundedAndCannotEnterWaiting(string nativeCode, string expectedCode)
        {
            var root = new GameObject("NfcBridgeReceiver");
            try
            {
                Component bridge = root.AddComponent(TypeNamed("NfcBridge"));
                var platform = new UidReaderPlatform();
                bridge.GetType().GetMethod("ConfigureUidReaderForTests").Invoke(bridge, new object[] { platform });
                var input = (INfcTagInput)Activator.CreateInstance(TypeNamed("AndroidNfcTagInput"), new object[] { bridge });
                using var service = new MultiRoomNfcActionMethodService(input, () => 0);
                service.Registry.Synchronize(new[] { "space_01" });
                Assert.IsTrue(service.ArmRegistration("space_01"));
                Assert.IsTrue(service.ReaderStarting); Assert.IsFalse(service.ReaderEnabled);
                string rejectedOperation = platform.Operation;
                Action<string, bool, string> readerState = (operation, active, code) => bridge.GetType().GetMethod("OnNativeUidReaderState").Invoke(bridge, new object[] {
                    "{\"operation\":\"" + operation + "\",\"active\":" + (active ? "true" : "false") + ",\"error\":\"" + code + "\"}" });
                readerState(rejectedOperation, false, nativeCode);
                Assert.AreEqual(expectedCode, service.LastReaderErrorCode);
                Assert.AreEqual(MultiRoomNfcState.Failed, service.State);
                Assert.IsFalse(service.ReaderEnabled); Assert.IsFalse(service.RegistrationArmed);
                Assert.AreEqual(0, service.Registry.Count);
                readerState(rejectedOperation, true, "");
                Assert.AreEqual(MultiRoomNfcState.Failed, service.State);
                Assert.IsTrue(service.ArmRegistration("space_01"));
                Assert.IsEmpty(service.LastReaderErrorCode);
                readerState(rejectedOperation, false, nativeCode);
                Assert.IsTrue(service.ReaderStarting);
                readerState(platform.Operation, true, "");
                Assert.IsTrue(service.ReaderEnabled);
                Assert.AreEqual(MultiRoomNfcState.RegistrationArmed, service.State);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
        [Test] public void BoundedDevelopmentLogsDoNotPrintRawUid()
        {
            string source = File.ReadAllText("Assets/Scripts/MultiRoomPrototype/MultiRoomStudyNfcCoordinator.cs");
            foreach (string line in source.Split('\n').Where(l => l.Contains("Debug.Log")))
            { StringAssert.DoesNotContain(".Uid", line); StringAssert.DoesNotContain("uidHex", line); }
        }
        [Test] public void DedicatedBuildIsExplicitDevelopmentWithoutEditingBuildSettings()
        {
            string source = File.ReadAllText("Assets/Editor/MultiRoomNfcValidationBuild.cs");
            StringAssert.Contains("scenes = new[] { ScenePath }", source);
            StringAssert.Contains("BuildOptions.Development", source);
            StringAssert.DoesNotContain("EditorBuildSettings.scenes =", source);
        }
    }
}
