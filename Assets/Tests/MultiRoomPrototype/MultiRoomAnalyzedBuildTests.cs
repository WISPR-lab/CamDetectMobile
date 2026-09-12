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
    public sealed class MultiRoomAnalyzedBuildTests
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
        private static void SetStage(MultiRoomStudyCoordinator coordinator, MultiRoomProductionStage stage)
        {
            var serialized = new SerializedObject(coordinator);
            serialized.FindProperty("productionStage").enumValueIndex = (int)stage;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        [TearDown] public void Cleanup()
        { if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true); }

        [Test] public void AnalyzedBuildHasSeparateCommandsAndArtifactPaths()
        {
            Assert.IsNotNull(Builder.GetMethod("BuildAnalyzedStudy"));
            Assert.IsNotNull(Builder.GetMethod("ValidateAnalyzedStudy"));
            Assert.AreNotEqual(Builder.GetField("CheckpointOutputPath").GetRawConstantValue(), Builder.GetField("AnalyzedStudyOutputPath").GetRawConstantValue());
            Assert.AreNotEqual(Builder.GetField("CheckpointSidecarPath").GetRawConstantValue(), Builder.GetField("AnalyzedStudySidecarPath").GetRawConstantValue());
        }

        [Test] public void RestoredBuildOverridesArePersistedWithoutHidingOtherSettingChanges()
        {
            const string path = "ProjectSettings/ProjectSettings.asset";
            AssetDatabase.SaveAssets();
            byte[] before = File.ReadAllBytes(path);
            string product = PlayerSettings.productName, version = PlayerSettings.bundleVersion;
            string company = PlayerSettings.companyName;
            int code = PlayerSettings.Android.bundleVersionCode;
            bool bundle = EditorUserBuildSettings.buildAppBundle;
            var preloaded = PlayerSettings.GetPreloadedAssets();
            void Restore() => Invoke("RestoreAnalyzedBuildSettings", product, version, code, bundle, preloaded);
            try
            {
                PlayerSettings.productName = "Temporary analyzed build";
                PlayerSettings.bundleVersion = "temporary-build";
                PlayerSettings.Android.bundleVersionCode = code + 1;
                PlayerSettings.SetPreloadedAssets(Array.Empty<UnityEngine.Object>());
                AssetDatabase.SaveAssets();
                Assert.IsFalse(before.SequenceEqual(File.ReadAllBytes(path)));
                Restore();
                CollectionAssert.AreEqual(before, File.ReadAllBytes(path), "Restored in-memory fields must reach disk before provenance validation.");
                PlayerSettings.companyName = "Concurrent source edit";
                Restore();
                Assert.AreEqual("Concurrent source edit", PlayerSettings.companyName);
                Assert.IsFalse(before.SequenceEqual(File.ReadAllBytes(path)), "Unrelated source edits must remain detectable.");
            }
            finally
            {
                PlayerSettings.companyName = company;
                Restore();
            }
        }

        [Test] public void AnalyzedValidatorLeavesAuthoredCheckpointSceneAndDefaultProfileUntouched()
        {
            const string path = "Assets/Scenes/MultiRoomStudy.unity";
            string original = File.ReadAllText(path);
            Assert.DoesNotThrow(() => Invoke("ValidateAnalyzedStudy"));
            Assert.AreEqual(original, File.ReadAllText(path));
            var c = Open();
            Assert.AreEqual(MultiRoomProductionStage.NfcSessionCaptureValidation, c.ProductionStage);
            Assert.IsFalse(c.AnalyzedStudyEnabled);
            Assert.IsFalse(((List<string>)Invoke("ValidateScene", scene)).Any(e => e.Contains("Unexpected Production Stage")));
        }

        [TestCase(MultiRoomProductionStage.NfcDeviceValidation)]
        [TestCase(MultiRoomProductionStage.NfcSessionCaptureValidation)]
        public void AnalyzedSceneValidatorRejectsOtherProfiles(MultiRoomProductionStage stage)
        {
            var coordinator = Open(); SetStage(coordinator, stage);
            var errors = (List<string>)Invoke("ValidateAnalyzedScene", scene);
            Assert.IsTrue(errors.Any(e => e.Contains("Unexpected Production Stage")));
            Assert.AreEqual(stage, coordinator.ProductionStage);
        }

        [Test] public void AnalyzedValidatorRejectsUnattestedObservationDelay()
        {
            var c = Open(); SetStage(c, MultiRoomProductionStage.NfcAnalyzedStudy);
            var serialized = new SerializedObject(c);
            serialized.FindProperty("postActionAlgoDelay").floatValue = 20;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var errors = (List<string>)Invoke("ValidateAnalyzedScene", scene);
            Assert.IsTrue(errors.Any(e => e.Contains("observation delays")));
        }

        [Test] public void AnalyzedValidatorRequiresConcreteProductionSessionService()
        {
            var c = Open(); SetStage(c, MultiRoomProductionStage.NfcAnalyzedStudy);
            var serialized = new SerializedObject(c);
            serialized.FindProperty("productionSessionService").objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.IsTrue(((List<string>)Invoke("ValidateAnalyzedScene", scene)).Any(e => e.Contains("production capture session")));
        }
    }
}
