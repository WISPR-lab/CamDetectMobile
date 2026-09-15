"""Offline contract input: real server loader, analysis and compact response emitter.

All signals are synthetic and written only below TemporaryDirectory. No capture,
gateway, session database, historical archive or live request is opened.
"""
import contextlib
import copy
import hashlib
import json
from pathlib import Path
import struct
import sys
import tempfile

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(sys.argv[1]).resolve()))
import numpy as np
from app.multiroom_v2 import analysis
from app.multiroom_v2.metrics import BYTE_METRIC, identity


def envelope(body):
    return dict(id='server_contract', op='multiroom.session.results', ok=True,
                status=200, error=None, body=body)


def emit(directory, case):
    count, t0 = 461, 1700000000000
    selected = {} if case == 'historical_counts' else dict(network_metric=BYTE_METRIC)
    feature = identity(selected)
    timing = dict(sample_start_index=0, sample_end_index=count - 1, sample_count=count,
                  dt_ms=1000, t0_unix_ms=t0, end_exclusive_unix_ms=t0 + count * 1000)
    windows = [dict(sample_start_index=300 + r * 35, sample_end_index=305 + r * 35) for r in range(4)]
    context = dict(round_id='round_01', phase_index=1, interval_seconds=30,
        round_start_sample_index=0, phase_start_sample_index=0, waiting_policy_version=2,
        eligible_spaces=[dict(space_id='space_01', repetition_index=4, global_action_id=4,
                             valid_action_count=4, valid_windows=windows)], invalid_windows=[])
    policy = dict(version=2)
    request = dict(timing_policy_version=1, clock_observation=dict(round_trip_ms=20), study_context=context)
    if case == 'early_timing_failure':
        request.pop('clock_observation')
    body = dict(schema_version=2, session_id='server_contract_session', analysis_id='an_cp_0001_v2',
                checkpoint_id='cp_0001', analysis_version=2, **selected)
    if case in ('queued', 'running', 'failed'):
        return envelope(analysis.compact_response(analysis._base(body, context, count - 1, case, policy)))
    directory.mkdir()

    def reference(path):
        raw = path.read_bytes()
        return dict(path=path.relative_to(directory).as_posix(), size_bytes=len(raw), sha256=hashlib.sha256(raw).hexdigest())

    targets = []
    for sid in ('space_01', 'space_02'):
        values = np.zeros(count, dtype=np.float32)
        if sid == 'space_01' and case != 'insufficient_actions':
            for window in windows:
                values[window['sample_start_index']:window['sample_end_index']] = 1
        path = directory / (sid + '.json')
        path.write_text(json.dumps(dict(timing=timing, values=values.tolist())), encoding='utf-8')
        targets.append(dict(space_id=sid, action_signal=reference(path)))
    # A cumulative byte total above 2^31 is intentional. Historical count fixtures
    # use their own small frame-count series, never disguised as byte volume.
    net = np.random.default_rng(42).integers(8_000_000, 20_000_000, count).astype(np.float32)
    if case == 'historical_counts':
        net = np.random.default_rng(42).integers(10, 100, count).astype(np.float32)
    if case == 'no_eligible_traffic':
        net[:] = 0
    header = dict(macs=['02:00:00:00:00:01'], offsets=[0], lengths=[count], **feature,
                  t0_unix_ms=t0, dt_ms=1000, sample_count=count, sample_end_index=count - 1,
                  window_end_unix_ms=t0 + count * 1000)
    encoded = json.dumps(header).encode('utf-8')
    network = directory / 'network_signal.bin'
    network.write_bytes(struct.pack('<Q', len(encoded)) + encoded + net.tobytes())
    manifest = dict(timing=timing, normalized_request=request, waiting_policy=policy, **selected,
        capture_info=dict(packet_count=2000), network_signal=reference(network), targets=targets,
        network_processing=dict(eligible_data_frames_in_window=0 if case == 'no_eligible_traffic' else 1492,
                                filtered_data_frames=1497, rejected_data_lines=0))
    # Exercise the actual emitter including its real scalar loader/classifiers.
    # Logging/legacy diagnostic prints cannot corrupt the machine-readable stdout.
    with contextlib.redirect_stdout(sys.stderr):
        completed = analysis.analyze_checkpoint(directory, manifest, body)
    if case == 'prioritized_details':
        # Capacity behavior needs controlled mixed classifications, independent
        # of classifier thresholds. Keep the actual emitted scope/diagnostics,
        # then feed synthetic full-output details through the real wire reducer.
        def device(index, monitoring, quality='valid'):
            return dict(device_id=f'02:00:00:00:{index // 256:02x}:{index % 256:02x}',
                        monitoring=monitoring, data_quality=quality,
                        algorithms=dict(ClfSpike=dict(monitoring=monitoring)))
        first = completed['spaces'][0]
        first.update(data_quality='valid', resolved=True, tbd_count=0,
                     rejection_reasons=[], devices=[device(index, False) for index in range(128)])
        second = copy.deepcopy(first)
        second.update(space_id='space_02', data_quality='invalid_statistics', resolved=False,
                      tbd_count=1, rejection_reasons=['fixture invalid evidence'],
                      devices=[device(128, True), device(129, 'TBD'), device(130, False, 'invalid_statistics')])
        completed['spaces'].append(second)
        completed['diagnostics']['rejection_reasons'] = second['rejection_reasons']
    return envelope(analysis.compact_response(completed))


with tempfile.TemporaryDirectory(prefix='camdetect-analysis-contract-') as temporary:
    root = Path(temporary)
    cases = ('byte_completed', 'no_eligible_traffic', 'insufficient_actions',
             'early_timing_failure', 'historical_counts', 'queued', 'running', 'failed',
             'prioritized_details')
    responses = [dict(case=case, response=emit(root / case, case)) for case in cases]
print(json.dumps(responses, allow_nan=False))
