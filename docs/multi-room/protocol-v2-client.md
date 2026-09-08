# Multi-room protocol v2 client layer

The canonical wire contract is `detection-server/docs/multiroom_protocol_v2.md`
in the sibling server checkout. This companion describes the offline C# layer.
There is no hardware dependency and no physical-device success is claimed.

## Isolation and model mappings

`Assets/Scripts/MultiRoomStudy/ProtocolV2/` contains a separate
`CamDetect.MultiRoom.ProtocolV2` assembly. `noEngineReferences:true` disallows
Unity references and `autoReferenced:false` prevents automatic access from runtime
assemblies. It uses the existing Newtonsoft.Json package; no package was installed
or changed. The protocol assembly remains engine-independent. The production capture stage now
references it explicitly through the coordinator/session service and durable queue;
existing one-room builders and RFCOMM framing remain unchanged. Use the current
[NFC session and capture validation guide](nfc-session-capture-validation.md) for
building, installation, testing and recovery.

| C# model | Wire representation |
|---|---|
| CreateManifest | schema_version 2, optional client ID/notes, app/method, spaces, channel_map, schedule, creation time |
| Space | stable space_id, separate display_name, target/transit/safe role |
| Channel | contiguous channel_index and stable target space_id |
| Schedule | round_count and repetitions_per_target |
| UploadDescription / UploadMetadata | session/upload identity, sample start, timing, per-upload study metadata |
| ProtocolEvent | sequence/event identity, timestamps, stable expected/detected IDs, counters, result, details |
| FinalizationSummary | completed-action/retry/wrong-tag/unknown-tag counters |
| ProtocolRequest | immutable operation/ID/JSON, copied binary and ByteCount |
| ProtocolResponse | validated envelope properties and a cloned JObject body |

DTOs use wire-field names to keep JSON mappings explicit. Builders validate and
snapshot inputs; changing a DTO, sample array or returned binary later cannot
mutate a built request. Responses validate operation, optional expected request
ID, status/ok/error consistency, schema, required fields/types/ranges and lifecycle
state. Status validation checks ordered nonoverlapping ranges and exact gap lists.
Unknown critical fields, duplicate JSON properties and comments are rejected.
Errors, including 409 conflicts, remain errors; they are not parsed as successes.

## Capability negotiation and builders

`MultiRoomProtocolV2Capabilities.ParseServerInfo` reads the existing server_info
envelope and its optional v2 fields. Missing fields, unsupported version/encoding,
or missing operation capabilities mean unsupported. `RequireV2()` fails explicitly;
there is no fallback to scalar `session.upload_action`.

`MultiRoomProtocolV2Requests` provides Create, UploadAction, AppendEvents, Status,
Finalize and Abort, plus strict FromBody for already-modeled JSON. These return
data only. They do not connect, frame, write files, send, start sessions, upload,
append, finalize or abort anything. The top-level token is separate from body.
Caller supplies request ID and sent_unix_ms so offline tests are deterministic.

UploadAction receives a validated frozen creation manifest and computes its map
hash and channel count. Sample count and byte count come from the encoded matrix.
It validates per-upload metadata against the manifest, rather than using display
names, NFC UID, group number, list index or source_id as channel identity.

## Binary and timing

`MultiRoomActionMatrixCodec.EncodeFloat32LittleEndian(samples, channelCount)`
returns IEEE-754 float32 little-endian bytes in sample-major row-major order.
Shape is `[sample_count,channel_count]`; byte count is rows × channels × 4.
Rows have identical length, finite exact 0/1 values and at most one active channel.
Negative zero is numerically zero but preserves its original bits. Decode is a
pure validation/test helper. Both hosts' native byte orders are handled explicitly.
ChannelMapHash hashes the canonical ASCII-ID/integer channel-map JSON specified
by the server. It never hashes participant-facing names as identity.

Client Unix time, client monotonic time, sample index and dt_ms are distinct.
Never compare client monotonic time with server monotonic time. The first server
upload freezes dt_ms/client_t0/optional sniffer_t0 for its session. Gaps are reported,
not fabricated. Upload IDs and batch/event IDs must be preserved for retries.
An identical upload/batch replay returns original counts plus replay=true;
changed valid content conflicts. Finalize/abort retries are likewise idempotent,
while either terminal state prohibits uploads and appends. Terminal operations
do not themselves stop capture or run analysis.

## Golden fixtures and offline verification

Client fixtures: `Assets/Tests/Fixtures/MultiRoomProtocolV2/`.
Server fixtures: `tests/fixtures/multiroom_v2/`.
Each manifest records every fixture's filename, byte count, SHA-256 and matrix
shape where applicable. Both languages validate the same 6×2 action bytes:

```
[0,0]
[1,0]
[1,0]
[0,0]
[0,1]
[0,0]
```

Run the server's `python scripts/verify_multiroom_v2_fixtures.py` explicitly to
compare both copies when the sibling checkout is present. It skips the optional
comparison if the client checkout is absent. Each repository still verifies its
local fixtures independently. Regenerate server fixtures only deliberately with
`python scripts/generate_multiroom_v2_fixtures.py`, then copy identical bytes to
the client fixture directory; never independently hand-edit one copy.

Unity tests are in `Assets/Tests/ProtocolV2/`. Runtime guards permit the explicit
production capture integration and reject v2 builder/operation usage elsewhere.
Existing tests continue to verify Mock-only prototype behavior and the frozen
one-room scene.

## Current runtime boundary

`NfcDeviceValidation` remains local-only. The separate production stage
`NfcSessionCaptureValidation` uses `MultiRoomProductionSessionService` through
`MultiRoomStudyCoordinator`, with the existing RFCOMM transport. It negotiates v2,
requires `server_info.capture_only == true` and
`sniffer_start_without_analysis == true`, freezes the channel map, persists session
and retry identity, then creates the session before starting capture.

The runtime owns bounded matrix/event queues, sampling continuity, capture health,
stop verification and explicit recovery. Terminal protocol calls do not stop the
sniffer: runtime cleanup must independently establish stopped capture before
terminal acknowledgment can allow outbox deletion. An unreadable outbox is retained
and permits independent **Stop capture safely**, without inventing a session ID.
Analysis/results remain unwired, and there is no scalar fallback. Offline codec
and model tests do not constitute physical hardware validation.
