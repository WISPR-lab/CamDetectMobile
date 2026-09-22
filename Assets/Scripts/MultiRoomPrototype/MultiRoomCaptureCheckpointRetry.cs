using System;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public sealed partial class MultiRoomCaptureSession
    {
        public const double SnapshotGraceSeconds = MultiRoomAnalyzedStudyBuildProfile.SnapshotGraceSeconds;
        public const double CheckpointRetryBudgetSeconds = MultiRoomAnalyzedStudyBuildProfile.CheckpointRetryBudgetSeconds;
        private CaptureWireRequest checkpointInFlight;
        private double checkpointRequestDeadline;
        public event Action<string> CheckpointDeferred;
        public bool HasDeferredCheckpoints => record?.checkpoint_intents.Any(x => x.state == "deferred") == true;
        public bool IsCheckpointDeferred(string id) => record?.checkpoint_intents.Any(x => x.checkpoint_id == id && x.state == "deferred") == true;
        public string CheckpointPreparationStatus => record?.checkpoint_intents.Any(x => x.state == "grace" || x.state == "backoff" || x.state == "in_flight") == true
            ? "Preparing analysis data; follow the current instructions."
            : HasDeferredCheckpoints ? "Some analysis data is deferred; follow the current instructions." : "";
        private bool OutstandingCheckpointIntents => record?.checkpoint_intents.Any(x => x.state != "acknowledged") == true;
        private bool RetryingCheckpointIntents => record?.checkpoint_intents.Any(x => x.state != "acknowledged" && x.state != "deferred") == true;

        // Called once at the existing cutoff-selection point, after choosing only
        // publishable bins. Its independent bound reserves room even when the
        // transport outbox is full; growing samples never move this cutoff.
        private void AddCheckpointIntent(CaptureWireRequest request)
        {
            if (record.checkpoint_intents.Count >= 320) throw new InvalidOperationException("CHECKPOINT_INTENT_BOUND");
            var body = JObject.Parse(request.Json)["body"];
            string id = (string)body["checkpoint_id"];
            if (record.checkpoint_intents.Any(x => x.checkpoint_id == id)) throw new InvalidOperationException("CHECKPOINT_INTENT_DUPLICATE");
            long selected = utc();
            var intent = new CaptureCheckpointIntent {
                request = CapturePending.From(request), checkpoint_id = id,
                required_sample_end_index = (int)body["sample_end_index"], required_event_sequence = record.next_event_sequence - 1,
                selected_unix_ms = selected, not_before_unix_ms = selected + (long)(SnapshotGraceSeconds * 1000),
                next_attempt_unix_ms = selected + (long)(SnapshotGraceSeconds * 1000)
            };
            QueueCheckpointAvailability(intent, "preparation_pending");
            record.checkpoint_intents.Add(intent);
        }

        private bool CheckpointPrefixAcknowledged(CaptureCheckpointIntent intent)
        {
            if (record.last_acknowledged_sequence < intent.required_event_sequence) return false;
            int end = 0;
            foreach (var receipt in record.receipts.OrderBy(x => x.sample_start_index))
            {
                if (receipt.sample_start_index != end) return false;
                end += receipt.sample_count;
                if (end > intent.required_sample_end_index) return true;
            }
            return false;
        }

        private void TickCheckpointIntents()
        {
            if (Interrupted || record == null || (!IsActive && Phase != CapturePhase.Synchronizing)) return;
            // Only a proven NOT_READY reply enables budget-based deferral.
            // Expire other intents even while one checkpoint occupies the lane.
            foreach (var intent in record.checkpoint_intents.Where(x => x.state == "backoff" && x.diagnostics != null && utc() >= x.retry_deadline_unix_ms).ToArray())
            {
                DeferCheckpoint(intent);
                if (Interrupted) return;
            }
            if (checkpointInFlight != null)
            {
                var active = record.checkpoint_intents.Single(x => x.request.id == checkpointInFlight.Id);
                if (active.state == "in_flight" && active.diagnostics != null && utc() >= active.retry_deadline_unix_ms) DeferCheckpoint(active);
                if (Interrupted) return;
                // Keep correlation for this one uncertain build. Deferring does
                // not create a concurrent retry, and Stop still cancels it.
                if (checkpointInFlight != null && clock() >= checkpointRequestDeadline)
                    LatchInterruption(Failure("REQUEST_TIMEOUT_CAPTURE_UNCONFIRMED", "Checkpoint acknowledgement timed out; remote commit is unknown", checkpointInFlight));
                return;
            }
            // Only the proven retryable response enables this budget path. A
            // transport timeout keeps the existing uncertain-response recovery.
            if (!RetryingCheckpointIntents) return;
            var retrying = record.checkpoint_intents.Where(x => x.state != "acknowledged" && x.state != "deferred").ToArray();
            int requiredEnd = retrying.Max(x => x.required_sample_end_index);
            long requiredSequence = retrying.Max(x => x.required_event_sequence);
            if (record.samples.Any(x => x.index <= requiredEnd) || record.events.Any(x => x.sequence <= requiredSequence))
            {
                // Retry only a prefix that could not enter the bounded queue at
                // selection. Newer rows keep ordinary 256-row/action-completion
                // batching; a snapshot wait must not create 1-Hz uploads.
                int queued = record.pending.Count;
                QueueAll();
                if (record.pending.Count != queued) Save();
            }
            var next = record.checkpoint_intents.FirstOrDefault(x => x.state != "deferred" && x.state != "acknowledged" &&
                utc() >= x.not_before_unix_ms && utc() >= x.next_attempt_unix_ms && CheckpointPrefixAcknowledged(x) && CheckpointAvailabilityAcknowledged(x));
            if (next == null) return;
            if (next.first_attempt_unix_ms == 0)
            {
                next.first_attempt_unix_ms = utc();
                next.retry_deadline_unix_ms = utc() + (long)(CheckpointRetryBudgetSeconds * 1000);
            }
            next.state = "in_flight"; next.attempt_count++; Save();
            var request = next.request.Request((string)record.manifest.study?["profile"]);
            Send(request, body =>
            {
                // A terminal local deferral is immutable control evidence. A
                // late successful build receipt is retained in the submitted
                // request ledger, but cannot revive this abandoned intent.
                if (UsesCheckpointAvailability && next.state == "deferred") return;
                var sent = (JObject)JObject.Parse(request.Json)["body"];
                AcknowledgeCheckpoint(sent, body);
                next.state = "acknowledged"; Save();
            }, checkpointLane: true);
        }

        private bool HandleCheckpointNotReady(CaptureWireRequest request, string json)
        {
            if (Interrupted) return false;
            var intent = record?.checkpoint_intents.SingleOrDefault(x => x.request.id == request.Id);
            if (intent == null || !MultiRoomProtocolV2Responses.TryParseCheckpointNotReady(json, request.Operation, request.Id, out JObject evidence)) return false;
            var sent = JObject.Parse(request.Json)["body"];
            var sync = sent["clock_sync"];
            long offset = (long)sync["server_unix_ms"] + ((long)sync["round_trip_ms"] + 1) / 2 - (long)sync["client_receive_unix_ms"];
            long expectedEnd = record.client_t0_unix_ms + offset + ((long)sent["sample_end_index"] + 1) * 1000;
            if ((long)evidence["requested_end_exclusive_unix_ms"] != expectedEnd) return false;
            intent.diagnostics = (JObject)evidence.DeepClone();
            if (utc() >= intent.retry_deadline_unix_ms) DeferCheckpoint(intent);
            else
            {
                int delay = Math.Min(5000, Math.Max((int)evidence["retry_after_ms"], 1000 * Math.Min(5, intent.attempt_count)));
                intent.state = "backoff";
                intent.next_attempt_unix_ms = Math.Min(intent.retry_deadline_unix_ms, utc() + delay);
                Diagnostic?.Invoke("[MultiRoomCheckpoint] id=" + intent.checkpoint_id + " state=backoff attempt=" + intent.attempt_count +
                    " retry_after_ms=" + delay + " coverage_deficit_ms=" + evidence["coverage_deficit_ms"]);
                Save(); Changed?.Invoke();
            }
            return true;
        }

        private void DeferCheckpoint(CaptureCheckpointIntent intent)
        {
            if (intent.state == "deferred") return;
            intent.state = "deferred"; intent.next_attempt_unix_ms = 0;
            QueueCheckpointAvailability(intent, "deferred", "CHECKPOINT_NOT_READY");
            Save();
            Diagnostic?.Invoke("[MultiRoomCheckpoint] id=" + intent.checkpoint_id + " state=deferred attempts=" + intent.attempt_count);
            if (UsesCheckpointAvailability && IsInitialCheckpoint(intent))
                StopForUnavailableBaseline(intent, null, "CHECKPOINT_NOT_READY");
            CheckpointDeferred?.Invoke(intent.checkpoint_id); Changed?.Invoke();
        }

        private void RetainOutstandingCheckpointsAtStop()
        {
            if (IsAnalyzedStudy && OutstandingCheckpointIntents) record.checkpoint_completion_deferred = true;
            foreach (var intent in record.checkpoint_intents.Where(x => x.state != "acknowledged"))
            { intent.state = "deferred"; intent.next_attempt_unix_ms = 0; }
        }

        private void PrepareCheckpointRecovery(bool abort)
        {
            if (abort) { record.checkpoint_intents.Clear(); record.checkpoint_completion_deferred = false; return; }
            foreach (var intent in record.checkpoint_intents.Where(x => x.state != "acknowledged"))
            {
                // Explicit synchronization grants one bounded replay attempt cycle.
                // Cutoff, metric, clock evidence, transport ID and barriers survive.
                intent.state = "backoff"; intent.next_attempt_unix_ms = Math.Max(utc(), intent.not_before_unix_ms);
                intent.first_attempt_unix_ms = utc(); intent.retry_deadline_unix_ms = utc() + (long)(CheckpointRetryBudgetSeconds * 1000);
            }
        }

        private void AcknowledgeCheckpoint(JObject sent, JObject body)
        {
            foreach (string key in new[] { "checkpoint_id", "checkpoint_type", "sample_end_index", "channel_map_hash", "network_metric" })
                if (!JToken.DeepEquals(sent[key], body[key])) throw new InvalidOperationException("CHECKPOINT_RECEIPT_SCOPE");
            if ((int)body["target_count"] != record.manifest.channel_map.Length) throw new InvalidOperationException();
            record.acknowledged_checkpoints++;
            Diagnostic?.Invoke("[MultiRoomCheckpoint] id=" + (string)sent["checkpoint_id"] + " state=acknowledged");
            if (sent["study_context"] != null && !recovering) QueueStudyAnalysis(sent);
        }
    }
}
