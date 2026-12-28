"""Resolve listening word from current official local question data, without sound.

Read only app.vocabgo.com TOPIC_DATA, never credentials or API endpoints.
Deleted records, ambiguous profiles and mismatched options are refused.
"""
import hashlib
import html
import json
import os
from pathlib import Path
import re
import time
import unicodedata
from urllib.parse import unquote

from inspect_question_storage import read_store,ORIGIN


def option_key(text):
    text=html.unescape(unquote(text))
    return ''.join(unicodedata.normalize('NFKC',re.sub('<[^>]*>','',text)).casefold().split())


def latest_topic(records):
    latest={}
    for key,value,sequence,operation,file in records:
        if key not in latest or sequence>latest[key][1]:latest[key]=(value,sequence,operation,file)
    maps={value for key,(value,seq,op,file) in latest.items() if op==1 and key.startswith(b'namespace-')
          and key.rstrip(b'/').endswith(ORIGIN) and value.isdigit()}
    topics=[entry for key,entry in latest.items() if any(key==b'map-'+m+b'-TOPIC_DATA' for m in maps)]
    if not topics:return None
    value,sequence,operation,file=max(topics,key=lambda item:item[1])
    if operation!=1:return None
    try:question=json.loads(value.decode('utf-16le'))
    except (ValueError,UnicodeError):return None
    return (question,sequence,file) if isinstance(question,dict) else None


def resolve_current_audio(options,profiles=None,now=None):
    if not 3<=len(options)<=12:return dict(found=False,reason='听力选项数量无法确认')
    expected=[option_key(value) for value in options]
    if len(set(expected))!=len(expected):return dict(found=False,reason='听力选项存在重复文字')
    profiles=Path(profiles) if profiles else Path(os.environ.get('APPDATA',str(Path.home()/'AppData/Roaming')))/'Tencent/xwechat/radium/web/profiles'
    now=time.time() if now is None else now
    matches=[];diagnostics={}
    def missed(stage):diagnostics[stage]=diagnostics.get(stage,0)+1
    if profiles.is_dir():
        for profile in profiles.iterdir():
            folder=profile/'Session Storage'
            if not folder.is_dir():continue
            try:records,issues=read_store(folder)
            except OSError:missed('store_unreadable');continue
            if issues:missed('store_incomplete');continue
            candidate=latest_topic(records)
            if candidate is None:missed('no_live_topic');continue
            question,sequence,file=candidate
            if question.get('topic_mode') not in (21,22) or question.get('enable_i_o')==1:missed('different_mode');continue
            try:
                age=now-(folder/file).stat().st_mtime
                # A paused current question can remain unchanged for minutes.
                # File age is not question identity: use the latest live map,
                # exact visible option order and the caller's second UI check.
                if age < -5:missed('future_timestamp');continue
            except OSError:missed('store_changed');continue
            raw_options=question.get('options')
            if not isinstance(raw_options,list) or any(not isinstance(o,dict) or not isinstance(o.get('content'),str) for o in raw_options):missed('invalid_options');continue
            if [option_key(o['content']) for o in raw_options]!=expected:missed('different_options');continue
            stem=question.get('stem')
            if not isinstance(stem,dict) or not isinstance(stem.get('content'),str):missed('invalid_stem');continue
            word=unquote(stem['content']).strip()
            if not re.fullmatch(r"[A-Za-z][A-Za-z' -]{0,79}",word):missed('unsupported_word');continue
            # Only a digest of local correlation data leaves this function.
            # No topic_code, task_id, session keys or resource credentials escape.
            identity=json.dumps([profile.name,sequence,word,expected],ensure_ascii=True)
            matches.append(dict(found=True,word=word.casefold(),source='wechat-current-topic',
                                identity=hashlib.sha256(identity.encode()).hexdigest()))
    if len(matches)==1:return matches[0]
    if len(matches)>1:missed('ambiguous_profiles')
    if not profiles.is_dir():missed('profiles_missing')
    return dict(found=False,reason='当前听力缓存尚未唯一匹配；未播放音频',diagnostics=diagnostics)
