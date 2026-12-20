import importlib.util
import json
import tempfile
import unittest
import threading
from unittest.mock import patch
from pathlib import Path
spec = importlib.util.spec_from_file_location('monitor', str(Path(__file__).with_name('monitor.py')))
m = importlib.util.module_from_spec(spec)
spec.loader.exec_module(m)

def event(kind, time='2026-10-13T10:00:00Z'):
    return (json.dumps({'type':'event_msg','timestamp':time,'payload':{'type':kind}})+'\n').encode()

class LifecycleTests(unittest.TestCase):
    def test_active_then_completed(self):
        lifecycle=m.Lifecycle()
        lifecycle.feed(event('task_started'))
        self.assertTrue(lifecycle.active_since(m.timestamp('2026-10-13T09:59:00Z')))
        lifecycle.feed(event('task_complete'))
        self.assertFalse(lifecycle.active_since(0))
    def test_aborted_and_restart(self):
        lifecycle=m.Lifecycle()
        lifecycle.feed(event('task_started')+event('turn_aborted'))
        self.assertFalse(lifecycle.active_since(0))
        lifecycle.feed(event('task_started'))
        self.assertFalse(lifecycle.active_since(m.timestamp('2026-10-13T11:00:00Z')))
    def test_partial_line_and_message_mentions(self):
        lifecycle=m.Lifecycle()
        line=event('task_started')
        lifecycle.feed(line[:17]);self.assertIsNone(lifecycle.event)
        lifecycle.feed(line[17:]);self.assertEqual(lifecycle.event,'task_started')
        lifecycle.feed(b'{"type":"response_item","payload":{"type":"task_complete"}}\n')
        self.assertEqual(lifecycle.event,'task_started')
    def test_file_truncation(self):
        with tempfile.TemporaryDirectory() as d:
            path=Path(d)/'log.jsonl';path.write_bytes(event('task_started'))
            lifecycle=m.Lifecycle();lifecycle.read(path)
            path.write_bytes(event('task_complete'))
            lifecycle.read(path);self.assertFalse(lifecycle.active_since(0))
    def test_elapsed(self):
        self.assertEqual(m.elapsed_seconds('2-01:02:03'),176523)
        self.assertEqual(m.elapsed_seconds('03:02'),182)

