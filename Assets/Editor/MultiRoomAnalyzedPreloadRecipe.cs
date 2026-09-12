using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Niantic.Lightship.AR.Loader;
using Niantic.Lightship.AR.Subsystems.Playback;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEditor.XR.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARCore;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using Object = UnityEngine.Object;

// Read-only declaration of the installed XR/Input/AR package callbacks' preloads.
// The build still invokes those existing callbacks; this does not add assets itself.
public static class MultiRoomAnalyzedPreloadRecipe
{
    [Serializable] public sealed class Entry
    {
        public string path, guid, operation;
        public long file_id;
        public bool removable_by_callback;
    }

    static bool RemovedBySettingsCallback(Object value) => value is XRGeneralSettings || value is XRSimulationSettings ||
        value is OpenXRSettings || value is LightshipSettings || value is InputSettings;
    static string Key(Entry entry) => (entry.guid ?? "") + ":" + entry.file_id.ToString(CultureInfo.InvariantCulture);
    static Entry Describe(Object value, string operation)
    {
        if (!value) return new Entry { path = "", guid = "", file_id = 0, operation = operation };
        if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out string guid, out long fileId))
            throw new InvalidOperationException("Preloaded asset has no persistent identity: " + value.GetType().FullName);
        return new Entry { path = AssetDatabase.GetAssetPath(value).Replace('\\', '/'), guid = guid, file_id = fileId,
            operation = operation, removable_by_callback = RemovedBySettingsCallback(value) };
    }
    public static Entry[] CaptureBaseline() => PlayerSettings.GetPreloadedAssets().Select(v => Describe(v, "task-start preloadedAssets")).ToArray();

    public static Entry[] GetAllowed()
    {
        var entries = CaptureBaseline().ToList();
        void Add(Object value, string operation) { if (value) entries.Add(Describe(value, operation)); }
        void Shader(string name, string operation)
        {
            var shader = UnityEngine.Shader.Find(name);
            if (!shader) throw new InvalidOperationException("Declared build callback shader unavailable: " + name);
            Add(shader, operation + " -> ARSubsystems.BuildHelper.AddBackgroundShaderToProject(" + name + ")");
        }
        var general = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
        if (general && general.Manager && general.Manager.activeLoaders.Count > 0)
            Add(general, "XRGeneralBuildProcessor.OnPreprocessBuildImpl(Android)");
        Add(XRSimulationSettings.currentSettings, "SimulationBuildProcessor -> XRBuildHelper<XRSimulationSettings>");
        Add(OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android), "OpenXRBuildProcessor -> XRBuildHelper<OpenXRSettings>(Android)");
        if (EditorBuildSettings.TryGetConfigObject(LightshipSettings.SettingsKey, out LightshipSettings lightship))
            Add(lightship, "LightshipBuildProcessor -> XRBuildHelper<LightshipSettings>");
        if (InputSystem.settings && EditorUtility.IsPersistent(InputSystem.settings))
            Add(InputSystem.settings, "InputSettingsBuildProvider.OnPreprocessBuild");
        if (general && general.Manager && general.Manager.activeLoaders.Any(loader => loader is ARCoreLoader))
            foreach (string name in ARCoreCameraSubsystem.backgroundShaderNames) Shader(name, "ARCorePreprocessBuild(Android, ARCoreLoader)");
#if NIANTIC_LIGHTSHIP_AR_LOADER_ENABLED
        foreach (string name in LightshipPlaybackCameraSubsystem.BackgroundShaderNames) Shader(name, "LightshipBuildProcessor.Preprocessor");
        foreach (string typeName in new[] { "ZBufferOcclusion", "OcclusionMesh", "Stabilization" })
        {
            // These package types are internal; read the exact compiled constants used by its callback.
            var type = typeof(LightshipSettings).Assembly.GetType("Niantic.Lightship.AR.Occlusion.Features." + typeName, true);
            var field = type.GetField("RequiredShaderName", BindingFlags.Public | BindingFlags.Static);
            if (field == null || !field.IsLiteral || field.FieldType != typeof(string))
                throw new InvalidOperationException("Declared Lightship shader constant unavailable: " + typeName);
            Shader((string)field.GetRawConstantValue(), "LightshipBuildProcessor.Preprocessor");
        }
#endif
        return entries.GroupBy(Key, StringComparer.Ordinal).Select(group => group.First()).ToArray();
    }

    public static void ValidateReferences(string serializedProjectSettings, Entry[] baseline, Entry[] allowed)
    {
        var section = Regex.Match(serializedProjectSettings, @"(?m)^  preloadedAssets:(?: \[\])?\r?\n(?<rows>(?:  - [^\r\n]*\r?\n)*)");
        if (!section.Success) throw new InvalidOperationException("ProjectSettings.asset preloadedAssets structure is not declared.");
        var actual = new List<string>();
        foreach (string row in section.Groups["rows"].Value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var reference = Regex.Match(row, @"^  - \{fileID: (?<id>-?\d+)(?:, guid: (?<guid>[0-9a-f]{32}), type: [23])?\}$");
            if (!reference.Success || (!reference.Groups["guid"].Success && reference.Groups["id"].Value != "0"))
                throw new InvalidOperationException("ProjectSettings.asset contains an undeclared preloadedAssets reference.");
            actual.Add(reference.Groups["guid"].Value + ":" + reference.Groups["id"].Value);
        }
        var permitted = new HashSet<string>((allowed ?? Array.Empty<Entry>()).Select(Key), StringComparer.Ordinal);
        var original = baseline ?? Array.Empty<Entry>();
        foreach (var group in actual.GroupBy(value => value, StringComparer.Ordinal))
            if (!permitted.Contains(group.Key) || group.Count() > Math.Max(1, original.Count(entry => Key(entry) == group.Key)))
                throw new InvalidOperationException("ProjectSettings.asset contains undeclared or duplicated preloadedAssets identity " + group.Key);
        int cursor = 0;
        foreach (var entry in original.Where(entry => !entry.removable_by_callback))
        {
            int found = actual.FindIndex(cursor, value => value == Key(entry));
            if (found < 0) throw new InvalidOperationException("ProjectSettings.asset removed or reordered original preloadedAssets identity " + Key(entry));
            cursor = found + 1;
        }
    }
}
