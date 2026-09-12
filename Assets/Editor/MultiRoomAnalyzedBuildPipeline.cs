using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CamDetect.MultiRoomPrototype;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public sealed partial class MultiRoomNfcValidationBuild
{
    private const string GeneratedIdentityPath = MultiRoomSourceProvenance.GeneratedIdentityPath;
    private const string FallbackFontPath = MultiRoomSourceProvenance.DynamicFallbackPath;
    private static AnalyzedBuildTrace analyzedTrace;

    [MenuItem("CamDetect/Multi-Room/Prepare Analyzed Study Only")]
    public static void PrepareAnalyzedStudyOnly() => RunAnalyzedLifecycle(true, null);
    // Tests inject failures into this real lifecycle without calling BuildPlayer.
    public static void ExerciseAnalyzedFailureForTests(string stage) => RunAnalyzedLifecycle(true, stage);
    public static void PrepareAnalyzedFont()
    {
        // Validation previews populate TMP's cache. Run the exact installed
        // clearing callback before freezing prepared inputs, not after hashing.
        new TMP_PreBuildProcessor().OnPreprocessBuild(null);
        AssetDatabase.SaveAssets();
    }
    public static void RequireSameFontDefinition(string authored, string generated)
    {
        string Definition(string text)
        {
            int texture = text.IndexOf("--- !u!28 &", StringComparison.Ordinal);
            if (texture < 0) throw new InvalidOperationException("Expected the declared single-atlas TMP font format");
            string definition = Regex.Replace(text.Substring(0, texture),
                "(?ms)^  (?:m_GlyphTable|m_CharacterTable|m_UsedGlyphRects|m_FreeGlyphRects|m_FontFeatureTable):.*?(?=^  [A-Za-z_]|^---|\\z)", "");
            definition = Regex.Replace(definition, "(?m)^  m_AtlasTextureIndex:[^\\r\\n]*\\r?\\n", "");
            string atlas = Regex.Replace(text.Substring(texture),
                "(?m)^  (?:m_Width|m_Height|m_CompleteImageSize|image data|_typelessdata):[^\\r\\n]*\\r?\\n", "");
            return definition + atlas;
        }
        if (Definition(authored) != Definition(generated))
            throw new InvalidOperationException("TMP authored font configuration changed beyond its declared dynamic cache fields");
    }
    private static void RunAnalyzedLifecycle(bool preparationOnly, string faultStage)
    {
        localBuild = false; analyzedBuild = true;
        AnalyzedBuildTrace trace = null; Exception failure = null;
        try
        {
            trace = new AnalyzedBuildTrace(preparationOnly); analyzedTrace = trace;
            trace.DiscoverRecipe();
            Validate(); AssetDatabase.SaveAssets(); trace.RecordPreview(); trace.ApplyRecipe();
            if (faultStage == "preparation") throw new InvalidOperationException("Injected preparation failure");
            PrepareAnalyzedFont(); trace.RecordFontPreparation();
            trace.PrepareQuality();
            trace.WriteGeneratedIdentity(); trace.FreezePrepared();
            PrepareAnalyzedFont();
            trace.VerifyEffective("D-before-build", "Repeat TMP callback to prove idempotence before BuildPlayer");
            if (faultStage == "callback-restored")
            {
                int originalVsync = QualitySettings.vSyncCount; buildingValidation = true;
                try
                {
                    QualitySettings.vSyncCount = (originalVsync + 1) % 3;
                    try { ObserveAnalyzedBuildBoundary("E-injected-transient", "Test simulates Unity catching a callback failure"); }
                    catch (InvalidOperationException) { }
                }
                finally { QualitySettings.vSyncCount = originalVsync; buildingValidation = false; }
                trace.RequireNoCallbackFailure();
            }
            if (faultStage == "build") throw new InvalidOperationException("Injected build failure");
            if (!preparationOnly)
            {
                buildIdentity = trace.Identity; buildingValidation = true;
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = new[] { ScenePath }, locationPathName = trace.ApkPath,
                    target = BuildTarget.Android, options = BuildOptions.Development });
                trace.VerifyEffective("F-before-cleanup", "BuildPlayer returned; ordinary settings have not been restored");
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("Analyzed APK compilation failed: " + report.summary.result);
            }
        }
        catch (Exception ex) { failure = ex; trace?.RecordFailure(ex); }
        finally
        {
            if (trace != null)
                try { trace.Restore(); } catch (Exception ex) { trace.RecordFailure(ex); failure = failure ?? ex; }
            analyzedTrace = null; buildingValidation = false; buildIdentity = null; analyzedBuild = false;
        }
        if (failure != null) throw new BuildFailedException("Analyzed build rejected: " + failure.Message);
        if (preparationOnly)
        {
            trace.Save("PREPARATION_ONLY.json", new { result = "PREPARATION_ONLY", apk_compiled = false,
                full_build_callbacks_exercised = false, settings_restored = true, build_id = trace.Identity.build_id });
            Debug.Log("[MultiRoomBuild] preparation_only=passed directory=" + trace.DirectoryPath); return;
        }
        try { trace.InspectAndPublish(); } catch (Exception ex) { trace.RecordFailure(ex); throw; }
    }
    public static void ObserveAnalyzedBuildBoundary(string stage, string operation, bool nativeScene = false)
    {
        if (buildingValidation && analyzedTrace != null)
        {
            try { analyzedTrace.VerifyEffective(stage, operation + "; read-only disk and in-memory observation, no SaveAssets", nativeScene); }
            catch (Exception ex) { analyzedTrace.LatchCallbackFailure(ex); throw; }
        }
    }
    private sealed class AnalyzedBuildTrace
    {
        public readonly string DirectoryPath, ApkPath, Root;
        public readonly MultiRoomBuildIdentityData Identity;
        private readonly MultiRoomSourceProvenance.Manifest source;
        private MultiRoomSourceProvenance.Manifest prepared;
        private readonly string product, version, ordinarySettings;
        private readonly int code; private readonly bool appBundle;
        private readonly UnityEngine.Object[] preloaded;
        private readonly byte[] fontBytes;
        private readonly MultiRoomAnalyzedQualityRecipe.Snapshot quality;
        private readonly MultiRoomAnalyzedPreloadRecipe.Entry[] baselinePreloads;
        private MultiRoomAnalyzedPreloadRecipe.Entry[] allowedPreloads;
        private string expectedSettings, identityJson;
        private bool ownsIdentity, restored;
        private Exception firstCallbackFailure;
        private JObject recipe, preparedDocument;
        private readonly List<object> generated = new List<object>();
        public AnalyzedBuildTrace(bool preparationOnly)
        {
            Root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string id = DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            DirectoryPath = Path.Combine(Root, "Builds/NfcAnalyzedStudy", id); Directory.CreateDirectory(DirectoryPath);
            ApkPath = Path.Combine(DirectoryPath, "CamDetect-NfcAnalyzedStudy-Development.apk");
            product = PlayerSettings.productName; version = PlayerSettings.bundleVersion;
            code = PlayerSettings.Android.bundleVersionCode; appBundle = EditorUserBuildSettings.buildAppBundle;
            preloaded = PlayerSettings.GetPreloadedAssets();
            ordinarySettings = File.ReadAllText("ProjectSettings/ProjectSettings.asset"); fontBytes = File.ReadAllBytes(FallbackFontPath);
            quality = new MultiRoomAnalyzedQualityRecipe.Snapshot();
            source = MultiRoomSourceProvenance.CapturePair(Root); Save("source.sources.json", source);
            MultiRoomSourceProvenance.WriteComparison(DirectoryPath, "A-source", source, source, "Authored inputs before preparation");
            baselinePreloads = MultiRoomAnalyzedPreloadRecipe.CaptureBaseline();
            Identity = new MultiRoomBuildIdentityData {
                build_id = id, git_commit = source.mobile.head, scene = ScenePath,
                application_id = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android), version_name = "nfc-analyzed-study-" + id,
                version_code = checked((int)Math.Max((long)code + 1, (long)(DateTime.UtcNow - new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds)),
                apk_path = ApkPath, built_utc = DateTime.UtcNow.ToString("O"), source_fingerprint = source.mobile.fingerprint,
                source_manifest_sha256 = FileHash("source.sources.json"), compatible_server_head = source.compatible_server.head,
                compatible_server_fingerprint = source.compatible_server.fingerprint };
            MultiRoomAnalyzedStudyBuildProfile.Apply(Identity);
            recipe = JObject.FromObject(Identity); recipe["schema_version"] = 1;
            recipe["productName"] = "CamDetect NFC Analyzed Study"; recipe["buildAppBundle"] = false;
            recipe["target"] = "Android"; recipe["options"] = "Development"; recipe["preparation_only"] = preparationOnly;
            recipe["baseline_preloads"] = JArray.FromObject(baselinePreloads);
            recipe["font_preparation"] = JObject.FromObject(new { path = FallbackFontPath,
                operation = "TMP_PreBuildProcessor.OnPreprocessBuild(null) then SaveAssets", authored_sha256 = MultiRoomSourceProvenance.Hash(fontBytes) });
            Save("recipe.json", recipe);
        }
        public void DiscoverRecipe()
        {
            // Discovery is inside the owned lifecycle so failures retain a
            // rejection record and run restoration, including lazy API writes.
            allowedPreloads = MultiRoomAnalyzedPreloadRecipe.GetAllowed();
            AssetDatabase.SaveAssets();
            MultiRoomSourceProvenance.RequireUnchangedAt(source, MultiRoomSourceProvenance.CapturePair(Root), DirectoryPath,
                "A-recipe-discovery", "Read existing callback references; lazy settings creation is not permitted");
            recipe["permitted_callback_preloads"] = JArray.FromObject(allowedPreloads);
            Save("recipe.json", recipe);
        }
        public void Save(string name, object value) => File.WriteAllText(Path.Combine(DirectoryPath, name),
            JsonConvert.SerializeObject(value, Formatting.Indented) + "\n", new UTF8Encoding(false));
        private string FileHash(string name) => MultiRoomSourceProvenance.Hash(File.ReadAllBytes(Path.Combine(DirectoryPath, name)));
        private static void RequireChangesOnly(MultiRoomSourceProvenance.Diff diff, params string[] allowed)
        {
            if (diff.anomalies.Length != 0 || diff.changes.Any(c => c.repository != "mobile" || !allowed.Contains(c.path)))
                throw new InvalidOperationException("Undeclared preparation change; inspect " + diff.diff_path);
        }
        public void RecordPreview()
        {
            var diff = MultiRoomSourceProvenance.WriteComparison(DirectoryPath, "B-preview", source,
                MultiRoomSourceProvenance.CapturePair(Root), "ValidateParticipantText preview and SaveAssets persisted dynamic font cache");
            RequireChangesOnly(diff, FallbackFontPath);
            RequireSameFontDefinition(Encoding.UTF8.GetString(fontBytes), File.ReadAllText(FallbackFontPath));
        }
        public void ApplyRecipe()
        {
            PlayerSettings.productName = (string)recipe["productName"]; PlayerSettings.bundleVersion = Identity.version_name;
            PlayerSettings.Android.bundleVersionCode = Identity.version_code; EditorUserBuildSettings.buildAppBundle = false;
            AssetDatabase.SaveAssets();
            expectedSettings = ReplaceSetting(ReplaceSetting(ReplaceSetting(ordinarySettings, "productName", (string)recipe["productName"]),
                "bundleVersion", Identity.version_name), "AndroidBundleVersionCode", Identity.version_code.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var diff = MultiRoomSourceProvenance.WriteComparison(DirectoryPath, "B-overrides", source,
                MultiRoomSourceProvenance.CapturePair(Root), "Explicit product/version/code/APK recipe applied and saved");
            RequireChangesOnly(diff, FallbackFontPath, "ProjectSettings/ProjectSettings.asset");
            RequireSameFontDefinition(Encoding.UTF8.GetString(fontBytes), File.ReadAllText(FallbackFontPath));
            ValidateSettings(File.ReadAllText("ProjectSettings/ProjectSettings.asset"));
        }
        private static string ReplaceSetting(string text, string field, string value) => Regex.Replace(text,
            "(?m)^(  " + Regex.Escape(field) + ": )[^\\r\\n]*", match => match.Groups[1].Value + value);
        private static string WithoutPreloads(string text) => Regex.Replace(text,
            "(?ms)^  preloadedAssets:[^\\r\\n]*(?:\\r?\\n  -[^\\r\\n]*)*", "  preloadedAssets: <recipe-controlled references>");
        private void ValidateSettings(string actual)
        {
            if (WithoutPreloads(actual) != WithoutPreloads(expectedSettings))
                throw new InvalidOperationException("Undeclared ProjectSettings field changed; expected only exact recipe overrides");
            MultiRoomAnalyzedPreloadRecipe.ValidateReferences(actual, baselinePreloads, allowedPreloads);
        }
        public void RecordFontPreparation()
        {
            var diff = MultiRoomSourceProvenance.WriteComparison(DirectoryPath, "B-font-prepared", source,
                MultiRoomSourceProvenance.CapturePair(Root), "Exact installed TMP callback cleared preview cache before input freeze");
            RequireChangesOnly(diff, FallbackFontPath, "ProjectSettings/ProjectSettings.asset");
            RequireSameFontDefinition(Encoding.UTF8.GetString(fontBytes), File.ReadAllText(FallbackFontPath));
            ValidateSettings(File.ReadAllText("ProjectSettings/ProjectSettings.asset"));
            recipe["font_preparation"]["prepared_sha256"] = MultiRoomSourceProvenance.Hash(File.ReadAllBytes(FallbackFontPath)); Save("recipe.json", recipe);
        }
        public void PrepareQuality()
        {
            quality.Prepare(); recipe["quality_preparation"] = quality.Recipe; Save("recipe.json", recipe);
            var diff = MultiRoomSourceProvenance.WriteComparison(DirectoryPath, "B-quality-prepared", source,
                MultiRoomSourceProvenance.CapturePair(Root), "Explicit Android quality selection and native serializer normalization with full platform defaults preserved");
            RequireChangesOnly(diff, FallbackFontPath, "ProjectSettings/ProjectSettings.asset", MultiRoomAnalyzedQualityRecipe.SettingsPath);
            quality.Verify(DirectoryPath, "B-quality-prepared");
            quality.Prepare(); quality.Verify(DirectoryPath, "B-quality-idempotent");
        }
        public void WriteGeneratedIdentity()
        {
            if (File.Exists(GeneratedIdentityPath) || File.Exists(GeneratedIdentityPath + ".meta"))
                throw new InvalidOperationException("A generated identity already exists; it is not owned by this build");
            identityJson = JsonConvert.SerializeObject(Identity, Formatting.Indented) + "\n";
            File.WriteAllText(GeneratedIdentityPath, identityJson, new UTF8Encoding(false)); ownsIdentity = true;
            AssetDatabase.ImportAsset(GeneratedIdentityPath, ImportAssetOptions.ForceUpdate);
            File.WriteAllText(Path.Combine(DirectoryPath, "identity.json"), identityJson, new UTF8Encoding(false));
            foreach (string path in new[] { GeneratedIdentityPath, GeneratedIdentityPath + ".meta" })
                generated.Add(new { path, sha256 = MultiRoomSourceProvenance.Hash(File.ReadAllBytes(path)), byte_count = new FileInfo(path).Length });
            var diff = MultiRoomSourceProvenance.WriteComparison(DirectoryPath, "C-generated-import", source,
                MultiRoomSourceProvenance.CapturePair(Root), "Named generated identity imported; exact bytes/meta recorded separately");
            RequireChangesOnly(diff, FallbackFontPath, "ProjectSettings/ProjectSettings.asset", MultiRoomAnalyzedQualityRecipe.SettingsPath);
            ValidateSettings(File.ReadAllText("ProjectSettings/ProjectSettings.asset"));
            quality.Verify(DirectoryPath, "C-quality-after-identity-import");
            if (MultiRoomSourceProvenance.Hash(File.ReadAllBytes(FallbackFontPath)) != (string)recipe["font_preparation"]["prepared_sha256"])
                throw new InvalidOperationException("Prepared font changed during generated identity import");
        }
        public void FreezePrepared()
        {
            prepared = MultiRoomSourceProvenance.CapturePair(Root);
            preparedDocument = JObject.FromObject(new { schema_version = 1, build_id = Identity.build_id,
                source_fingerprint = source.mobile.fingerprint, inputs = prepared, generated_inputs = generated }); Save("prepared.json", preparedDocument);
        }
        public void VerifyGenerated()
        {
            if (File.ReadAllText(GeneratedIdentityPath) != identityJson) throw new InvalidOperationException("Generated identity changed after preparation");
            foreach (JObject item in (JArray)preparedDocument["generated_inputs"])
                if (MultiRoomSourceProvenance.Hash(File.ReadAllBytes((string)item["path"])) != (string)item["sha256"])
                    throw new InvalidOperationException("Generated input changed: " + (string)item["path"]);
        }
        public void VerifyEffective(string stage, string operation, bool nativeScene = false)
        {
            RequireNoCallbackFailure();
            var diff = MultiRoomSourceProvenance.WriteComparison(DirectoryPath, stage, prepared,
                MultiRoomSourceProvenance.CapturePair(Root), operation);
            RequireChangesOnly(diff, "ProjectSettings/ProjectSettings.asset");
            ValidateSettings(File.ReadAllText("ProjectSettings/ProjectSettings.asset")); VerifyGenerated();
            quality.Verify(DirectoryPath, stage, nativeScene);
            var effectivePreloads = MultiRoomAnalyzedPreloadRecipe.CaptureBaseline();
            Save(stage + ".effective-preloads.json", effectivePreloads);
            MultiRoomAnalyzedPreloadRecipe.ValidateReferences(SerializedEffectivePlayerSettings(effectivePreloads), baselinePreloads, allowedPreloads);
            if (PlayerSettings.productName != (string)recipe["productName"] || PlayerSettings.bundleVersion != Identity.version_name ||
                PlayerSettings.Android.bundleVersionCode != Identity.version_code || EditorUserBuildSettings.buildAppBundle ||
                PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android) != Identity.application_id)
                throw new InvalidOperationException("Effective PlayerSettings differ from the explicit build recipe at " + stage);
        }
        public void LatchCallbackFailure(Exception failure)
        {
            if (firstCallbackFailure != null) return;
            firstCallbackFailure = failure; // Retain before diagnostic I/O; Unity may catch callback exceptions.
            Save("CALLBACK_REJECTED.json", new { path = "build callback", error = failure.Message, stack = failure.StackTrace });
        }
        public void RequireNoCallbackFailure()
        {
            if (firstCallbackFailure != null) throw new InvalidOperationException("Latched callback violation: " + firstCallbackFailure.Message);
        }
        private static string SerializedEffectivePlayerSettings(MultiRoomAnalyzedPreloadRecipe.Entry[] entries)
        {
            // Validate the actual callback-managed references without persisting
            // any native scene-export settings to ordinary project files.
            return "  preloadedAssets:\n" + string.Join("", entries.Select(e => "  - {fileID: " + e.file_id.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                (string.IsNullOrEmpty(e.guid) ? "" : ", guid: " + e.guid + ", type: 2") + "}\n"));
        }
        public void RecordFailure(Exception ex)
        {
            MultiRoomAnalyzedQualityRecipe.Observe(DirectoryPath, "F-failure-quality");
            MultiRoomSourceProvenance.WriteComparison(DirectoryPath, "F-failure-before-restoration", prepared ?? source,
                MultiRoomSourceProvenance.CapturePair(Root), "Failure observed; writer is not inferred");
            var rejection = new { verification_result = "REJECTED", build_id = Identity.build_id, error = ex.Message, settings_restored = restored };
            Save("REJECTED.json", rejection);
            // A failure publishing the latest pointer must also revoke any
            // already-written receipt from this unique, build-owned directory.
            string receipt = Path.ChangeExtension(ApkPath, ".build.json");
            if (File.Exists(receipt)) AtomicWrite(receipt, rejection);
        }
        public void Restore()
        {
            MultiRoomSourceProvenance.WriteComparison(DirectoryPath, "F-finally-entry", prepared ?? source,
                MultiRoomSourceProvenance.CapturePair(Root), "Immediately before restoration");
            RestoreAnalyzedBuildSettings(product, version, code, appBundle, preloaded);
            quality.Restore();
            if (ownsIdentity) AssetDatabase.DeleteAsset(GeneratedIdentityPath);
            File.WriteAllBytes(FallbackFontPath, fontBytes); AssetDatabase.ImportAsset(FallbackFontPath, ImportAssetOptions.ForceUpdate);
            MultiRoomSourceProvenance.RequireUnchangedAt(source, MultiRoomSourceProvenance.CapturePair(Root), DirectoryPath,
                "G-restored", "Ordinary settings and owned preview cache restored; all authored inputs verified"); restored = true;
            string rejected = Path.Combine(DirectoryPath, "REJECTED.json");
            if (File.Exists(rejected))
            {
                var record = JObject.Parse(File.ReadAllText(rejected)); record["settings_restored"] = true;
                Save("REJECTED.json", record);
            }
        }
        public void InspectAndPublish()
        {
            RequireNoCallbackFailure();
            if (!restored) throw new InvalidOperationException("Ordinary settings have not been verified");
            JObject candidate = JObject.FromObject(Identity);
            candidate["apk_sha256"] = MultiRoomSourceProvenance.Hash(File.ReadAllBytes(ApkPath)); candidate["verification_result"] = "CANDIDATE";
            foreach (var item in new[] { Tuple.Create("source_manifest", "source.sources.json"), Tuple.Create("prepared_manifest", "prepared.json"),
                Tuple.Create("build_recipe", "recipe.json"), Tuple.Create("build_identity", "identity.json") })
            { candidate[item.Item1 + "_path"] = item.Item2; candidate[item.Item1 + "_sha256"] = FileHash(item.Item2); }
            Save("candidate.json", candidate);
            string script = Path.Combine(Root, "Tools/Inspect-NfcAnalyzedStudy.ps1");
            string aapt = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines/AndroidPlayer/SDK/build-tools/32.0.0/aapt.exe");
            string Quote(string value) { if (value.Contains("\"")) throw new InvalidOperationException("Unsafe tool path"); return "\"" + value + "\""; }
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File " + Quote(script) +
                " -ApkPath " + Quote(ApkPath) + " -SidecarPath " + Quote(Path.Combine(DirectoryPath, "candidate.json")) + " -AaptPath " + Quote(aapt) + " -Candidate")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var process = System.Diagnostics.Process.Start(start))
            {
                var errors = process.StandardError.ReadToEndAsync(); string output = process.StandardOutput.ReadToEnd(); process.WaitForExit();
                File.WriteAllText(Path.Combine(DirectoryPath, "inspection.log"), output + errors.Result);
                if (process.ExitCode != 0) throw new InvalidOperationException("Local APK inspection failed; see inspection.log");
            }
            MultiRoomSourceProvenance.RequireUnchangedAt(source, MultiRoomSourceProvenance.CapturePair(Root), DirectoryPath,
                "G-before-publication", "Verify authored inputs again after local APK inspection");
            candidate["verification_result"] = "ACCEPTED"; candidate["settings_restored"] = true; candidate["local_apk_identity"] = "verified";
            Save("verification.json", new { verification_result = "ACCEPTED", settings_restored = true, source_unchanged = true,
                local_apk_identity = "verified", build_id = Identity.build_id, apk_sha256 = (string)candidate["apk_sha256"] });
            string receipt = Path.ChangeExtension(ApkPath, ".build.json"); AtomicWrite(receipt, candidate);
            AtomicWrite(Path.Combine(Root, "Builds/NfcAnalyzedStudy/latest-accepted.json"), new { build_id = Identity.build_id,
                receipt_path = Identity.build_id + "/" + Path.GetFileName(receipt),
                receipt_sha256 = MultiRoomSourceProvenance.Hash(File.ReadAllBytes(receipt)), apk_sha256 = (string)candidate["apk_sha256"] });
            Debug.Log("[MultiRoomBuild] result=ACCEPTED build_id=" + Identity.build_id + " apk=" + ApkPath + " source_fingerprint=" + source.mobile.fingerprint);
        }
        private static void AtomicWrite(string path, object value)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, JsonConvert.SerializeObject(value, Formatting.Indented) + "\n", new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
        }
    }
}

// Observers reuse Unity's callback pipeline and generate no scenes or settings.
public sealed class MultiRoomAnalyzedPreBuildObserver : IPreprocessBuildWithReport
{
    public int callbackOrder => int.MinValue;
    public void OnPreprocessBuild(BuildReport report) => MultiRoomNfcValidationBuild.ObserveAnalyzedBuildBoundary("E-preprocess-entry", "Before package preprocess callbacks");
}
public sealed class MultiRoomAnalyzedPostPreBuildObserver : IPreprocessBuildWithReport
{
    public int callbackOrder => int.MaxValue;
    public void OnPreprocessBuild(BuildReport report) => MultiRoomNfcValidationBuild.ObserveAnalyzedBuildBoundary("E-preprocess-exit", "After package preprocess callbacks; only recipe-listed preload refs permitted");
}
public sealed class MultiRoomAnalyzedPostBuildObserver : IPostprocessBuildWithReport
{
    public int callbackOrder => int.MaxValue;
    public void OnPostprocessBuild(BuildReport report) => MultiRoomNfcValidationBuild.ObserveAnalyzedBuildBoundary("E-postprocess-exit", "After package postprocess callbacks, before ordinary restoration");
}
