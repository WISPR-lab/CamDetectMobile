# Integrated safe-area waiting and filtered results

Historical timing policy: the exit-anchored, result-dependent transition below
is superseded by [continuously scheduled phases](asynchronous-study-timing.md).
Filtered-result presentation remains applicable; old artifacts keep their identity.

New builds identify the intentional timing change as
`cooldown_timing_policy=same_round_observed_exit_overlap_v1` in build identity,
receipt, boot evidence and session manifest notes. Existing sessions retain
their original identity. Analysis version 2, waiting policy 2, byte-volume
metric, checkpoint timing/retries and interruption policy 1 are unchanged.

## Participant presentation

Idle, cooldown and analysis share the ordinary safe-area screen. The graph or
its visible access button, current-round roles, waiting instruction, countdown,
next-action guidance and Stop remain available. Background results require no
acknowledgement, do not close the graph or reset scrolling, and do not change
another ROI's active NFC action. Only actual idle/cooldown produces all-zero
channels; pending analysis does not reset the recorder.

Lists show canonical Monitoring and genuine TBD entries, grouped by stable ROI
and current name. Conclusive Not-monitoring rows are hidden. Invalid negative
entries retain a room-level evidence-unavailable count; they are not relabeled
TBD. An empty filtered list does not mean no devices, no cameras, or resolution.
MAC display uses the existing masked suffix convention. Full received evidence
remains cached, and the scheduler uses complete validated aggregate decisions.

The existing global 128-detail response limit now prioritizes Monitoring/TBD,
then inconclusive evidence, then conclusive negatives. Full stored results and
classifier calculations are unchanged. `devices_truncated` remains truthful;
the UI reports omitted details when relevant entries themselves exceed the cap.

## Timing and provenance

For a prospective next phase in the **same round**, current waiting policy 2
anchors eligible cooldown to the accepted observed completion of the phase's
final required target action. Another ROI's instructed activity is not quiet
time. Invalid attempts retain their existing validity/reset rules. Uploads,
the ten-second tail, snapshot grace, retries and analysis do not restart this
anchor.

After a valid relevant decision requires another phase, readiness is the maximum
of eligible anchor + 300 seconds, actual decision time and other existing
deadlines. A result at exit+40 leaves 260 seconds; at exit+300 or +340 it adds no
second cooldown. Phase activation and phase-start samples use actual transition
time, never a backdated timestamp. Ordinary running analysis cannot advance the
phase without its required decision. After waiting expires the same screen says:
"Timing wait complete. Finishing analysis—please stay in the safe area."

Within-phase completion+interval waits and the first-ROI clean 90-second
prehistory requirement remain unchanged and combine by maximum. A **new round**
changes graph roles only at the actual decision and starts its initial cooldown
then; old-round safe-area time is not credited. Historical waiting policy 1
retains its original timing/confirmation semantics.

Timing provenance uses the existing `action_reset` observation with reason
`study_wait_timing`; recording this observation does not reset a live action.
Study details and `[MultiRoomWaiting]` logs record eligibility anchor, selected
cooldown anchor/reason, result receipt, decision availability, actual phase
activation and remaining wait separately. Monotonic values are on the existing
client axis, not the server's. Events/logs occur when timing state changes,
not on every sample, countdown tick or repeated UI binding.

## Distinct outcomes

- Queued/running analysis: existing background polling; no guessed decision.
- A failed analysis, including a valid empty `spaces` reply, remains a scoped
  unavailable-evidence warning. It is not shown as an analysis job still running.
- Deferred/unavailable checkpoint: the separately approved bounded continuation
  remains unresolved, with its checkpoint-selection anchor for same-round wait.
  A new round still starts its cooldown at the actual transition.
- Invalid/insufficient completed evidence: More evidence needed; never zero TBD
  or resolution. The retained completed byte diagnostics still parse.
- Terminal interruption: independent shutdown, preservation and inactive archive;
  no resume, automatic synchronization or replay.

Final checkpoint/stop/flush/finalization barriers remain unchanged. Deployment
waits until recording has ended and capture is confirmed stopped.
