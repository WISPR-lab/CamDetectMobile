using System;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public sealed partial class MultiRoomCaptureSession
    {
        private const string CheckpointStateOperation = "multiroom.session.checkpoint_state";
        private const string BaselineUnavailableCode = "CHECKPOINT_BASELINE_UNAVAILABLE";
        private bool UsesCheckpointAvailability => IsAnalyzedStudy &&
            (string)record.manifest.study["incremental_selection_policy"] == "roi_tbd_only_v2";

        private static JObject IntentCheckpoint(CaptureCheckpointIntent intent) =>
            (JObject)JObject.Parse(intent.request.json)["body"];

        private void QueueCheckpointAvailability(CaptureCheckpointIntent intent, string state, string reason = null)
        {
            if (!UsesCheckpointAvailability) return;
            var checkpoint = IntentCheckpoint(intent);
            var context = (JObject)checkpoint["study_context"];
            var eligible = ((JArray)context["eligible_spaces"]).Single();
            if (intent.availability_revision >= 4096) throw new InvalidOperationException("CHECKPOINT_STATE_REVISION_BOUND");
            var body = new JObject {
                ["schema_version"] = 2, ["session_id"] = ServerSessionId,
                ["checkpoint_id"] = intent.checkpoint_id, ["revision"] = ++intent.availability_revision,
                ["checkpoint_state"] = state, ["round_id"] = context["round_id"].DeepClone(),
                ["space_id"] = eligible["space_id"].DeepClone(), ["valid_action_count"] = eligible["valid_action_count"].DeepClone(),
                ["sample_end_index"] = intent.required_sample_end_index,
                ["incremental_selection_policy"] = record.manifest.study["incremental_selection_policy"].DeepClone(),
                ["reason"] = reason == null ? JValue.CreateNull() : new JValue(reason)
            };
            intent.availability_reason = reason;
            intent.availability_pending = CapturePending.From(CaptureWireRequest.ForStudy(
                MultiRoomProtocolV2Requests.FromBody(CheckpointStateOperation, body, null, NewId(), utc()),
                (string)record.manifest.study["profile"]));
        }

        private bool CheckpointAvailabilityAcknowledged(CaptureCheckpointIntent intent) => !UsesCheckpointAvailability ||
            intent.availability_acknowledged_state == "preparation_pending";

        private bool SendCheckpointAvailability()
        {
            if (!UsesCheckpointAvailability || Interrupted || !IsActive) return false;
            // A terminal deferral is an explicit statement, never inferred from
            // an absent server artifact. Poll its revision under the server's
            // bounded dependency policy even when no later action is performed.
            foreach (var deferred in record.checkpoint_intents.Where(x => x.state == "deferred" &&
                x.availability_pending == null && (string)x.availability_response?["dependency_state"] == "pending" &&
                utc() >= x.availability_next_poll_unix_ms))
                QueueCheckpointAvailability(deferred, "deferred", deferred.availability_reason);
            var intent = record.checkpoint_intents.FirstOrDefault(x => x.availability_pending != null);
            if (intent == null) return false;
            Save();
            var pending = intent.availability_pending;
            var request = pending.Request((string)record.manifest.study["profile"]);
            var sent = (JObject)JObject.Parse(request.Json)["body"];
            Send(request, body => {
                foreach (string field in new[] { "session_id", "checkpoint_id", "revision", "checkpoint_state", "round_id",
                    "space_id", "valid_action_count", "sample_end_index", "incremental_selection_policy", "reason" })
                    if (!JToken.DeepEquals(sent[field], body[field])) throw new InvalidOperationException("CHECKPOINT_STATE_SCOPE_MISMATCH");
                intent.availability_acknowledged_state = (string)body["checkpoint_state"];
                intent.availability_response = (JObject)body.DeepClone();
                intent.availability_next_poll_unix_ms = utc() + 2000;
                if (ReferenceEquals(intent.availability_pending, pending)) intent.availability_pending = null;
                Save();
                if ((string)body["failure_code"] == BaselineUnavailableCode)
                    StopForUnavailableBaseline(intent, body, intent.availability_reason, request);
            });
            return true;
        }

        private void StopForUnavailableBaseline(CaptureCheckpointIntent intent, JObject dependency, string originalError,
            CaptureWireRequest request = null)
        {
            if (Interrupted) return;
            var checkpoint = IntentCheckpoint(intent);
            var target = ((JArray)checkpoint["study_context"]["eligible_spaces"]).Single();
            var failure = Failure(BaselineUnavailableCode,
                "No usable earlier assessment remains for the affected ROI after definitive checkpoint/dependency failure.",
                request ?? intent.request.Request((string)record.manifest.study["profile"]));
            failure.checkpoint_id = intent.checkpoint_id;
            var failedSpace = (dependency?["spaces"] as JArray)?.FirstOrDefault(s =>
                (string)s["space_id"] == (string)target["space_id"]);
            failure.diagnostics = new JObject {
                ["checkpoint_id"] = intent.checkpoint_id, ["round_id"] = checkpoint["study_context"]["round_id"].DeepClone(),
                ["space_id"] = target["space_id"].DeepClone(), ["valid_action_count"] = target["valid_action_count"].DeepClone(),
                ["analysis_id"] = dependency?["analysis_id"]?.DeepClone(),
                ["sample_end_index"] = intent.required_sample_end_index, ["original_error"] = originalError,
                ["dependency_candidates"] = dependency?["dependency_candidates"]?.DeepClone() ?? failedSpace?["dependency_candidates"]?.DeepClone() ?? new JArray(),
                ["dependency_response"] = dependency?.DeepClone(), ["checkpoint_diagnostics"] = intent.diagnostics?.DeepClone()
            };
            LatchInterruption(failure);
        }

        private bool StopForUnavailableAnalysisBaseline(JObject body, CaptureWireRequest request)
        {
            if (!UsesCheckpointAvailability || (string)body["failure_code"] != BaselineUnavailableCode) return false;
            var intent = record.checkpoint_intents.Single(x => x.checkpoint_id == (string)body["checkpoint_id"]);
            StopForUnavailableBaseline(intent, body, (string)body["failure_code"], request);
            return true;
        }

        private bool StopForInitialCheckpointFailure(CaptureWireRequest request, JObject response)
        {
            if (!UsesCheckpointAvailability || request.Operation != "multiroom.session.checkpoint") return false;
            var intent = record.checkpoint_intents.Single(x => x.request.id == request.Id);
            if (!IsInitialCheckpoint(intent)) return false;
            string code = (string)response["body"]?["code"] ?? "CHECKPOINT_REQUEST_FAILED";
            intent.state = "deferred"; intent.next_attempt_unix_ms = 0;
            QueueCheckpointAvailability(intent, "failed", code);
            Save();
            StopForUnavailableBaseline(intent, response["body"] as JObject, SafeServerReason(response["error"]), request);
            return true;
        }

        private bool IsInitialCheckpoint(CaptureCheckpointIntent intent) =>
            (int)((JArray)IntentCheckpoint(intent)["study_context"]["eligible_spaces"]).Single()["valid_action_count"] == 4;
    }
}
