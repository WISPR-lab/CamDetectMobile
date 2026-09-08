using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using CamDetect.MultiRoomPrototype;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Validated, single-scene device build. Ordinary Build Settings are never changed.</summary>
public sealed class MultiRoomNfcValidationBuild : IProcessSceneWithReport
{
    public const string ScenePath = "Assets/Scenes/MultiRoomStudy.unity";
    public const string OutputPath = "Builds/NfcValidation/CamDetect-NfcValidation-Development.apk";
    private const string ValidationCopyPath = "Assets/MultiRoomStudy.ValidationCopy.unity";
    private static bool buildingValidation;
    private static MultiRoomBuildIdentityData buildIdentity;
    public const string SidecarPath = "Builds/NfcValidation/CamDetect-NfcValidation-Development.build.json";
    public const string ProductLabel = "CamDetect NFC Validation";

    [Serializable]
    private sealed class BuildArtifact : MultiRoomBuildIdentityData
    {
        public string apk_sha256;
    }
    public int callbackOrder => 100;

    [MenuItem("CamDetect/Multi-Room/Validate Production Device Build")]
    public static void Validate()
    {
        List<string> errors = ValidatePath(ScenePath);
        if (errors.Count != 0) throw new BuildFailedException("Production device validation failed:\n" + string.Join("\n", errors));
        Debug.Log("[MultiRoomBuild] validator=passed scene=" + ScenePath + " mode=Production stage=NfcDeviceValidation");
    }

    public static List<string> ValidatePath(string path)
    {
        if (path != ScenePath) return new List<string> { "NFC validation startup scene must be MultiRoomStudy." };
        if (File.Exists(ValidationCopyPath)) return new List<string> { "A previous validation copy exists. Close it and remove Assets/MultiRoomStudy.ValidationCopy.unity before retrying." };
        File.Copy(path, ValidationCopyPath);
        AssetDatabase.ImportAsset(ValidationCopyPath);
        Scene scene = default;
        Scene previousActiveScene = SceneManager.GetActiveScene();
        try
        {
            scene = EditorSceneManager.OpenScene(ValidationCopyPath, OpenSceneMode.Additive);
            if (!SceneManager.SetActiveScene(scene))
                return new List<string> { "The production validation copy could not become the active scene." };
            return ValidateScene(scene);
        }
        finally
        {
            if (previousActiveScene.IsValid() && previousActiveScene.isLoaded)
                SceneManager.SetActiveScene(previousActiveScene);
            if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
            AssetDatabase.DeleteAsset(ValidationCopyPath);
        }
    }

    public static List<string> ValidateScene(Scene scene)
    {
        var errors = new List<string>();
        if (scene.path != ScenePath && scene.path != ValidationCopyPath) errors.Add("NFC validation startup scene must be MultiRoomStudy.");
        var roots = scene.GetRootGameObjects();
        var presenters = roots.SelectMany(r => r.GetComponentsInChildren<MultiRoomPrototypeController>(true)).ToArray();
        var coordinators = roots.SelectMany(r => r.GetComponentsInChildren<MultiRoomStudyCoordinator>(true)).ToArray();
        var commandOwners = roots.SelectMany(r => r.GetComponentsInChildren<MultiRoomFlowControllerCore>(true)).ToArray();
        var mockOwners = roots.SelectMany(r => r.GetComponentsInChildren<MultiRoomMockFlowController>(true)).ToArray();
        var connections = roots.SelectMany(r => r.GetComponentsInChildren<MultiRoomProductionConnectionService>(true)).ToArray();
        var providers = roots.SelectMany(r => r.GetComponentsInChildren<MultiRoomNfcServiceProvider>(true)).ToArray();
        var bridges = roots.SelectMany(r => r.GetComponentsInChildren<NfcBridge>(true)).ToArray();
        if (presenters.Length != 1) errors.Add("Exactly one Version A UI presenter is required.");
        if (coordinators.Length != 1 || commandOwners.Length != 1) errors.Add("Exactly one MultiRoomStudyCoordinator command sink is required.");
        if (mockOwners.Length != 0) errors.Add("MultiRoomMockFlowController is forbidden in MultiRoomStudy.");
        if (connections.Length != 1) errors.Add("Exactly one MultiRoomProductionConnectionService is required.");
        if (providers.Length != 1) errors.Add("Exactly one production multi-room NFC service is required.");
        if (bridges.Length != 1) errors.Add("Exactly one NfcBridge is required.");
        foreach (var presenter in presenters)
        {
            if (!presenter.enabled || !presenter.gameObject.activeInHierarchy) errors.Add("The shared presenter must be active and enabled.");
            if (coordinators.Length == 1 && presenter.Coordinator != coordinators[0]) errors.Add("The serialized presenter command owner must be this scene's production coordinator.");
            foreach (var button in presenter.GetComponentsInChildren<Button>(true))
                if (button.onClick.GetPersistentEventCount() != 0) errors.Add("Participant button " + button.name + " must have no persistent command listeners.");
        }
        if (coordinators.Length == 1)
        {
            var c = coordinators[0];
            if (c.SelectedRuntimeMode != MultiRoomRuntimeMode.Production || c.IsModeLockedToMock) errors.Add("Runtime Mode must be Production, without a Mock lock.");
            if (c.ProductionStage != MultiRoomProductionStage.NfcDeviceValidation) errors.Add("Production Stage must be NfcDeviceValidation.");
            if (!c.enabled || !c.gameObject.activeInHierarchy) errors.Add("Coordinator must be active and enabled.");
            if (!(c.ProductionConnectionService is MultiRoomProductionConnectionService) || !connections.Contains(c.ProductionConnectionService)) errors.Add("Connection reference must select this scene's concrete production service; mocks are rejected.");
            if (!(c.ProductionNfcService is MultiRoomNfcServiceProvider) || !providers.Contains(c.ProductionNfcService)) errors.Add("NFC reference must select this scene's concrete production service; mocks are rejected.");
        }
        foreach (var p in providers)
        {
            if (!p.enabled) errors.Add("Production NFC service must be enabled.");
        }
        foreach (var c in connections)
        {
            if (!c.enabled) errors.Add("Production connection service must be enabled.");
            var serialized = new SerializedObject(c);
            if (serialized.FindProperty("serverClient").objectReferenceValue == null || serialized.FindProperty("rfcommClient").objectReferenceValue == null) errors.Add("Production RFCOMM client references are required.");
        }
        if (errors.Count == 0) ValidateParticipantText(coordinators[0], errors);
        return errors.Distinct().ToList();
    }

