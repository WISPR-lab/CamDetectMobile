using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class MultiRoomAnalyzedQualityRecipe
{
    public const string SettingsPath = "ProjectSettings/QualitySettings.asset";
    public static string DiagnosticDirectory;
    public sealed class Snapshot
    {
        public readonly byte[] OriginalBytes = File.ReadAllBytes(SettingsPath);
        private readonly string originalJson = EditorJsonUtility.ToJson(SettingsObject());
        private readonly bool originalDirty = EditorUtility.IsDirty(SettingsObject());
        private readonly JObject original = Configuration();
        private JObject prepared;
        private byte[] preparedBytes;
        public JObject Recipe { get; private set; }
        public void Prepare()
        {
            if (prepared != null) { RequireConfiguration(prepared, Configuration(), "repeated preparation"); return; }
            var defaults = (JObject)original["m_PerPlatformDefaultQuality"];
            if (defaults == null || !defaults.HasValues || defaults["Android"] == null)
                throw new InvalidOperationException(SettingsPath + ": an explicit Android platform default is required");
            int index = (int)defaults["Android"];
            var levels = (JArray)original["m_QualitySettings"];
            if (index < 0 || index >= levels.Count || ((JArray)levels[index]["excludedTargetPlatforms"]).Any(p => (string)p == "Android"))
                throw new InvalidOperationException(SettingsPath + ": Android default quality is unavailable");
            var expected = (JObject)original.DeepClone(); expected["m_CurrentQuality"] = index;
            QualitySettings.SetQualityLevel(index, false);
            RequireConfiguration(expected, Configuration(), "Android quality selection");
            // This is explicit preparation, outside native player scene export.
            // Unity's installed serializer migrates schema 2 to 3 while the full
            // Editor platform map and all quality/render settings are present.
            EditorUtility.SetDirty(SettingsObject()); AssetDatabase.SaveAssets();
            RequireConfiguration(expected, Configuration(), "quality normalization");
            prepared = expected; preparedBytes = File.ReadAllBytes(SettingsPath);
            Recipe = JObject.FromObject(new {
                path = SettingsPath, operation = "Select authored Android default by name; explicitly serialize before input freeze",
                android_quality_index = index, android_quality_name = (string)levels[index]["name"],
                android_quality_settings = levels[index], platform_defaults = defaults,
                authored_sha256 = MultiRoomSourceProvenance.Hash(OriginalBytes), prepared_sha256 = MultiRoomSourceProvenance.Hash(preparedBytes),
                editor_configuration = prepared,
                native_scene_projection = "Only m_PerPlatformDefaultQuality is temporarily empty during native Android scene export; disk defaults and complete return-state remain required" });
        }
        public void Verify(string directory, string stage, bool nativeScene = false)
        {
            if (prepared == null) throw new InvalidOperationException("Quality preparation has not completed");
            Observe(directory, stage);
            var expected = (JObject)prepared.DeepClone();
            if (nativeScene) expected["m_PerPlatformDefaultQuality"] = new JObject();
            var actual = Configuration();
            var changed = ChangedFields(expected, actual);
            bool diskMatches = File.ReadAllBytes(SettingsPath).SequenceEqual(preparedBytes);
            bool mapMatches = JToken.DeepEquals(expected["m_PerPlatformDefaultQuality"], ReadPlatformDefaults());
            File.WriteAllText(Path.Combine(directory, stage + ".quality-diff.json"), JObject.FromObject(new {
                path = SettingsPath, stage, native_scene_projection = nativeScene, disk_matches = diskMatches,
                direct_map_matches = mapMatches, expected, actual, changed_fields = changed }).ToString(Formatting.Indented));
            if (!diskMatches || !mapMatches || changed.Length != 0)
                throw new InvalidOperationException(SettingsPath + " unexpected quality mutation at " + stage + ": " + string.Join(", ", changed));
        }
        public void Restore()
        {
            EditorJsonUtility.FromJsonOverwrite(originalJson, SettingsObject());
            if (originalDirty) EditorUtility.SetDirty(SettingsObject()); else EditorUtility.ClearDirty(SettingsObject());
            File.WriteAllBytes(SettingsPath, OriginalBytes);
            RequireConfiguration(original, Configuration(), "ordinary quality restoration");
        }
    }
    public static JObject Configuration() => (JObject)JObject.Parse(EditorJsonUtility.ToJson(SettingsObject()))["QualitySettings"];
    public static string[] ChangedFields(JObject expected, JObject actual)
    {
        var changes = new System.Collections.Generic.List<string>();
        void Compare(JToken left, JToken right, string path)
        {
            if (JToken.DeepEquals(left, right)) return;
            if (left is JObject lo && right is JObject ro)
                foreach (string key in lo.Properties().Select(p => p.Name).Union(ro.Properties().Select(p => p.Name)).OrderBy(p => p, StringComparer.Ordinal))
                    Compare(lo[key], ro[key], path.Length == 0 ? key : path + "." + key);
            else if (left is JArray la && right is JArray ra && la.Count == ra.Count)
                for (int i = 0; i < la.Count; i++) Compare(la[i], ra[i], path + "[" + i + "]");
            else changes.Add(path);
        }
        Compare(expected, actual, ""); return changes.ToArray();
    }
    private static void RequireConfiguration(JObject expected, JObject actual, string operation)
    {
        var changed = ChangedFields(expected, actual);
        if (changed.Length != 0) throw new InvalidOperationException(SettingsPath + " changed during " + operation + ": " + string.Join(", ", changed));
    }
    public static UnityEngine.Object SettingsObject()
    {
        var method = typeof(Unsupported).GetMethod("GetSerializedAssetInterfaceSingleton", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (method == null) throw new InvalidOperationException("Installed Unity cannot expose effective QualitySettings for provenance");
        return (UnityEngine.Object)method.Invoke(null, new object[] { "QualitySettings" });
    }
    public static JObject ReadEffective()
    {
        var settings = SettingsObject();
        return JObject.FromObject(new {
            instance_id = settings.GetInstanceID(), active_build_target = EditorUserBuildSettings.activeBuildTarget.ToString(),
            active_index = QualitySettings.GetQualityLevel(), active_name = QualitySettings.names[QualitySettings.GetQualityLevel()],
            names = QualitySettings.names, dirty = EditorUtility.IsDirty(settings),
            serialized_object_platform_defaults = ReadPlatformDefaults(),
            serialized = JObject.Parse(EditorJsonUtility.ToJson(settings)),
            stack = Environment.StackTrace });
    }
    public static JObject ReadPlatformDefaults()
    {
        using (var serialized = new SerializedObject(SettingsObject()))
        {
            var property = serialized.FindProperty("m_PerPlatformDefaultQuality");
            if (property == null || !property.isArray) throw new InvalidOperationException("QualitySettings platform defaults cannot be inspected");
            var result = new JObject();
            for (int i = 0; i < property.arraySize; i++)
            {
                var pair = property.GetArrayElementAtIndex(i);
                result[pair.FindPropertyRelative("first").stringValue] = pair.FindPropertyRelative("second").intValue;
            }
            return result;
        }
    }
    public static void Observe(string directory, string stage)
    {
        Directory.CreateDirectory(directory);
        byte[] bytes = File.ReadAllBytes(SettingsPath);
        File.WriteAllBytes(Path.Combine(directory, stage + ".quality.asset"), bytes);
        var memory = ReadEffective(); memory["disk_sha256"] = MultiRoomSourceProvenance.Hash(bytes);
        memory["disk_byte_count"] = bytes.Length;
        File.WriteAllText(Path.Combine(directory, stage + ".quality.json"), memory.ToString(Formatting.Indented) + "\n", new UTF8Encoding(false));
    }
    [MenuItem("CamDetect/Multi-Room/Diagnose Quality Preparation Only")]
    public static void DiagnosePreparationOnly()
    {
        string directory = Path.GetFullPath("../.offline-readiness-20260911/quality-preparation-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ"));
        byte[] quality = File.ReadAllBytes(SettingsPath);
        const string fontPath = MultiRoomSourceProvenance.DynamicFallbackPath;
        byte[] font = File.ReadAllBytes(fontPath);
        string memory = EditorJsonUtility.ToJson(SettingsObject());
        try
        {
            Observe(directory, "A-entry-no-save");
            MultiRoomNfcValidationBuild.ValidateAnalyzedStudy(); Observe(directory, "B-preview-no-save");
            MultiRoomNfcValidationBuild.PrepareAnalyzedFont(); Observe(directory, "C-existing-preparation-save");
            InternalEditorUtility.SaveToSerializedFileAndForget(new[] { SettingsObject() }, SettingsPath, true);
            Observe(directory, "D-targeted-quality-serialization");
            var names = QualitySettings.names;
            int android = Array.IndexOf(names, "Medium");
            if (android < 0) throw new InvalidOperationException("Diagnostic fixture Android Medium quality unavailable");
            QualitySettings.SetQualityLevel(android, false); Observe(directory, "E-explicit-Medium-selection-no-save");
            InternalEditorUtility.SaveToSerializedFileAndForget(new[] { SettingsObject() }, SettingsPath, true);
            Observe(directory, "F-targeted-selected-quality-save");
        }
        finally
        {
            EditorJsonUtility.FromJsonOverwrite(memory, SettingsObject());
            EditorUtility.ClearDirty(SettingsObject());
            File.WriteAllBytes(SettingsPath, quality);
            File.WriteAllBytes(fontPath, font); AssetDatabase.ImportAsset(fontPath, ImportAssetOptions.ForceUpdate);
            Observe(directory, "G-restored-no-save");
        }
        File.WriteAllText(Path.Combine(directory, "PREPARATION_ONLY.json"), "{\"apk_compiled\":false,\"native_player_scene_processing_exercised\":false}");
        Debug.Log("[MultiRoomQuality] preparation_only=" + directory);
    }
    public static void DiagnoseSceneProcessingOnly()
    {
        string directory = Path.GetFullPath("../.offline-readiness-20260911/quality-scene-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ"));
        byte[] quality = File.ReadAllBytes(SettingsPath);
        string memory = EditorJsonUtility.ToJson(SettingsObject());
        var preloads = PlayerSettings.GetPreloadedAssets();
        var player = (UnityEngine.Object)typeof(Unsupported).GetMethod("GetSerializedAssetInterfaceSingleton", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { "PlayerSettings" });
        bool playerDirty = EditorUtility.IsDirty(player);
        byte[] playerBytes = File.ReadAllBytes("ProjectSettings/ProjectSettings.asset");
        byte[] fontBytes = File.ReadAllBytes(MultiRoomSourceProvenance.DynamicFallbackPath);
        int transitions = 0;
        void Changed(int previous, int current) => Observe(directory, "quality-event-" + (++transitions) + "-" + previous + "-to-" + current);
        try
        {
            DiagnosticDirectory = directory; QualitySettings.activeQualityLevelChanged += Changed;
            Observe(directory, "A-before-native-scene-build");
#pragma warning disable 618
            string error = BuildPipeline.BuildStreamedSceneAssetBundle(new[] { MultiRoomNfcValidationBuild.ScenePath },
                Path.Combine(directory, "diagnostic-scene.bundle"), BuildTarget.Android, BuildOptions.Development);
#pragma warning restore 618
            Observe(directory, "F-after-native-scene-build");
            File.WriteAllText(Path.Combine(directory, "SCENE_ONLY.json"), JsonConvert.SerializeObject(new {
                apk_compiled = false, operation = "BuildStreamedSceneAssetBundle(Android)", error,
                full_player_build_exercised = false }, Formatting.Indented));
        }
        finally
        {
            DiagnosticDirectory = null; QualitySettings.activeQualityLevelChanged -= Changed;
            PlayerSettings.SetPreloadedAssets(preloads);
            if (playerDirty) EditorUtility.SetDirty(player); else EditorUtility.ClearDirty(player);
            File.WriteAllBytes("ProjectSettings/ProjectSettings.asset", playerBytes);
            File.WriteAllBytes(MultiRoomSourceProvenance.DynamicFallbackPath, fontBytes);
            AssetDatabase.ImportAsset(MultiRoomSourceProvenance.DynamicFallbackPath, ImportAssetOptions.ForceUpdate);
            EditorJsonUtility.FromJsonOverwrite(memory, SettingsObject()); EditorUtility.ClearDirty(SettingsObject());
            File.WriteAllBytes(SettingsPath, quality); Observe(directory, "G-restored-no-save");
        }
    }
}
public sealed class MultiRoomQualityDiagnosticSceneObserver : IProcessSceneWithReport
{
    public int callbackOrder => int.MinValue;
    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (MultiRoomAnalyzedQualityRecipe.DiagnosticDirectory != null)
            MultiRoomAnalyzedQualityRecipe.Observe(MultiRoomAnalyzedQualityRecipe.DiagnosticDirectory, "E-native-scene-processing");
    }
}
