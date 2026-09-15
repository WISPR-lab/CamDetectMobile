"""Consume real C# request envelopes; execute the local SQLite analysis worker.

Only UUID allocation and the capture/network hardware boundary are synthetic.
All request validation, action storage, checkpoint publication, real classifier
math, incremental selection, queue execution and result emission are production.
No live service, capture, session archive or network connection is opened.
"""
import base64
import contextlib
import json
from pathlib import Path
import struct
import sys
import tempfile
import uuid
from unittest.mock import patch

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(sys.argv[1]).resolve()))
import numpy as np
from app.multiroom_v2 import analysis, checkpoints
from app.multiroom_v2.metrics import identity
from app.multiroom_v2.storage import Store


def run(bundle):
    requests = {key: json.loads(value) for key, value in bundle['requests'].items()}
    def body(key):
        request = requests[key]
        assert request['op'] == 'multiroom.session.' + key
        return request['body']
    def envelope(key, response):
        return dict(id=requests[key]['id'], op=requests[key]['op'], ok=True, status=200, error=None, body=response)
    def snapshot(path, *_):
        path.write_bytes(b'SYNTHETIC_OFFLINE_CONTRACT_CAPTURE')
        return dict(packet_count=2000, capture_active=True)
    def network(*, output_path, requested_t0_unix_ms, dt_ms, sample_count, network_metric, **_):
        feature = identity(dict(network_metric=network_metric))
        # Fixed synthetic observations. Neither classifier outputs nor statistical
        # validity are stubbed: production code decides from these real inputs.
        signal = np.random.default_rng(42).integers(8_000_000, 20_000_000, sample_count).astype('<f4')
        header = dict(macs=['02:00:00:00:00:01'], offsets=[0], lengths=[sample_count], **feature,
            t0_unix_ms=requested_t0_unix_ms, dt_ms=dt_ms, sample_count=sample_count,
            sample_end_index=sample_count - 1, window_end_unix_ms=requested_t0_unix_ms + sample_count * dt_ms)
        encoded = json.dumps(header).encode('utf-8')
        output_path.write_bytes(struct.pack('<Q', len(encoded)) + encoded + signal.tobytes())
        return dict(eligible_data_frames_in_window=1492, filtered_data_frames=1497, rejected_data_lines=0,
            **feature, **{k: header[k] for k in ('t0_unix_ms', 'dt_ms', 'sample_count', 'sample_end_index')})
    with tempfile.TemporaryDirectory(prefix='camdetect-csharp-worker-contract-') as temporary:
        store = Store(Path(temporary) / 'store.sqlite3')
        with patch('app.multiroom_v2.storage.uuid.uuid4', return_value=uuid.UUID(int=1)):
            created = store.execute('create', body('create'))
        assert created['session_id'] == body('analyze')['session_id']
        store.execute('upload_action', body('upload_action'), base64.b64decode(bundle['binary']))
        with patch.object(checkpoints.network, 'snapshot_capture', snapshot), patch.object(checkpoints.network, 'build_network_signal', network):
            checkpoint = store.execute('checkpoint', body('checkpoint'))
        availability = analysis.handle(store, 'checkpoint_state', body('checkpoint_state'), b'')
        queue = analysis.AnalysisQueue(store)
        try:
            queued = queue.request('analyze', body('analyze'))
            # Joining the offline test worker does not introduce a wait in the app.
            # C# deliberately withholds its reply while advancing the fake clock.
            queue.pool.shutdown(wait=True)
            completed = queue.request('results', body('results'))
            assert completed['state'] == 'completed', completed
            replay = queue.request('analyze', body('analyze'))
            assert replay == queued, 'Original queued acknowledgement changed on retry'
        finally:
            queue.pool.shutdown(wait=True)
        return dict(create=envelope('create', created), checkpoint=envelope('checkpoint', checkpoint),
            checkpoint_state=envelope('checkpoint_state', availability),
            queued=envelope('analyze', queued), completed=envelope('results', completed))


with contextlib.redirect_stdout(sys.stderr):
    response = run(json.loads(Path(sys.argv[2]).read_text(encoding='utf-8-sig')))
print(json.dumps(response, allow_nan=False))
