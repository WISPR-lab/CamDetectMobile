using System.Collections;
using System.Linq;
using System.Reflection;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        private JObject ResultReply(CaptureWireRequest request, bool tbd)
        {
            var sent = JObject.Parse(request.Json)["body"];
            string analysisId = (string)sent["analysis_id"];
            var analysis = wire.Inner.Requests.Last(r => r.Operation == "multiroom.session.analyze" &&
                (string)JObject.Parse(r.Json)["body"]["analysis_id"] == analysisId);
            var analysisBody = JObject.Parse(analysis.Json)["body"];
            var checkpoint = JObject.Parse(wire.Inner.Checkpoints[(string)analysisBody["checkpoint_id"]].Json)["body"];
            var context = checkpoint["study_context"];
            var body = new JObject { ["schema_version"] = 2, ["session_id"] = CaptureFakeTransport.SessionId,
                ["analysis_id"] = analysisId, ["checkpoint_id"] = checkpoint["checkpoint_id"], ["analysis_version"] = 2,
                ["state"] = request.Operation == "multiroom.session.analyze" ? "queued" : "completed",
                ["round_id"] = context["round_id"], ["phase_index"] = context["phase_index"],
                ["sample_end_index"] = checkpoint["sample_end_index"], ["spaces"] = new JArray(),
                ["network_metric"] = checkpoint["network_metric"],
                ["network_units"] = MultiRoomProtocolV2Validation.ByteVolumeUnits,
                ["network_length_definition"] = MultiRoomProtocolV2Validation.ByteVolumeLengthDefinition,
                ["waiting_policy_version"] = 2, ["waiting_policy_sha256"] = new string('a', 64),
                ["incremental_selection_policy"] = context["incremental_selection_policy"],
                ["analysis_profile"] = MultiRoomProtocolV2Validation.StudyProfile,
                ["implemented_classifiers"] = new JArray("ClfSpike"), ["placeholder_classifiers"] = new JArray("ClfSeq"),
                ["diagnostics"] = new JObject { ["capture_frames"] = 100, ["eligible_data_frames"] = 80,
                    ["parsed_device_series"] = 4, ["rejection_reasons"] = new JArray() } };
            if ((string)body["state"] != "completed") { CaptureFakeTransport.AddCohortAnalysisMetadata(body); return body; }
            foreach (var eligible in (JArray)context["eligible_spaces"])
            {
                var space = new JObject();
                foreach (string field in new[] { "session_id", "round_id", "phase_index", "checkpoint_id", "sample_end_index", "analysis_version", "waiting_policy_version", "waiting_policy_sha256", "network_metric", "network_units", "network_length_definition" })
                    space[field] = body[field].DeepClone();
                space["space_id"] = eligible["space_id"]; space["data_quality"] = "valid";
                space["resolved"] = !tbd; space["tbd_count"] = tbd ? 2 : 0;
                space["device_count"] = 4; space["devices_truncated"] = false;
                space["incremental_selection_policy"] = body["incremental_selection_policy"].DeepClone();
                space["predecessor_analysis_id"] = JValue.CreateNull();
                space["analyzed_device_count"] = 4; space["carried_device_count"] = 0; space["skipped_device_count"] = 0;
                space["unassessed_device_count"] = 0; space["unresolved_device_count"] = tbd ? 2 : 0;
                space["devices"] = new JArray(
                    new JObject { ["device_id"] = "AA:00:00:00:00:01", ["monitoring"] = true, ["data_quality"] = "valid" },
                    new JObject { ["device_id"] = "AA:00:00:00:00:02", ["monitoring"] = false, ["data_quality"] = "valid" },
                    new JObject { ["device_id"] = "AA:00:00:00:00:03", ["monitoring"] = tbd ? new JValue("TBD") : new JValue(false), ["data_quality"] = "valid" },
                    new JObject { ["device_id"] = "AA:00:00:00:00:04", ["monitoring"] = tbd ? new JValue("TBD") : new JValue(false), ["data_quality"] = "valid" });
                foreach (var device in (JArray)space["devices"]) device["assessed"] = true;
                ((JArray)body["spaces"]).Add(space);
            }
            CaptureFakeTransport.AddCohortAnalysisMetadata(body);
            return body;
        }

        private IEnumerator CompleteResultPhase(string uid, int tailSeconds = 13)
        {
            for (int repetition = 0; repetition < 4; repetition++)
            {
                AdvanceToDeadline(); yield return new WaitForSeconds(1.1f);
                AckReader(); yield return null; Scan(uid); yield return null;
                Advance(2); yield return new WaitForSeconds(1.1f); Scan(uid); yield return null;
            }
            Advance(tailSeconds); // Ten observed bins, publication boundary, then snapshot grace.
            for (int index = 0; index < 30; index++) { coordinator.CaptureSession.Tick(); coordinator.TickAdaptiveForTests(); yield return null; }
            coordinator.RefreshPresentation(); yield return null;
        }

        [UnityTest]
        public IEnumerator ActualInitialCheckpointDefinitiveFailureStopsEntireStudyAndPreservesIntent()
        {
            wire.Intercept = request => {
                if (request.Operation != "multiroom.session.checkpoint") return null;
                var sent = JObject.Parse(request.Json)["body"];
                var record = captureDisk.Load(); var sync = sent["clock_sync"];
                long offset = (long)sync["server_unix_ms"] + ((long)sync["round_trip_ms"] + 1) / 2 - (long)sync["client_receive_unix_ms"];
                long end = record.client_t0_unix_ms + offset + ((long)sent["sample_end_index"] + 1) * 1000;
                return new JObject { ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = false,
                    ["status"] = 409, ["error"] = "CHECKPOINT_NOT_READY", ["body"] = new JObject {
                        ["code"] = "CHECKPOINT_NOT_READY", ["retryable"] = true, ["retry_after_ms"] = 1000,
                        ["requested_end_exclusive_unix_ms"] = end, ["latest_timestamped_frame_unix_ms"] = end - 100,
                        ["latest_eligible_data_unix_ms"] = end - 100, ["snapshot_unix_ms"] = end + 2000,
                        ["complete_prefix_bytes"] = 8192, ["coverage_deficit_ms"] = 100 } }.ToString();
            };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            Assert.IsTrue(coordinator.CaptureSession.IsActive);
            Assert.AreEqual(0, Count("sniffer.stop"));
            var readiness = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness);
            StringAssert.Contains("Preparing analysis data; follow the current instructions.", readiness.Element("detail").Text.text);
            Assert.IsEmpty(wire.Inner.Checkpoints);
            var original = captureDisk.Load().checkpoint_intents.Single();
            string immutableRequest = original.request.json;
            int health = Count("sniffer.status");
            Advance(31); yield return null; coordinator.RefreshPresentation();
            Assert.IsFalse(coordinator.CaptureSession.IsActive);
            Assert.IsFalse(wire.Inner.Running); Assert.AreEqual(1, Count("sniffer.stop"));
            Assert.Greater(Count("sniffer.status"), health);
            Assert.AreEqual(AdaptiveStudyState.Interrupted, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(4, coordinator.AdaptiveStudy.CompletedActions.Count);
            Assert.AreEqual("CHECKPOINT_BASELINE_UNAVAILABLE", coordinator.CaptureSession.ErrorCode);
            Assert.AreEqual("space_01", (string)coordinator.CaptureSession.Interruption.original.diagnostics["space_id"]);
            Assert.AreEqual(4, (int)coordinator.CaptureSession.Interruption.original.diagnostics["valid_action_count"]);
            var retained = captureDisk.Load();
            Assert.AreEqual(immutableRequest, retained.checkpoint_intents.Single().request.json);
            Assert.AreEqual("deferred", retained.checkpoint_intents.Single().state);
            Assert.AreEqual("deferred", (string)JObject.Parse(retained.checkpoint_intents.Single().availability_pending.json)["body"]["checkpoint_state"]);
            int requestCount = wire.Inner.Requests.Count;
            Advance(10); yield return null;
            Assert.IsFalse(wire.Inner.Requests.Skip(requestCount).Any(r => r.Operation.StartsWith("multiroom.session.")));
            Assert.IsFalse(wire.Inner.Running); Assert.AreEqual(0, Count("multiroom.session.finalize"));
            Assert.IsNotNull(captureDisk.Load());
        }

        [UnityTest]
        public IEnumerator ActualPhaseResultShowsMonitoringAndTbdMacsAboveGraphAndRetainsThemAfterStop()
        {
            wire.AnalysisReply = request => ResultReply(request, true);
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            Assert.AreEqual(2, coordinator.AdaptiveStudy.PhaseIndex);
            Assert.AreEqual(AdaptiveStudyState.Cooldown, coordinator.AdaptiveStudy.State);
            var readiness = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness);
            Assert.AreEqual("Wait in the safe area", readiness.Element("title").Text.text);
            string summary = readiness.Element("detail").Text.text;
            StringAssert.Contains("**:**:**:**:00:01 — Monitoring", summary);
            StringAssert.DoesNotContain("**:**:**:**:00:02", summary);
            StringAssert.DoesNotContain("AA:00:00:00:", summary);
            StringAssert.Contains("**:**:**:**:00:03 — TBD", summary);
            StringAssert.Contains("**:**:**:**:00:04 — TBD", summary);
            StringAssert.Contains("4 observed devices; 2 TBD", summary);
            StringAssert.Contains("phase 1 / cp_0001", summary);
            StringAssert.Contains("Continue the scheduled actions and timing phases", summary);
            StringAssert.Contains("safe area", summary);
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(readiness.Content);
            var bodyText = readiness.Element("detail").Text; bodyText.ForceMeshUpdate();
            Assert.IsFalse(bodyText.isTextTruncated, "Filtered devices and waiting instructions must remain readable above the graph.");
            var bodyCorners = new Vector3[4]; var graphCorners = new Vector3[4];
            // Redesign v2: participants read the phase feedback in the waiting view; "detail" keeps the full text.
            ((RectTransform)readiness.Element("waitingView").Target.transform).GetWorldCorners(bodyCorners);
            ((RectTransform)presenter.SpaceGraph.transform).GetWorldCorners(graphCorners);
            Assert.GreaterOrEqual(bodyCorners[0].y, graphCorners[1].y, "Phase feedback must appear before the graph.");
            Assert.AreEqual(0, Count("sniffer.stop"));
            yield return StopStudy();
            string completed = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Complete).Element("body").Text.text;
            StringAssert.Contains("**:**:**:**:00:03 — TBD", completed);
            StringAssert.Contains("Recorded data was retained", completed);
            StringAssert.DoesNotContain("Continue the scheduled actions", completed);
            var completionScreen = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Complete);
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(completionScreen.Content);
            completionScreen.Element("body").Text.ForceMeshUpdate();
            Assert.IsFalse(completionScreen.Element("body").Text.isTextTruncated);

            // Supply a fresh session service, as after loading an empty outbox.
            // Exercise the public Start command with this coordinator's retained
            // result view; the terminal page does not offer a restart button.
            wire = new StudyCaptureTransport(() => 1000000L + (long)(now * 1000));
            Invoke(provider, "ConfigureHardwareForTests", wire, new CaptureMemoryOutbox(),
                (System.Func<double>)(() => now), (System.Func<long>)(() => 1000000L + (long)(now * 1000)));
            coordinator.ConfigureAnalyzedStudy(provider);
            Assert.IsNotEmpty(coordinator.StudyResultsSummary);
            Assert.IsTrue(coordinator.TryStartPreviewSession(out string startError), startError);
            yield return AwaitPhase(CapturePhase.Active);
            Assert.IsEmpty(coordinator.StudyResultsSummary); Assert.IsNull(coordinator.StudyResultTitle);
            StringAssert.DoesNotContain("AA:00:00:00:00", presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness).Element("detail").Text.text);
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator ActualZeroTbdFinishesOnlyCoveredRoomThenCompletesAfterAllTargets()
        {
            wire.AnalysisReply = request => ResultReply(request, false);
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            Assert.AreEqual(2, coordinator.AdaptiveStudy.CurrentRound.RoundId);
            Assert.AreEqual(0, coordinator.AdaptiveStudy.CompletedForSpace("space_02"));
            Assert.AreEqual(0, Count("sniffer.stop")); Assert.IsTrue(coordinator.CaptureSession.IsActive);
            var readiness = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness);
            // Redesign v2 (screen 16): the round change is a banner over the normal waiting screen.
            Assert.AreEqual("Wait in the safe area", readiness.Element("title").Text.text);
            Assert.IsTrue(readiness.Element("roundBanner").Target.activeSelf);
            StringAssert.StartsWith("New round: Round 2", readiness.Element("roundBanner").Text.text);
            StringAssert.Contains("Continue until every target room has been tested", readiness.Element("detail").Text.text);
            yield return CompleteResultPhase("040002"); yield return AwaitPhase(CapturePhase.Completed);
            Assert.AreEqual(AdaptiveStudyState.Complete, coordinator.AdaptiveStudy.State);
            Assert.AreEqual(8, coordinator.AdaptiveStudy.CompletedActions.Count);
            Assert.AreEqual(1, Count("sniffer.stop")); Assert.AreEqual(1, Count("multiroom.session.finalize"));
            string completed = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Complete).Element("body").Text.text;
            StringAssert.Contains("cp_0001", completed); StringAssert.Contains("cp_0002", completed);
            StringAssert.Contains("**:**:**:**:00:01 — Monitoring", completed);
        }

        [UnityTest]
        public IEnumerator ActualStaleForeignAndAlreadyAppliedResultsCannotReplaceVisibleMacs()
        {
            JObject accepted = null;
            wire.AnalysisReply = request => { var body = ResultReply(request, true); if ((string)body["state"] == "completed") accepted = (JObject)body.DeepClone(); return body; };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001");
            Assert.IsNotNull(accepted); string original = coordinator.StudyResultsSummary;
            foreach (string field in new[] { "stale", "session_id", "checkpoint_id", "sample_end_index", "round_id", "phase_index", "analysis_version", "space_id", "already_applied" })
            {
                var rejected = (JObject)accepted.DeepClone(); var space = rejected["spaces"][0];
                space["devices"][0]["device_id"] = "UNTRUSTED_DEVICE";
                if (field == "stale") space[field] = true;
                else if (field != "already_applied") space[field] = space[field].Type == JTokenType.Integer ? new JValue((int)space[field] + 1) : new JValue("foreign_scope");
                typeof(MultiRoomFlowControllerCore).GetMethod("HandleStudyAnalysis", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(coordinator, new object[] { rejected });
                Assert.AreEqual(original, coordinator.StudyResultsSummary, field);
            }
            StringAssert.DoesNotContain("UNTRUSTED_DEVICE", coordinator.StudyResultsSummary);
            yield return StopStudy();
        }

        [UnityTest]
        public IEnumerator ActualForeignWireScopeNeverDisplaysDeviceClaims()
        {
            wire.AnalysisReply = request => { var body = ResultReply(request, true); if ((string)body["state"] == "completed") body["checkpoint_id"] = "foreign_checkpoint"; return body; };
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            yield return CompleteResultPhase("040001"); yield return AwaitPhase(CapturePhase.Recovery);
            Assert.IsEmpty(coordinator.StudyResultsSummary); Assert.IsNull(coordinator.StudyResultTitle);
            Assert.IsFalse(wire.Inner.Running);
            Assert.IsTrue(coordinator.CaptureSession.Interrupted);
            Assert.AreEqual(0, Count("multiroom.session.abort")); Assert.AreEqual(0, Count("multiroom.session.finalize"));
            StringAssert.DoesNotContain("AA:00:00:00:00", presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness).Element("detail").Text.text);
        }
    }
}
