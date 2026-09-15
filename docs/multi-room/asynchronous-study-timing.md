# Continuously scheduled phases and asynchronous analysis

This is the current participant timing contract. It supersedes the result-dependent
phase transitions and exit-anchored overlap described in earlier scheduler and
integrated-waiting documents. Historical manifests, receipts and archives retain
their original policy identities.

Current identity: `cooldown_timing_policy=per_roi_tail_boundary_nonblocking_v1` and
negotiated `incremental_selection_policy=roi_tbd_only_v1`. Statistical analysis
version 2, waiting policy 2, byte-volume metric, checkpoint timing/retry version 1
and interruption policy 1 retain their existing meanings.

## Participant schedule

Each ROI owns its phase, repetition count, eligible deadline, accepted decision,
pending-job count and resolved/retirement-pending/exhausted status. Graph rounds
still determine target order and safe areas. Within a round, visit the lowest
unfinished phase, then stable target ID; complete its four repetitions before
moving to the next eligible target. Actual actions remain serialized.

| Event | Participant deadline / behavior |
| --- | --- |
| Capture/session ready or actual round transition | Initial 300-second cooldown |
| Ordinary accepted exits 1–3 | Observed exit + that ROI's interval: 30/60/120/240 |
| Fourth accepted exit | Observation tail to observed exit + endPadding (10) |
| Fourth-exit tail boundary | Enter next permitted phase; deadline = boundary + 300 |
| Last 240-second phase completed | Exhaust that ROI, retaining unresolved status |
| Late valid unresolved result | Preserve the existing deadline |
| Valid complete nonempty result, no unresolved devices | Retire only its ROI |
| Resolving result while same ROI active | Finish its real matching exit, retain samples, then retire |

For fourth exit t=0, phase 2 begins at t=10 with 300 seconds remaining. At t=40
270 seconds remain. At t=310 its next action opens even if no result has arrived.
Neither upload acknowledgement, snapshot retry, result arrival nor rendering
anchors or restarts this cooldown. There is no 300-second action-interval phase.

Another ROI's instructed activity is not quiet time. A selected ROI must also
satisfy last actual global exit + 90 seconds if untested, or + its own interval
otherwise. This is a separate lower bound; it does not move its phase anchor.
Invalid observed actions keep existing explicit retry, timing and uncertainty
safeguards. Starting another action alone does not invalidate an older completed
immutable evidence prefix.

## Independent background work

At an eligible exit, freeze cumulative own-ROI valid windows, invalid-window
context, original round/phase sample origins, repetition/action identity, policy,
metric and endpoint. Preserve this origin in the local outbox, including across
unexpected interruption. First-phase eligibility is four valid actions for that
ROI; each later valid action creates eligibility after its configured tail.

The recorder's observed edge maps to its first following sample. The fixed
checkpoint end is `exit_sample_edge + tail_seconds - 1`. At the ten-second
participant boundary the required complete bins may not yet be publishable;
in the integer-clock fixture they are ready at +11, then the unchanged two-second
snapshot grace permits a request at +13. Eligibility and request dispatch are
different events. No incomplete bin, upload acknowledgement or event prefix is
bypassed. Snapshot retries reuse the selected request bytes, cutoff and timing
evidence. Later phases never rebuild or discard an earlier origin.

The cumulative N-channel matrix and shared network timeline retain their original
session t0/dt/index rules. One network artifact is shared by all target columns;
retirement never renumbers channels or deletes their earlier signal history.

Responses match registered immutable session/ROI/round/phase/checkpoint/endpoint/
version/metric/policy scope. They may arrive in another phase or during an action.
Only a newer accepted outcome supersedes an older one; a newer request or server
completion alone does not. Empty/failed/invalid/unassessed outcomes stay unresolved.

Newer accepted unresolved evidence cancels an earlier pending retirement. It can
reactivate an idle retired ROI only inside the current, nonexhausted graph round,
without resetting its counters or deadlines. Already departed rounds never rewind;
late evidence still updates their reported resolved/unresolved status. A participant
mistake retains the existing explicit uncertainty reset before pending retirement
is applied. Historical exhaustion records remain separate from current evidence.

## Versioned incremental candidate selection

The initial four-action ROI analysis establishes candidates. Subsequent jobs use
the full stored immediate preceding per-ROI result, including candidates omitted
by the bounded wire display. Only its statistically valid TBD devices run through
the unchanged classifier. Valid Monitoring/Not-monitoring decisions carry forward;
invalid evidence and new devices are skipped, retained and explicitly unresolved.
New devices use assessed=false, monitoring=null and quality=unassessed; no device
is silently converted into TBD or a conclusive negative.

Dependency selection is persisted in SQLite `analysis_dependencies`, including
predecessor checkpoint/analysis IDs. A missing/pending predecessor keeps only that
job queued, with no worker sleeps or capture locks. Its original 300-second job
dependency budget expires into an explicit unresolved failure. Queue capacity is
bounded; pressure also records an explicit background failure, rather than
interrupting participant scheduling. Counts record actual analyzed, carried,
skipped, unassessed and unresolved devices. Historical cached results are never
relabeled with this policy.
New-request admission also expires overdue, inactive queued dependency reservations
without replay, preserving their original acknowledgements and leaving historical-policy rows untouched.
The capacity bound counts actual inflight workers plus current-policy reservations;
dormant historical jobs cannot prevent a fresh study from submitting work.

## Presentation, completion and preservation

The ordinary graph/safe-area screen shows actual participant timing, phase, ROI,
repetition, filtered Monitoring/TBD feedback and a small background indicator.
At the phase boundary it reads “Phase 2 — next action in 05:00.” Analysis has no
countdown, acknowledgement or separate waiting page. Active NFC screens and
nonzero channels remain active until the actual exit or established safety path.

After all ROIs retire or exhaust, finish required observation tails and select
their checkpoints. Normal checkpoint drain is bounded to 45 seconds; a failure
to finish required work uses safe interruption/preservation, retaining unacknowledged
data. Pending analysis alone does not keep capture running. Completion reports
pending analysis count honestly. Health/sample/event/stop work retains priority.
Polling rotates through bounded pending jobs, so one slow ROI does not hide
another ROI's completed response. Local job records distinguish awaiting submission,
queued and running; none of these states changes participant deadlines.
Unexpected interruption still stops, preserves and archives without old-run replay.
