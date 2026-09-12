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

## State and waiting

`Start -> Cooldown -> Ready -> Active -> Idle` repeats per action. A participant
self-report of arrival in the approved waiting space is necessary before Ready;
it cannot shorten a monotonic deadline. A doorway NFC scan never proves continuous
location. The coordinator must pass the event's own monotonic timestamp into the
entry/exit methods. Wrong-space, pre-deadline, stale (>1 second), future-dated, or
duplicate entry/exit scans do not increment counts. App pause interrupts the
scheduler; recovery uses the existing capture safety path, not a timer bypass.
An explicitly invalidated wrong/unknown doorway scan while Ready also withdraws
readiness, requires another waiting self-report, and restarts the quiet interval
(90 seconds for an untested ROI). Its uncertain location interval is retained by
the coordinator rather than supplied as clean negative evidence.
For that uncertain return only, `ConfirmWaitingLocation(..., resetQuiet: true)`
anchors a clean quiet window at the participant's confirmation. Normal return
confirmation preserves the original completion + interval deadline.

`BuildRounds` chooses a common non-target waiting location for each graph round,
preferring transit spaces, then stable IDs. It finds a deterministic
shortest route to each target using door/open-boundary or pass-through edges.
Visibility is a conflict relation and does not establish a traversable route.
No intermediate route node can be another active ROI. A round without a feasible
waiting location and return route is rejected before capture starts.

Future-round targets can be used for waiting/transit in the current round. Their
session-wide channel identity and target role remain unchanged. The active
instructed-action channel is the sole nonzero channel; every channel is zero
during idle, cooldown, and transit. Explicit round validity windows prevent
waiting/transit activity from being interpreted as clean negative evidence.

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
