#!/usr/bin/env python3
"""Read-only quota adapters. No prompts, logins, or provider credential files."""
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time


def claude_windows(payload):
    limits = payload.get('rate_limits') if isinstance(payload, dict) else None
    rows = []
    for key, label in [('five_hour', '5 小时'), ('seven_day', '每周'), ('spend_limit', '支出上限')]:
        window = limits.get(key) if isinstance(limits, dict) else None
        if not isinstance(window, dict):
            continue
        used = window.get('used_percentage')
        if type(used) not in (float, int) or not 0 <= used <= 100:
            continue
        reset = window.get('resets_at')
        if type(reset) not in (float, int) or not 0 < reset < 1e11:
            reset = None
        rows.append({'label': label, 'remaining': f'{100-used:.0f}%', 'resetEpoch': reset})
    return rows


def capture_claude(payload=None):
    directory = Path.home() / 'Library/Application Support/axbro'
    directory.mkdir(mode=0o700, parents=True, exist_ok=True)
    try:
        rows = claude_windows(json.loads(payload if payload is not None else sys.stdin.buffer.read(1048577)))
    except (ValueError, RecursionError):
        rows = []
    # Save only summary values; never keep the original status-line payload.
    with tempfile.NamedTemporaryFile(mode='w', dir=directory, delete=False) as temporary:
        json.dump({'rows': rows, 'capturedAt': time.time()}, temporary, ensure_ascii=False, allow_nan=False)
    os.replace(temporary.name, directory / 'claude-quota.json')
    if rows:
        print('axbro: ' + ' · '.join(row['label'] + ' ' + row['remaining'] for row in rows))


def agy_rows(output):
    # The official usage command prints group, limit, remaining %/count, and reset columns.
    output = re.sub(r'\x1b\[[0-?]*[ -/]*[@-~]', '', output)
    rows = []
    heading = False
    for line in output.splitlines():
        if re.search(r'\bremaining\b|\bleft\b', line, re.I) and re.search(r'\breset', line, re.I):
            heading = True
            continue
        if not heading:
            # Current agy emits tab-separated rows with no column names.
            fields = line.split('\t')
            if len(fields) == 4 and re.fullmatch(r'[\w .()+-]{1,60}', fields[0]) and re.fullmatch(r'[\w -]+ Limit Remaining', fields[1]) and re.fullmatch(r'(?:100|[0-9]{1,2})(?:\.[0-9]+)?%',fields[2]) and float(fields[2][:-1]) <= 100 and re.fullmatch(r'\d{4}-\d{2}-\d{2}T[\d:.]+Z',fields[3]):
                rows.append({'label':fields[0]+' · '+fields[1], 'remaining':fields[2], 'resetText':fields[3]})
            continue
        columns = [part.strip() for part in re.split(r'\s{2,}|[│|]', line.strip(' │|')) if part.strip()]
        if len(columns) < 3:
            continue
        group, limit, amount, *reset = columns if len(columns) >= 4 else ['', *columns]
        if not re.fullmatch(r'(?:100|\d{1,2})(?:\.\d+)?%|\d[\d,]*(?:\s*/\s*\d[\d,]*)?', amount):
            continue
        if amount.endswith('%') and float(amount[:-1]) > 100:
            continue
        label = (' · '.join(x for x in [group, limit] if x))[:90]
        when = reset[0][:60] if reset and re.fullmatch(r'[\dA-Za-z:+. /—-]+', reset[0]) else None
        rows.append({'label': label, 'remaining': amount, 'resetText': when})
    return rows[:24]


