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


def capture_claude():
    directory = Path.home() / 'Library/Application Support/axbro'
    directory.mkdir(mode=0o700, parents=True, exist_ok=True)
    try:
        rows = claude_windows(json.loads(sys.stdin.buffer.read(1048577)))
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
        version = run(['--version'], 4)
        match = re.search(r'\bv?(\d+)\.(\d+)\.(\d+)\b', version.stdout)
        if version.returncode or not match or tuple(map(int, match.groups())) < (1, 5, 22):
            return {'rows': [], 'status': '请更新 Antigravity CLI 至 1.5.22 或以上'}
        result = run(['usage'], 12)
    except subprocess.TimeoutExpired:
        return {'rows': [], 'status': '额度查询超时'}
    except OSError:
        return {'rows': [], 'status': '无法启动 Antigravity CLI'}
    if result.returncode:
        return {'rows': [], 'status': '查询失败；请确认 agy 已用 Google 账号登录'}
    rows = agy_rows(result.stdout)
    return {'rows': rows, 'capturedAt': time.time()} if rows else {'rows': [], 'status': 'CLI 未返回可识别额度；请直接运行 agy usage'}


if __name__ == '__main__':
    if sys.argv[1:] == ['capture-claude']:
        capture_claude()
    elif len(sys.argv) == 3 and sys.argv[1] == 'agy' and Path(sys.argv[2]).is_absolute():
        print(json.dumps(read_agy(sys.argv[2]), ensure_ascii=False, allow_nan=False))
    else:
        sys.exit(2)
