# Adaptive round/phase scheduler

This is the analyzed-study policy, implemented by
`Assets/Scripts/MultiRoomPrototype/MultiRoomAdaptiveStudyScheduler.cs`. The old
capture/checkpoint APK retains its bounded smoke schedule. Neither the scheduler
nor these changes instantiate or modify the one-room `TimerManager`.
See [the code-referenced legacy timing table](adaptive-study-timing.md).

The current contract is [continuously scheduled phases](asynchronous-study-timing.md).
Earlier result-dependent transition and cooldown instructions in this document
are historical. Current phases advance at accepted fourth exit + observation tail,
with independent per-ROI deadlines and asynchronous result retirement.

Unexpected interruption follows [local interruption policy 1](interruption-policy.md):
independent safe stop, preserved evidence and a permanently inactive archive.
It never initiates old-session synchronization or analysis. Healthy checkpoint
availability retries and normal successful completion retain their existing rules.

## Independent identities and ordering

The graph assigns the round. Inside each round the scheduler orders active ROIs
by ordinal stable space ID, then performs repetitions 1–4 for each unresolved
ROI. A timing phase is separate from the graph round. Counts are per ROI and
phase; the global action ID only identifies a successfully completed action.
An invalid attempt retains the same repetition and does not receive a valid
global action ID. Capture events retain that attempt and its original time.

The first interval in every round is 30 seconds. Subsequent phases double it:
30, 60, 120, 240. The round exhausts its interval policy when the next interval
would exceed 300; there is no inserted 300-second phase. This is different from
the legacy classifier's `ReachMaxInterval` metadata (`interval >= 300`), which
remains false throughout this configured progression. Unresolved results remain
unresolved at exhaustion, and the scheduler still starts each later round.

The initial round cooldown and each inter-phase cooldown are 300 seconds. All
successive instructed actions are serialized behind completion + phase interval;
another ROI cannot occupy that quiet interval. `ActualPerRoiInterval` additionally
records the next valid entry minus that ROI's previous valid completion, including
longer waits and invalid attempts. The elapsed capture timeline is never reduced.

The first action for a newly tested ROI also requires 90 seconds after the last
instructed target action. This provides the clean initial pre-action window needed
by the existing ClfSpike adapter: the deadline is the maximum of the existing
phase interval deadline and completion + 90, not an extra delay after analysis.
The first ROI already has the 300-second initial cooldown. An invalid first
attempt restarts this clean baseline. The UI exposes the reason
`first_roi_clean_baseline` instead of implying that analysis reset the idle timer.

## State and waiting policy 2

Before Start study, the participant reviews the full configured graph and each
round's roles, with the instruction: **While waiting, please stay in the safe
area.** Start creates the server session and confirms capture startup before the
300-second initial cooldown begins automatically. The sequence
`Start -> Cooldown -> Ready -> Active -> Idle` needs no waiting-location input.
Ready still requires the existing timing, capture and data barriers.

The first accepted matching NFC tap starts the ROI's action; its valid second
matching tap ends the action after exit. The coordinator passes the same accepted
observed timestamp to the recorder and scheduler, closes the interval, and returns
all live target channels to zero. The existing completion + interval deadline
begins immediately; removing confirmation neither shortens it nor adds another
wait. The app assumes instructed idle compliance. It does not measure or record
an exact waiting location, participant path, arrival, or continuous occupancy.

Wrong-space, pre-deadline, stale (>1 second), future-dated, and duplicate scans
are not valid exits and do not increment counts. A supported invalid attempt
retains its repetition and original samples/windows. The explicit **Retry action**
reset closes the uncertainty window at reset time, then anchors the existing wait
there: 90 seconds for a previously untested ROI, otherwise the current phase
interval. This is another instructed-compliance assumption, not an observed exit
or verified arrival. The event records `explicit_retry_reset` and its timestamp;
normal completion records `accepted_nfc_exit` and the accepted exit timestamp.
Neither invokes the historical self-report command. App pause and genuine service
failures continue to use capture recovery and safe stop.

`BuildRounds` preserves all configured spaces V, the immutable session targets T,
and the fixed planned round target set R. The round safe area is **V minus R**.
Resolving one ROI does not recolor it as safe during that round. Future-round
targets and session-wide non-target spaces can both be in the safe set without
changing their stable IDs, session roles, or action-channel indexes.

There is no common waiting-node requirement. Each ROI must have configured
walkable access from some represented safe-area node without traversing another
current-round ROI. Only a confirmed doorway/open boundary supplies walkable
access; pass-through and visibility flags remain additional graph context.
Missing or invalid topology fails setup. A round with an empty safe set reports
`NO_REPRESENTED_SAFE_AREA`; no outside node or active ROI is invented to fix it.
The graph retains every node and real undirected relationship during preview
and live guidance, with a separate current-action marker and no guessed location.

