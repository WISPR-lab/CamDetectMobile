using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomStudySceneBoundaryTests
    {
        private const string PrototypeScenePath = "Assets/Scenes/MultiRoomPrototype.unity";
        private const string StudyScenePath = "Assets/Scenes/MultiRoomStudy.unity";
        private const string RpiIntegrationScenePath = "Assets/Scenes/RpiIntegration.unity";
        private const string ExpectedServiceUuid = "8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21";
        private const string PresenterSourcePath =
            "Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeController.cs";
        private const string ProductionPreflightSourcePath =
            "Assets/Scripts/MultiRoomStudy/MultiRoomProductionConnectionService.cs";
        private const string FrozenRpiIntegrationSha256 =
            "76A8CB787906A102B70D32C2418446B290E5063AD1EE2784D8E4BE2DDB51EA09";

        [TearDown]
        public void CloseSerializedScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void PrototypeScenePinsCoordinatorToMockMode()
        {
            MultiRoomFlowControllerCore coordinator = OpenCoordinator(PrototypeScenePath);
            var serialized = new SerializedObject(coordinator);
            SerializedProperty runtimeMode = RequiredProperty(serialized, "runtimeMode");
            SerializedProperty lockToMock = RequiredProperty(serialized, "lockRuntimeModeToMock");

            Assert.AreEqual(SerializedPropertyType.Enum, runtimeMode.propertyType);
            Assert.AreEqual((int)MultiRoomRuntimeMode.Mock, runtimeMode.enumValueIndex);
            Assert.IsTrue(lockToMock.boolValue,
                "The accepted MultiRoomPrototype scene must remain permanently pinned to Mock mode.");
            Assert.AreEqual(MultiRoomRuntimeMode.Mock, coordinator.RuntimeMode);
            Assert.IsTrue(coordinator.IsModeLockedToMock);
        }

        [Test]
        public void StudySceneHasAnExplicitUnlockedSerializableRuntimeMode()
        {
            MultiRoomFlowControllerCore coordinator = OpenCoordinator(StudyScenePath);
            var serialized = new SerializedObject(coordinator);
            SerializedProperty runtimeMode = RequiredProperty(serialized, "runtimeMode");
            SerializedProperty lockToMock = RequiredProperty(serialized, "lockRuntimeModeToMock");

            Assert.AreEqual(SerializedPropertyType.Enum, runtimeMode.propertyType);
            CollectionAssert.AreEqual(
                new[] { nameof(MultiRoomRuntimeMode.Mock), nameof(MultiRoomRuntimeMode.Production) },
                runtimeMode.enumDisplayNames,
                "Both explicit study runtime modes must remain Unity-serializable choices.");
            Assert.AreEqual((int)MultiRoomRuntimeMode.Production, runtimeMode.enumValueIndex,
                "MultiRoomStudy is the explicit Production device-validation entry point.");
            Assert.IsFalse(lockToMock.boolValue,
                "MultiRoomStudy must permit an explicit Mock/Production selection.");
            Assert.IsFalse(coordinator.IsModeLockedToMock);
        }

        [Test]
        public void StudySceneWiresAnInactiveProductionProviderToTheExistingClients()
        {
            MultiRoomFlowControllerCore coordinator = OpenCoordinator(StudyScenePath);
            MonoBehaviour provider = coordinator.ProductionConnectionService;

            Assert.IsNotNull(provider, "MultiRoomStudy must serialize its production connection provider.");
            Assert.IsInstanceOf<IMultiRoomConnectionService>(provider,
                "The serialized provider must implement the UI assembly's connection-service boundary.");
            Assert.AreEqual("MultiRoomProductionConnectionService", provider.GetType().Name);
            Assert.AreEqual("ProductionServices", provider.gameObject.name);
            Assert.IsFalse(provider.gameObject.activeSelf,
                "Production services stay inert until the coordinator validates and activates them.");

            Component rfcommClient = RequiredComponentByTypeName(provider.gameObject, "BluetoothRfcommClient");
            Component serverClient = RequiredComponentByTypeName(provider.gameObject, "BluetoothMonitorServerClient");
            var providerSerialized = new SerializedObject(provider);
            Assert.AreSame(rfcommClient, RequiredProperty(providerSerialized, "rfcommClient").objectReferenceValue);
            Assert.AreSame(serverClient, RequiredProperty(providerSerialized, "serverClient").objectReferenceValue);

            Assert.AreEqual(ExpectedServiceUuid, ReadPublicField<string>(serverClient, "serviceUuid"));
            Assert.IsFalse(ReadPublicField<bool>(serverClient, "autoConnectOnStart"));
            Assert.IsTrue(ReadPublicField<bool>(serverClient, "connectBeforeRequests"));
            Assert.IsFalse(ReadPublicField<bool>(serverClient, "verboseLogging"));
            Assert.IsFalse(string.IsNullOrWhiteSpace(ReadPublicField<string>(serverClient, "rpiBluetoothMac")),
                "The integration scene needs a usable fresh-install endpoint, not only an optional PlayerPrefs override.");

            Scene rpiScene = EditorSceneManager.OpenScene(RpiIntegrationScenePath, OpenSceneMode.Additive);
            try
            {
                Component source = rpiScene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Component>(true))
                    .Single(component => component.GetType().Name == "BluetoothMonitorServerClient");
                foreach (string field in new[]
                         {
                             "rpiBluetoothMac", "serviceUuid", "token", "snifferInterface",
                             "connectTimeoutSeconds", "requestTimeoutSeconds"
                         })
                {
                    Assert.AreEqual(ReadPublicField<object>(source, field), ReadPublicField<object>(serverClient, field),
                        $"MultiRoomStudy must seed '{field}' from the frozen one-room connection configuration.");
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(rpiScene, true);
            }
        }

        [Test]
        public void ProductionPresenterHasNoParticipantVisibleMockCopyOnAnyScreen()
        {
            MultiRoomFlowControllerCore coordinator = OpenCoordinator(StudyScenePath);
            MonoBehaviour provider = coordinator.ProductionConnectionService;
            coordinator.ConfigureScene(MultiRoomRuntimeMode.Production, false, provider);

            MultiRoomPrototypeController presenter = coordinator.GetComponent<MultiRoomPrototypeController>();
            Assert.IsNotNull(presenter);
            presenter.InitializePresentation();
            coordinator.InitializeCommandFlow();

            MultiRoomPrototypeState state = presenter.State;
            foreach (PrototypeArea area in state.Areas)
            {
                area.IsRegistered = true;
                area.TagId = "TEST | " + area.Id;
            }
            state.Areas[0].IsRoi = true;
            state.Areas[1].IsRoi = true;
            Assert.IsTrue(state.TryBuildGroups(out string error), error);
            state.StartSession();

            foreach (PrototypeScreen screen in Enum.GetValues(typeof(PrototypeScreen)))
            {
                state.Screen = screen;
                coordinator.RefreshPresentation();

                TMP_Text[] visibleTexts = presenter.GetComponentsInChildren<TMP_Text>(false)
                    .Where(text => text.gameObject.activeInHierarchy && !string.IsNullOrWhiteSpace(text.text))
                    .ToArray();
                foreach (TMP_Text visibleText in visibleTexts)
                {
                    Assert.IsFalse(
                        visibleText.text.IndexOf("mock", StringComparison.OrdinalIgnoreCase) >= 0,
                        $"Production screen {screen} exposes mock copy at " +
                        $"'{GetHierarchyPath(visibleText.transform)}': {visibleText.text}");
                }
            }
        }

        [Test]
        public void PresenterSourceHasNoDirectProductionTransportDependencies()
        {
            string source = ReadAssetText(PresenterSourcePath);

            foreach (string forbidden in new[]
                     {
                         "BluetoothRfcommClient",
                         "AndroidJavaObject",
                         "TimerManager",
                         "using CamDetect.MultiRoomStudy",
                         "MultiRoomProductionConnectionService",
                         "MultiRoomPrototypeAdapterFactory",
                         "MultiRoomActionMethodServiceFactory",
                         "MultiRoomMockConnectionService",
                         "RegisterArea",
                         "new MultiRoomStudyCoordinator"
                     })
            {
                StringAssert.DoesNotContain(forbidden, source,
                    $"The Version A presenter crossed the production boundary through '{forbidden}'.");
            }
        }

        [Test]
        public void ProductionPreflightUsesReadOnlyConnectionAndStatusOperationsOnly()
        {
            string source = ReadAssetText(ProductionPreflightSourcePath);

            AssertSourceInvokes(source, "EnsureConnected");
            AssertSourceInvokes(source, "ServerInfo");
            AssertSourceInvokes(source, "SnifferStatus");
            StringAssert.Contains("CamDetectRfcommDebug", source,
                "The preflight must validate the expected detection-server service identity.");
            StringAssert.Contains("8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21", source,
                "The preflight must validate the shared Bluetooth Classic RFCOMM UUID.");

            foreach (string forbiddenCall in new[]
                     {
                         "Health",
                         "Ping",
                         "Echo",
                         "BinarySha256",
                         "AnalysisWarmup",
                         "Close",
                         "SendRequest",
                         "CreateSession",
                         "StartSniffer",
                         "StartSniffing",
                         "StopSniffer",
                         "StopSniffing",
                         "UploadActionSignal",
                         "UploadActionBinary",
                         "Analyze",
                         "AnalyzeSession",
                         "GetResults",
                         "DebugFiles",
                         "PollResultsUntilReady",
                         "StartCapture",
                         "StopCapture",
                         "StartSession",
                         "StopOrFinalizeSession",
                         "StartAction",
                         "FinishAction"
                     })
            {
                Assert.IsFalse(SourceInvokes(source, forbiddenCall),
                    $"Connection preflight must not invoke the production operation '{forbiddenCall}'.");
            }

            foreach (string forbiddenOperation in new[]
                     {
                         "\"sniffer.start\"",
                         "\"sniffer.stop\"",
                         "\"session.create\"",
                         "\"session.upload_action\"",
                         "\"session.analyze\"",
                         "\"session.results\"",
                         "\"session.debug_files\""
                     })
            {
                StringAssert.DoesNotContain(forbiddenOperation, source,
                    $"Connection preflight must not issue the mutating or analysis operation {forbiddenOperation}.");
            }
        }

        [Test]
        public void RpiIntegrationSceneRemainsByteForByteFrozen()
        {
            Assert.AreEqual(
                FrozenRpiIntegrationSha256,
                ComputeSha256(RpiIntegrationScenePath),
                "RpiIntegration.unity changed even though this integration is isolated to MultiRoomStudy.");
        }

        [Test]
        public void BuildSettingsPreserveExistingOrderAndAppendDisabledStudyScene()
        {
            EditorBuildSettingsScene[] originalScenes = EditorBuildSettings.scenes;
            string settingsPath = AssetAbsolutePath("ProjectSettings/EditorBuildSettings.asset");
            byte[] originalBytes = File.ReadAllBytes(settingsPath);
            string[] expectedPaths =
            {
                PrototypeScenePath,
                "Assets/Scenes/NfcTagTest.unity",
                RpiIntegrationScenePath,
                "Assets/Scenes/BluetoothRfcommDebug.unity",
                StudyScenePath
            };
            bool[] expectedEnabled = { true, false, true, false, false };
            string[] frozenGuids =
            {
                "f436ade125c947f8ada0625836bc8154",
                "d5b0fa0b4a9a4b808c0bca27deaa4ed9",
                "bef81c12b3fff7b41a39d511f45a678b",
                "505df8f214d1edc43ae8ce10aac89cf3"
            };

            Type builder = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("MultiRoomStudySceneBuilder"))
                .First(type => type != null);
            MethodInfo append = builder.GetMethod("AppendDisabledBuildScene", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(append);
            try
            {
                // Exercise the builder against an isolated fixture; participant
                // and developer build choices are not repository invariants.
                EditorBuildSettings.scenes = expectedPaths.Take(expectedPaths.Length - 1)
                    .Select((path, index) => new EditorBuildSettingsScene(path, expectedEnabled[index])).ToArray();
                append.Invoke(null, null);
                for (int pass = 0; pass < 2; pass++)
                {
                    EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
                    Assert.AreEqual(expectedPaths.Length, scenes.Length,
                        "MultiRoomStudy must be appended once without removing or reordering existing build scenes.");
                    for (int index = 0; index < expectedPaths.Length; index++)
                    {
                        Assert.AreEqual(expectedPaths[index], scenes[index].path, $"Build scene path at index {index}");
                        Assert.AreEqual(expectedEnabled[index], scenes[index].enabled, $"Build scene enabled flag at index {index}");
                    }
                    if (pass == 0)
                    {
                        // An already-present Study scene keeps its index and is
                        // disabled without changing any other scene's flags.
                        scenes[scenes.Length - 1] = new EditorBuildSettingsScene(StudyScenePath, true);
                        EditorBuildSettings.scenes = scenes;
                        append.Invoke(null, null);
                    }
                }
            }
            finally
            {
                // Restore both Unity's in-memory selection and the exact user
                // file, including unrelated settings and original formatting.
                EditorBuildSettings.scenes = originalScenes;
                File.WriteAllBytes(settingsPath, originalBytes);
            }

            for (int index = 0; index < frozenGuids.Length; index++)
            {
                Assert.AreEqual(frozenGuids[index], AssetDatabase.AssetPathToGUID(expectedPaths[index]),
                    $"The preexisting scene asset at build index {index} was replaced.");
            }

            Assert.IsFalse(string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(StudyScenePath)),
                "MultiRoomStudy.unity must be a real serialized scene asset.");
        }

        [Test]
        public void StudyScenePreservesAcceptedPrototypeSizeAndWrappingSerialization()
        {
            Scene prototype = EditorSceneManager.OpenScene(PrototypeScenePath, OpenSceneMode.Single);
            UiSemanticSnapshot expected = CaptureDriftProneUiSemantics(prototype, "MultiRoomPrototype");

            Scene study = EditorSceneManager.OpenScene(StudyScenePath, OpenSceneMode.Single);
            GameObject studyRoot = study.GetRootGameObjects().Single(candidate => candidate.name == "MultiRoomStudy");
            var presenter = studyRoot.GetComponentsInChildren<MultiRoomPrototypeController>(true).Single();
            var graphs = studyRoot.GetComponentsInChildren<MultiRoomSpaceGraphView>(true);
            Assert.AreEqual(1, graphs.Length, "The authorized additive graph must remain one reusable view.");
            Assert.AreSame(graphs[0], presenter.SpaceGraph, "The graph must have its actual serialized presenter binding.");
            Transform graphRoot = graphs[0].transform;
            Assert.AreSame(presenter.Screens.Single(screen => screen.Screen == PrototypeScreen.Connections).Content,
                graphRoot.parent, "The authored graph belongs to connection review; runtime placement is presentation-only.");
            Assert.AreEqual(graphRoot.parent.childCount - 1, graphRoot.GetSiblingIndex(),
                "Append the new graph so every original Version A sibling address remains unchanged.");
            // Exclude only this explicitly bound additive subtree. All legacy addresses, sizes
            // and TMP wrapping values below remain checked exactly against the accepted scene.
            UiSemanticSnapshot actual = CaptureDriftProneUiSemantics(study, "MultiRoomStudy", graphRoot);

            CollectionAssert.AreEquivalent(
                expected.SizeDeltas.Keys,
                actual.SizeDeltas.Keys,
                "The production study copy must retain every accepted Version A RectTransform address.");
            foreach (KeyValuePair<string, Vector2> pair in expected.SizeDeltas)
            {
                Assert.AreEqual(pair.Value, actual.SizeDeltas[pair.Key],
                    $"RectTransform.m_SizeDelta drifted at sibling address {pair.Key}.");
            }

            CollectionAssert.AreEquivalent(
                expected.WordWrapping.Keys,
                actual.WordWrapping.Keys,
                "The production study copy must retain every accepted Version A TMP component address.");
            foreach (KeyValuePair<string, bool> pair in expected.WordWrapping)
            {
                Assert.AreEqual(pair.Value, actual.WordWrapping[pair.Key],
                    $"TMP_Text.m_enableWordWrapping drifted at sibling address {pair.Key}.");
            }
        }

        private static UiSemanticSnapshot CaptureDriftProneUiSemantics(Scene scene, string rootName, Transform excludedGraph = null)
        {
            GameObject root = scene.GetRootGameObjects().Single(candidate => candidate.name == rootName);
            var sizeDeltas = new Dictionary<string, Vector2>(StringComparer.Ordinal);
            foreach (RectTransform rect in root.GetComponentsInChildren<RectTransform>(true))
            {
                if (excludedGraph != null && (rect.transform == excludedGraph || rect.transform.IsChildOf(excludedGraph))) continue;
                var serialized = new SerializedObject(rect);
                serialized.Update();
                SerializedProperty property = RequiredProperty(serialized, "m_SizeDelta");
                Assert.AreEqual(SerializedPropertyType.Vector2, property.propertyType,
                    $"Unexpected m_SizeDelta type at {GetHierarchyPath(rect.transform)}.");
                sizeDeltas.Add(SiblingAddress(root.transform, rect.transform) + "|RectTransform", property.vector2Value);
            }

            var wordWrapping = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (excludedGraph != null && text.transform.IsChildOf(excludedGraph)) continue;
                TMP_Text[] peers = text.GetComponents<TMP_Text>();
                int componentIndex = Array.IndexOf(peers, text);
                Assert.GreaterOrEqual(componentIndex, 0, GetHierarchyPath(text.transform));

                var serialized = new SerializedObject(text);
                serialized.Update();
                SerializedProperty property = RequiredProperty(serialized, "m_enableWordWrapping");
                Assert.AreEqual(SerializedPropertyType.Boolean, property.propertyType,
                    $"Unexpected m_enableWordWrapping type at {GetHierarchyPath(text.transform)}.");
                string key = SiblingAddress(root.transform, text.transform) + "|TMP|" +
                    text.GetType().FullName + "|" + componentIndex;
                wordWrapping.Add(key, property.boolValue);
            }

            return new UiSemanticSnapshot(sizeDeltas, wordWrapping);
        }

        private static string SiblingAddress(Transform root, Transform target)
        {
            var reversed = new List<int>();
            Transform current = target;
            while (current != root)
            {
                Assert.IsNotNull(current);
                Assert.IsNotNull(current.parent,
                    $"{GetHierarchyPath(target)} is not below the expected Version A root.");
                reversed.Add(current.GetSiblingIndex());
                current = current.parent;
            }

            reversed.Reverse();
            return reversed.Count == 0 ? "<root>" : string.Join("/", reversed);
        }

        private sealed class UiSemanticSnapshot
        {
            public readonly Dictionary<string, Vector2> SizeDeltas;
            public readonly Dictionary<string, bool> WordWrapping;

            public UiSemanticSnapshot(
                Dictionary<string, Vector2> sizeDeltas,
                Dictionary<string, bool> wordWrapping)
            {
                SizeDeltas = sizeDeltas;
                WordWrapping = wordWrapping;
            }
        }

        private static MultiRoomFlowControllerCore OpenCoordinator(string scenePath)
        {
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath),
                $"Required serialized scene does not exist: {scenePath}");
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            MultiRoomFlowControllerCore[] coordinators = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<MultiRoomFlowControllerCore>(true))
                .ToArray();
            Assert.AreEqual(1, coordinators.Length,
                $"{scenePath} must contain exactly one authoritative MultiRoomStudyCoordinator.");
            Assert.AreEqual(scenePath == PrototypeScenePath ? typeof(MultiRoomMockFlowController) : typeof(MultiRoomStudyCoordinator), coordinators[0].GetType());
            Assert.IsTrue(scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                .All(button => button.onClick.GetPersistentEventCount() == 0), "Participant button prefab/scene listeners must remain empty.");
            return coordinators[0];
        }

        private static SerializedProperty RequiredProperty(SerializedObject serialized, string propertyName)
        {
            SerializedProperty property = serialized.FindProperty(propertyName);
            Assert.IsNotNull(property, $"Missing serialized coordinator field '{propertyName}'.");
            return property;
        }

        private static Component RequiredComponentByTypeName(GameObject gameObject, string typeName)
        {
            Component component = gameObject.GetComponents<Component>()
                .SingleOrDefault(candidate => candidate != null && candidate.GetType().Name == typeName);
            Assert.IsNotNull(component, $"{gameObject.name} is missing required component {typeName}.");
            return component;
        }

        private static T ReadPublicField<T>(Component component, string fieldName)
        {
            FieldInfo field = component.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public);
            Assert.IsNotNull(field, $"{component.GetType().Name} is missing public field '{fieldName}'.");
            return (T)field.GetValue(component);
        }

        private static void InvokeNonPublic(object target, string methodName)
        {
            MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, $"{target.GetType().Name} is missing method '{methodName}'.");
            method.Invoke(target, null);
        }

        private static string GetHierarchyPath(Transform transform)
        {
            string path = transform.name;
            while (transform.parent != null)
            {
                transform = transform.parent;
                path = transform.name + "/" + path;
            }
            return path;
        }

        private static void AssertSourceInvokes(string source, string methodName)
        {
            Assert.IsTrue(SourceInvokes(source, methodName),
                $"Production preflight must invoke the existing {methodName} path.");
        }

        private static bool SourceInvokes(string source, string methodName)
        {
            return Regex.IsMatch(
                source,
                $@"\b{Regex.Escape(methodName)}\s*\(",
                RegexOptions.CultureInvariant);
        }

        private static string ReadAssetText(string assetPath)
        {
            string absolutePath = AssetAbsolutePath(assetPath);
            Assert.IsTrue(File.Exists(absolutePath), $"Required source asset does not exist: {assetPath}");
            return File.ReadAllText(absolutePath);
        }

        private static string ComputeSha256(string assetPath)
        {
            string absolutePath = AssetAbsolutePath(assetPath);
            Assert.IsTrue(File.Exists(absolutePath), $"Required asset does not exist: {assetPath}");
            using (FileStream stream = File.OpenRead(absolutePath))
            using (SHA256 sha = SHA256.Create())
            {
                return string.Concat(sha.ComputeHash(stream).Select(value => value.ToString("X2")));
            }
        }

        private static string AssetAbsolutePath(string assetPath)
        {
            return Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "..",
                assetPath.Replace('/', Path.DirectorySeparatorChar)));
        }
    }
}