def read_agy(exe):
    def run(args, seconds):
        env = dict(os.environ, NO_COLOR='1', TERM='dumb', LC_ALL='en_US.UTF-8')
        return subprocess.run([exe, *args], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, timeout=seconds, text=True, errors='replace',
                              cwd=Path.home(), env=env)
    try:
        version = run(['--version'], 15)
        match = re.search(r'\bv?(\d+)\.(\d+)\.(\d+)\b', version.stdout)
        if version.returncode or not match or tuple(map(int, match.groups())) < (1, 5, 22):
            return {'rows': [], 'status': '请更新 Antigravity CLI 至 1.5.22 或以上'}
        result = run(['usage'], 50)
    except subprocess.TimeoutExpired:
        return {'rows': [], 'status': '额度查询超时'}
    except OSError:
        return {'rows': [], 'status': '无法启动 Antigravity CLI'}
    if result.returncode:
        if re.search('authentication|log in|sign in', result.stderr, re.I):
            return status('已安装 · Google 授权未完成')
        return status('Google 额度暂不可用')
    rows = agy_rows(result.stdout)
    return {'rows': rows, 'capturedAt': time.time()} if rows else {'rows': [], 'status': '未返回可识别的模型额度'}


def status(message):
    return {'rows': [], 'status': message}


def configure_claude():
    import shlex
    root = Path(os.environ.get('CLAUDE_CONFIG_DIR') or Path.home() / '.claude')
    root.mkdir(mode=0o700, parents=True, exist_ok=True)
    path = root / 'settings.json'
    if path.is_symlink():
        return status('已保留链接配置，未写入')
    raw = path.read_bytes() if path.exists() else None
    settings = json.loads(raw) if raw is not None else {}
    if not isinstance(settings, dict):
        return status('配置格式异常，已保留')
    line = settings.get('statusLine', {'type': 'command'})
    if not isinstance(line, dict) or line.get('type') != 'command' or not isinstance(line.get('command', ''), str):
        return status('已保留不兼容的状态栏')
    old = line.get('command', '')
    cmd = shlex.join([sys.executable, '-I', str(Path(__file__).resolve()), 'capture-claude'])
    if old != cmd and not old.startswith(cmd + ' --chain '):
        if old and 'ai_quota.py' not in old:
            cmd += ' --chain ' + shlex.quote(old)
        settings['statusLine'] = dict(line, command=cmd)
        if raw is not None:
            backup = root / 'settings.axbro-original.json'
            if not backup.exists():
                with os.fdopen(os.open(backup, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), 'wb') as f:
                    f.write(raw)
        with tempfile.NamedTemporaryFile('w', dir=root, delete=False) as f:
            json.dump(settings, f, ensure_ascii=False, indent=2)
        if (path.read_bytes() if path.exists() else None) != raw or path.is_symlink():
            Path(f.name).unlink()
            return status('配置变动，稍后重试')
        os.replace(f.name, path)
    return status('已配置 · 等待 Claude Code 采样')


def google_signed(path):
    return subprocess.run(['/usr/bin/codesign', '--verify', '--strict', '-R',
                           '=anchor apple generic and certificate leaf[subject.OU] = "EQHXZ8M8AV"', str(path)],
                          stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=15).returncode == 0


def download(url, destination, timeout, resume=False):
    args = ['/usr/bin/curl', '-q', '-fsS', '--proto', '=https', '--connect-timeout', '12',
            '--max-time', str(timeout), '--output', str(destination)]
    if resume:
        args.extend(['--continue-at', '-'])
    subprocess.run(args + [url], check=True, timeout=timeout+5, stderr=subprocess.DEVNULL)


def file_sha512(path):
    import hashlib
    sha = hashlib.sha512()
    with path.open('rb') as source:
        for chunk in iter(lambda: source.read(1048576), b''):
            sha.update(chunk)
    return sha.hexdigest()


