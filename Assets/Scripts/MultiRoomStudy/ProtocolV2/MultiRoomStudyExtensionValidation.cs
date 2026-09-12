using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoom.ProtocolV2
{
    public static partial class MultiRoomProtocolV2Validation
    {
        public const string StudyProfile = "adaptive_round_phase_v1";
        public const int CurrentAnalysisVersion = 2;
        public const int CheckpointTimingVersion = 1;
        private static void ValidateStudy(JObject manifest)
        {
            var s = manifest["study"];
            Obj(s, "profile initial_interval_seconds actions_per_phase max_interval_seconds cooldown_seconds end_padding_seconds post_action_delay_seconds rounds");
            Require((string)s["profile"] == StudyProfile, "Unsupported study profile");
            Int(s["initial_interval_seconds"], 30, 30); Int(s["actions_per_phase"], 4, 4);
            Int(s["max_interval_seconds"], 300, 300); Int(s["cooldown_seconds"], 300, 300);
            Int(s["end_padding_seconds"], 10, 300); Int(s["post_action_delay_seconds"], 10, 300);
            Require(s["rounds"] is JArray rounds && rounds.Count == (int)manifest["schedule"]["round_count"], "Study round count");
            var spaces = new HashSet<string>(((JArray)manifest["spaces"]).Select(x => (string)x["space_id"]));
            var targets = new HashSet<string>(((JArray)manifest["channel_map"]).Select(x => (string)x["space_id"]));
            var seen = new HashSet<string>(); var ids = new HashSet<string>();
            foreach (var round in (JArray)s["rounds"])
            {
                Obj(round, "round_id target_space_ids waiting_space_id return_routes"); Id(round["round_id"]);
                Require(ids.Add((string)round["round_id"]), "Duplicate round");
                Require(round["target_space_ids"] is JArray r && r.Count > 0, "Empty round");
                var active = new HashSet<string>();
                foreach (var target in (JArray)round["target_space_ids"])
                { Id(target); Require(targets.Contains((string)target) && seen.Add((string)target) && active.Add((string)target), "Round targets must partition session targets"); }
                string waiting = Str(round["waiting_space_id"]);
                Require(spaces.Contains(waiting) && !active.Contains(waiting), "Waiting must be outside active ROIs");
                Require(round["return_routes"] is JObject routes && active.SetEquals(routes.Properties().Select(p => p.Name)), "Routes must cover round targets");
                foreach (var route in ((JObject)round["return_routes"]).Properties())
                {
                    Require(route.Value is JArray path && path.Count >= 2 && path.Count <= 20, "Invalid route");
                    var pathIds = ((JArray)route.Value).Select(x => Str(x)).ToArray();
                    Require(pathIds.First() == waiting && pathIds.Last() == route.Name && pathIds.Distinct().Count() == pathIds.Length &&
                        pathIds.All(spaces.Contains) && pathIds.Take(pathIds.Length - 1).All(x => !active.Contains(x)), "Unsafe return route");
                }
            }
            Require(seen.SetEquals(targets) && (int)manifest["schedule"]["repetitions_per_target"] == 4, "Incomplete adaptive study");
        }
        private static void ValidateStudyContext(JObject context, int end)
        {
            Obj(context, "round_id phase_index interval_seconds round_start_sample_index phase_start_sample_index eligible_spaces invalid_windows");
            Id(context["round_id"]); int phase = (int)Int(context["phase_index"], 1, 4);
            Int(context["interval_seconds"], 30 << (phase - 1), 30 << (phase - 1));
            long start = Int(context["round_start_sample_index"], 0, end);
            Int(context["phase_start_sample_index"], start, end);
            Require(context["eligible_spaces"] is JArray eligible && eligible.Count >= 1 && eligible.Count <= 20, "Invalid eligible spaces");
            var ids = new HashSet<string>();
            foreach (var space in (JArray)context["eligible_spaces"])
            {
                Obj(space, "space_id repetition_index global_action_id valid_action_count valid_windows"); Id(space["space_id"]);
                Require(ids.Add((string)space["space_id"]), "Duplicate eligible ROI");
                int rep = (int)Int(space["repetition_index"], phase == 1 ? 4 : 1, 4);
                Int(space["global_action_id"], 1); Int(space["valid_action_count"], (phase - 1) * 4 + rep, (phase - 1) * 4 + rep);
                ValidateWindows(space["valid_windows"], start, end + 1, 16);
                Require(((JArray)space["valid_windows"]).Count == (int)space["valid_action_count"], "Valid window count mismatch");
            }
            ValidateWindows(context["invalid_windows"], start, end + 1, 256);
        }
        private static void ValidateWindows(JToken value, long start, long end, int maximum)
        {
            Require(value is JArray array && array.Count <= maximum, "Invalid window list");
            long previous = start;
            foreach (var window in (JArray)value)
            {
                Obj(window, "sample_start_index sample_end_index");
                long begin = Int(window["sample_start_index"], previous, end - 1);
                previous = Int(window["sample_end_index"], begin + 1, end);
            }
        }
    }
}
