using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomCheckpointBuildTests
    {
        private Scene scene;
        private static Type Builder => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("MultiRoomNfcValidationBuild")).First(t => t != null);
        private static object Invoke(string method, params object[] args) => Builder.GetMethod(method).Invoke(null, args);
        private MultiRoomStudyCoordinator Open()
        {
            scene = EditorSceneManager.OpenScene("Assets/Scenes/MultiRoomStudy.unity", OpenSceneMode.Additive);
            return scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MultiRoomStudyCoordinator>(true)).Single();
        }
        [TearDown] public void Cleanup()
        { if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true); }

        [Test] public void CheckpointCommandIsExplicitAndProductionSceneHasFourRepetitions()
        {
            Assert.IsNotNull(Builder.GetMethod("BuildCheckpoint"));
            Assert.IsNotNull(Builder.GetMethod("ValidateCheckpoint"));
            var c = Open();
            Assert.AreEqual(MultiRoomRuntimeMode.Production, c.SelectedRuntimeMode);
            Assert.AreEqual(MultiRoomProductionStage.NfcSessionCaptureValidation, c.ProductionStage);
            Assert.IsTrue(c.CheckpointSchedulingEnabled);
            Assert.AreEqual(4, c.CaptureRepetitions);
            Assert.IsFalse(c.CaptureRepetitionOverrideActive);
            Assert.AreEqual("MultiRoomProductionSessionService", c.ProductionSessionService.GetType().Name);
        }

        [Test] public void CheckpointValidatorRejectsLocalStageInsteadOfConvertingIt()
        {
            var c = Open();
            var serialized = new SerializedObject(c);
            serialized.FindProperty("productionStage").enumValueIndex = (int)MultiRoomProductionStage.NfcDeviceValidation;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var errors = (List<string>)Invoke("ValidateScene", scene);
            Assert.IsTrue(errors.Any(e => e.Contains("Unexpected Production Stage")));
            Assert.AreEqual(MultiRoomProductionStage.NfcDeviceValidation, c.ProductionStage);
        }

        [Test] public void ExplicitLocalValidatorPreservesAuthoredCaptureScene()
        {
            const string path = "Assets/Scenes/MultiRoomStudy.unity";
            string original = File.ReadAllText(path);
            Assert.DoesNotThrow(() => Invoke("ValidateDevice"));
            Assert.AreEqual(original, File.ReadAllText(path));
            var c = Open();
            Assert.AreEqual(MultiRoomProductionStage.NfcSessionCaptureValidation, c.ProductionStage);
        }

        [Test] public void CheckpointValidatorRejectsMissingRealSessionService()
        {
            var c = Open();
            var serialized = new SerializedObject(c);
            serialized.FindProperty("productionSessionService").objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.IsTrue(((List<string>)Invoke("ValidateScene", scene)).Any(e => e.Contains("production capture session")));
        }

        [Test] public void CheckpointValidatorRejectsDevelopmentRepetitionOverride()
        {
            var c = Open(); var serialized = new SerializedObject(c);
            serialized.FindProperty("captureValidationRepetitions").intValue = 1;
            serialized.FindProperty("allowCaptureRepetitionOverride").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.IsTrue(((List<string>)Invoke("ValidateScene", scene)).Any(e => e.Contains("four actions per target")));
        }

        [TestCase("LOCAL TEST COMPLETE")]
        [TestCase("NFC device validation completed")]
        [TestCase("No server session, capture, upload, or analysis occurred.")]
        [TestCase("Results remain in memory only.")]
        public void LocalCompletionCopyCannotPassCheckpointValidator(string text)
        { Assert.IsTrue((bool)Invoke("IsForbiddenCaptureText", text)); }

        [Test] public void CaptureCompletionCopyPassesCheckpointValidator()
        { Assert.IsFalse((bool)Invoke("IsForbiddenCaptureText", "CAPTURE SESSION COMPLETE\nMulti-room capture completed\nThe network capture and action signals were stored successfully.\nAnalysis has not been run.")); }
    }
}