Safe area means outside this round's targets, not verified camera-free. Ordinary
idle samples remain zero under the stated compliance assumption. Explicitly
reported errors keep their invalidity metadata; zeros alone do not establish
sensor-verified quiet or clean negative evidence. Statistical math is unchanged.

## Negotiation and historical experiments

New sessions require `server_info.multiroom_waiting_policy_versions` to contain
`2`. The study manifest adds `waiting_policy_version: 2` and validated actual
`connections`; each round contains `round_id`, `target_space_ids`, and
`safe_space_ids`. New rounds do not contain `waiting_space_id` or `return_routes`.
Checkpoint `study_context` carries the same waiting-policy version. Events,
derived provenance, analysis result scope and relevant cache identity retain this
policy separately from statistical policy 2 and checkpoint timing policy 1.
An unsupported detector blocks Start with a compatibility error. New analyzed
sessions also require `multiroom_network_metrics` to advertise
`wifi_data_frame_bytes_v1` and `multiroom_checkpoint_retry_versions` to contain
`1`. There is no fallback to packet counts or checkpoints without retry support.

The immutable create manifest explicitly selects
`network_metric: wifi_data_frame_bytes_v1`. Checkpoint, analysis and results
requests preserve that selection. Responses carry `network_units: bytes_per_bin`
and `network_length_definition:
original_80211_frame_length_including_reported_fcs`; mismatched identity fails
scope validation. Each eligible recorded 802.11 data frame contributes its
original reported frame length, excluding Radiotap/container metadata and any
reported capture-only DATA_PAD alignment. Reported FCS bytes remain included;
snaplen truncation does not replace original length with captured length. Thus
lengths 100, 500 and 1000 in one device/bin contribute 1600 bytes, not three
packets. Management/control frames may prove coverage but contribute no data
bytes. The server's versioned extractor retains existing source attribution and
does not introduce deduplication, retransmission filtering or payload-throughput
measurement. Classifier mathematics and thresholds are unchanged.

Metric identity is also part of derived headers/manifests, compact results and
analysis/cache provenance. Historical manifests without the metric remain
packet-count experiments; their artifact bytes, hashes, responses and caches are
not rewritten. This does not establish parity with an earlier experimental
byte-volume extractor or validate detector accuracy.

The former common-waiting-node, mandatory-return-route and arrival-self-report
requirements are **historical policy only**. Legacy manifests, checkpoint hashes,
outboxes and replay responses keep their original interpretation and bytes;
they are not upgraded to claim assumed compliance. The legacy scheduler
constructor/confirmation API is retained solely for explicit historical behavior,
never called automatically for a new-policy study.

## Checkpoints and decisions

In phase 1, each ROI first becomes eligible after its own fourth valid action plus
`endPadding`. In later phases, repetitions 1–3 become eligible after
`postActionAlgoDelay`; repetition 4 uses `endPadding`. Both defaults are 10 seconds.
The observation deadline and the next-action deadline are independent, so a
checkpoint at +10 does not move an existing +30/+60 action deadline. Snapshot
processing does not gate the next action once its immutable checkpoint intent
has been selected. Upload chunk boundaries have no scheduling significance.

The coordinator consumes `DueCheckpoints`, selects only complete publishable
action bins, persists the immutable cumulative request and calls
`RegisterCheckpoint` with its ID, inclusive sample endpoint and analysis version.
The fixed request includes original clock evidence, channel map, schedule context
and metric. Required action/event prefixes must be acknowledged before a snapshot
attempt, but selection does not wait for continuously growing buffers to empty.
Sealed NFC action samples retain their existing immutable semantics.

## Snapshot grace, bounded retries and unavailable data

The processing settings are distinct from participant timing:

| Setting | Meaning |
| --- | --- |
| Observation tail | Existing `endPadding` / `postActionAlgoDelay`, each default 10 seconds; complete publishable bins only |
| Snapshot grace | First attempt no earlier than 2 seconds after the fixed cutoff is selected, and after required prefix acknowledgements |
| Retry budget | 30 seconds from the first attempt; bounded backoff starts at 1 second and caps at 5 seconds, respecting bounded server retry advice |
| Clock uncertainty | Existing 500ms timing policy, with independent live observations; grace/retries do not relax it |

