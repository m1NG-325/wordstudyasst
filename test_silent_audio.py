import json
import os
from pathlib import Path
import tempfile
import time
import unittest
from unittest.mock import patch

import silent_audio
from inspect_question_storage import ORIGIN
from worker import Service,meaning_options


class LessonTests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.s=Service(tmp.name)
        self.addCleanup(self.s.db.close)
        for word,meaning in [('echo','noun 回声；回响'),('clip','noun 片段，剪辑')]:
            self.s.solve(dict(rows=[dict(text=t) for t in (word,'词义',meaning,'查看详细释义 >>','继续')]))
        self.options=['noun 回响；回声','noun 限制','noun 末端']

    def test_unique_only_after_confirmed_choice(self):
        self.assertIsNone(self.s.unique_lesson_word(self.options))
        self.s.record(dict(rows=[dict(text=t) for t in ['echo']+self.options],
                           plan=dict(kind='choice',ids=[1],text=''),outcome='correct'))
        self.assertEqual(self.s.unique_lesson_word(self.options),'echo')
        self.assertIsNone(self.s.unique_lesson_word(self.options+['noun 剪辑；片段']))
        self.assertIsNone(self.s.unique_lesson_word(self.options+['noun 回声；回响']))
        self.s.handle(dict(op='reset_lesson'))
        self.assertIsNone(self.s.unique_lesson_word(self.options))

    def test_extra_bracket_is_still_an_option(self):
        self.assertEqual(meaning_options([dict(text='adj ）独立的')]),[0])
        self.assertEqual(meaning_options([dict(text='verb ；传播；调动； 转移')]),[0])

    def test_multiple_pronunciations_keep_all_senses(self):
        self.s.add_lesson_card('transfer',['transfer','词义','verb ；传播；调动； 转移','美','[a]','英','[b]','播放按钮','词义','noun 转让','查看详细释义 >>'])
        self.assertEqual(len(self.s.lesson_cards['transfer']),2)


class SilentAudioTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.root=Path(self.temp.name)
        self.folder=self.root/'profile'/'Session Storage';self.folder.mkdir(parents=True)
        (self.folder/'000001.log').write_bytes(b'fixture')
        self.now=time.time();os.utime(self.folder/'000001.log',(self.now,self.now))
        self.options=['adj 凉爽的','adj 快速的','adj 错误的','adj 不同的']

    def tearDown(self):self.temp.cleanup()

    def records(self,word='brisk',mode=22,seq=10):
        question={'topic_mode':mode,'stem':{'content':word,'ph_us_url':'/Resource/brisk.mp3'},
                  'options':[{'content':t} for t in self.options],
                  'task_id':'private-task','topic_code':'private-code','UserToken':'private-token'}
        return [(b'namespace-tab-'+ORIGIN,b'1',1,1,'000001.log'),
                (b'map-1-TOPIC_DATA',json.dumps(question).encode('utf-16le'),seq,1,'000001.log')]

    def resolve(self,records,options=None,issues=None):
        with patch.object(silent_audio,'read_store',return_value=(records,issues or [])):
            return silent_audio.resolve_current_audio(options or self.options,self.root,self.now)

    def test_hidden_word_is_read_without_audio_or_private_fields(self):
        value=self.resolve(self.records())
        self.assertTrue(value['found']);self.assertEqual('brisk',value['word'])
        self.assertNotIn('private',json.dumps(value))
        self.assertEqual({'found','word','source','identity'},set(value))

    def test_full_option_order_must_match(self):
        self.assertFalse(self.resolve(self.records(),list(reversed(self.options)))['found'])

    def test_does_not_fall_back_to_old_listening_record(self):
        entries=self.records()+[self.records('credit',mode=31,seq=11)[1]]
        self.assertFalse(self.resolve(entries)['found'])

    def test_deletion_and_namespace_deletion_are_honored(self):
        entries=self.records()+[(b'map-1-TOPIC_DATA',b'',11,0,'000001.log')]
        self.assertFalse(self.resolve(entries)['found'])
        entries=self.records()+[(b'namespace-tab-'+ORIGIN,b'',11,0,'000001.log')]
        self.assertFalse(self.resolve(entries)['found'])

    def test_paused_current_question_is_not_expired_by_file_age(self):
        os.utime(self.folder/'000001.log',(self.now-181,self.now-181))
        self.assertTrue(self.resolve(self.records())['found'])

    def test_future_files_and_incomplete_reads_are_refused(self):
        os.utime(self.folder/'000001.log',(self.now+6,self.now+6))
        self.assertFalse(self.resolve(self.records())['found'])
        os.utime(self.folder/'000001.log',(self.now,self.now))
        self.assertFalse(self.resolve(self.records(),issues=[{'error':'partial'}])['found'])

    def test_ambiguous_profile_matches_are_refused(self):
        second=self.root/'other'/'Session Storage';second.mkdir(parents=True)
        (second/'000001.log').write_bytes(b'fixture');os.utime(second/'000001.log',(self.now,self.now))
        self.assertFalse(self.resolve(self.records())['found'])

    def test_encoded_phrase_is_decoded_for_lookup(self):
        self.assertEqual('be able to',self.resolve(self.records('be%20able%20to'))['word'])

    def test_pending_data_can_be_resolved_after_later_cache_write(self):
        pending=self.resolve(self.records(mode=31))
        self.assertFalse(pending['found'])
        self.assertEqual({'different_mode':1},pending['diagnostics'])
        self.assertEqual('brisk',self.resolve(self.records(seq=11))['word'])

    def test_failure_diagnostics_only_include_stage_counts(self):
        result=self.resolve(self.records(),list(reversed(self.options)))
        self.assertEqual({'different_options':1},result['diagnostics'])
        self.assertNotIn('private',json.dumps(result))

    def test_transient_store_read_error_is_retryable(self):
        with patch.object(silent_audio,'read_store',side_effect=PermissionError('fixture')):
            result=silent_audio.resolve_current_audio(self.options,self.root,self.now)
        self.assertFalse(result['found'])
        self.assertEqual({'store_unreadable':1},result['diagnostics'])
        self.assertTrue(self.resolve(self.records())['found'])


if __name__=='__main__':unittest.main()
