# Adaptive round / phase study

The current contract is [continuously scheduled phases](asynchronous-study-timing.md).
The result-dependent transitions and exit-anchored cooldown overlap below are
historical and are superseded by the observed-exit + tail phase boundary.

This table was recorded before implementation. The existing checkpoint APK is a
smoke-test profile; it is not the adaptive study or its stopping rule.

| State / decision | Verified one-room source | Existing checkpoint smoke profile | Adaptive study contract |
| --- | --- | --- | --- |
| Initial interval | `Assets/Scripts/timer/TimerManager.cs:221`: input; invalid fallback 34 | No adaptive interval | Default 30 seconds; one-room unchanged |
| Initial cooldown | `TimerManager.cs:290`: first deadline = start + `maxCooldown` (300) | Immediate baseline | 300 seconds, with capture already active |
| Within-phase action | `TimerManager.cs:335`: four completions; next prompt = completion + interval | Four repetitions per target then finish | Four valid repetitions per unresolved ROI per phase; independent counts |
| First analysis | `TimerManager.cs:347`: first phase has no intermediate analysis; action 4 uses `endPadding` | Session-global action 4 | Each ROI's fourth valid first-phase action + endPadding (10) |
| Later analysis | `TimerManager.cs:347,366`: actions 1–3 use postActionAlgoDelay; action 4 uses endPadding | Every global action after 4 | Per ROI / phase eligibility; 10-second observation overlaps the existing idle deadline |
| Phase transition | `TimerManager.cs:498`: double interval; stop if next > maxCooldown; otherwise cooldown 300 | No timing phases | 30 / 60 / 120 / 240; then exhausted, preserving unresolved results; no 300-second phase |
| Early stop | `TimerManager.cs:170`: ClfSpike executed and no TBD; `:1166` still calls placeholder IsExperimentContinue | Fixed N x 4 actions | Successful current scoped analysis only; empty/invalid/stale results cannot resolve an ROI |
| Result scope | `Assets/Scripts/ServerRelated/BluetoothMonitorServerClient.cs:579` result parser and `AlgorithmBridge/MonitoringSharedState.cs` use legacy shared state | No analysis | Session + round + ROI + checkpoint cutoff + analysis version; cache also isolated by device/profile |

Graph rounds select target groups. Timing phases belong to one round, and a new
round restarts at interval 30 and first-phase eligibility. Targets remain stable
session channels even when included in the safe-area set of another round.

The serialized policy is target-major, ordered by stable space ID within each
graph round, with repetitions 1–4 per unresolved ROI. Every next instructed action
must wait at least the current interval after the previous valid completion,
including transitions between ROIs. Analysis cannot shorten this deadline and
does not add a second interval. Actual per-ROI completion intervals are recorded.
Initial and inter-phase cooldowns are separate 300-second deadlines.

Waiting policy 2 has no selected waiting room, route assignment, or arrival
confirmation. For all configured spaces V and fixed round targets R, the safe
area is V minus R. The full graph presents those sets with the instruction:
"While waiting, please stay in the safe area." Each ROI must have real doorway
access from the represented safe area without crossing another round ROI.
Visibility and pass-through context alone do not establish a doorway. Empty safe
sets and invalid topology remain setup errors.

Capture startup automatically begins cooldown. An accepted matching second NFC
tap closes the action and returns all channels to zero. Its observed exit time
anchors the existing completion-based deadline with no added interval or UI gate.
Ordinary idle compliance is assumed under the instruction; exact location and
continuous occupancy remain unknown. Reported errors retain their original
samples and explicit invalid windows. Safe-area labels do not establish camera
absence or verified negative evidence.

Compatibility is negotiated as `adaptive_round_phase_v1`, analysis version 2,
checkpoint timing version 1, and separately waiting policy 2, under the explicit
analyzed-study gateway/profile. A new client requires advertised
`multiroom_waiting_policy_versions: [2]`; there is no fallback to confirmation.
New study manifests contain validated actual `connections`,
`waiting_policy_version: 2`, and round target/safe sets. New checkpoint contexts
carry the version, and derived artifacts/results/cache identity retain waiting
provenance. Historical manifests without this extension retain the original
`waiting_space_id`/`return_routes` interpretation, hashes and immutable retries.
Their arrival-self-report requirements are historical, not current instructions.

The analyzed capture profile has an explicit 86,400-sample / 24-hour safety bound;
the smoke profile retains its previous 3,600-sample bound. Sampling gaps, clock
discontinuities, pause and capture failures still stop safely and preserve the
outbox. Recovery synchronizes and closes interrupted capture; it does not resume
an interrupted monotonic phase as though capture had been continuous.

The first action of each ROI needs the existing ClfSpike 90-second clean baseline.
Switching to an untested ROI therefore waits at least 90 seconds after the prior
action, within the same deadline policy. A supported invalid attempt retains its
uncertainty window through explicit Retry action. Reset time anchors a fresh
90-second first-ROI baseline or the existing phase interval for a previously
tested ROI. This reset assumes instructed compliance; it does not fabricate an
exit, arrival or participant path and does not increment a valid repetition.
Native doorway timestamps older than one second are rejected in the analyzed
profile. Accepted observed UTC edges map through the immutable client sample-zero
anchor to the recorder and scheduler together. A grid sample at an exact edge
retains the preceding state: the first affected index is `floor(edge - t0) + 1`.
The last second of samples is stored in the durable local outbox but withheld
from upload, permitting accepted delayed callbacks to update that unpublished
tail. Queued/hashed sample bytes are sealed and cannot be corrected. Rejected
timing retains observed/delivered timestamps and invalidity metadata through the
explicit retry/reset boundary, even if sealed samples are zero. It never
increments a valid repetition. Accepted normal exits instead retain their original
completion deadline automatically, with no additional waiting-location input.
Complete observation bins can require up to one extra sampling boundary
after the nominal 10-second tail; this never shifts the next action's idle deadline.

Corrected analyzed checkpoints negotiate timing policy 1 and carry both the
immutable initial `clock_sync` and a separate current `clock_observation`.
Five-second health polls measure current evidence; they never reset t0. Timing
must be usable before action progression, checkpoint sealing, or result decisions.
For each exchange, uncertainty is `ceil(RTT/2) + 50ms`. The fixed 500ms total
budget is `max(initial uncertainty, current uncertainty + absolute offset
change + age allowance)`, with an explicit 100ppm age allowance. The initial
offset is the fixed point used by every checkpoint; adding its uncertainty to
the current bound again double-counts it and can reject stable clocks when
Bluetooth delay varies. The initial poll still requires at most 250ms
uncertainty to leave startup headroom. Current evidence expires after 15 seconds;
unusable/high-RTT responses cannot renew it. These are conservative monitoring
bounds, not a guarantee against an arbitrary undetectable clock step between
polls. Missing initial evidence gets only a 15-second startup grace. Drift,
steps or stale evidence stop safely, retain the outbox and timing diagnostics,
and require recovery. Existing checkpoint retry bodies remain unchanged.

Storage order is local durable samples/events -> acknowledged SQLite uploads ->
immutable shared-network/per-ROI checkpoint -> queued analysis -> scoped result.
The analysis worker loads one network artifact per checkpoint; its bounded result
reply retains aggregate device counts when detailed device entries are truncated.
Invalid quality is displayed as unresolved and holds the phase for intervention;
it never becomes a negative classification or successful early stop.

Full wire schemas, analysis windows, cache isolation and server startup profiles:
`detection-server/docs/multiroom_adaptive_study.md` in the sibling repository.
