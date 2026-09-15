# Terminal interruption policy (local version 1)

An unexpectedly interrupted experiment never resumes actions or replays its
upload, checkpoint or analysis queue. This is a mobile lifecycle rule, recorded
as `interruption_policy_version: 1` in the generated build identity, receipt and
interruption/archive metadata. It does not change protocol v2 or the compatible
server's analysis policy, checkpoint contract or network metric.

| State | Permitted work | Fresh recording |
| --- | --- | --- |
| Interrupted; capture shutdown unknown | Freeze experimental dispatch; independently identify/stop the owned capture; retain the first failure and pending bytes | Blocked |
| Interrupted; safely stopped; preservation incomplete | Preserve the old capture and durable local evidence; retain any cleanup/persistence failure separately | Blocked |
| Interrupted; safely stopped and archived | Inspect preserved evidence; keep unsent requests inactive | Allowed with fresh session IDs and timing |

The live action vector is cleared immediately; sealed samples and original
pending request IDs/bytes remain unchanged. A restored unfinished active outbox
defaults to interruption, including after process death. Reconnection may serve
cleanup and preservation; it never drains an interrupted experiment's data queue.
Already transmitted requests may still finish on the detector. Their late
receipts belong to the old run and cannot restart dispatch or affect a new run.
Late receipts are appended through the separate `<archive>.interruption.json`
journal; the immutable archived outbox bytes and hash remain unchanged.

Necessary cleanup remains independent of ordinary request cancellation and local
diagnostic writes. A write failure must not prevent an owned-capture stop attempt.
Failed preservation retains existing evidence and does not claim successful
archival. Existing archives are never rewritten to retrofit this policy.

The first initiating failure is retained with its operation/request identity,
structured server code, bounded sanitized diagnostic and original timestamp.
Generic wrappers and later cleanup failures do not replace it. If an old record
never retained the cause, report that the original cause is unavailable. Do not
infer an acknowledged server terminal state from a local stop or archive receipt.
Unknown remote terminal state remains explicit; it does not block a fresh run
after capture shutdown and preservation are verified.
An interrupted start whose acknowledgement never established the capture ID and
time anchor remains preservation-incomplete (`CAPTURE_START_EVIDENCE_UNCONFIRMED`).
The independent stop is still attempted; a later verified start receipt can
support a cleanup/preservation retry without resuming experimental work.

During a healthy active experiment, `CHECKPOINT_NOT_READY` still uses its
2-second grace, bounded background retries and deferred outcome. It is not by
itself a terminal interruption. Participant scan mistakes retain their existing
in-session correction behavior. Successful completion retains the required
checkpoint, capture-stop, remaining-flush, status and finalize barriers.
Deliberate user Stop retains its existing stop/remaining-flush/terminal-intent
workflow; this repair changes unexpected interruption, not deliberate Stop.

Use **Start new experiment** only after the UI confirms cleanup and preservation.
Interrupted studies have no default resume/synchronization action. Inspect the
archived details to distinguish local unuploaded data, acknowledged server data,
partial results, initiating failure, secondary cleanup failures and shutdown state.

Build using `MultiRoomNfcValidationBuild.BuildAnalyzedStudy`; the accepted APK,
bound recipe and embedded profile must all attest interruption policy 1. The
installer additionally requires `interruption_policy_version=1` in the fresh boot
log. Building or inspecting locally does not install, deploy or start capture.

Older replay-first recovery instructions in the capture/checkpoint reports are
historical. Their recorded experiments and artifact identities remain unchanged.
