using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public abstract partial class MultiRoomFlowControllerCore
    {
        // Full validated evidence is retained for archival. The participant filter
        // is never consulted by the scheduler or the server's aggregate decision.
        private readonly Dictionary<string, Func<string>> studyResultSummaries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, JObject> scopedStudyResults = new(StringComparer.Ordinal);
        private string latestStudyResultSpaceId;
        // Redesign v2 (screen 18): participant-facing badge per space. Read-only view of results already received;
        // it never feeds the scheduler, analysis or saved data.
        private readonly Dictionary<string, (string status, string[] tails)> studyResultBadges = new(StringComparer.Ordinal);

        public bool TryGetStudyResultBadge(string spaceId, out string status, out IReadOnlyList<string> deviceTails, out string detail)
        {
            status = null; deviceTails = Array.Empty<string>(); detail = null;
            if (spaceId == null || !studyResultBadges.TryGetValue(spaceId, out var badge))
                return false;
            status = badge.status;
            deviceTails = badge.tails;
            detail = studyResultSummaries.TryGetValue(spaceId, out var summary) ? summary() : null;
            return true;
        }

        private static string StudyDeviceTail(string value)
        {
            var mac = Regex.Match(value ?? "", @"([0-9a-f]{2}:[0-9a-f]{2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (mac.Success) return "\u2022\u2022:" + mac.Groups[1].Value.ToLowerInvariant();
            string plain = PlainStudyText(value);
            return plain.Length <= 8 ? plain : "\u2022\u2022" + plain.Substring(plain.Length - 6);
        }
        public string StudyResultTitle { get; private set; }
        private string acceptedStudyAnalysisStatus = "Not yet analyzed";
        public string StudyAnalysisStatus { get => HasCurrentStudyAnalysisFailure ? "More evidence needed" : acceptedStudyAnalysisStatus;
            private set => acceptedStudyAnalysisStatus = value; }
        public bool HasCurrentStudyAnalysisFailure => AdaptiveStudy != null && AdaptiveStudy.CurrentRound.TargetSpaceIds.Any(id =>
            TryCurrentStudyAnalysisFailure(id, out _));
        public string LatestStudyResultSummary => latestStudyResultSpaceId != null &&
            studyResultSummaries.TryGetValue(latestStudyResultSpaceId, out var summary) ? summary() : null;
        public string StudyResultNextStep { get; private set; }
        public string StudyResultsSummary => string.Join("\n\n", studyResultSummaries.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value()));
        public string StudyResultsWaitingSummary => string.Join("\n\n", state.TargetAreas.OrderBy(a => a.Id, StringComparer.Ordinal)
            .Select(a => DescribeWaitingStudySpace(a.Id)));

        private bool TryCurrentStudyAnalysisFailure(string spaceId, out string checkpointId)
        {
            checkpointId = null;
            var progress = AdaptiveStudy?.GetProgress(spaceId);
            return progress != null && captureSession != null && captureSession.TryGetStudyAnalysisFailure(spaceId,
                RoundKey(progress.RoundId), progress.PhaseIndex, out checkpointId);
        }

        private string DescribeWaitingStudySpace(string spaceId)
        {
            bool failed = TryCurrentStudyAnalysisFailure(spaceId, out string checkpointId);
            string pendingCheckpoint = null;
            var progress = AdaptiveStudy?.GetProgress(spaceId);
            bool pending = progress != null && captureSession != null && captureSession.TryGetPendingStudyAnalysis(spaceId,
                RoundKey(progress.RoundId), progress.PhaseIndex, out pendingCheckpoint);
            string accepted = studyResultSummaries.TryGetValue(spaceId, out var summary) ? summary() :
                StudySpaceLabel(spaceId) + (failed || pending ? "" : ": Not yet analyzed");
            return accepted + (failed ? "\nMore evidence needed: Analysis unavailable for " + PlainStudyText(checkpointId) +
                ". This target remains unresolved." : pending ? "\nAnalysis pending for " + PlainStudyText(pendingCheckpoint) + "." : "");
        }

        private string StudySpaceLabel(string spaceId) => PlainStudyText(state.FindArea(spaceId)?.Name ?? spaceId) +
            " (" + PlainStudyText(spaceId) + ")";

        private void ClearStudyResults()
        {
            studyResultSummaries.Clear(); scopedStudyResults.Clear(); studyResultBadges.Clear(); latestStudyResultSpaceId = null;
            StudyResultTitle = StudyResultNextStep = null; StudyAnalysisStatus = "Not yet analyzed";
        }

        private void RememberStudyResult(AdaptiveStudyResult result, JObject source)
        {
            bool cohortPolicy = (string)source["incremental_selection_policy"] == MultiRoomProtocolV2Validation.IncrementalSelectionPolicy;
            var devices = ((JArray)source["devices"]).Select(device => MultiRoomAnalysisDevice.Parse(device,
                source["incremental_selection_policy"] != null, cohortPolicy)).ToArray();
            scopedStudyResults[result.SpaceId] = (JObject)source.DeepClone();
            UpdateInterruptionSchedulerSnapshot();
            bool valid = result.Succeeded && result.Quality == "valid" &&
                (cohortPolicy ? (bool?)source["cohort_assessment_valid"] == true : result.ObservedDeviceCount > 0);
            bool unresolved = result.TbdCount > 0 || (int?)source["unresolved_device_count"] > 0 || (bool?)source["resolved"] == false;
            StudyResultTitle = valid ? unresolved ? "Phase results: unresolved evidence remains" :
                cohortPolicy ? "Phase results: assessed cohort complete" : "Phase results: target resolved" : "Phase results need attention";
            StudyAnalysisStatus = valid ? "Results updated" : "More evidence needed";
            StudyResultNextStep = !valid ? "More evidence is needed; the scheduled actions continue within the study limits." : unresolved ?
                "Continue the scheduled actions and timing phases." : "Continue until every target room has been tested.";
            bool truncated = (bool)source["devices_truncated"];
            int unassessed = (int?)source["unassessed_device_count"] ?? 0;
            int cohortCount = (int?)source["cohort_device_count"] ?? 0;
            int excludedCount = (int?)source["excluded_device_count"] ?? 0;
            // Resolve names at binding time, while retaining stable ROI grouping.
            studyResultSummaries[result.SpaceId] = () => DescribeStudyResult(result, devices, valid, unresolved, truncated,
                unassessed, cohortPolicy, cohortCount, excludedCount);
            latestStudyResultSpaceId = result.SpaceId;
            var flagged = devices.Where(d => d.Classification == MultiRoomDeviceClassification.Monitoring).Select(d => StudyDeviceTail(d.DeviceId)).ToArray();
            studyResultBadges[result.SpaceId] = (flagged.Length > 0 ? flagged.Length + " flagged" : valid && !unresolved ? "Nothing flagged" : "Unresolved", flagged);
        }

        private string DescribeStudyResult(AdaptiveStudyResult result, MultiRoomAnalysisDevice[] devices, bool valid, bool unresolved,
            bool truncated, int unassessed, bool cohortPolicy, int cohortCount, int excludedCount)
        {
            var lines = new List<string> { StudySpaceLabel(result.SpaceId) + " — phase " + result.PhaseIndex + " / " + result.CheckpointId,
                result.ObservedDeviceCount + " observed devices; " + result.TbdCount + " TBD" };
            if (cohortPolicy)
                lines.Add(cohortCount + " eligible phase-1 devices; " + excludedCount + " excluded records retained.");
            if (!valid) lines.Add("Unresolved: " + PlainStudyText(result.Quality ?? "analysis_error"));
            foreach (var status in new[] { MultiRoomDeviceClassification.Monitoring, MultiRoomDeviceClassification.Tbd })
            {
                var group = devices.Where(d => d.Classification == status).ToArray();
                if (group.Length == 0) continue;
                string label = status == MultiRoomDeviceClassification.Monitoring ? "Monitoring" : "TBD";
                lines.Add(label + ":");
                foreach (var device in group)
                    lines.Add(StudyDeviceLabel(device.DeviceId) + " — " + label +
                        (device.HasValidEvidence ? "" : " (evidence: " + PlainStudyText(device.DataQuality) + ")"));
            }
            int unavailable = devices.Count(d => d.Classification == MultiRoomDeviceClassification.NotMonitoring && !d.HasValidEvidence);
            if (unavailable > 0)
                lines.Add("Evidence unavailable for " + unavailable + " additional device entries; these are not conclusive Not-monitoring results.");
            if (cohortPolicy && excludedCount > 0)
            {
                if (valid) lines.Add("Phase-1 cohort assessment completed. The exclusions below apply to individual devices.");
                lines.Add(excludedCount + " individual devices excluded from ongoing candidates; their evidence remains stored.");
                var excluded = devices.Where(d => !d.EligibleCandidate).ToArray();
                int noTraffic = excluded.Count(d => d.ExclusionReason == "phase1_invalid" && d.DataQuality == "no_eligible_traffic");
                int otherInvalid = excluded.Count(d => d.ExclusionReason == "phase1_invalid") - noTraffic;
                int absent = excluded.Count(d => d.ExclusionReason == "absent_from_phase1");
                var reasons = new List<string>();
                if (noTraffic > 0) reasons.Add(noTraffic + " lacked usable phase-1 traffic");
                if (otherInvalid > 0) reasons.Add(otherInvalid + " lacked valid phase-1 evidence");
                if (absent > 0) reasons.Add(absent + " were absent from the phase-1 assessment");
                if (reasons.Count > 0) lines.Add("In the available device details: " + string.Join("; ", reasons) + ".");
            }
            else if (unassessed > 0) lines.Add(unassessed + " newly observed device entries are unassessed; no classification is claimed for them.");
            if (!devices.Any(d => d.Classification == MultiRoomDeviceClassification.Monitoring || d.Classification == MultiRoomDeviceClassification.Tbd))
                lines.Add("No Monitoring or TBD entries in the available details. This does not establish absence of devices or cameras.");
            if (truncated) lines.Add("Device details are incomplete; additional Monitoring/TBD entries may be omitted. Full results are stored on the detector.");
            if (!valid) lines.Add("This result does not resolve the target.");
            else lines.Add(unresolved ? result.TbdCount > 0 ? "TBD devices remain unresolved." : "Additional evidence remains unresolved." :
                cohortPolicy ? "The assessed phase-1 cohort is complete. This does not establish absence of cameras." : "This target is resolved.");
            return string.Join("\n", lines);
        }

        private void RememberStudyContinuation(AdaptiveStudyContinuation continuation)
        {
            StudyResultTitle = "Analysis data deferred: target unresolved";
            StudyAnalysisStatus = "Checkpoint data deferred";
            studyResultSummaries[continuation.SpaceId] = () => StudySpaceLabel(continuation.SpaceId) + " — phase " + continuation.PhaseIndex + " / " + continuation.CheckpointId +
                "\nCheckpoint data is unavailable. No classifier result was received for this checkpoint.\n" +
                "The target remains unresolved.";
            latestStudyResultSpaceId = continuation.SpaceId;
            if (!studyResultBadges.ContainsKey(continuation.SpaceId) || studyResultBadges[continuation.SpaceId].tails.Length == 0)
                studyResultBadges[continuation.SpaceId] = ("Unresolved", Array.Empty<string>());
            StudyResultNextStep = "Continue the scheduled timing phases and safe-area instructions within the study limits.";
        }

        // Match established MAC masking; existing server pseudonyms remain intact.
        private static string StudyDeviceLabel(string value) => PlainStudyText(Regex.Replace(value ?? "",
            @"\b(?:[0-9a-f]{2}:){4}([0-9a-f]{2}:[0-9a-f]{2})\b", "**:**:**:**:$1", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

        // TMP labels support rich text; device identifiers and room names are data.
        private static string PlainStudyText(string value) => (value ?? "").Replace("<", "\u2039").Replace(">", "\u203a").Replace("\r", " ").Replace("\n", " ");
    }
}
