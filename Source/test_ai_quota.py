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


if __name__ == '__main__':
    unittest.main()
