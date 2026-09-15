"""Replay actual scene/coordinator requests in isolated offline server storage.

Only allocated fixture IDs and capture/network observations are synthetic.
SQLite, immutable checkpoint publication, controls, dependency selection, queue,
classifier mathematics and emitted responses all use production code.
"""
import base64
import contextlib
import json
from pathlib import Path
import struct
import sys
import tempfile
import time
from unittest.mock import patch

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(sys.argv[1]).resolve()))
import numpy as np
from app.multiroom_v2 import analysis, checkpoints, service
from app.multiroom_v2.errors import ProtocolError
from app.multiroom_v2.metrics import identity
from app.multiroom_v2.storage import Store
from app.multiroom_v2.validation import canonical


def run(bundle):
    requests = [(json.loads(item['json']), base64.b64decode(item['binary'])) for item in bundle['requests']]
    sid = next(r['body']['session_id'] for r, _ in requests if 'session_id' in r.get('body', {}))
    original_create = Store.create
    active_checkpoint = None

    def allocate(db, body):
        # Harness server IDs predate this contract. Substitute only allocation,
        # before any child row exists; every caller still sends its exact bytes.
        reply = original_create(db, body)
        if reply['session_id'] != sid:
            old = reply['session_id']
            reply['session_id'] = sid
            db.execute('UPDATE sessions SET id=?,response=? WHERE id=?', (sid, canonical(reply), old))
        return reply

    def snapshot(path, start, end):
        if active_checkpoint == 'cp_0002' and bundle.get('defer_intermediate'):
            raise ProtocolError('CHECKPOINT_NOT_READY', 409, dict(code='CHECKPOINT_NOT_READY', retryable=True,
                retry_after_ms=1000, requested_end_exclusive_unix_ms=end,
                latest_timestamped_frame_unix_ms=end - 100, latest_eligible_data_unix_ms=end - 100,
                snapshot_unix_ms=end + 2000, complete_prefix_bytes=8192, coverage_deficit_ms=100))
        path.write_bytes(b'SYNTHETIC_OFFLINE_COHORT_CAPTURE')
        return dict(packet_count=2000, capture_active=True)

    def network(*, output_path, requested_t0_unix_ms, dt_ms, sample_count, network_metric, **_):
        mode = bundle.get('network', 'variable')
        macs = [] if mode == 'empty' else ['02:00:00:00:00:01']
        signal = np.empty(0, dtype='<f4') if not macs else (
            np.full(sample_count, 12_000_000, dtype='<f4') if mode == 'constant' else
            np.random.default_rng(42).integers(8_000_000, 20_000_000, sample_count).astype('<f4'))
        feature = identity(dict(network_metric=network_metric))
        header = dict(macs=macs, offsets=[0] if macs else [], lengths=[sample_count] if macs else [], **feature,
            t0_unix_ms=requested_t0_unix_ms, dt_ms=dt_ms, sample_count=sample_count,
            sample_end_index=sample_count - 1, window_end_unix_ms=requested_t0_unix_ms + sample_count * dt_ms)
        encoded = json.dumps(header).encode('utf-8')
        output_path.write_bytes(struct.pack('<Q', len(encoded)) + encoded + signal.tobytes())
        return dict(eligible_data_frames_in_window=1492 if macs else 0, filtered_data_frames=1497 if macs else 0,
            rejected_data_lines=0, **feature,
            **{k: header[k] for k in ('t0_unix_ms', 'dt_ms', 'sample_count', 'sample_end_index')})

    with tempfile.TemporaryDirectory(prefix='camdetect-scene-cohort-contract-') as temporary:
        root = Path(temporary)
        responses, facts = {}, {}
        with patch.object(service, 'DATA_ROOT', root), patch.object(Store, 'create', staticmethod(allocate)), \
                patch.object(checkpoints.network, 'snapshot_capture', snapshot), \
                patch.object(checkpoints.network, 'build_network_signal', network):
            try:
                for request, binary in requests:
                    op, body = request['op'], request.get('body', {})
                    if not op.startswith('multiroom.session.'):
                        continue
                    if op.endswith(('.stop', '.finalize', '.abort')):
                        continue
                    active_checkpoint = body.get('checkpoint_id')
                    try:
                        response = service.handle(op, body, binary, analyzed_study=True)
                        responses[request['id']] = dict(id=request['id'], op=op, ok=True, status=200, error=None, body=response)
                    except ProtocolError as error:
                        if not (op.endswith('.checkpoint') and active_checkpoint == 'cp_0002' and bundle.get('defer_intermediate')):
                            raise
                        responses[request['id']] = dict(id=request['id'], op=op, ok=False, status=error.status,
                            error=str(error), body=error.body)
                    if op.endswith('.analyze'):
                        # Offline worker barrier only. The phone-side test can
                        # withhold these real replies while participant time moves.
                        queue = analysis._QUEUES[str((root / 'store.sqlite3').resolve())]
                        deadline = time.monotonic() + 15
                        while queue.inflight:
                            if time.monotonic() > deadline:
                                raise AssertionError('Offline cohort worker timed out')
                            time.sleep(.01)
                store = Store(root / 'store.sqlite3')
                with store.transaction(False) as db:
                    completed = {}
                    if db.execute("SELECT 1 FROM sqlite_master WHERE name='analyses'").fetchone():
                        for row in db.execute('SELECT * FROM analyses'):
                            completed[row['analysis_id']] = analysis.compact_response(json.loads(row['result'] or row['original_response']))
                    for row in db.execute('SELECT * FROM checkpoints'):
                        manifest = json.loads((root / row['manifest_path']).read_text(encoding='utf-8'))
                        directory = (root / row['manifest_path']).parent
                        target = manifest['study_context']['eligible_spaces'][0]
                        facts[row['checkpoint_id']] = dict(sample_end_index=row['sample_end_index'],
                            valid_windows=target['valid_windows'], valid_action_count=target['valid_action_count'],
                            target_count=row['target_count'], network_signal=manifest['network_signal']['path'],
                            actions={t['space_id']: json.loads((directory / t['action_signal']['path']).read_text())['values']
                                     for t in manifest['targets']},
                            shared_references=[t['shared_network_signal'] for t in manifest['targets']])
                return dict(responses=responses, completed=completed, checkpoints=facts)
            finally:
                queue = analysis._QUEUES.pop(str((root / 'store.sqlite3').resolve()), None)
                if queue is not None:
                    queue.pool.shutdown(wait=True)


with contextlib.redirect_stdout(sys.stderr):
    result = run(json.loads(Path(sys.argv[2]).read_text(encoding='utf-8-sig')))
print(json.dumps(result, allow_nan=False))
