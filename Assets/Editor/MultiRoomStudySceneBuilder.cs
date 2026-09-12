using System;
using System.Collections.Generic;
using System.Linq;
using CamDetect.BluetoothDebug;
using CamDetect.MultiRoomPrototype;
using CamDetect.MultiRoomPrototype.Editor;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Creates the production-integration study scene as a serialized copy of the
/// accepted Version A prototype. This lives in the predefined Editor assembly
/// so it can wire both the isolated UI assembly and existing production types.
/// </summary>
public static class MultiRoomStudySceneBuilder
{
    public const string StudyScenePath = "Assets/Scenes/MultiRoomStudy.unity";
    private const string RpiIntegrationScenePath = "Assets/Scenes/RpiIntegration.unity";
    private const string ExpectedServiceUuid = "8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21";

    [MenuItem("Tools/CamDetect/Create Multi-Room Study Integration Scene")]
    public static void Build()
    {
        Scene prototype = EditorSceneManager.OpenScene(
            MultiRoomPrototypeSceneBuilder.ScenePath,
            OpenSceneMode.Single);
        if (!prototype.IsValid())
            throw new InvalidOperationException("The accepted MultiRoomPrototype scene could not be opened.");

        GameObject prototypeRoot = prototype.GetRootGameObjects()
            .FirstOrDefault(root => root.name == "MultiRoomPrototype");
        if (prototypeRoot == null)
            throw new InvalidOperationException("The accepted MultiRoomPrototype scene does not contain its Version A root.");
        UiSerializationSnapshot acceptedUi = UiSerializationSnapshot.Capture(prototypeRoot.transform);

        if (!EditorSceneManager.SaveScene(prototype, StudyScenePath, true))
            throw new InvalidOperationException("Unity could not copy MultiRoomPrototype to MultiRoomStudy.");

        Scene study = EditorSceneManager.OpenScene(StudyScenePath, OpenSceneMode.Single);
        GameObject studyRoot = study.GetRootGameObjects()
            .FirstOrDefault(root => root.name == "MultiRoomPrototype");
        if (studyRoot == null)
            throw new InvalidOperationException("The copied scene does not contain the Version A root.");
        studyRoot.name = "MultiRoomStudy";

        MultiRoomMockFlowController mock = studyRoot.GetComponentInChildren<MultiRoomMockFlowController>(true);
        if (mock == null) throw new InvalidOperationException("Prototype has no mock command owner.");
        GameObject commandObject = mock.gameObject;
        UnityEngine.Object.DestroyImmediate(mock);
        MultiRoomStudyCoordinator coordinator = commandObject.AddComponent<MultiRoomStudyCoordinator>();
        MultiRoomPrototypeController presenter = studyRoot.GetComponentInChildren<MultiRoomPrototypeController>(true);
        if (coordinator == null || presenter == null)
            throw new InvalidOperationException("The copied scene is missing its coordinator or presenter.");

        GameObject productionServices = new GameObject("ProductionServices");
        productionServices.transform.SetParent(studyRoot.transform, false);
        productionServices.AddComponent<BluetoothRfcommClient>();
        BluetoothMonitorServerClient serverClient = productionServices.AddComponent<BluetoothMonitorServerClient>();
        MultiRoomProductionConnectionService connectionService =
            productionServices.AddComponent<MultiRoomProductionConnectionService>();
        var sessionService = productionServices.AddComponent<MultiRoomProductionSessionService>();
        var serializedSession = new SerializedObject(sessionService);
        serializedSession.FindProperty("serverClient").objectReferenceValue = serverClient;
        serializedSession.ApplyModifiedPropertiesWithoutUndo();
        GameObject receiver = new GameObject(NfcBridge.ReceiverGameObjectName);
        receiver.transform.SetParent(productionServices.transform, false);
        NfcBridge bridge = receiver.AddComponent<NfcBridge>();
        MultiRoomNfcServiceProvider nfcProvider = receiver.AddComponent<MultiRoomNfcServiceProvider>();
        var serializedNfc = new SerializedObject(nfcProvider);
        serializedNfc.FindProperty("bridge").objectReferenceValue = bridge;
        serializedNfc.ApplyModifiedPropertiesWithoutUndo();

        // Seed this new scene from the frozen scene's known-good serialized
        // endpoint. Runtime overrides still load from the same PlayerPrefs keys.
        CopyExistingConnectionConfiguration(serverClient);
        serverClient.serviceUuid = ExpectedServiceUuid;
        serverClient.autoConnectOnStart = false;
        serverClient.connectBeforeRequests = true;
        serverClient.verboseLogging = false;
        productionServices.SetActive(false);

        // The dedicated study scene is a fail-closed production entry point.
        coordinator.ConfigureScene(MultiRoomRuntimeMode.Production, false, connectionService, 45f);
        var serializedCoordinator = new SerializedObject(coordinator);
        serializedCoordinator.FindProperty("productionStage").enumValueIndex = (int)MultiRoomProductionStage.NfcSessionCaptureValidation;
        serializedCoordinator.FindProperty("deviceTestRepetitions").intValue = 1;
        serializedCoordinator.FindProperty("productionNfcService").objectReferenceValue = nfcProvider;
        serializedCoordinator.ApplyModifiedPropertiesWithoutUndo();
        coordinator.ConfigureCaptureValidation(sessionService, MultiRoomProductionStudySchedule.DefaultActionsPerTarget);

        EditorUtility.SetDirty(studyRoot);
        EditorUtility.SetDirty(productionServices);
        EditorUtility.SetDirty(serverClient);
        EditorUtility.SetDirty(connectionService);
        EditorUtility.SetDirty(coordinator);
        var presenterSerialized = new SerializedObject(presenter);
        presenterSerialized.FindProperty("coordinator").objectReferenceValue = coordinator;
        presenterSerialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(presenter);

        // Opening and saving a scene copy can run layout/TMP editor callbacks.
        // Restore these known drift-prone serialized values from the accepted
        // prototype immediately before the final save. Sibling-index addresses
        // remain stable even though this builder renames the root and appends a
        // non-UI ProductionServices child.
        acceptedUi.Restore(studyRoot.transform);

        EditorSceneManager.MarkSceneDirty(study);
        if (!EditorSceneManager.SaveScene(study, StudyScenePath))
            throw new InvalidOperationException("Unity could not save MultiRoomStudy.");

        AppendDisabledBuildScene();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[Multi-room study] Created integration scene in Production/NfcSessionCaptureValidation mode; checkpoints=true actions_per_target=4; appended disabled in Build Settings.");
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            Build();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            throw;
        }
    }

    private static void AppendDisabledBuildScene()
    {
        EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
        int existingIndex = Array.FindIndex(
            scenes,
            scene => string.Equals(scene.path, StudyScenePath, StringComparison.Ordinal));
        if (existingIndex < 0)
        {
            EditorBuildSettings.scenes = scenes
                .Concat(new[] { new EditorBuildSettingsScene(StudyScenePath, false) })
                .ToArray();
            return;
        }

        // Preserve every index and flag except this scene's safety lock.
        scenes[existingIndex] = new EditorBuildSettingsScene(StudyScenePath, false);
        EditorBuildSettings.scenes = scenes;
    }

    private static void CopyExistingConnectionConfiguration(BluetoothMonitorServerClient destination)
    {
        Scene rpiScene = EditorSceneManager.OpenScene(RpiIntegrationScenePath, OpenSceneMode.Additive);
        try
        {
            BluetoothMonitorServerClient[] candidates = rpiScene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<BluetoothMonitorServerClient>(true))
                .ToArray();
            BluetoothMonitorServerClient source = candidates
                .FirstOrDefault(candidate => candidate.gameObject.name == "Managers")
                ?? candidates.SingleOrDefault();
            if (source == null)
                throw new InvalidOperationException("RpiIntegration has no unambiguous Bluetooth server client.");

            destination.rpiBluetoothMac = source.rpiBluetoothMac;
            destination.serviceUuid = source.serviceUuid;
            destination.token = source.token;
            destination.snifferInterface = source.snifferInterface;
            destination.connectTimeoutSeconds = source.connectTimeoutSeconds;
            destination.requestTimeoutSeconds = source.requestTimeoutSeconds;
        }
        finally
        {
            EditorSceneManager.CloseScene(rpiScene, true);
        }
    }

    private sealed class UiSerializationSnapshot
    {
        private readonly List<RectTransformState> rectTransforms;
        private readonly List<TextWrappingState> textComponents;

        private UiSerializationSnapshot(
            List<RectTransformState> rectTransforms,
            List<TextWrappingState> textComponents)
        {
            this.rectTransforms = rectTransforms;
            this.textComponents = textComponents;
        }

        public static UiSerializationSnapshot Capture(Transform root)
        {
            if (root == null)
                throw new ArgumentNullException(nameof(root));

            var rectStates = new List<RectTransformState>();
            foreach (RectTransform rect in root.GetComponentsInChildren<RectTransform>(true))
            {
                var serialized = new SerializedObject(rect);
                serialized.Update();
                SerializedProperty sizeDelta = RequireProperty(
                    serialized,
                    "m_SizeDelta",
                    SerializedPropertyType.Vector2,
                    RelativeHierarchyPath(root, rect.transform));
                rectStates.Add(new RectTransformState(
                    AddressOf(root, rect.transform),
                    rect.gameObject.name,
                    sizeDelta.vector2Value));
            }

            var textStates = new List<TextWrappingState>();
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                TMP_Text[] peers = text.GetComponents<TMP_Text>();
                int componentIndex = Array.IndexOf(peers, text);
                if (componentIndex < 0)
                    throw new InvalidOperationException("Could not resolve TMP component index at " +
                        RelativeHierarchyPath(root, text.transform) + ".");

                var serialized = new SerializedObject(text);
                serialized.Update();
                SerializedProperty wordWrapping = RequireProperty(
                    serialized,
                    "m_enableWordWrapping",
                    SerializedPropertyType.Boolean,
                    RelativeHierarchyPath(root, text.transform));
                textStates.Add(new TextWrappingState(
                    AddressOf(root, text.transform),
                    text.gameObject.name,
                    text.GetType().FullName,
                    componentIndex,
                    wordWrapping.boolValue));
            }

            return new UiSerializationSnapshot(rectStates, textStates);
        }

        public void Restore(Transform root)
        {
            if (root == null)
                throw new ArgumentNullException(nameof(root));

            foreach (RectTransformState state in rectTransforms)
            {
                Transform target = Resolve(root, state.Address, state.GameObjectName);
                RectTransform rect = target.GetComponent<RectTransform>();
                if (rect == null)
                    throw new InvalidOperationException("Copied Version A hierarchy lost RectTransform at " +
                        RelativeHierarchyPath(root, target) + ".");

                var serialized = new SerializedObject(rect);
                serialized.Update();
                SerializedProperty sizeDelta = RequireProperty(
                    serialized,
                    "m_SizeDelta",
                    SerializedPropertyType.Vector2,
                    RelativeHierarchyPath(root, target));
                if (sizeDelta.vector2Value.Equals(state.SizeDelta))
                    continue;

                sizeDelta.vector2Value = state.SizeDelta;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(rect);
            }

            foreach (TextWrappingState state in textComponents)
            {
                Transform target = Resolve(root, state.Address, state.GameObjectName);
                TMP_Text[] texts = target.GetComponents<TMP_Text>();
                if (state.ComponentIndex < 0 || state.ComponentIndex >= texts.Length)
                    throw new InvalidOperationException("Copied Version A hierarchy lost TMP component at " +
                        RelativeHierarchyPath(root, target) + ".");

                TMP_Text text = texts[state.ComponentIndex];
                if (!string.Equals(text.GetType().FullName, state.ComponentType, StringComparison.Ordinal))
                    throw new InvalidOperationException("Copied Version A TMP type changed at " +
                        RelativeHierarchyPath(root, target) + ". Expected " + state.ComponentType +
                        " but found " + text.GetType().FullName + ".");

                var serialized = new SerializedObject(text);
                serialized.Update();
                SerializedProperty wordWrapping = RequireProperty(
                    serialized,
                    "m_enableWordWrapping",
                    SerializedPropertyType.Boolean,
                    RelativeHierarchyPath(root, target));
                if (wordWrapping.boolValue == state.WordWrapping)
                    continue;

                wordWrapping.boolValue = state.WordWrapping;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(text);
            }
        }

        private static SerializedProperty RequireProperty(
            SerializedObject serialized,
            string propertyName,
            SerializedPropertyType expectedType,
            string context)
        {
            SerializedProperty property = serialized.FindProperty(propertyName);
            if (property == null || property.propertyType != expectedType)
                throw new InvalidOperationException("Required serialized property " + propertyName +
                    " is unavailable at " + context + ".");
            return property;
        }

        private static int[] AddressOf(Transform root, Transform target)
        {
            var reversed = new List<int>();
            Transform current = target;
            while (current != root)
            {
                if (current == null || current.parent == null)
                    throw new InvalidOperationException("UI component is not below the accepted Version A root.");
                reversed.Add(current.GetSiblingIndex());
                current = current.parent;
            }

            reversed.Reverse();
            return reversed.ToArray();
        }

        private static Transform Resolve(Transform root, int[] address, string expectedName)
        {
            Transform current = root;
            foreach (int siblingIndex in address)
            {
                if (siblingIndex < 0 || siblingIndex >= current.childCount)
                    throw new InvalidOperationException("Copied Version A hierarchy no longer matches its accepted sibling structure.");
                current = current.GetChild(siblingIndex);
            }

            if (!string.Equals(current.gameObject.name, expectedName, StringComparison.Ordinal))
                throw new InvalidOperationException("Copied Version A hierarchy changed at a captured sibling address. " +
                    "Expected " + expectedName + " but found " + current.gameObject.name + ".");
            return current;
        }

        private static string RelativeHierarchyPath(Transform root, Transform target)
        {
            if (target == root)
                return root.name;

            var names = new List<string>();
            Transform current = target;
            while (current != root)
            {
                if (current == null)
                    return "<outside-root>";
                names.Add(current.name);
                current = current.parent;
            }

            names.Add(root.name);
            names.Reverse();
            return string.Join("/", names);
        }

        private sealed class RectTransformState
        {
            public readonly int[] Address;
            public readonly string GameObjectName;
            public readonly Vector2 SizeDelta;

            public RectTransformState(int[] address, string gameObjectName, Vector2 sizeDelta)
            {
                Address = address;
                GameObjectName = gameObjectName;
                SizeDelta = sizeDelta;
            }
        }

        private sealed class TextWrappingState
        {
            public readonly int[] Address;
            public readonly string GameObjectName;
            public readonly string ComponentType;
            public readonly int ComponentIndex;
            public readonly bool WordWrapping;

            public TextWrappingState(
                int[] address,
                string gameObjectName,
                string componentType,
                int componentIndex,
                bool wordWrapping)
            {
                Address = address;
                GameObjectName = gameObjectName;
                ComponentType = componentType;
                ComponentIndex = componentIndex;
                WordWrapping = wordWrapping;
            }
        }
    }
}
