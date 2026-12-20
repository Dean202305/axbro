import contextlib
import io
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import ai_quota as quota


class ClaudeTests(unittest.TestCase):
    def test_agy_tsv_without_heading(self):
        rows = quota.agy_rows("Gemini Models\tWeekly Limit Remaining\t0%\t2026-12-21T02:16:55Z")
        self.assertEqual([r['remaining'] for r in rows], ['0%'])
        self.assertEqual(quota.agy_rows("Group\tWeekly Limit Remaining\t101%\t2026-12-21T02:16:55Z"), [])

    def test_capture_keeps_only_official_quota_summary(self):
        data = {'transcript_path': '/not-for-export', 'rate_limits': {
            'five_hour': {'used_percentage': 25, 'resets_at': 1890000000, 'unrelated': 'discard'},
            'seven_day': {'used_percentage': 100},
            'spend_limit': {'used_percentage': 45, 'used_usd': 99}}}
        with tempfile.TemporaryDirectory() as directory, patch.object(Path, 'home', return_value=Path(directory)):
            with patch.object(quota.sys, 'stdin', io.TextIOWrapper(io.BytesIO(json.dumps(data).encode()))), contextlib.redirect_stdout(io.StringIO()):
                quota.capture_claude()
            file = Path(directory) / 'Library/Application Support/axbro/claude-quota.json'
            saved = json.loads(file.read_text())
            self.assertEqual(set(saved), {'rows', 'capturedAt'})
            self.assertEqual([row['remaining'] for row in saved['rows']], ['75%', '0%', '55%'])
            self.assertEqual(saved['rows'][0]['resetEpoch'], 1890000000)
            self.assertNotIn('transcript', file.read_text())
            self.assertNotIn('discard', file.read_text())
            self.assertEqual(file.stat().st_mode & 0o777, 0o600)

    def test_invalid_or_absent_values_are_not_a_fake_zero(self):
        for invalid in (None, False, '0', -1, 101, float('nan')):
            with self.subTest(invalid=invalid):
                self.assertEqual(quota.claude_windows({'rate_limits': {'five_hour': {'used_percentage': invalid}}}), [])


class AntigravityTests(unittest.TestCase):
    table = ('Model Group  Limit                   Remaining  Reset\n'
             'Gemini       Five-hour limit         75%        2026-12-18T02:00:00Z\n'
             'Gemini       Weekly limit            3 / 100    —\n'
             'Other        Weekly limit            110%       —\n')

    def test_query_is_version_gated_and_uses_no_prompt_mode(self):
        with patch.object(subprocess, 'run', side_effect=[
            subprocess.CompletedProcess([], 0, stdout='agy v1.5.22', stderr=''),
            subprocess.CompletedProcess([], 0, stdout=self.table, stderr='')]) as run:
            result = quota.read_agy('/installed/agy')
        self.assertEqual([call.args[0] for call in run.call_args_list], [['/installed/agy', '--version'], ['/installed/agy', 'usage']])
        self.assertEqual([row['remaining'] for row in result['rows']], ['75%', '3 / 100'])
        self.assertEqual(result['rows'][0]['resetText'], '2026-12-18T02:00:00Z')

    def test_old_version_never_runs_usage(self):
        with patch.object(subprocess, 'run', return_value=subprocess.CompletedProcess([], 0, stdout='agy v1.5.21', stderr='')) as run:
            self.assertEqual(quota.read_agy('/installed/agy')['rows'], [])
        run.assert_called_once()

    def test_timeout_and_unknown_table_do_not_invent_quota(self):
        with patch.object(subprocess, 'run', side_effect=subprocess.TimeoutExpired('agy', 1)):
            self.assertEqual(quota.read_agy('/installed/agy')['rows'], [])
        self.assertEqual(quota.agy_rows('Your plan was advertised at 100%'), [])


class AutoTests(unittest.TestCase):
    def test_preserves_existing_status_and_only_saves_quota(self):
        import os
        with tempfile.TemporaryDirectory() as tmp, patch.dict(os.environ, HOME=tmp, CLAUDE_CONFIG_DIR=tmp):
            path = Path(tmp)/'settings.json'
            original = {'other':1, 'statusLine':{'type':'command','command':"printf 'original'; cat",'padding':2}}
            path.write_text(json.dumps(original))
            quota.configure_claude()
            data = json.loads(path.read_text())
            self.assertEqual(data['other'],1)
            self.assertEqual(data['statusLine']['padding'],2)
            self.assertEqual(json.loads((Path(tmp)/'settings.axbro-original.json').read_text()),original)
            quota.configure_claude()
            self.assertEqual(json.loads(path.read_text()),data)
            payload = b'{"rate_limits":{"five_hour":{"used_percentage":7}}}'
            self.assertEqual(subprocess.check_output(['/bin/sh','-c',data['statusLine']['command']],input=payload), b'original'+payload)
            saved = Path(tmp)/'Library/Application Support/axbro/claude-quota.json'
            self.assertEqual(json.loads(saved.read_text())['rows'][0]['remaining'],'93%')

    def test_invalid_settings_untouched(self):
        import os
        with tempfile.TemporaryDirectory() as tmp, patch.dict(os.environ,CLAUDE_CONFIG_DIR=tmp):
            path = Path(tmp)/'settings.json'
            path.write_text('{')
            self.assertEqual(quota.auto('claude')['rows'],[])
            self.assertEqual(path.read_text(),'{')

    def test_deepseek_missing_key(self):
        with patch.dict(quota.os.environ,{},clear=True):
            self.assertEqual(quota.auto('deepseek')['rows'],[])

    def test_deepseek_balance(self):
        with patch.dict(quota.os.environ,DEEPSEEK_API_KEY='test'), patch('http.client.HTTPSConnection') as client:
            res = client.return_value.getresponse.return_value
            res.status = 200
            res.read.return_value = b'{"balance_infos":[{"currency":"CNY","total_balance":"12.50"}]}'
            self.assertEqual(quota.auto('deepseek')['rows'],[{'label':'API CNY','remaining':'12.50'}])
            client.assert_called_once_with('api.deepseek.com',timeout=12)


if __name__ == '__main__':
    unittest.main()
