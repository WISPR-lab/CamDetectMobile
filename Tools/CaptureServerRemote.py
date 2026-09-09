"""Deployment helper sent over configured SSH stdin; never starts packet capture."""
import importlib
import contextlib
import io
import json
import os
from pathlib import Path
import re
import signal
import subprocess
import sys
import time

BRANCH = 'sniffing-on-rpi-ble'
MODULES = {'app.rfcomm_debug_gateway', 'app.rfcomm_gateway'}


class Blocked(RuntimeError):
    pass


def sanitize(text, token=None):
    text = re.sub(r'(?i)(?:[0-9a-f]{2}:){4}([0-9a-f]{2}:[0-9a-f]{2})', r'**:**:**:**:\1', text)
    text = re.sub(r'(?i)dev_(?:[0-9a-f]{2}_){4}([0-9a-f]{2}_[0-9a-f]{2})', r'dev_XX_XX_XX_XX_\1', text)
    text = re.sub(r'(?i)(--token(?:=|\s+))\S+', r'\1[redacted]', text)
    text = re.sub(r'(?i)((?:uidHex|raw_uid|nfc_uid)[\s"\x27:=]+)[0-9a-f]{4,}', r'\1[redacted]', text)
    return text.replace(token, '[redacted]') if token else text


def run(args, cwd, timeout=30):
    env = dict(os.environ, GIT_TERMINAL_PROMPT='0', GIT_SSH_COMMAND='ssh -o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=yes')
    result = subprocess.run(args, cwd=cwd, capture_output=True, text=True, timeout=timeout, env=env)
    if result.returncode:
        raise Blocked('Command failed: ' + ' '.join(args[:2]) + '; interactive authentication is not supported.')
    return result.stdout.strip()


def locate(path=None):
    candidates = [Path(path).expanduser()] if path else [Path.cwd(), Path.home() / 'detection-server', Path.home() / 'camdect-work/detection-server']
    roots = []
    for candidate in candidates:
        if (candidate / '.git').exists() and (candidate / 'app/sniffer.py').is_file():
            resolved = candidate.resolve()
            if resolved not in roots:
                roots.append(resolved)
    if len(roots) != 1:
        raise Blocked('Supply -PiPath with the existing detection-server checkout; no filesystem/network scan is performed.')
    return roots[0]


def snapshot(repo):
    return {'pwd': run(['pwd'], repo), 'status_short': run(['git', 'status', '--short'], repo),
            'branch': run(['git', 'branch', '--show-current'], repo), 'commit': run(['git', 'rev-parse', 'HEAD'], repo)}


def require_clean(state):
    if state['status_short']:
        raise Blocked('Remote worktree is dirty. No fetch, update, overwrite, stash or reset is permitted.')
    if state['branch'] != BRANCH:
        raise Blocked('Remote checkout is not on the authorized branch ' + BRANCH + '.')


def process(pid, proc=Path('/proc')):
    root = proc / str(pid)
    try:
        fields = (root / 'stat').read_text().rsplit(')', 1)[1].split()
        if fields[0] in ('Z', 'X'):
            return None
        args = [p.decode('utf-8', 'replace') for p in (root / 'cmdline').read_bytes().split(b'\0') if p]
        return {'pid': int(pid), 'start_ticks': int(fields[19]), 'pgid': int(fields[2]), 'session': int(fields[3]), 'argv': args}
    except FileNotFoundError:
        return None
    except (PermissionError, ValueError, IndexError):
        raise Blocked('OS process identity is unreadable; capture state is UNKNOWN.')


def os_captures():
    found = []
    for entry in Path('/proc').iterdir():
        if not entry.name.isdigit():
            continue
        p = process(int(entry.name))
        if not p or not p['argv']:
            continue
        args = p['argv']
        if Path(args[0]).name in ('dumpcap', 'tshark') or any(Path(a).name == 'wisc_setup.sh' for a in args):
            found.append(p)
    return found


def evidence(p):
    paths = [p['argv'][n + 1] for n, value in enumerate(p['argv'][:-1]) if value == '-w']
    files = []
    for value in paths:
        try:
            stat = Path(value).stat()
            files.append({'path': value, 'bytes': stat.st_size, 'mtime_ns': stat.st_mtime_ns})
        except FileNotFoundError:
            files.append({'path': value, 'exists': False})
    return {**{k: p[k] for k in ('pid', 'start_ticks', 'pgid', 'session')},
            'command': Path(p['argv'][0]).name, 'capture_paths': paths, 'capture_files': files}


