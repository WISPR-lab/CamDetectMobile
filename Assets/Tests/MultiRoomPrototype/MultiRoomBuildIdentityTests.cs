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

        [Test] public void CheckpointIdentityRetainsStageAndCheckpointFlagThroughSerialization()
        {
            var identity = AddIdentity();
            var data = MultiRoomBuildIdentity.Current;
            data.stage = "NfcSessionCaptureValidation";
            data.checkpoints = true;
            data.build_profile = "stage=NfcSessionCaptureValidation checkpoints=true actions_per_target=4";
            identity.ConfigureForBuild(data);
            var serialized = JsonUtility.ToJson(identity);
            Object.DestroyImmediate(identity);
            var restored = scene.GetRootGameObjects()[0].AddComponent<MultiRoomBuildIdentity>();
            JsonUtility.FromJsonOverwrite(serialized, restored);
            Assert.IsTrue(MultiRoomBuildIdentity.Current.checkpoints);
            Assert.AreEqual("NfcSessionCaptureValidation", MultiRoomBuildIdentity.Current.stage);
            Assert.AreEqual(data.build_profile, MultiRoomBuildIdentity.Current.build_profile);
        }

        [Test] public void DuplicateGeneratedIdentitiesCannotAttest()
        {
            AddIdentity(); AddIdentity();
            Assert.AreEqual("invalid-multiple-identities", MultiRoomBuildIdentity.Current.build_id);
            Assert.AreEqual("Unattested", MultiRoomBuildIdentity.Current.mode);
        }

        [Test] public void AnalyzedIdentitySerializesExactAdaptiveTimingAndCapability()
        {
            var component = AddIdentity();
            var data = MultiRoomBuildIdentity.Current;
            MultiRoomAnalyzedStudyBuildProfile.Apply(data);
            component.ConfigureForBuild(data);
            var serialized = JsonUtility.ToJson(component);
            Object.DestroyImmediate(component);
            var restored = scene.GetRootGameObjects()[0].AddComponent<MultiRoomBuildIdentity>();
            JsonUtility.FromJsonOverwrite(serialized, restored);
            Assert.IsTrue(MultiRoomAnalyzedStudyBuildProfile.Matches(MultiRoomBuildIdentity.Current));
            Assert.AreEqual(1, MultiRoomBuildIdentity.Current.interruption_policy_version);
            StringAssert.Contains("interruption_policy_version=1", MultiRoomBuildIdentity.Current.build_profile);
            Assert.AreEqual(MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy, MultiRoomBuildIdentity.Current.cooldown_timing_policy);
            Assert.AreEqual("roi_tbd_only_v2", MultiRoomBuildIdentity.Current.incremental_selection_policy);
            StringAssert.Contains("cooldown_timing_policy=" + MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy, MultiRoomBuildIdentity.Current.build_profile);
            CollectionAssert.AreEqual(new[] { 30, 60, 120, 240 }, MultiRoomBuildIdentity.Current.phase_intervals_seconds);
            MultiRoomBuildIdentity.Current.phase_intervals_seconds[0] = 34;
            Assert.AreEqual(30, MultiRoomBuildIdentity.Current.phase_intervals_seconds[0]);
        }

        [TestCase("stage")]
        [TestCase("mode")]
        [TestCase("checkpoints")]
        [TestCase("analyzed_study")]
        [TestCase("analysis_profile")]
        [TestCase("analysis_version")]
        [TestCase("checkpoint_timing_version")]
        [TestCase("waiting_policy_version")]
        [TestCase("schedule_profile")]
        [TestCase("phase_intervals_seconds")]
        [TestCase("cooldown_seconds")]
        [TestCase("cooldown_timing_policy")]
        [TestCase("incremental_selection_policy")]
        [TestCase("valid_actions_per_roi")]
        [TestCase("end_padding_seconds")]
        [TestCase("post_action_delay_seconds")]
        [TestCase("network_metric")]
        [TestCase("network_units")]
        [TestCase("network_length_definition")]
        [TestCase("checkpoint_retry_version")]
        [TestCase("interruption_policy_version")]
        [TestCase("snapshot_grace_seconds")]
        [TestCase("checkpoint_retry_budget_seconds")]
        [TestCase("build_profile")]
        public void AlteredAnalyzedIdentityFailsClosed(string field)
        {
            var identity = new MultiRoomBuildIdentityData();
            MultiRoomAnalyzedStudyBuildProfile.Apply(identity);
            var member = typeof(MultiRoomBuildIdentityData).GetField(field);
            object changed = member.FieldType == typeof(bool) ? (object)false : member.FieldType == typeof(int) ? 0 :
                member.FieldType == typeof(int[]) ? new[] { 30, 60, 120, 240, 300 } : (object)"NfcSessionCaptureValidation";
            member.SetValue(identity, changed);
            Assert.IsFalse(MultiRoomAnalyzedStudyBuildProfile.Matches(identity), field);
        }

        [Test] public void HistoricalAnalyzedIdentityIsNotRelabeledWithNewCooldownTiming()
        {
            var identity = new MultiRoomBuildIdentityData();
            MultiRoomAnalyzedStudyBuildProfile.Apply(identity);
            var historical = Newtonsoft.Json.Linq.JObject.Parse(JsonUtility.ToJson(identity));
            historical.Remove("cooldown_timing_policy");
            historical["build_profile"] = identity.build_profile.Replace(" cooldown_timing_policy=" + MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy, "");
            var restored = JsonUtility.FromJson<MultiRoomBuildIdentityData>(historical.ToString());
            Assert.IsFalse(MultiRoomAnalyzedStudyBuildProfile.Matches(restored));
            Assert.IsTrue(string.IsNullOrEmpty(restored.cooldown_timing_policy));
            StringAssert.DoesNotContain("cooldown_timing_policy", restored.build_profile);
        }

        [Test] public void HistoricalCandidatePolicyNeverAttestsAsTheNewDependencyPolicy()
        {
            var identity = new MultiRoomBuildIdentityData();
            MultiRoomAnalyzedStudyBuildProfile.Apply(identity);
            identity.incremental_selection_policy = "roi_tbd_only_v1";
            identity.build_profile = identity.build_profile.Replace("roi_tbd_only_v2", "roi_tbd_only_v1");
            string original = JsonUtility.ToJson(identity);
            var restored = JsonUtility.FromJson<MultiRoomBuildIdentityData>(original);
            Assert.IsFalse(MultiRoomAnalyzedStudyBuildProfile.Matches(restored));
            Assert.AreEqual(original, JsonUtility.ToJson(restored));
        }

        [Test] public void CheckpointIdentityNeverAttestsAnalyzedStudy()
        {
            AddIdentity();
            var identity = MultiRoomBuildIdentity.Current;
            identity.stage = "NfcSessionCaptureValidation"; identity.checkpoints = true;
            identity.build_profile = "stage=NfcSessionCaptureValidation checkpoints=true actions_per_target=4";
            Assert.IsFalse(MultiRoomAnalyzedStudyBuildProfile.Matches(identity));
        }
    }
}
