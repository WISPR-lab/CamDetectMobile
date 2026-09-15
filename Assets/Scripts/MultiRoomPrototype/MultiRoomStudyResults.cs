using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public abstract partial class MultiRoomFlowControllerCore
    {
        // Presentation snapshots are populated only after wire scope validation and
        // scheduler acceptance. Stopping retains them; a new experiment clears them.
        private readonly Dictionary<string, string> studyResultSummaries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, JObject> scopedStudyResults = new(StringComparer.Ordinal);
        public string StudyResultTitle { get; private set; }
        public string LatestStudyResultSummary { get; private set; }
        public string StudyResultNextStep { get; private set; }
        public string StudyResultsSummary => string.Join("\n\n", studyResultSummaries.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value));

        private void ClearStudyResults()
        {
            studyResultSummaries.Clear(); scopedStudyResults.Clear(); StudyResultTitle = LatestStudyResultSummary = StudyResultNextStep = null;
        }

        private void RememberStudyResult(AdaptiveStudyResult result, JObject source)
        {
            scopedStudyResults[result.SpaceId] = (JObject)source.DeepClone();
            UpdateInterruptionSchedulerSnapshot();
            string name = PlainStudyText(state.FindArea(result.SpaceId)?.Name ?? result.SpaceId);
            bool valid = result.Succeeded && result.Quality == "valid" && result.ObservedDeviceCount > 0;
            StudyResultTitle = valid ? result.TbdCount > 0 ? "Phase results: TBD devices remain" : "Phase results: target resolved" : "Phase results need attention";
            var lines = new List<string> { name + " — phase " + result.PhaseIndex + " / " + result.CheckpointId };
            lines.Add(valid ? result.ObservedDeviceCount + " observed devices; " + result.TbdCount + " TBD" :
                "Unresolved: " + PlainStudyText(result.Quality ?? "analysis_error"));
            foreach (var device in (source["devices"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string mac = PlainStudyText((string)device["device_id"]);
                if (string.IsNullOrWhiteSpace(mac)) continue;
                string status = device["monitoring"]?.ToString();
                string label = string.Equals(status, "true", StringComparison.OrdinalIgnoreCase) ? "Monitoring" :
                    string.Equals(status, "false", StringComparison.OrdinalIgnoreCase) ? "Not monitoring" : "TBD";
                bool deviceValid = valid && ((string)device["data_quality"] == null || (string)device["data_quality"] == "valid");
                lines.Add(mac + " — " + (deviceValid ? label : "TBD (" + PlainStudyText((string)device["data_quality"] ?? result.Quality) + ")"));
            }
            if ((bool?)source["devices_truncated"] == true) lines.Add("Device list shortened; full results are stored on the detector.");
            if (!valid) lines.Add("This result does not resolve the target.");
            else lines.Add(result.TbdCount > 0 ? "TBD devices remain unresolved." : "This target is resolved.");
            StudyResultNextStep = !valid ? "Analysis needs attention before this target can be resolved." : result.TbdCount > 0 ?
                "Continue the scheduled actions and timing phases." : "Continue until every target room has been tested.";
            LatestStudyResultSummary = string.Join("\n", lines);
            studyResultSummaries[result.SpaceId] = LatestStudyResultSummary;
        }

        private void RememberStudyContinuation(AdaptiveStudyContinuation continuation)
        {
            string name = PlainStudyText(state.FindArea(continuation.SpaceId)?.Name ?? continuation.SpaceId);
            StudyResultTitle = "Analysis data deferred: target unresolved";
            LatestStudyResultSummary = name + " — phase " + continuation.PhaseIndex + " / " + continuation.CheckpointId +
                "\nCheckpoint data is unavailable. No classifier result was received for this checkpoint.\n" +
                "The target remains unresolved.";
            StudyResultNextStep = "Continue the scheduled timing phases and safe-area instructions within the study limits.";
            studyResultSummaries[continuation.SpaceId] = LatestStudyResultSummary;
        }

        // TMP labels support rich text; device identifiers and room names are data.
        private static string PlainStudyText(string value) => (value ?? "").Replace("<", "\u2039").Replace(">", "\u203a").Replace("\r", " ").Replace("\n", " ");
    }
}
