using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    public abstract partial class MultiRoomFlowControllerCore
    {
        private string lastStudyWaitingTiming;

        private void RecordStudyWaitingTiming()
        {
            var study = AdaptiveStudy;
            if (study == null || captureSession?.IsActive != true || captureSession.Interrupted ||
                study.State == AdaptiveStudyState.Interrupted) return;
            JToken Milliseconds(double? seconds) => seconds.HasValue
                ? new JValue((long)Math.Round(seconds.Value * 1000)) : JValue.CreateNull();
            // These are the existing client monotonic axis. Only observed_unix_ms
            // is wall time; none of these values claim server-monotonic identity.
            var timing = new JObject {
                ["cooldown_timing_policy"] = MultiRoomAdaptiveStudyScheduler.CooldownTimingPolicy,
                ["round_id"] = RoundKey(study.CurrentRound.RoundId), ["phase_index"] = study.PhaseIndex,
                ["eligible_cooldown_anchor_monotonic_ms"] = Milliseconds(study.EligibleCooldownAnchor),
                ["cooldown_anchor_monotonic_ms"] = Milliseconds(study.CooldownAnchor),
                ["cooldown_anchor_reason"] = study.CooldownAnchorReason,
                ["result_received_monotonic_ms"] = Milliseconds(study.LastResultReceivedAt),
                ["decision_available_monotonic_ms"] = Milliseconds(study.DecisionAvailableAt),
                ["phase_activated_monotonic_ms"] = Milliseconds(study.PhaseActivatedAt) };
            string key = timing.ToString(Formatting.None);
            if (key == lastStudyWaitingTiming) return;
            // Set before publishing: saving an event can cause a presentation callback.
            lastStudyWaitingTiming = key;
            timing["observed_unix_ms"] = StudyUtc;
            timing["remaining_wait_ms"] = Milliseconds(study.RemainingSeconds);
            timing["ready_deadline_monotonic_ms"] = Milliseconds(study.Deadline);
            captureSession.ObserveStudyWaitingTiming(timing);
            Debug.Log("[MultiRoomWaiting] " + timing.ToString(Formatting.None));
        }
    }
}
