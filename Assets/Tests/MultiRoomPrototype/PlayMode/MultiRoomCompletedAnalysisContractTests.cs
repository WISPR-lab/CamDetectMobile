using System.Collections;
using System.IO;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        [UnityTest]
        public IEnumerator RetainedByteResultReachesSchedulerAsUnresolvedWithoutParsingInterruption()
        {
            var fixture = JObject.Parse(File.ReadAllText(Path.Combine(Application.dataPath,
                "Tests/Fixtures/MultiRoomProtocolV2/completed_byte_analysis_response.json")));
            Assert.DoesNotThrow(() => MultiRoomProtocolV2Responses.Parse(fixture.ToString(),
                "multiroom.session.results", (string)fixture["id"]), "The unmodified historical response remains readable.");
            JObject received = null;
            wire.AnalysisReply = request => {
                var scope = ResultReply(request, true);
                if ((string)scope["state"] != "completed") return scope;
                var body = (JObject)fixture["body"].DeepClone();
                // Rebind correlation/schedule identities to this fresh simulated
                // run. Keep actual diagnostics, device values and quality intact.
                foreach (string key in new[] { "session_id", "analysis_id", "checkpoint_id", "round_id", "phase_index", "sample_end_index", "waiting_policy_sha256" })
                    body[key] = scope[key].DeepClone();
                foreach (var space in (JArray)body["spaces"])
                {
                    foreach (string key in new[] { "session_id", "checkpoint_id", "round_id", "phase_index", "sample_end_index", "waiting_policy_sha256" })
                        space[key] = body[key].DeepClone();
                    space["incremental_selection_policy"] = scope["incremental_selection_policy"].DeepClone();
                    space["predecessor_analysis_id"] = JValue.CreateNull();
                    space["analyzed_device_count"] = (int)space["device_count"];
                    space["carried_device_count"] = 0; space["skipped_device_count"] = 0; space["unassessed_device_count"] = 0;
                    space["unresolved_device_count"] = 1;
                    foreach (var device in (JArray)space["devices"]) device["assessed"] = true;
                }
                body["incremental_selection_policy"] = scope["incremental_selection_policy"].DeepClone();
                CaptureFakeTransport.AddCohortAnalysisMetadata(body);
                foreach (var space in (JArray)body["spaces"])
                {
                    space["cohort_device_count"] = 4; space["excluded_device_count"] = 2;
                    foreach (var device in (JArray)space["devices"])
                        if ((string)device["data_quality"] != "valid")
                        { device["eligible_candidate"] = false; device["exclusion_reason"] = "phase1_invalid"; }
                }
                return body;
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            coordinator.CaptureSession.StudyAnalysisReceived += body => received = (JObject)body.DeepClone();
            yield return CompleteResultPhase("040001");
            Assert.IsNotNull(received, coordinator.CaptureSession.ErrorCode);
            Assert.AreEqual("invalid_statistics", (string)received["spaces"][0]["data_quality"]);
            Assert.IsFalse((bool)received["spaces"][0]["resolved"]);
            Assert.AreEqual(1, (int)received["spaces"][0]["tbd_count"]);
            Assert.IsTrue(JToken.DeepEquals(fixture["body"]["diagnostics"], received["diagnostics"]));
            StringAssert.Contains("invalid_statistics", coordinator.StudyResultsSummary);
            StringAssert.Contains("This result does not resolve the target.", coordinator.StudyResultsSummary);
            StringAssert.Contains("6 observed devices; 1 TBD", coordinator.StudyResultsSummary);
            StringAssert.Contains("**:**:**:**:00:01 — TBD", coordinator.StudyResultsSummary);
            StringAssert.Contains("4 eligible phase-1 devices; 2 excluded records retained", coordinator.StudyResultsSummary);
            StringAssert.DoesNotContain("**:**:**:**:00:02 — TBD", coordinator.StudyResultsSummary);
            StringAssert.DoesNotContain("**:**:**:**:00:06 — TBD", coordinator.StudyResultsSummary);
            Assert.AreEqual("More evidence needed", coordinator.StudyAnalysisStatus);
            Assert.AreEqual("invalid_statistics", coordinator.AdaptiveStudy.AnalysisBlockReason);
            Assert.IsFalse(coordinator.CaptureSession.Interrupted, coordinator.CaptureSession.ErrorCode);
            Assert.AreNotEqual("RESPONSE_OR_OUTBOX_INVALID", coordinator.CaptureSession.ErrorCode);
            Assert.AreEqual(0, Count("sniffer.stop"));
            Assert.IsTrue(coordinator.CaptureSession.IsActive);
            Assert.IsTrue(wire.Inner.Running);
        }
    }
}
