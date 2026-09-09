"""Offline deployment tests: no SSH, Bluetooth or real capture processes."""
import contextlib
import importlib.util
import io
import sys
from pathlib import Path
import tempfile
import types
import unittest
from unittest.mock import Mock, patch

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location('deploy', Path(__file__).with_name('CaptureServerRemote.py'))
d = importlib.util.module_from_spec(spec)
spec.loader.exec_module(d)
SHA = 'a' * 40
CLEAN = {'pwd': '/repo', 'status_short': '', 'branch': d.BRANCH, 'commit': SHA}


class DeploymentTests(unittest.TestCase):
    def test_dirty_worktree_blocks_every_mutating_or_capture_call(self):
        state = dict(CLEAN, status_short='?? local-data.json')
        with patch.object(d, 'locate', return_value=Path('/repo')), patch.object(d, 'snapshot', return_value=state), \
                patch.object(d, 'gateways') as gateway, patch.object(d, 'update') as update, patch.object(d, 'prove_stopped') as stop:
            with contextlib.redirect_stdout(io.StringIO()), self.assertRaises(d.Blocked):
                d.execute({'revision': SHA})
            gateway.assert_not_called(); update.assert_not_called(); stop.assert_not_called()

    def test_wrong_branch_blocks_updates(self):
        with self.assertRaises(d.Blocked):
            d.require_clean(dict(CLEAN, branch='main'))

    def test_invalid_revision_precedes_gateway_control(self):
        with patch.object(d, 'locate', return_value=Path('/repo')), patch.object(d, 'snapshot', return_value=CLEAN), patch.object(d, 'gateways') as gateway:
            with contextlib.redirect_stdout(io.StringIO()), self.assertRaises(d.Blocked):
                d.execute({'revision': 'main;bad'})
            gateway.assert_not_called()

    def test_exact_commit_updates_only_through_fast_forward(self):
        calls = []
        def run(args, *_):
            calls.append(args)
            return SHA if args[1] == 'rev-parse' else ''
        with patch.object(d, 'snapshot', return_value=CLEAN), patch.object(d, 'run', side_effect=run):
            self.assertEqual(SHA, d.update(Path('/repo'), SHA)['commit'])
        self.assertEqual(['fetch', 'rev-parse', 'merge-base', 'merge'], [c[1] for c in calls])
        self.assertEqual(['git', 'merge', '--ff-only', SHA], calls[-1])

    def test_unrelated_history_is_never_reset_or_merged(self):
        calls = []
        def run(args, *_):
            calls.append(args)
            if args[1] == 'merge-base':
                raise d.Blocked('unrelated history')
            return SHA
        with patch.object(d, 'snapshot', return_value=CLEAN), patch.object(d, 'run', side_effect=run), self.assertRaises(d.Blocked):
            d.update(Path('/repo'), SHA)
        self.assertFalse(any(c[1] in ('reset', 'checkout', 'merge', 'stash') for c in calls))

    def fixtures(self, status='running', observed=True):
        sniffer = Mock(); owner = Mock()
        sniffer.get_sniffer_status.side_effect = [{'status': status, 'ownership_verified': True}, {'status': 'stopped', 'ownership_verified': True}]
        owner.record_lock.side_effect = lambda _: contextlib.nullcontext()
        owner.load_record.return_value = {'capture_id': 'owned'}
        p = {'pid': 42, 'start_ticks': 100, 'pgid': 42, 'session': 42, 'argv': ['dumpcap', '-w', '/missing-capture']}
        owner.owned_processes.return_value = [p] if observed else []
        return sniffer, owner, p

    def test_verified_owned_capture_stops_then_os_absence_is_required(self):
        sniffer, owner, p = self.fixtures()
        with patch.object(d, 'owned_modules', return_value=(sniffer, owner)), patch.object(d, 'os_captures', side_effect=[[p], []]):
            self.assertTrue(d.prove_stopped(Path('/repo'), True)['owned_os_process_absent'])
        sniffer.stop_sniffer.assert_called_once()

    def test_unowned_capture_is_never_killed(self):
        sniffer, owner, p = self.fixtures(); owner.owned_processes.return_value = []
        with patch.object(d, 'owned_modules', return_value=(sniffer, owner)), patch.object(d, 'os_captures', return_value=[p]), self.assertRaises(d.Blocked):
            d.prove_stopped(Path('/repo'), True)
        sniffer.stop_sniffer.assert_not_called()

    def test_memory_only_stopped_flag_cannot_pass_os_check(self):
        sniffer, owner, p = self.fixtures(status='stopped')
        with patch.object(d, 'owned_modules', return_value=(sniffer, owner)), patch.object(d, 'os_captures', return_value=[p]), self.assertRaises(d.Blocked):
            d.prove_stopped(Path('/repo'), True)

    def test_unverified_stopped_response_blocks_gateway_restart(self):
        sniffer, owner, _ = self.fixtures(status='stopped', observed=False)
        sniffer.get_sniffer_status.side_effect = [{'status': 'stopped'}, {'status': 'stopped'}]
        with patch.object(d, 'owned_modules', return_value=(sniffer, owner)), patch.object(d, 'os_captures', return_value=[]), self.assertRaises(d.Blocked):
            d.prove_stopped(Path('/repo'), True)

    def test_pid_reuse_cannot_signal_unrelated_gateway(self):
        original = {'pid': 42, 'start_ticks': 100, 'pgid': 42, 'session': 42, 'argv': ['python3', '-m', 'app.rfcomm_debug_gateway']}
        with patch.object(d, 'process', return_value=dict(original, start_ticks=200)), patch.object(d.os, 'kill') as kill, self.assertRaises(d.Blocked):
            d.terminate_gateway(original)
        kill.assert_not_called()

    def test_stop_precedes_update_and_new_gateway_and_is_rechecked(self):
        with tempfile.TemporaryDirectory() as folder:
            repo = Path(folder); (repo / 'app').mkdir(); (repo / 'app/capture_ownership.py').touch()
            self.assertEqual(Path(tempfile.gettempdir()).resolve(), repo.resolve().parent)
            order = []
            with patch.object(d, 'locate', return_value=repo), patch.object(d, 'snapshot', return_value=CLEAN), patch.object(d, 'gateways', return_value=[{'pid': 42}]), \
                    patch.object(d, 'prove_stopped', side_effect=lambda *a, **k: order.append('prove') or {}), \
                    patch.object(d, 'terminate_gateway', side_effect=lambda _: order.append('terminate')), \
                    patch.object(d, 'update', side_effect=lambda *a: order.append('update') or CLEAN), \
                    patch.object(d, 'start_gateway', side_effect=lambda *a: order.append('start') or {}), contextlib.redirect_stdout(io.StringIO()):
                d.execute({'revision': SHA, 'start_gateway': True})
            self.assertEqual(['prove', 'terminate', 'prove', 'update', 'prove', 'start'], order)

    def test_log_sanitization_masks_addresses_paths_and_token(self):
        text = d.sanitize('AA:BB:CC:DD:EE:FF dev_AA_BB_CC_DD_EE_FF --token secret-token uidHex=04ABCDEF', 'secret-token')
        for forbidden in ('AA:BB:CC:DD:EE:FF', 'dev_AA_BB_CC_DD_EE_FF', 'secret-token', '04ABCDEF'):
            self.assertNotIn(forbidden, text)

    def gateway_start(self, unexpected=False):
        with tempfile.TemporaryDirectory() as folder:
            self.assertEqual(Path(tempfile.gettempdir()).resolve(), Path(folder).resolve().parent)
            parser = Mock(return_value=types.SimpleNamespace(capture_only=True, token='secret-token'))
            module = types.SimpleNamespace(parse_args=parser)
            child = Mock(pid=600); child.poll.return_value = None
            def spawn(args, **kwargs):
                self.assertIn('--capture-only', args)
                kwargs['stdout'].write('analysis warmup starting\n' if unexpected else
                    'RFCOMM gateway ready and waiting for paired Android clients\nCapture-only gateway mode active; analysis and warmup disabled\n')
                kwargs['stdout'].flush()
                return child
            with patch.dict(d.sys.modules, {'app': types.ModuleType('app'), 'app.rfcomm_debug_gateway': module}), \
                    patch.object(d.Path, 'home', return_value=Path(folder)), patch.object(d, 'run', return_value=SHA), \
                    patch.object(d.subprocess, 'Popen', side_effect=spawn), patch.object(d, 'process', return_value={'pid': 600}), \
                    patch.object(d, 'terminate_gateway') as stop, contextlib.redirect_stdout(io.StringIO()) as output:
                old = [{'argv': ['python3', '-m', 'app.rfcomm_debug_gateway', '--token', 'secret-token']}]
                if unexpected:
                    with self.assertRaises(d.Blocked): d.start_gateway(Path(folder), old)
                    stop.assert_called_once()
                else:
                    result = d.start_gateway(Path(folder), old)
                    self.assertTrue(result['capture_only']); stop.assert_not_called()
                    self.assertIn('commit=' + SHA, output.getvalue())
                self.assertIn('--capture-only', parser.call_args.args[0])

    def test_gateway_start_forces_capture_only_and_prints_exact_commit(self):
        self.gateway_start()

    def test_unexpected_warmup_stops_gateway_test(self):
        self.gateway_start(unexpected=True)


if __name__ == '__main__':
    unittest.main(verbosity=1)
