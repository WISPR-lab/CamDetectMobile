using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomBuildIdentityTests
    {
        private Scene scene;

        [SetUp] public void SetUp()
        {
            // Match the other EditMode scene fixtures: the runner commonly has
            // an unsaved Untitled scene, which Unity cannot extend additively.
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SceneManager.SetActiveScene(scene);
        }

        [TearDown] public void TearDown()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        private MultiRoomBuildIdentity AddIdentity()
        {
            var root = new GameObject("Generated build identity");
            SceneManager.MoveGameObjectToScene(root, scene);
            var identity = root.AddComponent<MultiRoomBuildIdentity>();
            identity.ConfigureForBuild(new MultiRoomBuildIdentityData
            {
                build_id = "20260907T010203Z-abcdef01", git_commit = "310e2fb",
                scene = "Assets/Scenes/MultiRoomStudy.unity", mode = "Production", stage = "NfcDeviceValidation",
                application_id = "com.Rf.camdetectRpi", version_name = "nfc-validation-20260907T010203Z-abcdef01",
                version_code = 210000001, apk_path = "Builds/NfcValidation/validation.apk", built_utc = "2026-09-07T01:02:03Z"
            });
            return identity;
        }

        [Test] public void MissingGeneratedIdentityIsExplicitlyUnattested()
        {
            Assert.AreEqual("unbuilt-editor", MultiRoomBuildIdentity.Current.build_id);
            Assert.AreEqual("Unattested", MultiRoomBuildIdentity.Current.mode);
        }

        [Test] public void GeneratedIdentitySurvivesUnitySerializationWithEverySidecarField()
        {
            var identity = AddIdentity();
            var serialized = JsonUtility.ToJson(identity);
            Object.DestroyImmediate(identity);
            var restored = scene.GetRootGameObjects()[0].AddComponent<MultiRoomBuildIdentity>();
            JsonUtility.FromJsonOverwrite(serialized, restored);
            var value = MultiRoomBuildIdentity.Current;
            Assert.AreEqual("20260907T010203Z-abcdef01", value.build_id);
            Assert.AreEqual("310e2fb", value.git_commit);
            Assert.AreEqual("Assets/Scenes/MultiRoomStudy.unity", value.scene);
            Assert.AreEqual("Production", value.mode);
            Assert.AreEqual("NfcDeviceValidation", value.stage);
            Assert.AreEqual("com.Rf.camdetectRpi", value.application_id);
            Assert.AreEqual("nfc-validation-20260907T010203Z-abcdef01", value.version_name);
            Assert.AreEqual(210000001, value.version_code);
            Assert.AreEqual("Builds/NfcValidation/validation.apk", value.apk_path);
            Assert.AreEqual("2026-09-07T01:02:03Z", value.built_utc);
        }

        [Test] public void CallerCannotMutateEmbeddedIdentityThroughDiagnosticSnapshot()
        {
            AddIdentity();
            MultiRoomBuildIdentity.Current.build_id = "forged";
            Assert.AreEqual("20260907T010203Z-abcdef01", MultiRoomBuildIdentity.Current.build_id);
        }

        [Test] public void DuplicateGeneratedIdentitiesCannotAttest()
        {
            AddIdentity(); AddIdentity();
            Assert.AreEqual("invalid-multiple-identities", MultiRoomBuildIdentity.Current.build_id);
            Assert.AreEqual("Unattested", MultiRoomBuildIdentity.Current.mode);
        }
    }
}
