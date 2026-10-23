using System;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Build metadata embedded into the generated player scene, never inferred from a UI label.</summary>
    [Serializable]
    public class MultiRoomBuildIdentityData
    {
        public string build_id;
        public string git_commit;
        public string scene;
        public string mode;
        public string stage;
        public bool checkpoints;
        public string build_profile;
        public bool analyzed_study;
        public string analysis_profile;
        public int analysis_version;
        public string schedule_profile;
        public int[] phase_intervals_seconds;
        public int cooldown_seconds;
        public string cooldown_timing_policy;
        public string incremental_selection_policy;
        public int valid_actions_per_roi;
        public int end_padding_seconds;
        public int post_action_delay_seconds;
        public string application_id;
        public string version_name;
        public int version_code;
        public string apk_path;
        public string built_utc;
        public string source_fingerprint;
        public string source_manifest_sha256;
        public string compatible_server_head;
        public string compatible_server_fingerprint;
        public int checkpoint_timing_version;
        public int waiting_policy_version;
        public string network_metric;
        public string network_units;
        public string network_length_definition;
        public int checkpoint_retry_version;
        public int interruption_policy_version;
        public int snapshot_grace_seconds;
        public int checkpoint_retry_budget_seconds;
    }

    /// <summary>Attested adaptive-study contract; the checkpoint smoke profile stays separate.</summary>
    public static class MultiRoomAnalyzedStudyBuildProfile
    {
        public const string AnalysisProfile = "adaptive_round_phase_v1";
        public const int AnalysisVersion = 2;
        public const int WaitingPolicyVersion = 2;
        public const int InterruptionPolicyVersion = 1;
        public const string ScheduleProfile = "adaptive-30-60-120-240-v1";
        public const int CooldownSeconds = 300;
        public const int ValidActionsPerRoi = 4;
        public const int EndPaddingSeconds = 10;
        public const int PostActionDelaySeconds = 10;
        public const int SnapshotGraceSeconds = 2;
        public const int CheckpointRetryBudgetSeconds = 30;
        public const string BuildProfile = "stage=NfcAnalyzedStudy checkpoints=true analyzed_study=true analysis_profile=adaptive_round_phase_v1 analysis_version=2 waiting_policy_version=2 schedule=30,60,120,240 cooldown=300 valid_actions_per_roi=4 end_padding=10 post_action_delay=10 network_metric=wifi_data_frame_bytes_v1 checkpoint_retry_version=1 snapshot_grace=2 retry_budget=30 interruption_policy_version=1 cooldown_timing_policy=" + MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy +
            " incremental_selection_policy=" + CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.IncrementalSelectionPolicy;

        public static void Apply(MultiRoomBuildIdentityData identity)
        {
            if (identity == null) throw new ArgumentNullException(nameof(identity));
            identity.mode = "Production";
            identity.stage = "NfcAnalyzedStudy";
            identity.checkpoints = true;
            identity.analyzed_study = true;
            identity.analysis_profile = AnalysisProfile;
            identity.analysis_version = AnalysisVersion;
            identity.waiting_policy_version = WaitingPolicyVersion;
            identity.interruption_policy_version = InterruptionPolicyVersion;
            identity.checkpoint_timing_version = CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.CheckpointTimingVersion;
            identity.network_metric = CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.ByteVolumeMetric;
            identity.network_units = CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.ByteVolumeUnits;
            identity.network_length_definition = CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.ByteVolumeLengthDefinition;
            identity.checkpoint_retry_version = 1;
            identity.snapshot_grace_seconds = SnapshotGraceSeconds;
            identity.checkpoint_retry_budget_seconds = CheckpointRetryBudgetSeconds;
            identity.schedule_profile = ScheduleProfile;
            identity.phase_intervals_seconds = new[] { 30, 60, 120, 240 };
            identity.cooldown_seconds = CooldownSeconds;
            identity.cooldown_timing_policy = MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy;
            identity.incremental_selection_policy = CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.IncrementalSelectionPolicy;
            identity.valid_actions_per_roi = ValidActionsPerRoi;
            identity.end_padding_seconds = EndPaddingSeconds;
            identity.post_action_delay_seconds = PostActionDelaySeconds;
            identity.build_profile = BuildProfile;
        }

        public static bool Matches(MultiRoomBuildIdentityData identity)
        {
            return identity != null && identity.mode == "Production" && identity.stage == "NfcAnalyzedStudy" &&
                identity.checkpoints && identity.analyzed_study && identity.analysis_profile == AnalysisProfile &&
                identity.analysis_version == AnalysisVersion && identity.waiting_policy_version == WaitingPolicyVersion && identity.checkpoint_timing_version == CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.CheckpointTimingVersion && identity.schedule_profile == ScheduleProfile &&
                identity.network_metric == CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.ByteVolumeMetric &&
                identity.network_units == CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.ByteVolumeUnits &&
                identity.network_length_definition == CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.ByteVolumeLengthDefinition &&
                identity.interruption_policy_version == InterruptionPolicyVersion &&
                identity.checkpoint_retry_version == 1 && identity.snapshot_grace_seconds == SnapshotGraceSeconds && identity.checkpoint_retry_budget_seconds == CheckpointRetryBudgetSeconds &&
                identity.phase_intervals_seconds != null && identity.phase_intervals_seconds.SequenceEqual(new[] { 30, 60, 120, 240 }) &&
                identity.cooldown_seconds == CooldownSeconds && identity.valid_actions_per_roi == ValidActionsPerRoi &&
                identity.cooldown_timing_policy == MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy &&
                identity.incremental_selection_policy == CamDetect.MultiRoom.ProtocolV2.MultiRoomProtocolV2Validation.IncrementalSelectionPolicy &&
                identity.end_padding_seconds == EndPaddingSeconds && identity.post_action_delay_seconds == PostActionDelaySeconds &&
                identity.build_profile == BuildProfile;
        }
    }

    [DisallowMultipleComponent]
    public sealed class MultiRoomBuildIdentity : MonoBehaviour
    {
        [SerializeField] private MultiRoomBuildIdentityData identity;

        public static MultiRoomBuildIdentityData Current
        {
            get
            {
                var scene = SceneManager.GetActiveScene();
                var identities = scene.IsValid() && scene.isLoaded
                    ? scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MultiRoomBuildIdentity>(true)).ToArray()
                    : Array.Empty<MultiRoomBuildIdentity>();
                if (identities.Length == 1 && identities[0].identity != null)
                    return JsonUtility.FromJson<MultiRoomBuildIdentityData>(JsonUtility.ToJson(identities[0].identity));
                return new MultiRoomBuildIdentityData
                {
                    build_id = identities.Length > 1 ? "invalid-multiple-identities" : "unbuilt-editor",
                    git_commit = "unavailable", scene = scene.path, mode = "Unattested", stage = "Unattested",
                    application_id = Application.identifier, version_name = Application.version,
                    version_code = 0, apk_path = "", built_utc = ""
                };
            }
        }

#if UNITY_EDITOR
        public void ConfigureForBuild(MultiRoomBuildIdentityData value)
        {
            if (value == null || string.IsNullOrWhiteSpace(value.build_id))
                throw new ArgumentException("Generated build identity is required.", nameof(value));
            identity = JsonUtility.FromJson<MultiRoomBuildIdentityData>(JsonUtility.ToJson(value));
        }
#endif
    }
}
