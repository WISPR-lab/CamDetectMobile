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
public sealed partial class MultiRoomNfcValidationBuild : IProcessSceneWithReport
{
    public const string ScenePath = "Assets/Scenes/MultiRoomStudy.unity";
    public const string OutputPath = "Builds/NfcValidation/CamDetect-NfcValidation-Development.apk";
    private const string ValidationCopyPath = "Assets/MultiRoomStudy.ValidationCopy.unity";
    public const string CheckpointOutputPath = "Builds/NfcCheckpointValidation/CamDetect-NfcCheckpointValidation-Development.apk";
    public const string CheckpointSidecarPath = "Builds/NfcCheckpointValidation/CamDetect-NfcCheckpointValidation-Development.build.json";
    public const string CaptureOutputPath = CheckpointOutputPath;
    public const string CaptureSidecarPath = CheckpointSidecarPath;
    public const string AnalyzedStudyOutputPath = "Builds/NfcAnalyzedStudy/CamDetect-NfcAnalyzedStudy-Development.apk";
    public const string AnalyzedStudySidecarPath = "Builds/NfcAnalyzedStudy/CamDetect-NfcAnalyzedStudy-Development.build.json";
    private static bool localBuild;
    private static bool analyzedBuild;
    private static bool captureBuild => !localBuild;
    private static MultiRoomProductionStage ExpectedStage => analyzedBuild ? MultiRoomProductionStage.NfcAnalyzedStudy : captureBuild ? MultiRoomProductionStage.NfcSessionCaptureValidation : MultiRoomProductionStage.NfcDeviceValidation;
    private static bool buildingValidation;

    [MenuItem("CamDetect/Multi-Room/Build NFC Capture Validation APK")]
    public static void BuildCapture() => BuildCheckpoint();

    [MenuItem("CamDetect/Multi-Room/Build NFC Checkpoint Validation APK")]
    public static void BuildCheckpoint()
    { localBuild = false; analyzedBuild = false; BuildSelected(); }

    [MenuItem("CamDetect/Multi-Room/Build NFC Analyzed Study APK")]
    public static void BuildAnalyzedStudy()
    { localBuild = false; analyzedBuild = true; try { BuildSelected(); } finally { analyzedBuild = false; } }

    [MenuItem("CamDetect/Multi-Room/Validate NFC Analyzed Study Build")]
    public static void ValidateAnalyzedStudy()
    { localBuild = false; analyzedBuild = true; try { Validate(); } finally { analyzedBuild = false; } }

    public static List<string> ValidateAnalyzedScene(Scene scene)
    { localBuild = false; analyzedBuild = true; try { return ValidateScene(scene); } finally { analyzedBuild = false; } }

    [MenuItem("CamDetect/Multi-Room/Validate NFC Capture Validation Build")]
    public static void ValidateCapture() => ValidateCheckpoint();

    [MenuItem("CamDetect/Multi-Room/Validate NFC Checkpoint Validation Build")]
    public static void ValidateCheckpoint()
    { localBuild = false; analyzedBuild = false; Validate(); }

    [MenuItem("CamDetect/Multi-Room/Validate Local NFC Device Build")]
    public static void ValidateDevice()
    { localBuild = true; analyzedBuild = false; try { Validate(); } finally { localBuild = false; } }