For an exit at t=470 and selection at t=480, the fixed interval remains
`[t0,t0+480)`, inclusive endpoint 479. The first attempt is no earlier than t=482.
A next action due at t=500 is still due at t=500. Retrying never crops, pads,
rebases, changes the metric or manufactures newer evidence inside that request.
The server validates its clock evidence at original selection time; five-second
live capture/clock health monitoring continues independently.

Only a validated structured `CHECKPOINT_NOT_READY` response enters this retry
path. It reports endpoint and snapshot coverage diagnostics. A temporarily
lagging healthy snapshot publishes no successful checkpoint or final artifact.
The same capture and request can later succeed from a newer snapshot; once
published, identical retries return the original receipt. Wrong identity,
corruption, stored-data inconsistency, invalid clock evidence, other validation
errors and uncertain transport failures retain the existing safety/recovery
paths. Covered bins with no eligible traffic can contain zero bytes; unknown
trailing coverage cannot be zero-filled.

`MultiRoomCaptureCheckpointRetry` maintains separate durable checkpoint intents
(bounded at 320) alongside the existing upload/event queue (bounded at 128).
Each intent retains its fixed request, required sample/event barriers, attempts,
grace/backoff/deferred state and bounded diagnostics. One checkpoint build is
active at a time. A delayed checkpoint does not block later sample/event uploads,
five-second health requests or the independent emergency-stop path. The UI says
"Preparing analysis data; follow the current instructions." without a modal
recovery transition. A timeout is not silently reclassified as snapshot lag.

On retry exhaustion the intent becomes `deferred`, with no acknowledgement or
analysis-success claim, and its automatic loop stops. Normal valid recording
and scheduled actions continue. At a phase boundary, missing results solely due
to deferred checkpoint availability leave affected ROIs unresolved and permit
the existing next phase. The existing `action_reset` event records
`reason=continuation_without_result`; its scoped `details.study` includes
`checkpoint_deferred=true`, checkpoint ID, ROI, round, phase and sample endpoint.
This availability decision does not invent a classifier TBD count. For that
deferred boundary the 300-second cooldown is anchored to the frozen phase
selection barrier, so retry processing is not added to instructed idle time.
Intervals still stop after 240 seconds before the next doubling exceeds 300.
Unresolved status is retained at policy exhaustion and later target rounds are
still tested. A later cumulative checkpoint has its own identity and cannot
overwrite the deferred request or bypass existing stale-result scope rules.

`ApplyResult` accepts only the current session + graph round + ROI + timing phase
+ expected checkpoint + exact sample endpoint + analysis version. New actions or
invalidated later attempts make earlier results stale. Only a successful `valid`
result with observed device series may clear an ROI's TBD state. Empty traffic,
missing windows, insufficient action history, timing errors, analysis errors and
pending results cannot resolve an ROI or advance a phase. The explicit deferred
availability continuation above is separate from classifier decisions; it cannot
bypass a genuine invalid result. Invalid quality leaves
the scheduler at `AwaitingAnalysis`, exposing `AnalysisBlockReason` for recovery.

After all unresolved ROIs have completed their four valid actions, the phase
waits for their relevant final results. Valid TBD starts the next doubled phase
with its 300-second cooldown. A valid zero-TBD result resolves only its covered
ROI; it cannot skip untested ROIs or later graph rounds. All resolved ROIs or
interval exhaustion completes the current round. Final completion is handed to
the coordinator, which retains the existing checkpoint acknowledgement, capture
stop, remaining-upload, status and finalization barriers. Scheduler completion
requires the latest relevant scoped terminal results or the explicitly recorded
deferred fallback; stale/superseded background analyses do not become an unbounded
final recording wait.

### Historical recovery behavior before local interruption policy 1

The following paragraph records the earlier implementation. Its replay-first
recovery instructions are superseded by [terminal interruption preservation](interruption-policy.md)
and must not be used to resume an interrupted study. Historical records are unchanged.

If required checkpoint data is still deferred when the study ends, capture stops
safely after its bounded retry opportunity, remaining samples/events are flushed,
and recovery retains the capture, immutable requests and incomplete-analysis
flag. The app does not finalize or delete that outbox or claim all pairs/results
were stored. Explicit synchronization may replay retained checkpoint inputs, but
cannot manufacture completion of missing analysis; incomplete evidence remains
available through recovery/archive handling. Explicit user Stop preempts grace,
retries and builds through independent cleanup. Process interruption preserves
existing recovery rules, and a fresh experiment never adopts the previous
session/capture identity. Existing archive handling remains an explicit operation.

Fake-clock coverage is in `MultiRoomAdaptiveStudySchedulerTests.cs`. Classifier
parity and strict artifact time-axis checks belong to the server adapter tests.
