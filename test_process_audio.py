"""Regression checks for quiet listening. No test triggers playback."""
import unittest,sys,json,sqlite3
from unittest.mock import patch
import worker

class GrammarChecks(unittest.TestCase):
    def test_audio_requires_one_matching_sense_in_active_lesson(self):
        from unified_bank import meaning_key
        s=worker.Service.__new__(worker.Service)
        s.lesson_open=False
        s.lesson_cards={'myth':{meaning_key('noun 神话'),meaning_key('noun 谎言；错误的看法')}}
        options=['noun 校园','noun 机构','noun 错误的看法；谎言']
        self.assertTrue(s.audio_choice('myth',options))
        self.assertFalse(s.audio_choice('campus',options))
        self.assertFalse(s.audio_choice('myth',options+['noun 神话']))
        self.assertFalse(s.audio_choice('',options))

    def test_every_choice_required(self):
        s=worker.Service.__new__(worker.Service)
        s.db=sqlite3.connect(':memory:')
        self.addCleanup(s.db.close)
        s.qa=None
        s.db.execute('CREATE TABLE cards(word TEXT,payload TEXT)')
        options=['v. 调和；协调','v. 影响；支配','v. 保证，承诺','v. 脱掉（某人的）衣服']
        for w,m in zip(['coordinate','dominate','commit','strip'],options):
            self.assertEqual(s.process_candidates(options),[])
            s.db.execute('INSERT INTO cards VALUES (?,?)',(w,json.dumps({'meanings':[m]})))
        self.assertEqual(s.process_candidates(options),['commit','coordinate','dominate','strip'])

@unittest.skipUnless(sys.platform=='win32','Core Audio')
class RouteChecks(unittest.TestCase):
    def guard(self,muted,session,routes,virtual=()):
        import process_audio as audio
        with patch.object(audio,'muted',return_value=muted),patch.object(audio,'sessions',side_effect=lambda ep=None: virtual if ep else session),patch.object(audio,'preferred_outputs',return_value=routes),patch.object(audio,'virtual_outputs',return_value=['virtual']):
            audio.ensure_quiet(10)
    def test_app_mute_does_not_supply_audio(self):
        with self.assertRaises(RuntimeError):self.guard(False,[(10,1,0)],['',''])
    def test_active_output_rejected(self):
        with self.assertRaises(RuntimeError):self.guard(False,[(10,0,1)],['',''])
    def test_mixed_routes_rejected(self):
        with self.assertRaises(RuntimeError):self.guard(True,[(10,0,1)],['#virtual#',''],[(10,0,1)])
    def test_stale_virtual_session_rejected(self):
        with self.assertRaises(RuntimeError):self.guard(False,[],['',''],[(10,0,1)])
    def test_muted_endpoint(self):
        self.guard(True,[(10,0,1)],['',''])
    def test_virtual_endpoint(self):
        self.guard(False,[(10,1,0)],['#virtual#']*2,[(10,0,1)])
    def test_unknown_app_rejected(self):
        with self.assertRaises(RuntimeError):self.guard(True,[(11,0,1)],['',''])