    private static void ConfigureBuildScene(Scene scene)
    {
        // Profiles are selected only in the validation/build copy. The authored
        // scene and existing capture/checkpoint APK remain the smoke workflow.
        if (captureBuild && !analyzedBuild) return;
        var roots = scene.GetRootGameObjects();
        var coordinator = roots.SelectMany(r => r.GetComponentsInChildren<MultiRoomStudyCoordinator>(true)).Single();
        var serialized = new SerializedObject(coordinator);
        if (analyzedBuild)
        {
            if (coordinator.SelectedRuntimeMode != MultiRoomRuntimeMode.Production || coordinator.IsModeLockedToMock ||
                coordinator.ProductionStage != MultiRoomProductionStage.NfcSessionCaptureValidation)
                throw new BuildFailedException("Analyzed study source must be the valid Production checkpoint scene.");
            serialized.FindProperty("productionStage").enumValueIndex = (int)MultiRoomProductionStage.NfcAnalyzedStudy;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return;
        }
        serialized.FindProperty("productionStage").enumValueIndex = (int)MultiRoomProductionStage.NfcDeviceValidation;
        serialized.FindProperty("productionSessionService").objectReferenceValue = null;
        serialized.FindProperty("deviceTestRepetitions").intValue = 1;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        foreach (var service in roots.SelectMany(r => r.GetComponentsInChildren<MultiRoomProductionSessionService>(true)))
            UnityEngine.Object.DestroyImmediate(service);
    }

    private static MultiRoomBuildIdentityData buildIdentity;
    public const string SidecarPath = "Builds/NfcValidation/CamDetect-NfcValidation-Development.build.json";
    public const string ProductLabel = "CamDetect NFC Validation";

    [Serializable]
    private sealed class BuildArtifact : MultiRoomBuildIdentityData
    {
        public string apk_sha256;
        public string source_manifest_path;
    }
    public int callbackOrder => 100;

    [MenuItem("CamDetect/Multi-Room/Validate Production Device Build")]
    public static void Validate()
    {
        List<string> errors = ValidatePath(ScenePath);
        if (errors.Count != 0) throw new BuildFailedException("Production device validation failed:\n" + string.Join("\n", errors));
        Debug.Log("[MultiRoomBuild] validator=passed scene=" + ScenePath + " mode=Production stage=" + ExpectedStage + " checkpoints=" + captureBuild.ToString().ToLowerInvariant() + " analyzed_study=" + analyzedBuild.ToString().ToLowerInvariant());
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
            ConfigureBuildScene(scene);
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
            if (analyzedBuild && (presenter.SpaceGraph == null || presenter.GetComponentsInChildren<MultiRoomSpaceGraphView>(true).Length != 1))
                errors.Add("Analyzed study requires one serialized full space graph with the Version A presenter binding.");
            if (!presenter.enabled || !presenter.gameObject.activeInHierarchy) errors.Add("The shared presenter must be active and enabled.");
            if (coordinators.Length == 1 && presenter.Coordinator != coordinators[0]) errors.Add("The serialized presenter command owner must be this scene's production coordinator.");
            foreach (var button in presenter.GetComponentsInChildren<Button>(true))
                if (button.onClick.GetPersistentEventCount() != 0) errors.Add("Participant button " + button.name + " must have no persistent command listeners.");
        }
        if (coordinators.Length == 1)
        {
            var c = coordinators[0];
            if (c.SelectedRuntimeMode != MultiRoomRuntimeMode.Production || c.IsModeLockedToMock) errors.Add("Runtime Mode must be Production, without a Mock lock.");
            if (c.ProductionStage != ExpectedStage) errors.Add("Unexpected Production Stage: " + c.ProductionStage);
            if (captureBuild && (!(c.ProductionSessionService is MultiRoomProductionSessionService) || roots.SelectMany(r => r.GetComponentsInChildren<MultiRoomProductionSessionService>(true)).Count() != 1)) errors.Add("Exactly one concrete production capture session service is required.");
            if (captureBuild && (!c.CheckpointSchedulingEnabled || c.CaptureRepetitions != MultiRoomProductionStudySchedule.DefaultActionsPerTarget || c.CaptureRepetitionOverrideActive)) errors.Add("Checkpoint validation requires checkpoints enabled and the production default of four actions per target without a development override.");
            if (analyzedBuild && !c.AnalyzedStudyEnabled) errors.Add("Analyzed study requires the adaptive scheduler and negotiated analysis capability.");
            if (analyzedBuild)
            {
                var schedule = new SerializedObject(c);
                if (schedule.FindProperty("endPadding").floatValue != MultiRoomAnalyzedStudyBuildProfile.EndPaddingSeconds ||
                    schedule.FindProperty("postActionAlgoDelay").floatValue != MultiRoomAnalyzedStudyBuildProfile.PostActionDelaySeconds)
                    errors.Add("Analyzed study observation delays must match its attested timing profile.");
            }
            if (captureBuild && c.ProductionSessionService is MultiRoomProductionSessionService sessionService)
            {
                var session = new SerializedObject(sessionService);
                if (!sessionService.enabled || !(session.FindProperty("serverClient").objectReferenceValue is BluetoothMonitorServerClient)) errors.Add("Production capture session must have an enabled real RFCOMM server binding.");
            }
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
        if (captureBuild)
            foreach (string file in new[] { "Assets/Scripts/MultiRoomPrototype/MultiRoomCaptureSession.cs", "Assets/Scripts/MultiRoomPrototype/MultiRoomCaptureSafety.cs", "Assets/Scripts/MultiRoomPrototype/MultiRoomCaptureOutbox.cs", "Assets/Scripts/MultiRoomStudy/MultiRoomProductionSessionService.cs" })
                foreach (string forbidden in new[] { "\"session.create\"", "\"session.upload_action\"", "\"session.analyze\"", "\"session.results\"", "\"multiroom.session.analyze\"", "\"multiroom.session.results\"", "\"analysis.warmup\"" })
                    if (File.ReadAllText(file).Contains(forbidden)) errors.Add("Forbidden capture runtime operation in " + file);
        if (errors.Count == 0) ValidateParticipantText(coordinators[0], errors);
        return errors.Distinct().ToList();
    }

