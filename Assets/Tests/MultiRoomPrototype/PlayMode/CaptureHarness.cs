using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    internal sealed class CaptureMemoryOutbox : ICaptureOutbox
    {
        public string Json;
        public bool FailSave;
        public CaptureRecoveryRecord Load() => Json == null ? null : JsonConvert.DeserializeObject<CaptureRecoveryRecord>(Json);
        public void Save(CaptureRecoveryRecord record)
        { if (FailSave) throw new IOException("test disk failure"); Json = JsonConvert.SerializeObject(record); }
        public void Delete() => Json = null;
    }

    // Only the wire boundary is fake. Requests, response validation, codecs,
    // queueing and disk serialization use production code.
    internal sealed class CaptureFakeTransport : IMultiRoomCaptureTransport
    {
        public readonly List<CaptureWireRequest> Requests = new();
        public readonly Dictionary<string, CaptureWireRequest> Uploads = new(), Batches = new();
        public bool V2 = true, WithoutAnalysis = true, CaptureOnly = true, OwnershipVerified = true, Running, FailStart, FailCreate, BackendFailed, DeferCleanup;
        public string StatusOverride;
        public int CancelCount;
        public readonly Queue<Action> Cleanup = new();
        public string HoldOperation, DropOperation, TerminalState = "created";
        public Action Release;
        public JObject Manifest, Terminal;
        public string MapHash;
        public const string SessionId = "runtime_test_session";
        public static JObject Fixture(string name) => JObject.Parse(File.ReadAllText(Path.Combine(Application.dataPath, "Tests/Fixtures/MultiRoomProtocolV2", name + ".json")));
        public JObject Info()
        {
            var b = (JObject)Fixture("server_info")["body"];
            if (!V2) b.Remove("multiroom_protocol_versions");
            b["sniffer_start_without_analysis"] = WithoutAnalysis; b["capture_only"] = CaptureOnly;
            return b;
        }
        public void Cancel() { CancelCount++; }
        public void SendCleanup(CaptureWireRequest request, Action<string> response)
        { if (DeferCleanup) Cleanup.Enqueue(() => Send(request, response)); else Send(request, response); }
        public void FlushCleanup() { while (Cleanup.Count > 0) Cleanup.Dequeue()(); }
        public void Send(CaptureWireRequest request, Action<string> response)
        {
            Requests.Add(request);
            string json = Respond(request);
            if (DropOperation == request.Operation) { DropOperation = null; response(null); return; }
            if (HoldOperation == request.Operation) { HoldOperation = null; Release = () => response(json); return; }
            response(json);
        }
        private string Respond(CaptureWireRequest r)
        {
            var b = (JObject)JObject.Parse(r.Json)["body"];
            bool failed = (r.Operation == "sniffer.start" && FailStart) || (r.Operation == "multiroom.session.create" && FailCreate);
            if (TerminalState != "created" && (r.Operation == "multiroom.session.upload_action" || r.Operation == "multiroom.session.append_events")) failed = true;
            JObject result = new();
            if (!failed) switch (r.Operation)
            {
                case "server_info": result = Info(); break;
                case "sniffer.status": result["status"] = StatusOverride ?? (Running && !BackendFailed ? "running" : "stopped"); result["capture_ready"] = Running && !BackendFailed; result["ownership_verified"] = OwnershipVerified; result["capture_ended_unexpectedly"] = BackendFailed; break;
                case "sniffer.start": Running = true; result["status"] = "running"; result["sniffer_t0_unix_ms"] = 1000000L; result["capture_ready"] = true; result["ownership_verified"] = true; break;
                case "sniffer.stop": Running = false; StatusOverride = null; result["status"] = "stopped"; result["capture_ended_unexpectedly"] = BackendFailed; break;
                case "multiroom.session.create":
                    if (Manifest != null) Assert.IsTrue(JToken.DeepEquals(Manifest, b), "Create retry mutated its manifest.");
                    Manifest = (JObject)b.DeepClone(); MapHash = MultiRoomProtocolV2Validation.ChannelMapHash((JArray)b["channel_map"]);
                    result = Common(); result["state"] = "created"; result["channel_count"] = ((JArray)b["channel_map"]).Count;
                    result["channel_map_hash"] = MapHash; result["created_unix_ms"] = 1000000L; break;
                case "multiroom.session.upload_action":
                    result = Common(); string upload = (string)b["upload_id"]; bool replay = Uploads.ContainsKey(upload);
                    if (replay) { Assert.AreEqual(Uploads[upload].Json, r.Json); CollectionAssert.AreEqual(Uploads[upload].Binary, r.Binary); }
                    Uploads[upload] = r;
                    foreach (string key in new[] { "upload_id", "sample_start_index", "sample_count", "channel_count" }) result[key] = b[key].DeepClone();
                    result["binary_sha256"] = MultiRoomActionMatrixCodec.Sha256(r.Binary); result["stored"] = true; result["idempotent_replay"] = replay; break;
                case "multiroom.session.append_events":
                    result = Common(); string batch = (string)b["batch_id"]; bool duplicate = Batches.ContainsKey(batch);
                    if (duplicate) Assert.AreEqual(Batches[batch].Json, r.Json);
                    Batches[batch] = r;
                    result["batch_id"] = batch; result["accepted_count"] = duplicate ? 0 : ((JArray)b["events"]).Count;
                    result["duplicate_count"] = duplicate ? ((JArray)b["events"]).Count : 0;
                    result["last_sequence"] = b["events"].Last["sequence"].DeepClone(); result["idempotent_replay"] = duplicate; break;
                case "multiroom.session.status": result = Status(); break;
                case "multiroom.session.finalize":
                case "multiroom.session.abort":
                    bool abort = r.Operation.EndsWith("abort"); Terminal = (JObject)b.DeepClone(); TerminalState = abort ? "aborted" : "finalized";
                    result = Common(); result["state"] = TerminalState; result["server_end_unix_ms"] = 1000000L; result["idempotent_replay"] = false;
                    string id = abort ? "abort_id" : "finalization_id"; result[id] = b[id].DeepClone(); break;
                default: Assert.Fail("Forbidden operation: " + r.Operation); break;
            }
            return new JObject { ["id"] = r.Id, ["op"] = r.Operation, ["ok"] = !failed, ["status"] = failed ? 500 : 200,
                ["error"] = failed ? "controlled failure" : null, ["body"] = result }.ToString(Formatting.None);
        }
        private static JObject Common() => new() { ["schema_version"] = 2, ["session_id"] = SessionId };
        public JObject Status()
        {
            var result = Common(); result["state"] = TerminalState; result["space_count"] = ((JArray)Manifest["spaces"]).Count;
            result["channel_count"] = ((JArray)Manifest["channel_map"]).Count; result["channel_map_hash"] = MapHash;
            result["upload_count"] = Uploads.Count;
            var events = Batches.Values.SelectMany(r => (JArray)JObject.Parse(r.Json)["body"]["events"]).OrderBy(e => (long)e["sequence"]).ToArray();
            result["event_count"] = events.Length; result["last_event_sequence"] = events.Length == 0 ? 0 : (long)events.Last()["sequence"];
            result["sample_ranges"] = new JArray(Uploads.Values.Select(r =>
            {
                var b = JObject.Parse(r.Json)["body"];
                return new JObject { ["upload_id"] = b["upload_id"], ["sample_start_index"] = b["sample_start_index"], ["sample_count"] = b["sample_count"], ["binary_sha256"] = MultiRoomActionMatrixCodec.Sha256(r.Binary) };
            }).OrderBy(r => (int)r["sample_start_index"]));
            result["missing_sample_ranges"] = new JArray(); result["finalization"] = TerminalState == "finalized" ? Terminal : null; result["abort"] = TerminalState == "aborted" ? Terminal : null;
            return result;
        }
    }
}