class UsageTests(unittest.TestCase):
    def monitor(self):
        monitor=m.Monitor();monitor.emit=lambda:None
        self.addCleanup(monitor.selector.close)
        return monitor
    def test_bucket_and_authoritative_reset_count(self):
        monitor=self.monitor()
        monitor.apply_usage({'rateLimits':{'primary':{'usedPercent':99}},'rateLimitsByLimitId':{'codex':{'primary':{'usedPercent':29}}},'rateLimitResetCredits':{'availableCount':2,'credits':[]}})
        self.assertEqual(monitor.snapshot['usage']['primary']['usedPercent'],29)
        self.assertEqual(monitor.snapshot['usage']['resetCount'],2)
    def test_missing_is_unknown_and_error_is_stale(self):
        monitor=self.monitor();monitor.apply_usage({'rateLimits':{'primary':{'usedPercent':45}}})
        self.assertIsNone(monitor.snapshot['usage']['resetCount'])
        monitor.unavailable('offline')
        self.assertEqual(monitor.snapshot['usageState'],'stale')
        self.assertIsNotNone(monitor.snapshot['usage'])
    def test_task_failure_keeps_quota(self):
        monitor=self.monitor()
        monitor.apply_usage({'rateLimits':{'primary':{'usedPercent':79,'windowDurationMins':10080},'planType':'prolite'}})
        with patch.object(monitor.tasks,'scan',side_effect=RuntimeError('unreadable')):
            monitor.collect_tasks(-1)
        self.assertEqual(monitor.task_results.get_nowait()['state'],'unknown')
        self.assertEqual(monitor.snapshot['usageState'],'live')
    def test_slow_tasks_do_not_delay_quota(self):
        monitor=self.monitor();ready=threading.Event();release=threading.Event()
        def slow(_):
            ready.set();release.wait(2)
            return {'count':0,'state':'idle','detail':''}
        with patch.object(monitor.tasks,'scan',side_effect=slow):
            worker=threading.Thread(target=monitor.collect_tasks,args=(-1,),daemon=True);worker.start()
            try:
                self.assertTrue(ready.wait(1))
                monitor.apply_usage({'rateLimits':{'primary':{'usedPercent':79},'planType':'prolite'}})
                self.assertEqual(monitor.snapshot['usageState'],'live')
                self.assertTrue(worker.is_alive())
            finally:release.set();worker.join(1)
    def test_never_use_another_model_bucket(self):
        monitor=self.monitor();monitor.apply_usage({'rateLimits':{'primary':{'usedPercent':0}},'rateLimitsByLimitId':{'other':{'primary':{'usedPercent':4}}}})
        self.assertEqual(monitor.snapshot['usageState'],'unavailable')
        self.assertIsNone(monitor.snapshot['usage'])

    def test_empty_windows_do_not_discard_last_sample(self):
        m1=self.monitor()
        m1.apply_usage({'rateLimits':{'primary':None}})
        self.assertIsNone(m1.snapshot['usage'])
        m1.apply_usage({'rateLimits':{'primary':{'usedPercent':24}}})
        m1.apply_usage({'rateLimits':{'primary':None}})
        self.assertEqual(m1.snapshot['usage']['primary']['usedPercent'],24)
        self.assertEqual(m1.snapshot['usageState'],'stale')

    def test_recent_session_and_signout(self):
        import time
        q=self.monitor()
        q.auth=1
        with patch.object(m,'auth_stamp',return_value=1), patch.object(m,'session_usage',return_value=(time.time(),{'primary':{'usedPercent':20}})):
            q.local_refresh()
            self.assertEqual(q.snapshot['usageMessage'],'本机记录')
            q.pending[1]=('account/rateLimits/read',0)
            q.receive({'id':1,'error':{'message':'401 unauthorized'}})
            q.local_refresh()
            self.assertIsNone(q.snapshot['usage'])

    def test_session_filter(self):
        import sqlite3,time,datetime
        with tempfile.TemporaryDirectory() as tmp,patch.object(m,'HOME',Path(tmp)):
            logs=m.HOME/'sessions';logs.mkdir()
            path=logs/'active.jsonl'
            db=sqlite3.connect(m.HOME/'state_5.sqlite')
            db.execute('create table threads(rollout_path text, archived int,updated_at int)')
            db.execute('insert into threads values (?,0,1)',(str(path),))
            db.commit(); db.close()
            now=time.time()
            def record(age,id='codex',reset=200):
                return json.dumps(dict(timestamp=datetime.datetime.fromtimestamp(now-age,datetime.timezone.utc).isoformat(),type='event_msg',payload=dict(type='token_count',rate_limits=dict(limit_id=id,primary=dict(used_percent=95,window_minutes=10080,resets_at=now+reset),plan_type='prolite'))))
            path.write_text('\n'.join([record(50),record(3,'other'),record(1,reset=-10)]))
            self.assertEqual(m.session_usage(now-100,now)[1]['primary']['usedPercent'],95)
            self.assertIsNone(m.session_usage(now-30,now))
            self.assertIsNone(m.session_usage(None,now))
    def test_auth_change(self):
        q=self.monitor()
        q.auth=1
        q.apply_usage({'rateLimits':{'primary':{'usedPercent':44}}})
        with patch.object(m,'auth_stamp',return_value=2):
            q.local_refresh()
        self.assertIsNone(q.snapshot['usage'])
        self.assertIsNone(q.snapshot['usageUpdatedAt'])

unittest.main()
