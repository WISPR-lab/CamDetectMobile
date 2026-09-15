using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using Space = CamDetect.MultiRoom.ProtocolV2.Space;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomAsyncWorkerContractTests
    {
        [Test] public void RealCSharpRequestsRunThroughPythonWorkerAndLateResultRetiresAfterObservedExit()
        {
            const string sid = "mr2_00000000000000000000000000000001";
            const long t0 = 1700000000000;
            double now = 0;
            var schedule = new MultiRoomAdaptiveStudyScheduler(sid, new[] {
                new AdaptiveStudyRound(1, new[] { "space_01" }, new[] { "space_02", "safe" }),
                new AdaptiveStudyRound(2, new[] { "space_02" }, new[] { "space_01", "safe" }) }, () => now);
            schedule.Start(); var windows = new JArray(); AdaptiveCompletedAction fourth = null;
            for (int i = 0; i < 4; i++)
            {
                now = schedule.Deadline; schedule.Tick(); Assert.IsTrue(schedule.TryBeginAction("space_01", now));
                int start = (int)now; now += 5;
                Assert.IsTrue(schedule.TryCompleteAction("space_01", now, out fourth));
                windows.Add(new JObject { ["sample_start_index"] = start, ["sample_end_index"] = (int)now });
            }
            double exit = now; now += 10; schedule.Tick();
            Assert.AreEqual(2, schedule.PhaseIndex); Assert.AreEqual(300, schedule.RemainingSeconds, .001);
            int count = (int)now;
            Assert.IsTrue(schedule.RegisterCheckpoint(fourth, "cp_0001", count - 1, "2"));
            var manifest = new CreateManifest { client_session_id = "offline_contract", app_version = "worker_contract",
                client_created_unix_ms = t0, network_metric = MultiRoomProtocolV2Validation.ByteVolumeMetric,
                spaces = new[] { new Space { space_id = "space_01", display_name = "First", role = "target" },
                    new Space { space_id = "space_02", display_name = "Second", role = "target" },
                    new Space { space_id = "safe", display_name = "Safe", role = "transit" } },
                channel_map = new[] { new Channel { channel_index = 0, space_id = "space_01" }, new Channel { channel_index = 1, space_id = "space_02" } },
                schedule = new Schedule { round_count = 2, repetitions_per_target = 4 },
                study = new JObject { ["profile"] = MultiRoomProtocolV2Validation.StudyProfile, ["initial_interval_seconds"] = 30,
                    ["actions_per_phase"] = 4, ["max_interval_seconds"] = 300, ["cooldown_seconds"] = 300,
                    ["end_padding_seconds"] = 10, ["post_action_delay_seconds"] = 10, ["waiting_policy_version"] = 2,
                    ["incremental_selection_policy"] = MultiRoomProtocolV2Validation.IncrementalSelectionPolicy,
                    ["rounds"] = new JArray(Enumerable.Range(1, 2).Select(i => new JObject { ["round_id"] = "round_0" + i,
                        ["target_space_ids"] = new JArray("space_0" + i), ["safe_space_ids"] = new JArray("space_0" + (3 - i), "safe") })),
                    ["connections"] = new JArray(Enumerable.Range(1, 2).Select(i => new JObject {
                        ["from_space_id"] = "safe", ["to_space_id"] = "space_0" + i,
                        ["door_or_open_boundary"] = true, ["required_pass_through"] = false, ["visible_from_each_other"] = false })) } };
            var create = MultiRoomProtocolV2Requests.Create(manifest, null, "create_contract", t0);
            var samples = Enumerable.Range(0, count).Select(index => new[] {
                windows.Any(w => index >= (int)w["sample_start_index"] && index < (int)w["sample_end_index"]) ? 1f : 0f, 0f }).ToArray();
            var upload = MultiRoomProtocolV2Requests.UploadAction(new UploadDescription { session_id = sid, upload_id = "upload_contract",
                client_t0_unix_ms = t0, sniffer_t0_unix_ms = t0 - 100,
                metadata = new UploadMetadata { round_index = 1, repetition_index = 4, first_action_index = 1, last_action_index = 4 } },
                samples, manifest, null, "upload_request", t0 + count * 1000);
            var context = new JObject { ["round_id"] = "round_01", ["phase_index"] = 1, ["interval_seconds"] = 30,
                ["round_start_sample_index"] = 0, ["phase_start_sample_index"] = 0, ["waiting_policy_version"] = 2,
                ["incremental_selection_policy"] = MultiRoomProtocolV2Validation.IncrementalSelectionPolicy,
                ["invalid_windows"] = new JArray(), ["eligible_spaces"] = new JArray(new JObject {
                    ["space_id"] = "space_01", ["repetition_index"] = 4, ["global_action_id"] = 4,
                    ["valid_action_count"] = 4, ["valid_windows"] = windows }) };
            long selected = t0 + (count + 3) * 1000L;
            var checkpoint = MultiRoomProtocolV2Requests.Checkpoint(new CheckpointDescription { session_id = sid, checkpoint_id = "cp_0001",
                checkpoint_type = "phase_end", sample_end_index = count - 1, checkpoint_unix_ms = selected,
                round_index = 1, repetition_index = 4, action_index = 4, study_context = context, timing_policy_version = 1,
                network_metric = manifest.network_metric, channel_map_hash = MultiRoomProtocolV2Validation.ChannelMapHash(JArray.FromObject(manifest.channel_map)),
                clock_sync = new CheckpointClockSync { client_send_unix_ms = t0 + 3980, client_receive_unix_ms = t0 + 4000,
                    round_trip_ms = 20, server_unix_ms = t0 + 3990, client_sample_zero_elapsed_ms = 4000 },
                clock_observation = new CheckpointClockSync { client_send_unix_ms = selected - 20, client_receive_unix_ms = selected,
                    round_trip_ms = 20, server_unix_ms = selected - 10, client_sample_zero_elapsed_ms = selected - t0 } }, null, "checkpoint_request", selected);
            var availability = MultiRoomProtocolV2Requests.FromBody("multiroom.session.checkpoint_state", new JObject {
                ["schema_version"] = 2, ["session_id"] = sid, ["checkpoint_id"] = "cp_0001", ["revision"] = 1,
                ["checkpoint_state"] = "acknowledged", ["round_id"] = "round_01", ["space_id"] = "space_01",
                ["valid_action_count"] = 4, ["sample_end_index"] = count - 1,
                ["incremental_selection_policy"] = MultiRoomProtocolV2Validation.IncrementalSelectionPolicy,
                ["reason"] = JValue.CreateNull() }, null, "availability_request", selected, manifest: JObject.FromObject(manifest));
            var analysisBody = new JObject { ["schema_version"] = 2, ["session_id"] = sid, ["analysis_id"] = "an_cp_0001_v2",
                ["checkpoint_id"] = "cp_0001", ["analysis_version"] = 2, ["network_metric"] = manifest.network_metric,
                ["incremental_selection_policy"] = MultiRoomProtocolV2Validation.IncrementalSelectionPolicy };
            var analyze = MultiRoomProtocolV2Requests.FromBody("multiroom.session.analyze", analysisBody, null, "analyze_request", selected);
            analysisBody.Remove("checkpoint_id");
            var results = MultiRoomProtocolV2Requests.FromBody("multiroom.session.results", analysisBody, null, "results_request", selected);
            var requests = new[] { create, upload, checkpoint, availability, analyze, results };
            var bundle = new JObject { ["requests"] = new JObject(requests.Select(r => new JProperty(r.Operation.Substring("multiroom.session.".Length), r.Json))),
                ["binary"] = Convert.ToBase64String(upload.Binary) };
            JObject replies;
            string input = Path.GetTempFileName();
            try
            {
                File.WriteAllText(input, bundle.ToString());
                string python = Environment.GetEnvironmentVariable("CAMDETECT_CONTRACT_PYTHON") ?? "python";
                string workspace = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
                string helper = Path.Combine(Application.dataPath, "../Tools/Run-AnalysisWorkerContract.py");
                using var process = Process.Start(new ProcessStartInfo(python, "-B \"" + helper + "\" \"" + Path.Combine(workspace, "detection-server") + "\" \"" + input + "\"") {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
                var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(45000)) { process.Kill(); Assert.Fail("Offline worker contract timed out."); }
                Assert.AreEqual(0, process.ExitCode, error.GetAwaiter().GetResult());
                replies = JObject.Parse(output.GetAwaiter().GetResult());
            }
            finally { File.Delete(input); }
            var queued = MultiRoomProtocolV2Responses.Parse(replies["queued"].ToString(), analyze.Operation, analyze.Id).Body;
            Assert.AreEqual("queued", (string)queued["state"]);
            var available = MultiRoomProtocolV2Responses.Parse(replies["checkpoint_state"].ToString(), availability.Operation, availability.Id).Body;
            Assert.AreEqual("acknowledged", (string)available["checkpoint_state"]);
            var completed = MultiRoomProtocolV2Responses.Parse(replies["completed"].ToString(), results.Operation, results.Id).Body;
            MultiRoomProtocolV2Validation.RequireNetworkMetric(completed, manifest.network_metric);
            MultiRoomProtocolV2Validation.RequireIncrementalSelectionPolicy(completed, MultiRoomProtocolV2Validation.IncrementalSelectionPolicy);
            var result = completed["spaces"][0]; Assert.AreEqual("valid", (string)result["data_quality"]);
            Assert.IsTrue((bool)result["resolved"]); Assert.AreEqual(1, (int)result["analyzed_device_count"]);
            Assert.Greater((long)completed["diagnostics"]["eligible_data_bytes"], int.MaxValue);
            now = exit + 40; schedule.Tick(); Assert.AreEqual(270, schedule.RemainingSeconds, .001);
            now = exit + 310; schedule.Tick(); Assert.AreEqual(AdaptiveStudyState.Ready, schedule.State);
            Assert.IsTrue(schedule.TryBeginAction("space_01", now)); now++;
            Assert.IsTrue(schedule.ApplyResult(new AdaptiveStudyResult { SessionId = sid, SpaceId = (string)result["space_id"], RoundId = 1,
                PhaseIndex = (int)result["phase_index"], CheckpointId = (string)result["checkpoint_id"], SampleEndIndex = (int)result["sample_end_index"],
                AnalysisVersion = "2", Succeeded = true, Quality = (string)result["data_quality"], ObservedDeviceCount = (int)result["device_count"],
                TbdCount = (int)result["tbd_count"], UnresolvedDeviceCount = (int)result["unresolved_device_count"], Resolved = (bool)result["resolved"],
                CohortAssessmentValid = (bool)result["cohort_assessment_valid"] }));
            Assert.AreEqual(AdaptiveStudyState.Active, schedule.State); Assert.IsTrue(schedule.GetProgress("space_01").RetirementPending);
            now += 4; Assert.IsTrue(schedule.TryCompleteAction("space_01", now, out var finalAction)); schedule.Tick();
            Assert.AreEqual(5, finalAction.CompletedAt - finalAction.StartedAt, .001);
            Assert.IsTrue(schedule.GetProgress("space_01").Retired); Assert.AreEqual(2, schedule.CurrentRound.RoundId);
            Assert.AreEqual(0, schedule.GetProgress("space_02").CompletedInPhase);
        }
    }
}
