# Multi-room checkpoint inputs

The capture-validation coordinator sends `multiroom.session.checkpoint` after
acknowledged action/event uploads. It does not call analysis or results operations.

## Study schedule

`TimerManager.CompleteCurrentAction` schedules post-action work for actions 1–3
only after its first four-action phase; action 4 schedules phase-end work after
`endPadding`. `AfterActionCheckCoroutine` uses `postActionAlgoDelay`.

The multi-room mapping is one **graph-assigned target group/round = one phase**.
Targets remain ordered by group then stable space ID. Each target performs its
configured `CaptureRepetitions` consecutive actions. The block size is therefore
the number of targets in that group times its repetition count, rather than a
hard-coded four. Transit/safe spaces have no actions in that schedule.

* In the first target group, only completion of its final action schedules work:
  `phase_end`, after configured `endPadding` (default 10 seconds).
* In later target groups, each nonfinal action schedules `post_action`, after
  configured `postActionAlgoDelay` (default 10 seconds); the group's last action
  schedules `phase_end` after `endPadding`.
* Round is the existing 1-based group index; repetition is 1-based within the
  current target; action index is the existing 1-based session schedule index.
* The completed action's context is frozen when scheduled. Due checkpoints are
  ordered by due time; a later NFC action cannot cancel a pending checkpoint.
* The coordinator's two serialized delays and TimerManager's corresponding
  serialized delays use `StudyCheckpointTiming` shared defaults. TimerManager is
  neither instantiated nor reused by the multi-room flow.

Upload chunks never create checkpoints. The session keeps sampling through the
final delay, waits for all checkpoint acknowledgements, then performs normal
`sniffer.stop`, any remaining action/event flush, status verification and finalize.
Explicit participant stop and failure cleanup remain immediate safety operations.

## Wire operation and acknowledgement barrier

The schema-2 body contains `session_id`, `checkpoint_id` (`cp_0001`, ...),
`checkpoint_type` (`phase_end` or `post_action`), `checkpoint_unix_ms`,
`sample_end_index`, `round_index`, `repetition_index`, `action_index`, and
`channel_map_hash`, plus `clock_sync` evidence. It has no binary payload; transport
authentication remains the top-level envelope `token`.

`sample_end_index` is **inclusive** and includes only completed one-second bins:
at elapsed 12.4 seconds it is 11, so the requested count is 12. Its time range is
half-open `[t0, t0 + 12 * dt_ms)`. The recorder's current row may also be uploaded,
but that unfinished bin is excluded from the checkpoint range.

All currently collected rows and relevant events enter the durable FIFO before
the checkpoint. A matching, validated upload/event acknowledgement removes each
preceding item; merely sending it or storing it remotely without acknowledgement
does not release the checkpoint. Pending checkpoint JSON and IDs are retained
unchanged across recovery. Normal retries replay that exact request. Explicit
abort may discard derived checkpoint requests while still synchronizing actions
and events. A process restart during the final sampling delay aborts recovery
instead of inventing the lost tail or finalizing without its checkpoint.

## One calibrated timeline

The existing approximately five-second `sniffer.status` health polling stays
active, including the final delay. Its first valid bounded response freezes
`clock_sync`: client send/receive Unix times, monotonic `round_trip_ms`, server
response `server_unix_ms`, and client monotonic elapsed time since sample zero.
No client monotonic timestamp is compared with a server monotonic timestamp.

The server maps the client sample zero to its capture clock with
`t0 = client_t0_unix_ms + server_unix_ms + ceil(round_trip_ms / 2) - client_receive_unix_ms`.
RTT must be at most 900 ms; client wall and monotonic elapsed values must agree
within 50 ms; mapped t0 must not precede `sniffer_t0_unix_ms`. The same accepted
calibration is reused across cumulative checkpoints. The reported uncertainty is
`ceil(RTT / 2) + 50 ms`, at most half of one sample bin. Local clock jumps and
sampling gaps abort capture. Missing calibration fails closed.

For a first group containing `space_01` and `space_02`, one repetition each, with
transit `space_03`, completing action 2 schedules `cp_0001/phase_end`. The server
creates one shared network artifact and two scalar action artifacts. Each target
references that same network path; the transit remains metadata only. These are
DERIVED inputs under `data/multiroom_v2/artifacts/<session>/checkpoints/cp_0001/`;
SQLite remains authoritative. No classifier, Granger analysis, synthetic warmup,
`session.analyze/results`, or `multiroom.session.analyze/results` is invoked.

The existing wire timeout remains 10 seconds (15-second coordinator watchdog),
so physical validation must confirm checkpoint processing returns within that
bound. Capture health checks continue on the same serialized request queue.
