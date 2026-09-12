using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor;

namespace CamDetect.MultiRoomPrototype.Tests
{
    // Unity EditMode executes these asset-owning tests serially.
    public sealed class MultiRoomAnalyzedBuildLifecycleTests
    {
        private const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Fallback.asset";
        private const string SettingsPath = "ProjectSettings/ProjectSettings.asset";
        private const string IdentityPath = "Assets/MultiRoomStudy.BuildIdentity.json";
        private const string OutputRoot = "Builds/NfcAnalyzedStudy";
        private static Type Builder => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("MultiRoomNfcValidationBuild")).First(t => t != null);
        private static Type Provenance => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("MultiRoomSourceProvenance")).First(t => t != null);
        private static object Invoke(string name, params object[] args) => Builder.GetMethod(name).Invoke(null, args);
        private static string Hash(byte[] bytes) => (string)Provenance.GetMethod("Hash").Invoke(null, new object[] { bytes });
        private static string[] OutputDirectories() => Directory.Exists(OutputRoot) ? Directory.GetDirectories(OutputRoot) : Array.Empty<string>();
        private static string NewOutput(string[] before) => OutputDirectories().Except(before, StringComparer.Ordinal).Single();
        private static JObject Json(string directory, string file) => JObject.Parse(File.ReadAllText(Path.Combine(directory, file)));
        private static void RestoreFont(byte[] original)
        {
            File.WriteAllBytes(FontPath, original);
            AssetDatabase.ImportAsset(FontPath, ImportAssetOptions.ForceUpdate);
        }

        [Test]
        public void ExactValidationPreviewMutationIsClearedBeforeFreezeAndSecondClearIsIdentical()
        {
            AssetDatabase.SaveAssets();
            byte[] original = File.ReadAllBytes(FontPath);
            try
            {
                Invoke("PrepareAnalyzedFont");
                byte[] expectedEmpty = File.ReadAllBytes(FontPath);
                Invoke("ValidateAnalyzedStudy"); AssetDatabase.SaveAssets();
                byte[] preview = File.ReadAllBytes(FontPath);
                var populated = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
                Assert.Greater(populated.glyphTable.Count, 0, "The real participant preview must reproduce the dynamic fallback glyph.");
                Assert.Greater(populated.characterTable.Count, 0);
                Assert.AreEqual(512, populated.atlasTexture.width);
                Assert.AreEqual(512, populated.atlasTexture.height);
                Assert.AreNotEqual(Hash(expectedEmpty), Hash(preview));
                Assert.DoesNotThrow(() => Invoke("RequireSameFontDefinition", Encoding.UTF8.GetString(expectedEmpty), Encoding.UTF8.GetString(preview)));

                Invoke("PrepareAnalyzedFont");
                var cleared = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
                Assert.AreEqual(0, cleared.glyphTable.Count);
                Assert.AreEqual(0, cleared.characterTable.Count);
                Assert.AreEqual(0, cleared.atlasTexture.width);
                Assert.AreEqual(0, cleared.atlasTexture.height);
                CollectionAssert.AreEqual(expectedEmpty, File.ReadAllBytes(FontPath), "Exact TMP clear must return the observed preview cache to its deterministic empty bytes.");
                Assert.DoesNotThrow(() => Invoke("RequireSameFontDefinition", Encoding.UTF8.GetString(preview), File.ReadAllText(FontPath)));
                Invoke("PrepareAnalyzedFont");
                CollectionAssert.AreEqual(expectedEmpty, File.ReadAllBytes(FontPath), "The later build callback must have nothing left to change.");
            }
            finally { RestoreFont(original); }
            CollectionAssert.AreEqual(original, File.ReadAllBytes(FontPath));
        }

        [TestCase("m_FamilyName")]
        [TestCase("m_SourceFontFileGUID")]
        [TestCase("m_ClearDynamicDataOnBuild")]
        [TestCase("m_FilterMode")]
        public void TmpPreparationCannotHideAuthoredFontOrAtlasSettingsChanges(string field)
        {
            string authored = File.ReadAllText(FontPath);
            var pattern = new Regex("(?m)^( +" + Regex.Escape(field) + ": )[^\\r\\n]*");
            Assert.IsTrue(pattern.IsMatch(authored), "The current fixture must contain the targeted authored field.");
            string changed = pattern.Replace(authored, match => match.Groups[1].Value + "unexpected-config-edit");
            var error = Assert.Throws<TargetInvocationException>(() => Invoke("RequireSameFontDefinition", authored, changed));
            StringAssert.Contains("beyond its declared dynamic cache fields", error.InnerException.Message);
        }

        [TestCase("preparation")]
        [TestCase("build")]
        public void InjectedLifecycleFailurePreservesPreExistingSettingsFontAndFailureEvidence(string stage)
        {
            AssetDatabase.SaveAssets();
            string originalProduct = PlayerSettings.productName, originalVersion = PlayerSettings.bundleVersion;
            int originalCode = PlayerSettings.Android.bundleVersionCode;
            bool originalBundle = EditorUserBuildSettings.buildAppBundle;
            var originalPreloads = PlayerSettings.GetPreloadedAssets();
            byte[] originalFont = File.ReadAllBytes(FontPath);
            Assert.IsFalse(File.Exists(IdentityPath) || File.Exists(IdentityPath + ".meta"), "Existing identity must be inspected rather than deleted by a test.");
            string[] before = OutputDirectories();
            try
            {
                PlayerSettings.productName = "Existing user lifecycle product";
                PlayerSettings.bundleVersion = "user-lifecycle-version";
                PlayerSettings.Android.bundleVersionCode = originalCode + 13;
                EditorUserBuildSettings.buildAppBundle = true;
                var expectedPreloads = originalPreloads.Reverse().ToArray();
                PlayerSettings.SetPreloadedAssets(expectedPreloads);
                Invoke("PrepareAnalyzedFont");
                Invoke("ValidateAnalyzedStudy");
                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
                Assert.Greater(font.glyphTable.Count, 0, "Create a nonempty user font cache before the build owns any preparation.");
                EditorUtility.SetDirty(font); EditorUtility.SetDirty(font.atlasTexture); AssetDatabase.SaveAssets();
                byte[] expectedFont = File.ReadAllBytes(FontPath), expectedSettings = File.ReadAllBytes(SettingsPath);

                var error = Assert.Throws<TargetInvocationException>(() => Invoke("ExerciseAnalyzedFailureForTests", stage));
                StringAssert.Contains("Injected " + stage + " failure", error.InnerException.Message);
                string directory = NewOutput(before);
                Assert.IsTrue(File.Exists(Path.Combine(directory, "REJECTED.json")));
                Assert.AreEqual("REJECTED", (string)Json(directory, "REJECTED.json")["verification_result"]);
                Assert.IsTrue(File.Exists(Path.Combine(directory, "F-failure-before-restoration.actual.sources.json")));
                Assert.IsTrue(File.Exists(Path.Combine(directory, "F-failure-before-restoration.diff.json")));
                JObject failure = Json(directory, "F-failure-before-restoration.actual.sources.json");
                JToken actualSettings = failure["mobile"]["inputs"].Single(i => (string)i["path"] == SettingsPath);
                Assert.AreEqual("CamDetect NFC Analyzed Study", (string)actualSettings["safe_fields"].Single(f => (string)f["name"] == "productName")["value"], "Failure evidence must be captured before ordinary product restoration.");
                Assert.IsTrue((bool)Json(directory, "G-restored.diff.json")["matches"]);
                CollectionAssert.AreEqual(expectedSettings, File.ReadAllBytes(SettingsPath));
                CollectionAssert.AreEqual(expectedFont, File.ReadAllBytes(FontPath));
                CollectionAssert.AreEqual(expectedPreloads, PlayerSettings.GetPreloadedAssets());
                Assert.AreEqual("Existing user lifecycle product", PlayerSettings.productName);
                Assert.AreEqual("user-lifecycle-version", PlayerSettings.bundleVersion);
                Assert.AreEqual(originalCode + 13, PlayerSettings.Android.bundleVersionCode);
                Assert.IsTrue(EditorUserBuildSettings.buildAppBundle);
                Assert.IsFalse(File.Exists(IdentityPath) || File.Exists(IdentityPath + ".meta"));
                Assert.IsFalse(Directory.GetFiles(directory, "*.apk").Any(), "Fault injection must never invoke APK compilation.");
                Assert.IsFalse(Directory.GetFiles(directory, "*.build.json").Any(), "A rejected lifecycle must not publish an accepted receipt.");
            }
            finally
            {
                Invoke("RestoreAnalyzedBuildSettings", originalProduct, originalVersion, originalCode, originalBundle, originalPreloads);
                RestoreFont(originalFont);
            }
        }

        [Test]
        public void CallbackViolationRemainsRejectedAfterUnityStyleCatchAndStateRestoration()
        {
            string[] before = OutputDirectories();
            byte[] settings = File.ReadAllBytes(SettingsPath), font = File.ReadAllBytes(FontPath);
            const string qualityPath = "ProjectSettings/QualitySettings.asset";
            byte[] quality = File.ReadAllBytes(qualityPath);
            var error = Assert.Throws<TargetInvocationException>(() => Invoke("ExerciseAnalyzedFailureForTests", "callback-restored"));
            StringAssert.Contains("callback violation", error.InnerException.Message);
            string directory = NewOutput(before);
            Assert.AreEqual("REJECTED", (string)Json(directory, "REJECTED.json")["verification_result"]);
            Assert.IsTrue((bool)Json(directory, "G-restored.diff.json")["matches"]);
            Assert.IsTrue(Directory.GetFiles(directory, "*.quality-diff.json")
                .Select(path => JObject.Parse(File.ReadAllText(path)))
                .Any(diff => (diff["changed_fields"] as JArray)?.Any(field => ((string)field).EndsWith(".vSyncCount", StringComparison.Ordinal)) == true),
                "Retain the original callback's exact quality-field violation even after its transient value is restored.");
            CollectionAssert.AreEqual(settings, File.ReadAllBytes(SettingsPath));
            CollectionAssert.AreEqual(font, File.ReadAllBytes(FontPath));
            CollectionAssert.AreEqual(quality, File.ReadAllBytes(qualityPath));
            Assert.IsFalse(Directory.GetFiles(directory, "*.apk").Any(), "The callback exception regression must not compile an APK.");
            Assert.IsFalse(Directory.GetFiles(directory, "*.build.json").Any(), "A swallowed callback failure must never publish an accepted receipt.");
        }

        [Test]
        public void ExistingGeneratedIdentityIsRejectedAndNeverDeleted()
        {
            Assert.IsFalse(File.Exists(IdentityPath) || File.Exists(IdentityPath + ".meta"), "Do not overwrite existing identity evidence.");
            byte[] sentinel = Encoding.UTF8.GetBytes("{\"owner\":\"pre-existing-test-fixture\"}\n");
            File.WriteAllBytes(IdentityPath, sentinel); AssetDatabase.ImportAsset(IdentityPath, ImportAssetOptions.ForceUpdate);
            byte[] sentinelMeta = File.ReadAllBytes(IdentityPath + ".meta");
            string[] before = OutputDirectories();
            try
            {
                var error = Assert.Throws<TargetInvocationException>(() => Invoke("PrepareAnalyzedStudyOnly"));
                StringAssert.Contains("not owned by this build", error.InnerException.Message);
                CollectionAssert.AreEqual(sentinel, File.ReadAllBytes(IdentityPath));
                CollectionAssert.AreEqual(sentinelMeta, File.ReadAllBytes(IdentityPath + ".meta"));
                Assert.AreEqual("REJECTED", (string)Json(NewOutput(before), "REJECTED.json")["verification_result"]);
            }
            finally
            {
                // Only this test-created asset is removed; a failed build must leave it intact.
                CollectionAssert.AreEqual(sentinel, File.ReadAllBytes(IdentityPath));
                AssetDatabase.DeleteAsset(IdentityPath);
            }
        }

        [Test]
        public void PreparationFreezesOneSourceIdentityAndRecordsGeneratedBytesSeparately()
        {
            string[] before = OutputDirectories();
            Invoke("PrepareAnalyzedStudyOnly");
            string directory = NewOutput(before);
            JObject source = Json(directory, "source.sources.json"), prepared = Json(directory, "prepared.json"), identity = Json(directory, "identity.json");
            string fingerprint = (string)source["mobile"]["fingerprint"];
            Assert.AreEqual(fingerprint, (string)identity["source_fingerprint"]);
            Assert.AreEqual(fingerprint, (string)prepared["source_fingerprint"]);
            Assert.AreEqual(Hash(File.ReadAllBytes(Path.Combine(directory, "source.sources.json"))), (string)identity["source_manifest_sha256"]);
            Assert.IsFalse(source["mobile"]["inputs"].Any(i => ((string)i["path"]).StartsWith(IdentityPath, StringComparison.Ordinal)));
            Assert.IsFalse(prepared["inputs"]["mobile"]["inputs"].Any(i => ((string)i["path"]).StartsWith(IdentityPath, StringComparison.Ordinal)));
            JToken generatedIdentity = prepared["generated_inputs"].Single(i => (string)i["path"] == IdentityPath);
            Assert.AreEqual(Hash(File.ReadAllBytes(Path.Combine(directory, "identity.json"))), (string)generatedIdentity["sha256"]);
            Assert.IsTrue((bool)Json(directory, "D-before-build.diff.json")["matches"]);
            Assert.IsTrue((bool)Json(directory, "G-restored.diff.json")["matches"]);
            Assert.AreEqual("PREPARATION_ONLY", (string)Json(directory, "PREPARATION_ONLY.json")["result"]);
            Assert.IsFalse((bool)Json(directory, "PREPARATION_ONLY.json")["apk_compiled"]);
            Assert.IsFalse(Directory.GetFiles(directory, "*.apk").Any());
            Assert.IsFalse(Directory.GetFiles(directory, "*.build.json").Any());
        }
    }
}
