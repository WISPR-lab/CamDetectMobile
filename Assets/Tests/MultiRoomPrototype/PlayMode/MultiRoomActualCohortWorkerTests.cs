using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        private JObject ReplayCohortWorker(string network, bool deferIntermediate, CaptureWireRequest additional = null)
        {
            var requests = wire.Inner.Requests.ToList();
            if (additional != null) requests.Add(additional);
            var bundle = new JObject { ["network"] = network, ["defer_intermediate"] = deferIntermediate,
                ["requests"] = new JArray(requests.Select(r => new JObject { ["json"] = r.Json,
                    ["binary"] = Convert.ToBase64String(r.Binary ?? Array.Empty<byte>()) })) };
            string input = Path.GetTempFileName();
            try
            {
                File.WriteAllText(input, bundle.ToString());
                string python = Environment.GetEnvironmentVariable("CAMDETECT_CONTRACT_PYTHON") ?? "python";
                string workspace = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
                string helper = Path.Combine(Application.dataPath, "../Tools/Run-CohortWorkerContract.py");
                using var process = Process.Start(new ProcessStartInfo(python, "-B \"" + helper + "\" \"" + Path.Combine(workspace, "detection-server") + "\" \"" + input + "\"") {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
                var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(45000)) { process.Kill(); Assert.Fail("Offline scene cohort worker timed out."); }
                Assert.AreEqual(0, process.ExitCode, error.GetAwaiter().GetResult());
                return JObject.Parse(output.GetAwaiter().GetResult());
            }
            finally { File.Delete(input); }
        }

        private IEnumerator CompleteWorkerActions(string uid, int count)
        {
            for (int i = 0; i < count; i++)
            {
                AdvanceToDeadline(); yield return new WaitForSeconds(1.1f);
                AckReader(); yield return null; Scan(uid); yield return null;
                Advance(5); yield return new WaitForSeconds(1.1f); Scan(uid); yield return null;
            }
        }

        [UnityTest]
        public IEnumerator ActualC6UsesRealServerC4FallbackAndAllSixRecordedActions()
        {
            var queued = new Dictionary<string, JObject>();
            JObject latest = null, deferredReply = null;
            string helperFailure = null;
            bool releaseC6 = false;
            wire.AnalysisReply = request => {
                try
                {
                    string id = (string)JObject.Parse(request.Json)["body"]["analysis_id"];
                    if (request.Operation.EndsWith(".analyze"))
                    {
                        latest = ReplayCohortWorker("variable", true);
                        queued[id] = (JObject)latest["responses"][request.Id]["body"].DeepClone();
                        return (JObject)queued[id].DeepClone();
                    }
                    if (releaseC6 && (string)queued[id]["checkpoint_id"] == "cp_0003")
                        return (JObject)latest["completed"][id].DeepClone();
                    var running = (JObject)queued[id].DeepClone(); running["state"] = "running"; return running;
                }
                catch (Exception e) { helperFailure = e.ToString(); throw; }
            };
            wire.Intercept = request => {
                var body = JObject.Parse(request.Json)["body"];
                if ((string)body?["checkpoint_id"] != "cp_0002") return null;
                try
                {
                    if (request.Operation == "multiroom.session.checkpoint")
                    {
                        if (deferredReply == null) deferredReply = (JObject)ReplayCohortWorker("variable", true, request)["responses"][request.Id];
                        return deferredReply.ToString();
                    }
                    if (request.Operation == "multiroom.session.checkpoint_state" && (string)body["checkpoint_state"] == "deferred")
                        return ReplayCohortWorker("variable", true, request)["responses"][request.Id].ToString();
                    return null;
                }
                catch (Exception e) { helperFailure = e.ToString(); throw; }
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteWorkerActions("040001", 4);
            Advance(10); yield return null;
            Assert.AreEqual(AdaptiveStudyState.Cooldown, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(300, coordinator.AdaptiveStudy.RemainingSeconds, .001);
            Advance(30); yield return null;
            Assert.IsNull(helperFailure, helperFailure);
            Assert.AreEqual(270, coordinator.AdaptiveStudy.RemainingSeconds, .001);
            Assert.AreEqual(1, queued.Count); Assert.AreEqual(0, Count("sniffer.stop"));
            yield return CompleteWorkerActions("040001", 1);
            Advance(13); yield return null; Advance(31); yield return null;
            Assert.IsNull(helperFailure, helperFailure);
            Assert.AreEqual("deferred", captureDisk.Load().checkpoint_intents.Single(x => x.checkpoint_id == "cp_0002").state);
            Assert.AreEqual(0, Count("sniffer.stop"));
            Assert.IsTrue(coordinator.CaptureSession.IsActive);
            yield return CompleteWorkerActions("040001", 1);
            Advance(13); yield return null;
            for (int i = 0; i < 30; i++) { coordinator.CaptureSession.Tick(); coordinator.TickAdaptiveForTests(); yield return null; }
            Assert.IsNull(helperFailure, helperFailure);
            Assert.AreEqual(6, coordinator.AdaptiveStudy.CompletedActions.Count(a => a.SpaceId == "space_01"));
            Assert.AreEqual(2, queued.Count, "The stored prefix and control acknowledgements must drain before C6 analysis.");
            var fact = latest["checkpoints"]["cp_0003"];
            Assert.AreEqual(6, (int)fact["valid_action_count"]);
            Assert.AreEqual(6, ((JArray)fact["valid_windows"]).Count);
            Assert.AreEqual(2, (int)fact["target_count"]);
            CollectionAssert.AreEqual(new[] { "network_signal.bin", "network_signal.bin" }, fact["shared_references"].Values<string>());
            var first = latest["checkpoints"]["cp_0001"]["actions"]["space_01"].Values<float>().ToArray();
            var sixth = fact["actions"]["space_01"].Values<float>().ToArray();
            CollectionAssert.AreEqual(first, sixth.Take(first.Length));
            Assert.AreEqual(30, sixth.Count(x => x == 1));
            Assert.IsTrue(fact["actions"]["space_02"].Values<float>().All(x => x == 0));
            string lastId = queued.Single(x => (string)x.Value["checkpoint_id"] == "cp_0003").Key;
            var completed = latest["completed"][lastId]; var scope = completed["spaces"][0];
            Assert.AreEqual("completed", (string)completed["state"]);
            Assert.AreEqual("cp_0001", (string)scope["predecessor_checkpoint_id"]);
            Assert.AreEqual("intermediate_checkpoint_deferred", (string)scope["fallback_reason"]);
            Assert.AreEqual("cp_0001", (string)scope["cohort_checkpoint_id"]);
            Assert.Greater((long)completed["diagnostics"]["eligible_data_bytes"], int.MaxValue);
            releaseC6 = true; Advance(6); yield return null;
            Assert.IsNull(helperFailure, helperFailure);
            Assert.IsFalse(coordinator.CaptureSession.Interrupted);
            Assert.AreEqual(6, coordinator.AdaptiveStudy.CompletedActions.Count(a => a.SpaceId == "space_01"));
            Assert.AreEqual(0, coordinator.AdaptiveStudy.CompletedForSpace("space_02"));
            Assert.AreEqual(0, Count("sniffer.stop"));
            StringAssert.Contains("cp_0003", coordinator.StudyResultsSummary);
            // End this deliberately partial fixture through the existing stop
            // path. C5 remains deferred; never manufacture its acknowledgement
            // or assert successful finalization merely to clean up the test.
            coordinator.StopPreviewSession(); yield return AwaitPhase(CapturePhase.Recovery);
            Assert.IsFalse(wire.Inner.Running); Assert.AreEqual(1, Count("sniffer.stop"));
            Assert.AreEqual(0, Count("multiroom.session.finalize"));
        }

        [UnityTest]
        public IEnumerator ActualRealServerNoInputFailureStopsIndependentlyWithoutParserInterruption()
        {
            JObject generated = null; string helperFailure = null;
            wire.AnalysisReply = request => {
                try
                {
                    string id = (string)JObject.Parse(request.Json)["body"]["analysis_id"];
                    if (request.Operation.EndsWith(".analyze"))
                    { generated = ReplayCohortWorker("empty", false); return (JObject)generated["responses"][request.Id]["body"].DeepClone(); }
                    return (JObject)generated["completed"][id].DeepClone();
                }
                catch (Exception e) { helperFailure = e.ToString(); throw; }
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteWorkerActions("040001", 4); Advance(16); yield return null;
            Assert.IsNull(helperFailure, helperFailure);
            Assert.IsNotNull(generated);
            var response = ((JObject)generated["completed"]).Properties().Single().Value;
            Assert.AreEqual("failed", (string)response["state"]);
            Assert.AreEqual("CHECKPOINT_BASELINE_UNAVAILABLE", (string)response["failure_code"]);
            Assert.AreEqual("CHECKPOINT_BASELINE_UNAVAILABLE", coordinator.CaptureSession.ErrorCode);
            Assert.IsTrue(coordinator.CaptureSession.Interrupted);
            Assert.AreEqual(1, Count("sniffer.stop")); Assert.AreEqual(0, Count("multiroom.session.finalize"));
            Assert.AreEqual(4, coordinator.AdaptiveStudy.CompletedActions.Count);
            int sent = wire.Inner.Requests.Count; Advance(20); yield return null;
            Assert.IsFalse(wire.Inner.Requests.Skip(sent).Any(r => r.Operation.StartsWith("multiroom.session.")));
        }
    }
}