    public static bool IsForbiddenParticipantText(string text)
    {
        return new[] { "MOCK", "Tap mock", "Simulate tag", "Simulate wrong tag", "UI PROTOTYPE", "Ready to simulate", "Simulate registration", "Wi-Fi sniffer Attached", "Network capture Starts with Detection" }
            .Any(term => (text ?? "").IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    public static bool IsForbiddenCaptureText(string text)
    {
        return new[] { "LOCAL TEST COMPLETE", "NFC device validation completed", "No server session", "Results remain in memory only." }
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
                    if (IsForbiddenParticipantText(label.text) || (captureBuild && IsForbiddenCaptureText(label.text))) errors.Add("Production screen " + screen + " has forbidden participant text at " + label.name + ".");
            }
        }
        catch (Exception ex) { errors.Add("Production binding failed: " + (ex.InnerException ?? ex).GetType().Name); }
        finally { coordinator.Nfc?.Dispose(); }
    }

    [MenuItem("CamDetect/Multi-Room/Build Local NFC Device Validation APK")]
    public static void Build()
    { localBuild = true; analyzedBuild = false; try { BuildSelected(); } finally { localBuild = false; } }

    private static void BuildSelected()
    {
        if (analyzedBuild) { RunAnalyzedLifecycle(false, null); return; }
        Validate();
        string output = analyzedBuild ? AnalyzedStudyOutputPath : captureBuild ? CheckpointOutputPath : OutputPath;
        string sidecar = analyzedBuild ? AnalyzedStudySidecarPath : captureBuild ? CheckpointSidecarPath : SidecarPath;
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        string ordinaryProductName = PlayerSettings.productName;
        string ordinaryVersion = PlayerSettings.bundleVersion;
        int ordinaryVersionCode = PlayerSettings.Android.bundleVersionCode;
        bool ordinaryAppBundle = EditorUserBuildSettings.buildAppBundle;
        UnityEngine.Object[] ordinaryPreloadedAssets = analyzedBuild ? PlayerSettings.GetPreloadedAssets() : null;
        if (analyzedBuild) AssetDatabase.SaveAssets();
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        MultiRoomSourceProvenance.Manifest source = analyzedBuild ? MultiRoomSourceProvenance.CapturePair(projectRoot) : null;
        string sourceJson = source == null ? null : JsonUtility.ToJson(source, true) + "\n";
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
                mode = "Production", stage = ExpectedStage.ToString(),
                checkpoints = captureBuild,
                build_profile = "stage=" + ExpectedStage + " checkpoints=" + captureBuild.ToString().ToLowerInvariant() + " actions_per_target=" + (captureBuild ? "4" : "1"),
                application_id = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android),
                version_name = (analyzedBuild ? "nfc-analyzed-study-" : captureBuild ? "nfc-checkpoint-validation-" : "nfc-validation-") + buildId, version_code = versionCode,
                apk_path = Path.GetFullPath(output), built_utc = utc.ToString("O")
            };
            if (analyzedBuild) MultiRoomAnalyzedStudyBuildProfile.Apply(buildIdentity);
            if (source != null)
            {
                buildIdentity.source_fingerprint = source.mobile.fingerprint;
                buildIdentity.source_manifest_sha256 = MultiRoomSourceProvenance.Hash(new UTF8Encoding(false).GetBytes(sourceJson));
                buildIdentity.compatible_server_head = source.compatible_server.head;
                buildIdentity.compatible_server_fingerprint = source.compatible_server.fingerprint;
            }
            PlayerSettings.productName = analyzedBuild ? "CamDetect NFC Analyzed Study" : captureBuild ? "CamDetect NFC Checkpoint Validation" : ProductLabel;
            PlayerSettings.bundleVersion = buildIdentity.version_name;
            PlayerSettings.Android.bundleVersionCode = buildIdentity.version_code;
            EditorUserBuildSettings.buildAppBundle = false;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = output,
                target = BuildTarget.Android,
                options = BuildOptions.Development
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("NFC validation APK failed: " + report.summary.result);
            // Restore the intentional build-only PlayerSettings before comparing
            // source bytes. Any other changed input invalidates this attestation.
            PlayerSettings.productName = ordinaryProductName;
            PlayerSettings.bundleVersion = ordinaryVersion;
            PlayerSettings.Android.bundleVersionCode = ordinaryVersionCode;
            EditorUserBuildSettings.buildAppBundle = ordinaryAppBundle;
            if (source != null) RestoreAnalyzedBuildSettings(ordinaryProductName, ordinaryVersion,
                ordinaryVersionCode, ordinaryAppBundle, ordinaryPreloadedAssets);
            if (source != null) MultiRoomSourceProvenance.RequireUnchanged(source, MultiRoomSourceProvenance.CapturePair(projectRoot));
            var artifact = JsonUtility.FromJson<BuildArtifact>(JsonUtility.ToJson(buildIdentity));
            if (source != null)
            {
                artifact.source_manifest_path = Path.GetFileName(Path.ChangeExtension(output, ".sources.json"));
                File.WriteAllText(Path.ChangeExtension(output, ".sources.json"), sourceJson, new UTF8Encoding(false));
            }
            using (var stream = File.OpenRead(output))
            using (var hash = SHA256.Create())
                artifact.apk_sha256 = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            string temporarySidecar = sidecar + ".tmp";
            File.WriteAllText(temporarySidecar, JsonUtility.ToJson(artifact, true) + "\n", new UTF8Encoding(false));
            if (File.Exists(sidecar)) File.Replace(temporarySidecar, sidecar, null);
            else File.Move(temporarySidecar, sidecar);
            string evidence = "startup_scene=" + ScenePath + "\nscene_count=1\nmode=Production\nstage=" + ExpectedStage + "\ncheckpoints=" + captureBuild.ToString().ToLowerInvariant() + "\ndevelopment=true\nbuild_commit=" + buildIdentity.git_commit + "\nbuild_id=" + buildIdentity.build_id + "\napk_sha256=" + artifact.apk_sha256 + "\noutput=" + Path.GetFullPath(output);
            if (analyzedBuild) evidence += "\nanalyzed_study=true\nbuild_profile=" + buildIdentity.build_profile;
            if (source != null) evidence += "\nsource_fingerprint=" + buildIdentity.source_fingerprint + "\ncompatible_server_fingerprint=" + buildIdentity.compatible_server_fingerprint;
            File.WriteAllText(Path.ChangeExtension(output, ".build.txt"), evidence);
            Debug.Log("[MultiRoomBuild] result=succeeded " + evidence.Replace("\n", " "));
        }
        finally
        {
            PlayerSettings.productName = ordinaryProductName;
            PlayerSettings.bundleVersion = ordinaryVersion;
            PlayerSettings.Android.bundleVersionCode = ordinaryVersionCode;
            EditorUserBuildSettings.buildAppBundle = ordinaryAppBundle;
            if (source != null) RestoreAnalyzedBuildSettings(ordinaryProductName, ordinaryVersion,
                ordinaryVersionCode, ordinaryAppBundle, ordinaryPreloadedAssets);
            buildingValidation = false;
            buildIdentity = null;
        }
    }

    public static void RestoreAnalyzedBuildSettings(string product, string version, int versionCode,
        bool appBundle, UnityEngine.Object[] preloadedAssets)
    {
        PlayerSettings.productName = product;
        PlayerSettings.bundleVersion = version;
        PlayerSettings.Android.bundleVersionCode = versionCode;
        EditorUserBuildSettings.buildAppBundle = appBundle;
        // XR build callbacks temporarily append loader/settings assets. Restore
        // this build-owned list and flush restored settings before hashing disk.
        // Other settings remain untouched so their changes still reject provenance.
        PlayerSettings.SetPreloadedAssets(preloadedAssets);
        AssetDatabase.SaveAssets();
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
        try { ProcessValidationScene(scene, report); }
        catch (Exception ex) { analyzedTrace?.LatchCallbackFailure(ex); throw; }
    }
    private static void ProcessValidationScene(Scene scene, BuildReport report)
    {
        ObserveAnalyzedBuildBoundary("E-scene-processing", "Before existing project scene/identity callback", true);
        if (analyzedTrace != null)
        {
            analyzedTrace.VerifyGenerated();
            buildIdentity = Newtonsoft.Json.JsonConvert.DeserializeObject<MultiRoomBuildIdentityData>(File.ReadAllText(GeneratedIdentityPath));
        }
        if (scene.path != ScenePath) throw new BuildFailedException("Unexpected scene in NFC validation build: " + scene.path);
        ConfigureBuildScene(scene);
        var coordinator = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MultiRoomStudyCoordinator>(true)).Single();
        if (coordinator.SelectedRuntimeMode != MultiRoomRuntimeMode.Production || coordinator.IsModeLockedToMock || coordinator.ProductionStage != ExpectedStage)
            throw new BuildFailedException("Production scene changed after validation.");
        if (captureBuild && (!coordinator.CheckpointSchedulingEnabled || coordinator.CaptureRepetitions != 4 || coordinator.CaptureRepetitionOverrideActive || !(coordinator.ProductionSessionService is MultiRoomProductionSessionService)))
            throw new BuildFailedException("Checkpoint scheduling or production session binding changed after validation.");
        if (analyzedBuild && (!coordinator.AnalyzedStudyEnabled || !MultiRoomAnalyzedStudyBuildProfile.Matches(buildIdentity)))
            throw new BuildFailedException("Analyzed study schedule or identity changed after validation.");
        if (scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MultiRoomBuildIdentity>(true)).Any())
            throw new BuildFailedException("Source scene must not contain a stale generated build identity.");
        var identityObject = new GameObject("Generated NFC Validation Build Identity");
        SceneManager.MoveGameObjectToScene(identityObject, scene);
        identityObject.AddComponent<MultiRoomBuildIdentity>().ConfigureForBuild(buildIdentity);
    }
}