def owned_modules(repo):
    # Import only the independent sniffer helper, never gateway main or an analyzer.
    sys.path.insert(0, str(repo))
    if not (repo / 'app/capture_ownership.py').is_file():
        raise Blocked('This revision lacks persistent capture ownership; independent OS inspection is required before deployment.')
    return importlib.import_module('app.sniffer'), importlib.import_module('app.capture_ownership')


def prove_stopped(repo, allow_stop=False):
    sniffer, ownership = owned_modules(repo)
    status = sniffer.get_sniffer_status()
    with ownership.record_lock(sniffer.OWNERSHIP_PATH):
        record = ownership.load_record(sniffer.OWNERSHIP_PATH)
        owned = ownership.owned_processes(record) if record else []
    observed = os_captures()
    if {p['pid'] for p in observed} - {p['pid'] for p in owned}:
        raise Blocked('An unowned/legacy capture process exists; no arbitrary process will be stopped.')
    before = {'status': status, 'os_processes': [evidence(p) for p in observed]}
    if status.get('status') != 'stopped' or observed:
        if not allow_stop:
            raise Blocked('Capture may be active. Stop it through the verified ownership helper before deployment.')
        sniffer.stop_sniffer()
    after = sniffer.get_sniffer_status()
    if after.get('status') != 'stopped' or after.get('ownership_verified') is not True or os_captures():
        raise Blocked('Capture shutdown is not independently proven; gateway start/restart refused.')
    return {'before': before, 'after': after, 'owned_os_process_absent': True}


def gateways(repo):
    found = []
    for entry in Path('/proc').iterdir():
        if not entry.name.isdigit():
            continue
        p = process(int(entry.name))
        if not p or not any(p['argv'][i:i+2] == ['-m', m] for m in MODULES for i in range(len(p['argv']) - 1)):
            continue
        try:
            cwd = (entry / 'cwd').resolve(strict=True)
        except (OSError, RuntimeError):
            raise Blocked('Cannot verify gateway checkout identity.')
        if cwd != repo:
            raise Blocked('A gateway from another checkout exists; it will not be stopped.')
        cgroup = (entry / 'cgroup').read_text()
        if re.search(r'/system\.slice/[^/\n]+\.service', cgroup):
            raise Blocked('Gateway is service-managed; stop/reconfigure its existing service before using this foreground deployment helper.')
        found.append(p)
    if len(found) > 1:
        raise Blocked('Multiple gateways exist; operator reconciliation is required.')
    return found


def terminate_gateway(p):
    current = process(p['pid'])
    if current is None:
        return
    if any(current[k] != p[k] for k in ('start_ticks', 'pgid', 'session', 'argv')):
        raise Blocked('Gateway PID identity changed; no signal sent.')
    os.kill(p['pid'], signal.SIGTERM)
    deadline = time.monotonic() + 5
    while time.monotonic() < deadline:
        current = process(p['pid'])
        if current is None or current['start_ticks'] != p['start_ticks']:
            return
        time.sleep(.1)
    raise Blocked('Verified gateway did not exit after TERM; no replacement started.')


def update(repo, revision):
    if not re.fullmatch(r'[0-9a-f]{40}', revision or ''):
        raise Blocked('An exact reviewed 40-character commit is required.')
    require_clean(snapshot(repo))
    run(['git', 'fetch', '--no-tags', 'origin'], repo, 60)
    target = run(['git', 'rev-parse', '--verify', revision + '^{commit}'], repo)
    if target != revision:
        raise Blocked('Fetched commit does not match requested revision.')
    run(['git', 'merge-base', '--is-ancestor', 'HEAD', target], repo)
    # A branch can only advance normally; unrelated history or rollback is refused.
    run(['git', 'merge', '--ff-only', target], repo)
    state = snapshot(repo)
    require_clean(state)
    if state['commit'] != revision:
        raise Blocked('Remote commit verification failed.')
    return state


