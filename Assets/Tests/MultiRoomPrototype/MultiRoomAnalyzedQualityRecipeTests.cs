using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomAnalyzedQualityRecipeTests
    {
        private const string QualityPath = "ProjectSettings/QualitySettings.asset";
        private const string PlayerPath = "ProjectSettings/ProjectSettings.asset";
        private byte[] qualityBytes, playerBytes;
        private string qualityMemory, playerMemory;
        private bool qualityDirty, playerDirty;
        private UnityEngine.Object playerObject;
        private static Type RecipeType => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("MultiRoomAnalyzedQualityRecipe")).First(t => t != null);
        private static object Static(string method, params object[] args) => RecipeType.GetMethod(method).Invoke(null, args);
        private static object NewSnapshot() => Activator.CreateInstance(RecipeType.GetNestedType("Snapshot"));
        private static object Call(object snapshot, string method, params object[] args) => snapshot.GetType().GetMethod(method).Invoke(snapshot, args);
        private static UnityEngine.Object QualityObject => (UnityEngine.Object)Static("SettingsObject");
        private static JObject QualityMemory()
        {
            var root = JObject.Parse(EditorJsonUtility.ToJson(QualityObject));
            return (JObject)(root["QualitySettings"] ?? root);
        }
        private static string EvidenceDirectory()
        {
            string directory = Path.GetFullPath("../.offline-readiness-20260911/quality-tests/" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }
        private static void Dirty(UnityEngine.Object value, bool dirty)
        { if (dirty) EditorUtility.SetDirty(value); else EditorUtility.ClearDirty(value); }

        [SetUp] public void RememberOriginalSettingsWithoutSaving()
        {
            qualityBytes = File.ReadAllBytes(QualityPath); playerBytes = File.ReadAllBytes(PlayerPath);
            qualityMemory = EditorJsonUtility.ToJson(QualityObject); qualityDirty = EditorUtility.IsDirty(QualityObject);
            var getter = typeof(Unsupported).GetMethod("GetSerializedAssetInterfaceSingleton", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            playerObject = (UnityEngine.Object)getter.Invoke(null, new object[] { "PlayerSettings" });
            playerMemory = EditorJsonUtility.ToJson(playerObject); playerDirty = EditorUtility.IsDirty(playerObject);
        }
        [TearDown] public void RestoreFixtureStateWithoutGlobalSave()
        {
            MultiRoomAnalyzedQualityTestSceneObserver.Observer = null;
            EditorJsonUtility.FromJsonOverwrite(qualityMemory, QualityObject); Dirty(QualityObject, qualityDirty);
            EditorJsonUtility.FromJsonOverwrite(playerMemory, playerObject); Dirty(playerObject, playerDirty);
            File.WriteAllBytes(QualityPath, qualityBytes); File.WriteAllBytes(PlayerPath, playerBytes);
        }

        [Test] public void RepeatedPreparationPreservesNamedAndroidDefaultsAndEveryQualityConfiguration()
        {
            JObject original = QualityMemory(); JObject defaults = (JObject)Static("ReadPlatformDefaults");
            int android = (int)defaults["Android"];
            string name = (string)original["m_QualitySettings"][android]["name"];
            Assert.AreEqual("Medium", name, "The authored Android recipe must identify the actual quality name.");
            object snapshot = NewSnapshot();
            try
            {
                Call(snapshot, "Prepare");
                Assert.AreEqual(android, QualitySettings.GetQualityLevel()); Assert.AreEqual(name, QualitySettings.names[QualitySettings.GetQualityLevel()]);
                Assert.IsTrue(JToken.DeepEquals(defaults, (JObject)Static("ReadPlatformDefaults")), "Preparation must retain every platform default.");
                JObject prepared = QualityMemory();
                var beforeDefinition = (JObject)original.DeepClone(); var afterDefinition = (JObject)prepared.DeepClone();
                beforeDefinition.Remove("m_CurrentQuality"); afterDefinition.Remove("m_CurrentQuality");
                Assert.IsTrue(JToken.DeepEquals(beforeDefinition, afterDefinition), "All quality entries, render-pipeline references and platform defaults must retain their effective values.");
                byte[] first = File.ReadAllBytes(QualityPath);
                Call(snapshot, "Prepare");
                CollectionAssert.AreEqual(first, File.ReadAllBytes(QualityPath));
                Assert.IsTrue(JToken.DeepEquals(prepared, QualityMemory()));
                Assert.DoesNotThrow(() => Call(snapshot, "Verify", EvidenceDirectory(), "prepared-idempotent", false));
            }
            finally { Call(snapshot, "Restore"); }
            CollectionAssert.AreEqual(qualityBytes, File.ReadAllBytes(QualityPath));
            Assert.AreEqual(qualityMemory, EditorJsonUtility.ToJson(QualityObject));
        }

        [Test] public void UnexpectedQualityFieldFailsWithExactPathAndFieldEvidenceBeforeRestoration()
        {
            string directory = EvidenceDirectory(); object snapshot = NewSnapshot();
            try
            {
                Call(snapshot, "Prepare");
                QualitySettings.vSyncCount = (QualitySettings.vSyncCount + 1) % 3;
                Assert.Throws<TargetInvocationException>(() => Call(snapshot, "Verify", directory, "unexpected-vsync", false));
                string diagnostics = string.Join("\n", Directory.GetFiles(directory, "*.json").Select(File.ReadAllText));
                StringAssert.Contains(QualityPath, diagnostics);
                StringAssert.Contains("vSyncCount", diagnostics);
            }
            finally { Call(snapshot, "Restore"); }
            CollectionAssert.AreEqual(qualityBytes, File.ReadAllBytes(QualityPath));
            Assert.IsTrue(Directory.GetFiles(directory, "*.json").Any(), "Cleanup must retain the rejected effective-input evidence.");
        }

        [Test] public void EmptyPlatformDefaultsAreRejectedInOrdinaryEditorContext()
        {
            object snapshot = NewSnapshot();
            try
            {
                Call(snapshot, "Prepare");
                using (var serialized = new SerializedObject(QualityObject))
                { serialized.FindProperty("m_PerPlatformDefaultQuality").arraySize = 0; serialized.ApplyModifiedPropertiesWithoutUndo(); }
                Assert.AreEqual(0, ((JObject)Static("ReadPlatformDefaults")).Count);
                string directory = EvidenceDirectory();
                Assert.Throws<TargetInvocationException>(() => Call(snapshot, "Verify", directory, "empty-editor-map", false));
                StringAssert.Contains("m_PerPlatformDefaultQuality", string.Join("\n", Directory.GetFiles(directory, "*.json").Select(File.ReadAllText)));
            }
            finally { Call(snapshot, "Restore"); }
        }

        [Test] public void ObservationDoesNotSaveOrClearUnrelatedDirtyPlayerAndQualitySettings()
        {
            PlayerSettings.companyName = "Unsaved observation fixture";
            QualitySettings.vSyncCount = (QualitySettings.vSyncCount + 1) % 3;
            int intendedVsync = QualitySettings.vSyncCount;
            bool playerWasDirty = EditorUtility.IsDirty(playerObject), qualityWasDirty = EditorUtility.IsDirty(QualityObject);
            Static("Observe", EvidenceDirectory(), "read-only-observation");
            CollectionAssert.AreEqual(playerBytes, File.ReadAllBytes(PlayerPath), "An observer must not globally save unrelated PlayerSettings.");
            CollectionAssert.AreEqual(qualityBytes, File.ReadAllBytes(QualityPath), "An observer must not persist the quality object.");
            Assert.AreEqual("Unsaved observation fixture", PlayerSettings.companyName);
            Assert.AreEqual(intendedVsync, QualitySettings.vSyncCount);
            Assert.AreEqual(playerWasDirty, EditorUtility.IsDirty(playerObject));
            Assert.AreEqual(qualityWasDirty, EditorUtility.IsDirty(QualityObject));
        }

        [Test] public void SnapshotRestoresExistingUserQualityMemoryBytesAndDirtyState()
        {
            QualitySettings.SetQualityLevel(Array.IndexOf(QualitySettings.names, "High"), false);
            QualitySettings.vSyncCount = 2;
            string userMemory = EditorJsonUtility.ToJson(QualityObject);
            bool userDirty = EditorUtility.IsDirty(QualityObject);
            byte[] userBytes = File.ReadAllBytes(QualityPath);
            object snapshot = NewSnapshot();
            try
            {
                Call(snapshot, "Prepare");
                QualitySettings.vSyncCount = 0;
            }
            finally { Call(snapshot, "Restore"); }
            Assert.AreEqual(userMemory, EditorJsonUtility.ToJson(QualityObject));
            Assert.AreEqual(userDirty, EditorUtility.IsDirty(QualityObject));
            CollectionAssert.AreEqual(userBytes, File.ReadAllBytes(QualityPath));
        }

        [Test] public void ActualAndroidSceneProcessingUsesExplicitNativeProjectionAndLeavesSourceBytesIntact()
        {
            object snapshot = NewSnapshot(); string directory = EvidenceDirectory();
            int callbacks = 0; Exception callbackFailure = null; byte[] preparedBytes = null;
            try
            {
                Call(snapshot, "Prepare"); preparedBytes = File.ReadAllBytes(QualityPath);
                MultiRoomAnalyzedQualityTestSceneObserver.Observer = (scene, report) =>
                {
                    try
                    {
                        callbacks++;
                        CollectionAssert.AreEqual(preparedBytes, File.ReadAllBytes(QualityPath), "The native projection must not overwrite the prepared project file.");
                        Assert.DoesNotThrow(() => Call(snapshot, "Verify", directory, "native-scene-accepted", true));
                        Assert.Throws<TargetInvocationException>(() => Call(snapshot, "Verify", directory, "native-view-is-not-editor-view", false));
                    }
                    catch (Exception error) { callbackFailure = error; }
                };
                Static("DiagnoseSceneProcessingOnly");
                Assert.IsNull(callbackFailure, callbackFailure?.ToString());
                Assert.AreEqual(1, callbacks, "The real Android scene bundle must execute one scene-processing callback; no APK is compiled.");
                CollectionAssert.AreEqual(preparedBytes, File.ReadAllBytes(QualityPath));
                Assert.DoesNotThrow(() => Call(snapshot, "Verify", directory, "editor-view-after-native-build", false));
            }
            finally { MultiRoomAnalyzedQualityTestSceneObserver.Observer = null; Call(snapshot, "Restore"); }
            CollectionAssert.AreEqual(qualityBytes, File.ReadAllBytes(QualityPath));
        }
    }

    // Test-only observer. It generates no scene/settings and is inactive outside
    // the single explicit scene-processing regression above.
    public sealed class MultiRoomAnalyzedQualityTestSceneObserver : IProcessSceneWithReport
    {
        internal static Action<Scene, BuildReport> Observer;
        public int callbackOrder => int.MinValue + 1;
        public void OnProcessScene(Scene scene, BuildReport report) => Observer?.Invoke(scene, report);
    }
}
