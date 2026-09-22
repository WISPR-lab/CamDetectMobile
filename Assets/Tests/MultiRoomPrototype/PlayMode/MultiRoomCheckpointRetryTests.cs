using System;
using System.IO;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomAnalyzedSessionTests
    {
        private sealed class CheckpointTimeoutTransport : IMultiRoomCaptureFailureTransport
        {
            private readonly StudyTransport inner;
            public CheckpointTimeoutTransport(StudyTransport inner) { this.inner = inner; }
            public void Cancel() => inner.Cancel();
            public void SendCleanup(CaptureWireRequest request, Action<string> response) => inner.SendCleanup(request, response);
            public void Send(CaptureWireRequest request, Action<string> response) => inner.Send(request, response);
            public void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed) => inner.Send(request, response);
            public void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed, Action<CaptureTransportFailure> failed)
            {
                if (request.Operation != "multiroom.session.checkpoint") { inner.Send(request, response); return; }
                inner.Requests.Add(request); observed(""); failed(CaptureTransportFailure.Timeout);
            }
        }

        [Test] public void NativeCheckpointTimeoutPreservesUnknownAcknowledgementAndSpecificFailureWithoutJsonParseInterruption()
        {
            session = new MultiRoomCaptureSession(new CheckpointTimeoutTransport(wire), disk, () => now, () => 1000000L + (long)(now * 1000));
            var context = At480Bins(); Select480(context); Advance(2);
            Assert.IsTrue(session.Interrupted); Assert.IsTrue(session.CaptureStopped);
            Assert.AreEqual("REQUEST_TIMEOUT_CAPTURE_UNCONFIRMED", session.Interruption.original.code);
            var intent = disk.Load().checkpoint_intents.Single();
            Assert.AreEqual(intent.request.id, session.Interruption.original.request_id);
            Assert.AreEqual("unknown", session.Interruption.submitted_requests.Single(x => x.request.id == intent.request.id).acknowledgement);
            Assert.IsFalse(session.Interruption.secondary.Any(x => x.code == "RESPONSE_OR_OUTBOX_INVALID" || x.code == "HISTORICAL_ACK_PRESERVATION_FAILED"));
            Assert.IsNull(session.Interruption.original.response_status, "A local timeout is not a server rejection.");
            int requests = wire.Requests.Count; Advance(10);
            Assert.AreEqual(requests, wire.Requests.Count); Assert.AreEqual(0, session.CheckpointCount);
            Assert.AreEqual(1, wire.Requests.Count(x => x.Operation == "sniffer.stop"));
        }

        private string NotReady(CaptureWireRequest request, int deficit = 125)
        {
            var body = JObject.Parse(request.Json)["body"];
            var sync = body["clock_sync"];
            long offset = (long)sync["server_unix_ms"] + ((long)sync["round_trip_ms"] + 1) / 2 - (long)sync["client_receive_unix_ms"];
            long end = disk.Load().client_t0_unix_ms + offset + ((long)body["sample_end_index"] + 1) * 1000;
            return new JObject {
                ["id"] = request.Id, ["op"] = request.Operation, ["ok"] = false, ["status"] = 409,
                ["error"] = "CHECKPOINT_NOT_READY", ["body"] = new JObject {
                    ["code"] = "CHECKPOINT_NOT_READY", ["retryable"] = true, ["retry_after_ms"] = 1000,
                    ["requested_end_exclusive_unix_ms"] = end,
                    ["latest_timestamped_frame_unix_ms"] = end - deficit,
                    ["latest_eligible_data_unix_ms"] = end - deficit - 100,
                    ["snapshot_unix_ms"] = 1000000L + (long)(now * 1000),
                    ["complete_prefix_bytes"] = 16384, ["coverage_deficit_ms"] = deficit
                }
            }.ToString(Formatting.None);
        }

        private JObject At480Bins()
        {
            var context = FourActionsAndTail();
            Advance(480 - (int)now);
            Assert.AreEqual(479, session.CompletedSampleEndIndex);
            return context;
        }

        private void Select480(JObject context)
        {
            Assert.IsTrue(session.TryQueueStudyCheckpoint(context, "phase_end", 1, 4, 4, out var id, out var end));
            Assert.AreEqual("cp_0001", id); Assert.AreEqual(479, end);
        }

        [Test] public void CaptureOnlyCheckpointAlsoUsesGraceAndStructuredRetryWithoutEnablingAnalysis()
        {
            wire.EnableStudy = false; Start(false); Advance(5);
            for (int i = 0; i < 4; i++) session.ActionCompleted();
            int attempts = 0;
            wire.Intercept = request => request.Operation == "multiroom.session.checkpoint" && ++attempts == 1 ? NotReady(request) : null;
            Advance(10); Assert.AreEqual(0, attempts);
            Assert.AreEqual(14, disk.Load().checkpoint_intents.Single().required_sample_end_index);
            Advance(2); Assert.AreEqual(1, attempts); Assert.IsTrue(session.IsActive);
            Advance(1); Assert.AreEqual(2, attempts); Assert.AreEqual(1, session.CheckpointCount);
            Assert.IsFalse(wire.Requests.Any(x => x.Operation == "sniffer.stop" || MultiRoomAnalyzedProtocol.IsAnalysisOperation(x.Operation)));
            Assert.IsNull(disk.Load().manifest.network_metric, "Capture-only historical metric semantics are unchanged.");
        }

        [Test] public void FractionallyShort480BinSnapshotRetriesOriginalCutoffAfterGraceWithoutStopping()
        {
            var context = At480Bins(); int attempts = 0;
            wire.Intercept = request => request.Operation == "multiroom.session.checkpoint" && ++attempts == 1 ? NotReady(request) : null;
            Select480(context);
            var selected = disk.Load().checkpoint_intents.Single(); string original = selected.request.json;
            Assert.AreEqual(480, (int)JObject.Parse(original)["body"]["sample_end_index"] + 1);
            Assert.AreEqual(MultiRoomProtocolV2Validation.ByteVolumeMetric, (string)JObject.Parse(original)["body"]["network_metric"]);
            session.SetActive("space_02"); session.Observe("action_started");
            Advance(1); Assert.AreEqual(0, attempts, "Snapshot grace must elapse even when uploads already acknowledged.");
            Advance(1); Assert.AreEqual(1, attempts);
            Assert.AreEqual("backoff", disk.Load().checkpoint_intents.Single().state);
            Assert.AreEqual(0, session.CheckpointCount); Assert.IsTrue(session.IsActive); Assert.IsTrue(wire.Capture.Running);
            StringAssert.Contains("Preparing analysis data", session.CheckpointPreparationStatus);
            Advance(1);
            Assert.AreEqual(2, attempts); Assert.AreEqual(1, session.CheckpointCount);
            var sent = wire.Requests.Where(x => x.Operation == "multiroom.session.checkpoint").ToArray();
            Assert.AreEqual(2, sent.Length); Assert.AreEqual(sent[0].Id, sent[1].Id);
            Assert.AreEqual(original, sent[0].Json); Assert.AreEqual(original, sent[1].Json);
            Assert.AreEqual(1, wire.Capture.Checkpoints.Count); Assert.IsTrue(session.IsActive);
            Assert.IsFalse(wire.Requests.Any(x => x.Operation == "sniffer.stop"));
            Assert.AreEqual("acknowledged", disk.Load().checkpoint_intents.Single().state);
            Assert.AreEqual(480, session.UploadedActionSampleCount, "Retry housekeeping must not force one-row uploads.");
            Assert.IsTrue(disk.Load().samples.Any(x => x.index >= 480));
            session.SetActive(null); session.Observe("action_finished"); session.ActionCompleted(); Pump();
            Assert.Greater(session.UploadedActionSampleCount, 480, "Ordinary action completion flushes later rows without changing the checkpoint.");
        }

        [TestCase("multiroom.session.upload_action")]
        [TestCase("multiroom.session.append_events")]
        public void FixedCheckpointWaitsForOnlyItsRequiredPrefixAcknowledgements(string operation)
        {
            var context = At480Bins(); session.Observe("action_finished"); wire.HoldOperation = operation;
            Select480(context); Pump(); Advance(3);
            Assert.IsEmpty(wire.Capture.Checkpoints); Assert.IsNotNull(wire.Release);
            var frozen = disk.Load().checkpoint_intents.Single();
            Assert.AreEqual(479, frozen.required_sample_end_index);
            wire.Release(); Pump();
            Assert.AreEqual(1, session.CheckpointCount); Assert.IsTrue(session.IsActive);
            Assert.AreEqual(479, (int)JObject.Parse(wire.Capture.Checkpoints["cp_0001"].Json)["body"]["sample_end_index"]);
        }

        [Test] public void HeldCheckpointBuildDoesNotBlockHealthEventsOrLaterSamplesAndStopPreemptsItsCallback()
        {
            var context = At480Bins(); wire.HoldOperation = "multiroom.session.checkpoint";
            Select480(context); Advance(2); Assert.IsNotNull(wire.Release);
            int health = wire.Requests.Count(x => x.Operation == "sniffer.status");
            int samples = session.UploadedActionSampleCount; long events = session.EventCount;
            for (int i = 0; i < 32; i++) session.Observe("transit_started");
            session.ActionCompleted(); Advance(5);
            Assert.Greater(session.UploadedActionSampleCount, samples); Assert.Greater(session.EventCount, events);
            Assert.AreEqual(health + 1, wire.Requests.Count(x => x.Operation == "sniffer.status"));
            Assert.IsTrue(session.IsActive); Assert.AreEqual(0, session.CheckpointCount);
            session.Finish(true); Pump(); Assert.IsFalse(wire.Capture.Running);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase, session.ErrorCode);
            Assert.IsNotNull(disk.Json); Assert.IsFalse(session.SessionFinalized);
            Assert.AreEqual("created", wire.Capture.TerminalState);
            wire.Release(); Pump(); Assert.AreEqual(0, session.CheckpointCount, "Late build receipt cannot revive a stopped generation.");
            Assert.IsFalse(wire.Requests.Any(x => x.Operation == "multiroom.session.finalize"));
        }

        [Test] public void HealthyCheckpointBuildBeyondBothOldTimeoutsAcknowledgesOnceWhileHealthAndSamplesContinue()
        {
            var context = At480Bins(); wire.HoldOperation = "multiroom.session.checkpoint";
            Select480(context); Advance(2); Assert.IsNotNull(wire.Release);
            string fixedRequest = disk.Load().checkpoint_intents.Single().request.json;
            int health = wire.Requests.Count(x => x.Operation == "sniffer.status");
            int firstSampleCount = session.Vectors.Samples.Count;
            Advance(20); // Exceeds both the former 10s RFCOMM and 15s session deadlines.
            Assert.IsTrue(session.IsActive, session.ErrorCode); Assert.IsTrue(wire.Capture.Running);
            Assert.AreEqual(health + 4, wire.Requests.Count(x => x.Operation == "sniffer.status"));
            Assert.AreEqual(firstSampleCount + 20, session.Vectors.Samples.Count);
            Assert.AreEqual(0, session.CheckpointCount);
            Assert.AreEqual(1, wire.Requests.Count(x => x.Operation == "multiroom.session.checkpoint"));
            wire.Release(); Pump();
            Assert.AreEqual(1, session.CheckpointCount); Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.AreEqual("acknowledged", disk.Load().checkpoint_intents.Single().state);
            Assert.AreEqual(fixedRequest, disk.Load().checkpoint_intents.Single().request.json);
            Assert.IsFalse(wire.Requests.Any(x => x.Operation == "sniffer.stop"));
        }

        [Test] public void CheckpointMissingBeyondBoundInterruptsWithUnknownCommitAndNeverReplaysOrRevivesLateReply()
        {
            var context = At480Bins(); wire.HoldOperation = "multiroom.session.checkpoint";
            Select480(context); Advance(2);
            var intent = disk.Load().checkpoint_intents.Single();
            int health = wire.Requests.Count(x => x.Operation == "sniffer.status");
            Advance((int)CaptureWireRequest.CheckpointTimeoutSeconds + 4);
            Assert.IsTrue(session.IsActive, session.ErrorCode);
            Assert.GreaterOrEqual(wire.Requests.Count(x => x.Operation == "sniffer.status"), health + 24);
            Advance(1);
            Assert.IsTrue(session.Interrupted); Assert.IsTrue(session.CaptureStopped);
            Assert.AreEqual("REQUEST_TIMEOUT_CAPTURE_UNCONFIRMED", session.ErrorCode);
            Assert.AreEqual(intent.request.id, session.Interruption.original.request_id);
            Assert.AreEqual("cp_0001", session.Interruption.original.checkpoint_id);
            var retained = disk.Load().checkpoint_intents.Single();
            Assert.AreEqual(intent.request.json, retained.request.json);
            Assert.AreEqual(intent.request.binary_base64, retained.request.binary_base64);
            Assert.AreEqual("unknown", session.Interruption.submitted_requests.Single(x => x.request.id == intent.request.id).acknowledgement);
            int requests = wire.Requests.Count;
            wire.Release(); Advance(5);
            Assert.IsTrue(session.Interrupted); Assert.AreEqual(0, session.CheckpointCount);
            Assert.AreEqual(requests, wire.Requests.Count, "A late callback must not restart or replay experimental requests.");
            Assert.AreEqual(1, wire.Requests.Count(x => x.Operation == "multiroom.session.checkpoint"));
            Assert.AreEqual(1, wire.Requests.Count(x => x.Operation == "sniffer.stop"));
            Assert.IsFalse(wire.Requests.Any(x => x.Operation == "multiroom.session.finalize"));
        }

        [Test] public void BackoffRetainsNewRowsForOrdinaryBatchingWhileEventAndActionFlushesContinue()
        {
            var context = At480Bins();
            wire.Intercept = request => request.Operation == "multiroom.session.checkpoint" ? NotReady(request) : null;
            Select480(context); Advance(2);
            int uploads = wire.Requests.Count(x => x.Operation == "multiroom.session.upload_action");
            long events = session.EventCount;
            Advance(6);
            Assert.AreEqual(uploads, wire.Requests.Count(x => x.Operation == "multiroom.session.upload_action"));
            Assert.GreaterOrEqual(disk.Load().samples.Count, 8, "Newer rows remain durably buffered under the established batch threshold.");
            for (int i = 0; i < 32; i++) session.Observe("transit_started");
            Pump(); Assert.AreEqual(events + 32, session.EventCount, "Ordinary event batches bypass a backoff checkpoint.");
            session.ActionCompleted(); Pump();
            Assert.Greater(wire.Requests.Count(x => x.Operation == "multiroom.session.upload_action"), uploads);
            Assert.IsTrue(session.IsActive); Assert.IsTrue(wire.Capture.Running);
            Assert.AreEqual(479, disk.Load().checkpoint_intents.Single().required_sample_end_index);
        }

        [Test] public void RetryBudgetDefersWithoutRecoveryOrStopAndFinalStopRetainsReplayableEvidence()
        {
            var context = At480Bins();
            wire.Intercept = request => request.Operation == "multiroom.session.checkpoint" ? NotReady(request) : null;
            Select480(context); Advance(2);
            string original = disk.Load().checkpoint_intents.Single().request.json;
            int deferred = 0; session.CheckpointDeferred += id => { Assert.AreEqual("cp_0001", id); deferred++; };
            Advance(30);
            Assert.AreEqual(1, deferred); Assert.IsTrue(session.HasDeferredCheckpoints); Assert.IsFalse(session.CheckpointPending);
            Assert.IsTrue(session.IsActive); Assert.IsTrue(wire.Capture.Running); Assert.AreEqual("", session.ErrorCode);
            int attempts = wire.Requests.Count(x => x.Operation == "multiroom.session.checkpoint");
            Assert.That(attempts, Is.InRange(2, 10)); Advance(10);
            Assert.AreEqual(attempts, wire.Requests.Count(x => x.Operation == "multiroom.session.checkpoint"));
            Assert.IsFalse(wire.Requests.Any(x => x.Operation == "sniffer.stop"));
            session.Finish(false); Pump();
            Assert.IsTrue(session.CaptureStopped); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.AreEqual("CHECKPOINT_DEFERRED", session.ErrorCode); Assert.AreEqual("created", wire.Capture.TerminalState);
            Assert.IsFalse(wire.Requests.Any(x => x.Operation == "multiroom.session.finalize" || x.Operation == "multiroom.session.abort"));
            Assert.AreEqual(original, disk.Load().checkpoint_intents.Single().request.json);
            Assert.IsTrue(disk.Load().checkpoint_completion_deferred);
        }

        [Test] public void DeferredCheckpointDoesNotBlockLaterCumulativeCheckpoint()
        {
            var context = At480Bins();
            wire.Intercept = request => request.Operation == "multiroom.session.checkpoint" &&
                (string)JObject.Parse(request.Json)["body"]["checkpoint_id"] == "cp_0001" ? NotReady(request) : null;
            Select480(context); Advance(32); Assert.IsTrue(session.IsCheckpointDeferred("cp_0001"));
            Assert.IsTrue(session.TryQueueStudyCheckpoint(context, "post_action", 1, 4, 5, out var id, out var end));
            Assert.AreEqual("cp_0002", id); Assert.Greater(end, 479); Advance(2);
            Assert.AreEqual(1, session.CheckpointCount); Assert.IsTrue(wire.Capture.Checkpoints.ContainsKey("cp_0002"));
            Assert.IsFalse(wire.Capture.Checkpoints.ContainsKey("cp_0001")); Assert.IsTrue(session.IsActive);
        }

        [Test] public void RetryBudgetExpiresEvenWithLastBuildResponsePendingWithoutDuplicatingIt()
        {
            var context = At480Bins();
            wire.Intercept = request => request.Operation == "multiroom.session.checkpoint" ? NotReady(request) : null;
            Select480(context); Advance(22); // Attempts at482,483,485,488,492,497,502.
            wire.HoldOperation = "multiroom.session.checkpoint"; Advance(5);
            Assert.IsNotNull(wire.Release); Assert.AreEqual("in_flight", disk.Load().checkpoint_intents.Single().state);
            int attempts = wire.Requests.Count(x => x.Operation == "multiroom.session.checkpoint");
            Advance(5); Assert.AreEqual(512, now);
            Assert.IsTrue(session.HasDeferredCheckpoints); Assert.IsTrue(session.IsActive); Assert.IsTrue(wire.Capture.Running);
            Assert.AreEqual(attempts, wire.Requests.Count(x => x.Operation == "multiroom.session.checkpoint"));
            session.Finish(true); Pump(); Assert.IsTrue(session.CaptureStopped);
            wire.Release(); Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
            Assert.AreEqual(0, session.CheckpointCount); Assert.IsNotNull(disk.Json);
        }

        [Test] public void AtomicRestartPreservesMetricFixedCutoffAndRetryIdentityWithoutAutomaticRecordingOrFinalization()
        {
            var context = At480Bins();
            wire.Intercept = request => request.Operation == "multiroom.session.checkpoint" ? NotReady(request) : null;
            Select480(context); Advance(2); session.Finish(true); Pump();
            string path = Path.Combine(Application.temporaryCachePath, "checkpoint-retry-" + Guid.NewGuid().ToString("N") + ".json");
            var atomic = new AtomicCaptureOutbox(path);
            try
            {
                atomic.Save(disk.Load()); var original = atomic.Load().checkpoint_intents.Single();
                Assert.AreEqual("deferred", original.state);
                Assert.AreEqual(MultiRoomProtocolV2Validation.ByteVolumeMetric, atomic.Load().manifest.network_metric);
                session = new MultiRoomCaptureSession(wire, atomic, () => now, () => 1000000L + (long)(now * 1000));
                Pump(); Assert.AreEqual(CapturePhase.Recovery, session.Phase);
                int before = wire.Requests.Count;
                wire.Intercept = null; Assert.IsTrue(session.Recover(false)); Pump();
                Assert.AreEqual("deferred", atomic.Load().checkpoint_intents.Single().state);
                Assert.AreEqual(original.request.json, atomic.Load().checkpoint_intents.Single().request.json);
                Assert.IsTrue(session.Interrupted); Assert.IsEmpty(wire.Capture.Checkpoints);
                Assert.IsFalse(wire.Requests.Skip(before).Any(r => r.Operation.StartsWith("multiroom.session.")));
                Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsFalse(session.SessionFinalized);
                Assert.AreEqual(1, wire.Requests.Count(x => x.Operation == "sniffer.start"));
            }
            finally { atomic.Delete(); if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp"); }
        }

        [TestCase("code")]
        [TestCase("retryable")]
        [TestCase("requested_end_exclusive_unix_ms")]
        public void MalformedOrForeignNotReadyEvidenceStillInvokesSafetyCleanup(string field)
        {
            var context = At480Bins();
            wire.Intercept = request => {
                if (request.Operation != "multiroom.session.checkpoint") return null;
                var error = JObject.Parse(NotReady(request));
                if (field == "code") error["body"][field] = "OTHER_ERROR";
                else if (field == "retryable") error["body"][field] = false;
                else error["body"][field] = (long)error["body"][field] + 1000;
                return error.ToString(Formatting.None);
            };
            Select480(context); Advance(2);
            Assert.AreEqual(CapturePhase.Recovery, session.Phase); Assert.IsTrue(session.CaptureStopped);
            Assert.IsFalse(session.HasDeferredCheckpoints); Assert.IsTrue(session.Interrupted);
            Assert.AreEqual(field == "code" ? "OTHER_ERROR" : "CHECKPOINT_NOT_READY", session.Interruption.original.code);
            Assert.IsFalse(session.IsActive, "Untrusted NOT_READY evidence is a terminal failure; the specific server diagnostic remains recorded.");
            Assert.AreEqual(1, wire.Requests.Count(x => x.Operation == "sniffer.stop"));
        }
    }
}