def start_gateway(repo, old, config_path=None):
    args = []
    if config_path:
        args = json.loads(Path(config_path).expanduser().read_text())['arguments']
    elif old:
        at = old[0]['argv'].index('-m')
        args = old[0]['argv'][at + 2:]
    if not isinstance(args, list) or not all(isinstance(a, str) for a in args):
        raise Blocked('Gateway config must contain a string arguments array.')
    if '--capture-only' not in args:
        args += ['--capture-only']
    from app.rfcomm_debug_gateway import parse_args
    try:
        with contextlib.redirect_stderr(io.StringIO()):
            parsed = parse_args(args)
    except SystemExit:
        raise Blocked('Invalid private gateway configuration; no gateway started.')
    if not parsed.capture_only:
        raise Blocked('Capture-only startup is mandatory.')
    # Exact remote revision is emitted before spawning the gateway.
    print('Starting capture-only gateway at commit=' + run(['git', 'rev-parse', 'HEAD'], repo), flush=True)
    folder = Path.home() / '.local/state/camdetect/capture-validation'
    folder.mkdir(parents=True, exist_ok=True)
    log = folder / ('gateway-' + time.strftime('%Y%m%dT%H%M%SZ', time.gmtime()) + '.log')
    with log.open('w') as handle:
        child = subprocess.Popen([sys.executable, '-m', 'app.rfcomm_debug_gateway', *args], cwd=repo,
                                 stdin=subprocess.DEVNULL, stdout=handle, stderr=subprocess.STDOUT, start_new_session=True)
    identity = process(child.pid)
    deadline = time.monotonic() + 8
    try:
        while time.monotonic() < deadline:
            text = sanitize(log.read_text(errors='replace'), parsed.token)
            if child.poll() is not None:
                raise Blocked('Capture-only gateway exited during startup.')
            unexpected = [line for line in text.splitlines() if re.search('warmup|analyz|granger', line, re.I) and 'disabled' not in line.lower()]
            if unexpected:
                raise Blocked('Unexpected analysis/warmup diagnostic; gateway stopped.')
            if 'Capture-only gateway mode active' in text and 'ready and waiting' in text:
                return {'pid': child.pid, 'capture_only': True, 'gateway_log': text, 'remote_log_path': str(log)}
            time.sleep(.2)
        raise Blocked('Capture-only gateway readiness was not observed.')
    except BaseException:
        if identity:
            terminate_gateway(identity)
        raise


def execute(config):
    repo = locate(config.get('path'))
    before = snapshot(repo)
    print(json.dumps({'remote_before': before}), flush=True)
    if config.get('inspect_only'):
        return {'remote': before, 'os_capture_processes': [evidence(p) for p in os_captures()],
                'gateway_running': bool(gateways(repo)), 'deployed': False}
    require_clean(before)  # No remote mutation, including locks/log files, before this gate.
    if not re.fullmatch(r'[0-9a-f]{40}', config.get('revision') or ''):
        raise Blocked('An exact reviewed commit is required before capture/gateway control.')
    old = gateways(repo)
    if (repo / 'app/capture_ownership.py').is_file():
        stopped = prove_stopped(repo, allow_stop=True)
    elif os_captures():
        raise Blocked('Legacy capture ownership is unknown; deployment refused.')
    else:
        stopped = {'legacy_os_capture_absent': True}
    # Stop an old gateway only after capture absence. Reconcile again afterward,
    # so a request racing shutdown cannot survive into replacement startup.
    for p in old:
        terminate_gateway(p)
    if (repo / 'app/capture_ownership.py').is_file():
        stopped = prove_stopped(repo, allow_stop=True)
    elif os_captures():
        raise Blocked('Legacy capture appeared during shutdown; operator reconciliation required.')
    after = update(repo, config.get('revision'))
    # Import ownership from the deployed revision, not modules cached before update.
    for name in ('app.sniffer', 'app.capture_ownership'):
        sys.modules.pop(name, None)
    stopped = prove_stopped(repo, allow_stop=True)
    result = {'remote_before': before, 'remote_after': after, 'deployed': True, 'capture_cleanup': stopped,
              'gateway_running': False, 'server_session_created': False}
    if config.get('start_gateway'):
        result['gateway'] = start_gateway(repo, old, config.get('gateway_config'))
        result['gateway_running'] = True
    return result


def main():
    import base64
    config = json.loads(base64.b64decode(sys.argv[1]))
    try:
        print(sanitize(json.dumps(execute(config))))
    except (Blocked, OSError, subprocess.TimeoutExpired) as error:
        print(sanitize(json.dumps({'blocked': str(error), 'capture_running': 'UNKNOWN', 'gateway_running': 'UNKNOWN'})))
        return 2
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