    public static bool IsForbiddenParticipantText(string text)
    {
        return new[] { "MOCK", "Tap mock", "Simulate tag", "Simulate wrong tag", "UI PROTOTYPE", "Ready to simulate", "Simulate registration", "Wi-Fi sniffer Attached", "Network capture Starts with Detection" }
            .Any(term => (text ?? "").IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static void ValidateParticipantText(MultiRoomStudyCoordinator coordinator, List<string> errors)
    {
        var presenter = coordinator.GetComponent<MultiRoomPrototypeController>();
        if (presenter == null) { errors.Add("The Version A presenter is missing."); return; }
        try
        {
            coordinator.InitializeCommandFlow();
            if (!ReferenceEquals(presenter.CommandSink, coordinator)) errors.Add("Presenter command sink did not resolve to MultiRoomStudyCoordinator.");
            if (!string.IsNullOrEmpty(coordinator.ConfigurationError)) errors.Add(coordinator.ConfigurationError);
            if (!string.IsNullOrEmpty(presenter.BlockingCode)) errors.Add("Production presentation is blocked: " + presenter.BlockingCode);
            if (coordinator.ConnectionServiceType != nameof(MultiRoomProductionConnectionService)) errors.Add("Production resolved an unexpected connection service: " + coordinator.ConnectionServiceType);
            var provider = coordinator.ProductionNfcService as MultiRoomNfcServiceProvider;
            // Serialized ProductionServices start inactive. The command owner
            // activates them before its dependency audit; validate hierarchy
            // readiness after the same initialization, never before it.
            if (provider != null && !string.IsNullOrEmpty(provider.ConfigurationError)) errors.Add(provider.ConfigurationError);
            if (provider == null || !(provider.CreateInput() is AndroidNfcTagInput)) errors.Add("Production did not resolve AndroidNfcTagInput.");
            var state = presenter.State;
            state.Areas[0].IsRoi = true;
            state.TryBuildGroups(out _);
            state.StartSession(); // Local preview state only, no service calls.
            var bind = typeof(MultiRoomPrototypeController).GetMethod("BindCurrentScreen", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (PrototypeScreen screen in Enum.GetValues(typeof(PrototypeScreen)))
            {
                state.Screen = screen;
                bind.Invoke(presenter, null);
                foreach (TMP_Text label in presenter.GetComponentsInChildren<TMP_Text>(false))
                    if (IsForbiddenParticipantText(label.text)) errors.Add("Production screen " + screen + " has forbidden participant text at " + label.name + ".");
            }
        }
        catch (Exception ex) { errors.Add("Production binding failed: " + (ex.InnerException ?? ex).GetType().Name); }
        finally { coordinator.Nfc?.Dispose(); }
    }

    [MenuItem("CamDetect/Multi-Room/Build NFC Validation Development APK")]
    public static void Build()
    {
        Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
        string ordinaryProductName = PlayerSettings.productName;
        string ordinaryVersion = PlayerSettings.bundleVersion;
        int ordinaryVersionCode = PlayerSettings.Android.bundleVersionCode;
        bool ordinaryAppBundle = EditorUserBuildSettings.buildAppBundle;
        buildingValidation = true;
        try
        {
            DateTime utc = DateTime.UtcNow;
            string buildId = utc.ToString("yyyyMMddTHHmmssZ") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            int versionCode = checked((int)Math.Max((long)ordinaryVersionCode + 1,
                (long)(utc - new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds));
            if (versionCode > 2100000000) throw new BuildFailedException("Android validation versionCode exceeds the supported limit.");
            buildIdentity = new MultiRoomBuildIdentityData
            {
                build_id = buildId, git_commit = ReadGitCommit(), scene = ScenePath,
                mode = "Production", stage = "NfcDeviceValidation",
                application_id = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android),
                version_name = "nfc-validation-" + buildId, version_code = versionCode,
                apk_path = Path.GetFullPath(OutputPath), built_utc = utc.ToString("O")
            };
            PlayerSettings.productName = ProductLabel;
            PlayerSettings.bundleVersion = buildIdentity.version_name;
            PlayerSettings.Android.bundleVersionCode = buildIdentity.version_code;
            EditorUserBuildSettings.buildAppBundle = false;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = OutputPath,
                target = BuildTarget.Android,
                options = BuildOptions.Development
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("NFC validation APK failed: " + report.summary.result);
            var artifact = JsonUtility.FromJson<BuildArtifact>(JsonUtility.ToJson(buildIdentity));
            using (var stream = File.OpenRead(OutputPath))
            using (var hash = SHA256.Create())
                artifact.apk_sha256 = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            string temporarySidecar = SidecarPath + ".tmp";
            File.WriteAllText(temporarySidecar, JsonUtility.ToJson(artifact, true) + "\n", new UTF8Encoding(false));
            if (File.Exists(SidecarPath)) File.Replace(temporarySidecar, SidecarPath, null);
            else File.Move(temporarySidecar, SidecarPath);
            string evidence = "startup_scene=" + ScenePath + "\nscene_count=1\nmode=Production\nstage=NfcDeviceValidation\ndevelopment=true\nbuild_commit=" + buildIdentity.git_commit + "\nbuild_id=" + buildIdentity.build_id + "\napk_sha256=" + artifact.apk_sha256 + "\noutput=" + Path.GetFullPath(OutputPath);
            File.WriteAllText(Path.ChangeExtension(OutputPath, ".build.txt"), evidence);
            Debug.Log("[MultiRoomBuild] result=succeeded " + evidence.Replace("\n", " "));
        }
        finally
        {
            PlayerSettings.productName = ordinaryProductName;
            PlayerSettings.bundleVersion = ordinaryVersion;
            PlayerSettings.Android.bundleVersionCode = ordinaryVersionCode;
            EditorUserBuildSettings.buildAppBundle = ordinaryAppBundle;
            buildingValidation = false;
            buildIdentity = null;
        }
    }

    private static string ReadGitCommit()
    {
        string projectPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).Replace('\\', '/');
        var start = new System.Diagnostics.ProcessStartInfo("git", "-c safe.directory=\"" + projectPath + "\" rev-parse --short HEAD")
        {
            WorkingDirectory = projectPath, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        using (var process = System.Diagnostics.Process.Start(start))
        {
            string result = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            if (process.ExitCode != 0 || !System.Text.RegularExpressions.Regex.IsMatch(result, "^[0-9a-f]{7,40}$"))
                throw new BuildFailedException("The current Git commit could not be read; an unattested validation build is rejected.");
            return result;
        }
    }

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (!buildingValidation || report == null) return;
        if (scene.path != ScenePath) throw new BuildFailedException("Unexpected scene in NFC validation build: " + scene.path);
        var coordinator = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MultiRoomStudyCoordinator>(true)).Single();
        if (coordinator.RuntimeMode != MultiRoomRuntimeMode.Production || coordinator.ProductionStage != MultiRoomProductionStage.NfcDeviceValidation)
            throw new BuildFailedException("Production scene changed after validation.");
        if (scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MultiRoomBuildIdentity>(true)).Any())
            throw new BuildFailedException("Source scene must not contain a stale generated build identity.");
        var identityObject = new GameObject("Generated NFC Validation Build Identity");
        SceneManager.MoveGameObjectToScene(identityObject, scene);
        identityObject.AddComponent<MultiRoomBuildIdentity>().ConfigureForBuild(buildIdentity);
    }
}