def ensure_agy():
    import platform
    import tarfile
    import shutil
    import fcntl
    root = Path.home() / 'Library/Application Support/axbro/bin'
    root.mkdir(parents=True, exist_ok=True, mode=0o700)
    target = root / 'agy'
    with (root / 'install.lock').open('a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        for path in [target, Path.home()/'.gemini/antigravity-cli/bin/agy', Path.home()/'.local/bin/agy',
                     Path('/opt/homebrew/bin/agy'), Path('/usr/local/bin/agy')]:
            if path.is_file() and os.access(path, os.X_OK) and google_signed(path):
                return path
        arch = {'arm64':'arm64', 'x86_64':'amd64'}[platform.machine()]
        with tempfile.TemporaryDirectory(dir=root) as temporary:
            manifest = Path(temporary) / 'manifest.json'
            download('https://antigravity-cli-auto-updater-974169037036.us-central1.run.app/manifests/darwin_'+arch+'.json', manifest, 20)
            info = json.loads(manifest.read_bytes())
            digest = info['sha512']
            if not re.fullmatch('[0-9a-f]{128}', digest) or not info['url'].startswith('https://storage.googleapis.com/antigravity-public/antigravity-cli/'):
                raise ValueError('manifest')
            archive = root / (digest + '.part')
            if archive.is_symlink():
                raise ValueError('unexpected link')
            if not archive.exists() or file_sha512(archive) != digest:
                try:
                    download(info['url'], archive, 300, True)
                except subprocess.CalledProcessError as error:
                    if error.returncode != 33:
                        raise
                    download(info['url'], archive, 300)
            if file_sha512(archive) != digest:
                archive.unlink()
                raise ValueError('digest')
            binary = Path(temporary) / 'agy'
            with tarfile.open(archive, 'r:gz') as tar:
                member = tar.getmember('antigravity')
                if not member.isfile() or member.size > 1024**3:
                    raise ValueError('archive')
                with binary.open('wb') as out:
                    shutil.copyfileobj(tar.extractfile(member), out)
            binary.chmod(0o700)
            if not google_signed(binary):
                raise ValueError('signature')
            os.replace(binary, target)
            archive.unlink()
            return target


def deepseek_balance():
    import http.client
    from decimal import Decimal
    key = os.environ.get('DEEPSEEK_API_KEY')
    if not key:
        return status('未检测到官方 API 授权')
    connection = http.client.HTTPSConnection('api.deepseek.com', timeout=12)
    try:
        connection.request('GET', '/user/balance', headers={'Authorization': 'Bearer '+key})
        response = connection.getresponse()
        if response.status != 200:
            return status('API 余额暂不可用')
        data = json.loads(response.read(65536))
    finally:
        connection.close()
    rows = []
    for item in data.get('balance_infos', []):
        amount = Decimal(str(item['total_balance']))
        if item['currency'] in ('CNY','USD') and amount.is_finite():
            rows.append({'label':'API '+item['currency'], 'remaining':str(amount)})
    return {'rows':rows,'capturedAt':time.time()} if rows else status('未返回 API 余额')


def auto(provider):
    try:
        if provider == 'claude':
            return configure_claude()
        if provider == 'agy':
            return read_agy(str(ensure_agy()))
        if provider == 'deepseek':
            return deepseek_balance()
    except Exception:
        return status('自动接入失败，稍后重试')
    return status('暂不支持')


if __name__ == '__main__':
    if sys.argv[1:] == ['capture-claude']:
        capture_claude()
    elif len(sys.argv) == 4 and sys.argv[1:3] == ['capture-claude','--chain']:
        import contextlib
        payload = sys.stdin.buffer.read()
        try:
            with contextlib.redirect_stdout(None):
                capture_claude(payload)
        finally:
            sys.exit(subprocess.run(['/bin/sh','-c',sys.argv[3]], input=payload).returncode)
    elif len(sys.argv) == 3 and sys.argv[1] == 'auto':
        print(json.dumps(auto(sys.argv[2]), ensure_ascii=False))
    elif len(sys.argv) == 3 and sys.argv[1] == 'agy' and Path(sys.argv[2]).is_absolute():
        print(json.dumps(read_agy(sys.argv[2]), ensure_ascii=False, allow_nan=False))
    else:
        sys.exit(2)
