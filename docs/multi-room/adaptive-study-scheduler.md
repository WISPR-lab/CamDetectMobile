# Adaptive round/phase scheduler

This is the analyzed-study policy, implemented by
`Assets/Scripts/MultiRoomPrototype/MultiRoomAdaptiveStudyScheduler.cs`. The old
capture/checkpoint APK retains its bounded smoke schedule. Neither the scheduler
nor these changes instantiate or modify the one-room `TimerManager`.
See [the code-referenced legacy timing table](adaptive-study-timing.md).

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
An unsupported detector blocks Start with a compatibility error.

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
checkpoint at +10 does not move an existing +30/+60 action deadline. Transport
may hold a ready action until checkpoint acknowledgement without restarting that
deadline. Upload chunk boundaries have no scheduling significance.

The coordinator consumes `DueCheckpoints`, materializes an immutable cumulative
cutoff only after upload acknowledgements, and calls `RegisterCheckpoint` with
the checkpoint ID, inclusive sample endpoint, and analysis version. Multiple ROI
triggers can reference the same checkpoint/cutoff while retaining their separate
round, phase, repetition, global-action and observation-deadline provenance.

`ApplyResult` accepts only the current session + graph round + ROI + timing phase
+ expected checkpoint + exact sample endpoint + analysis version. New actions or
invalidated later attempts make earlier results stale. Only a successful `valid`
result with observed device series may clear an ROI's TBD state. Empty traffic,
missing windows, insufficient action history, timing errors, analysis errors and
pending results cannot resolve an ROI or advance a phase. Invalid quality leaves
the scheduler at `AwaitingAnalysis`, exposing `AnalysisBlockReason` for recovery.

After all unresolved ROIs have completed their four valid actions, the phase
waits for their relevant final results. Valid TBD starts the next doubled phase
with its 300-second cooldown. A valid zero-TBD result resolves only its covered
ROI; it cannot skip untested ROIs or later graph rounds. All resolved ROIs or
interval exhaustion completes the current round. Final completion is handed to
the coordinator, which retains the existing checkpoint acknowledgement, capture
stop, remaining-upload, status and finalization barriers.

Fake-clock coverage is in `MultiRoomAdaptiveStudySchedulerTests.cs`. Classifier
parity and strict artifact time-axis checks belong to the server adapter tests.
