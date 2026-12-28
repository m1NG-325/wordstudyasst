"""Persistent local OCR/answer service. stdout is JSONL; no credentials in logs."""
from __future__ import annotations
import hashlib, json, os, re, sqlite3, sys, time, uuid, urllib.request, urllib.parse, urllib.error
from collections import OrderedDict
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
# The bundled Python ._pth isolates sys.path and omits the script directory.
# Load our adjacent runtime adapter explicitly, including in the shipped EXE.
if str(HERE) not in sys.path:sys.path.insert(0,str(HERE))
from unified_bank import POS_PREFIX,POS_NAMES,collocation_contains
class ModelUnavailableError(RuntimeError):pass
for p in (HERE / 'runtime', ROOT / '.venv/Lib/site-packages'):
    if p.exists(): sys.path.append(str(p))

def norm(text):
    return ''.join(c for c in str(text).casefold() if c.isalnum())

def key(rows):
    # Preserve order and all visible text: a partial/context-free match is unsafe.
    return hashlib.sha256('\n'.join(norm(r['text']) for r in rows).encode()).hexdigest()

def meaning_options(rows):
    result=[]
    for i,r in enumerate(rows):
        text=r['text'].strip();match=POS_PREFIX.match(text)
        if match and re.match(r'[）)；;，,、：:\s]*[\u4e00-\u9fff（(]',text[match.end():]):result.append(i)
    return result

def question_key(rows,heard=''):
    base=key(rows)
    return hashlib.sha256((base+'|heard:'+norm(heard)).encode()).hexdigest() if heard else base

def choice_identity(rows,heard=''):
    options=meaning_options(rows)
    if len(options)<3:return ''
    context=[norm(r['text']) for r in rows[:min(options)] if re.search('[a-zA-Z]',r['text'])]
    target=[norm(r['text']) for r in rows[:min(options)] if r.get('marked')]
    return hashlib.sha256(json.dumps([context,target,sorted(norm(rows[i]['text']) for i in options),norm(heard)],ensure_ascii=True).encode()).hexdigest()

def audio_question(rows):
    options=meaning_options(rows)
    if len(options)<3 or not any(r['text'].strip() in ('播放','播放按钮') for r in rows):return False
    return not any(re.fullmatch("[A-Za-z][A-Za-z '-]+",r['text'].strip()) for r in rows[:min(options)])

def speech_vocabulary(words, model):
    # Vosk drops unknown grammar tokens; do not repeatedly send unsupported words.
    return sorted({word for word in words if re.fullmatch("[a-z][a-z '-]{1,40}",word)
                   and all(model.vosk_model_find_word(token)>=0 for token in word.split())})

def meaning_tokens(text):
    text=POS_PREFIX.sub('',text.strip())
    text=re.sub(r'（[^）]*）|\([^)]*\)','',text)
    return frozenset(norm(v) for v in re.split('[;；,，、/]',text) if norm(v))

def same_meaning(a,b):
    def pos(text):
        m=POS_PREFIX.match(text.strip())
        return POS_NAMES.get(m[1].lower(),m[1].lower()) if m else ''
    pa,pb=pos(a),pos(b)
    return not (pa and pb and pa!=pb) and meaning_tokens(a)==meaning_tokens(b)

def word_grid_heading(text):
    text=text.strip().lower()
    if (re.fullmatch(r'synonyms?|近义词|同义词',text)
            or re.search(r'^(?:choose|select|pick|find|which)\b.*\b(?:synonyms?|similar meanings?|similar in meaning|closest in meaning|nearest in meaning)\b',text)
            or re.search(r'^(?:请)?(?:选|找|从|下列).*?(?:近义词|同义词|意思相近|含义相近|意义相近)',text)):
        return 'synonym'
    return 'collocation' if 'commonly used' in text else None


def collocation_page(rows):
    headings=[(i,relation) for i,r in enumerate(rows) if (relation:=word_grid_heading(r['text']))]
    if len(headings)!=1:return None
    heading,relation=headings[0]
    words=[i for i in range(heading+1,len(rows)) if re.fullmatch("[A-Za-z][A-Za-z'-]*",rows[i]['text'].strip())]
    if len(words)<3:return None
    text=''.join(r['text'] for r in rows)
    remaining=re.search(r'剩余机会\s*[:：]?\s*(\d+)',text);needed=re.search(r'还需选中\s*[:：]?\s*(\d+)',text)
    def counter(label,match):
        labels=[r for r in rows if r['text'].strip().rstrip(':：')==label]
        if len(labels)==1:
            r=labels[0]
            numbers=[v for v in rows if re.fullmatch(r'\d+',v['text'].strip()) and v['x']>=r['x']+r['w']-5 and abs(v['y']-r['y'])<12]
            if numbers:return int(min(numbers,key=lambda v:v['x'])['text'].strip())
        return int(match[1]) if match else None
    attempts=counter('剩余机会',remaining);count=counter('还需选中',needed)
    if attempts is None or count is None:return None
    if relation=='synonym':
        if not all(all(field in row for field in ('x','y','w')) for row in rows):return None
        counters=[r['y'] for r in rows if any(label in r['text'] for label in ('剩余机会','还需选中'))]
        if not counters:return None
        boundary=min(counters)
        target=[i for i in words if rows[heading]['y']<=rows[i]['y']<boundary]
        if len(target)!=1:return None
        words=target+[i for i in words if rows[i]['y']>boundary]
    # Read the complete chip grid, whose row count changes with the target word.
    # Example phrases below the grid have adjacent spans, rather than chip gaps.
    options=words[1:7]
    if options and all(all(field in row for field in ('x','y','w')) for row in rows):
        groups=[]
        for i in words[1:]:
            if not groups or abs(rows[i]['y']-rows[groups[-1][0]]['y'])>12:groups.append([])
            groups[-1].append(i)
        options=[];previous_y=None;columns=[]
        for group in groups:
            group.sort(key=lambda i:rows[i]['x'])
            separated=len(group)>=2 and all(rows[b]['x']-(rows[a]['x']+rows[a]['w'])>=16 for a,b in zip(group,group[1:]))
            # A final grid row may contain one chip (live bid/lose page).
            # Keep it only when aligned with an established grid column;
            # isolated target spans in prose below the grid remain excluded.
            if len(group)==1 and columns:
                separated=any(abs(rows[group[0]]['x']-x)<=12 for x in columns)
            if not separated or (previous_y is not None and rows[group[0]]['y']-previous_y>120):break
            options.extend(group);previous_y=rows[group[0]]['y'];columns.extend(rows[i]['x'] for i in group)
        # OCR rows also have coordinates. Use the whole separated chip grid,
        # rather than truncating it to six chips. Keep the legacy linear-row
        # fallback for synthetic server queries without a two-column layout.
        if not options:
            if relation=='synonym' or all(r.get('control') for r in rows):return None
            options=words[1:7]
    if relation=='synonym' and (len(options)<2 or count>len(options)):return None
    return dict(word=rows[words[0]]['text'].strip().lower(),options=options,remaining=attempts,needed=count,relation=relation)


def word_grid_memory_key(page):
    return ('synonym:' if page.get('relation')=='synonym' else '')+page['word']

def required_pos(context,marked):
    word=re.escape(marked.strip().lower())
    if not word:return ''
    lower=context.lower()
    # Infinitives after explicit verb constructions; do not generalize every 'to' (e.g. look forward to).
    if re.search(r'\b(?:decid(?:e|es|ed)|want(?:s|ed)?|plan(?:s|ned)?|hope(?:s|d)?|need(?:s|ed)?|pay|pays|paid|try|tries|tried|able)\s+to\s+'+word+r'\b',lower):return 'verb'
    if re.search(r'\b(?:a|an)\s+'+word+r'\b',lower):return 'noun'
    if re.search(r'\bthe\s+'+word+r'\s+(?:went|goes|was|is|were|are|has|had|will|would|can|could)\b',lower):return 'noun'
    if re.search(r'\b(?:i|you|we|they|he|she|it)\s+'+word+r'\s+(?:me|you|us|them|him|her)\b',lower):return 'verb'
    if re.search(r'\b(?:i|you|we|they|he|she|it|can|could|will|would|must|should|may|might)\s+'+word+r'\b',lower):return 'verb'
    return ''

def sentence_chip_grid(rows,target,options):
    """Recognize the two-column chip grid when blank slots were not detected."""
    if not 4<=len(options)<=12:return False
    if any(r['text'].strip() not in ('返回','...','…','……') for r in rows[:target]):return False
    if options!=list(range(target+1,len(rows))):return False
    if not all(type(rows[i].get(f)) is int for i in [target]+options for f in ('x','y')):return False
    first,second=(rows[i] for i in options[:2]);span=second['x']-first['x']
    if span<65 or abs(second['y']-first['y'])>span*.08:return False
    if not span*.35<=first['y']-rows[target]['y']<=span*1.55:return False
    previous=first['y'];gaps=[]
    for j in range(2,len(options),2):
        left=rows[options[j]];gap=left['y']-previous
        if not span*.18<=gap<=span*.72 or abs(left['x']-first['x'])>span*.24:return False
        if j+1<len(options):
            right=rows[options[j+1]]
            if abs(right['x']-second['x'])>span*.24 or abs(right['y']-left['y'])>span*.08:return False
        gaps.append(gap);previous=left['y']
    return max(gaps)<=min(gaps)*1.35


def sentence_page(rows):
    if any(r.get('editable') or r.get('inputHint') for r in rows) or meaning_options(rows) or collocation_page(rows):return None
    labels=[r['text'].strip() for r in rows]
    explicit_slots=rows[0].get('slotCount',0) if rows else 0
    if type(explicit_slots) is not int or not 0<=explicit_slots<=20:return None
    if any(v in labels for v in ('提交','继续','下一题','播放','播放按钮','再试一次','回答正确','回答错误')):return None
    chinese=[i for i,r in enumerate(rows) if re.search('[\u4e00-\u9fff]',r['text']) and r['text'].strip() not in ('返回','跳过','继续','提交')]
    if len(chinese)!=1:return None
    target=chinese[0]
    options=[i for i,r in enumerate(rows) if i>target and re.fullmatch("[A-Za-z][A-Za-z' -]*",r['text'].strip())]
    if not 2<=len(options)<=20:return None
    if not explicit_slots and '跳过' not in labels:
        return dict(translation=rows[target]['text'],options=options,slots=None) if sentence_chip_grid(rows,target,options) else None
    slots=explicit_slots or len(options)
    if not 1<=slots<=len(options):return None
    return dict(translation=rows[target]['text'],options=options,slots=slots)

def phrase_order(phrase,rows,options):
    tokens=re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",phrase.lower());ordered=[]
    while tokens:
        matches=[(i,re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",rows[i]['text'].lower())) for i in options if i not in ordered]
        matches=[(i,chunk) for i,chunk in matches if chunk and tokens[:len(chunk)]==chunk]
        if len(matches)!=1:return None
        i,chunk=matches[0];ordered.append(i);tokens=tokens[len(chunk):]
    return ordered

def notice_context(rows):
    labels={r['text'].strip() for r in rows}
    if '今日打卡成功' in labels:return 'check-in'
    if '题型说明' in labels:return 'tutorial'
    return ''


def tutorial_confirmation(rows):
    """Dismiss a recognized practice notice, never a generic confirmation."""
    if any(any(marker in r['text'] for marker in ('安全验证','安全检测','验证码')) for r in rows):return None
    context=notice_context(rows)
    if not context:return None
    allowed=('我知道了','确定','确认') if context=='check-in' else ('确定','确认')
    buttons=[i for i,r in enumerate(rows) if r['text'].strip() in allowed]
    if len(buttons)!=1:return None
    reason='关闭打卡奖励提示，继续答题' if context=='check-in' else '关闭题型说明，继续答题'
    return validate(dict(kind='continue',ids=buttons,reason=reason),rows)


def validate(plan, rows):
    kind = plan.get('kind')
    if kind not in ('choice', 'collocation', 'sentence', 'fill', 'continue', 'done', 'unknown','wait'):
        raise ValueError('未知操作类型')
    ids = plan.get('ids', [])
    if not isinstance(ids, list) or any(type(i) is not int or not 0 <= i < len(rows) for i in ids):
        raise ValueError('选项坐标索引无效')
    if kind in ('choice', 'collocation', 'continue') and len(ids) != 1:
        raise ValueError('单次操作只能选择一个目标')
    if kind=='choice':
        options=meaning_options(rows)
        if options and ids[0] not in options:
            raise ValueError('单选目标不是释义选项，已阻止点击题干')
    if kind == 'sentence' and (not ids or len(ids) != len(set(ids)) or len(ids) > 20):
        raise ValueError('组句词块无效或重复')
    if kind == 'fill' and (len(ids) != 1 or not re.fullmatch(r"[A-Za-z][A-Za-z'-]{0,39}", plan.get('text', ''))):
        raise ValueError('填词输出无效')
    if any(rows[i].get('score', 1) < .85 for i in ids):
        raise ValueError('目标文字识别置信度不足')
    for i in ids:
        if rows[i]['text'].strip() in ('返回','跳过','退出','设置','开始选词','开始练习','继续任务','激活课程','切换课程'):
            raise ValueError('目标属于导航或任务管理，已阻止答题操作')
    if kind=='continue' and any(rows[i]['text'].strip() not in ('继续','下一题','继续学习','确认','确定','我知道了','再试一次') for i in ids):
        raise ValueError('继续操作的目标不在允许列表中')
    if kind=='continue' and any(rows[i]['text'].strip() in ('确定','我知道了') for i in ids) and not notice_context(rows):
        raise ValueError('未识别为可自动关闭的练习提示，已暂停')
    if kind=='continue' and any(rows[i]['text'].strip()=='我知道了' for i in ids) and notice_context(rows)!='check-in':
        raise ValueError('未识别为打卡奖励提示，已暂停')
    return dict(kind=kind, ids=ids, text=plan.get('text', ''), reason=plan.get('reason', ''))

class Service:
    def __init__(self, data, session=None):
        self.data = Path(data); self.data.mkdir(parents=True, exist_ok=True)
        self.db = sqlite3.connect(self.data / 'answers.sqlite3')
        self.db.execute('CREATE TABLE IF NOT EXISTS answers (key TEXT PRIMARY KEY, payload TEXT NOT NULL, source TEXT NOT NULL)')
        self.db.execute('CREATE TABLE IF NOT EXISTS evidence (id INTEGER PRIMARY KEY, key TEXT, payload TEXT, outcome TEXT, created REAL)')
        self.db.execute('CREATE TABLE IF NOT EXISTS cards (word TEXT PRIMARY KEY, payload TEXT NOT NULL)')
        self.db.execute('CREATE TABLE IF NOT EXISTS collocations (word TEXT, option TEXT, outcome TEXT, PRIMARY KEY(word,option))')
        self.db.execute('CREATE TABLE IF NOT EXISTS rejected_choices (question TEXT, option TEXT, PRIMARY KEY(question,option))')
        # Earlier hosts could label a correct chip wrong while the two counters
        # animated independently. Retire only those old rejection hints, keeping
        # their evidence and all user records for diagnosis. New rejections stay.
        self.db.execute('CREATE TABLE IF NOT EXISTS desktop_migrations (name TEXT PRIMARY KEY)')
        if not self.db.execute('SELECT 1 FROM desktop_migrations WHERE name=?',('settled-collocation-feedback-v1',)).fetchone():
            with self.db:
                self.db.execute('CREATE TABLE IF NOT EXISTS legacy_collocation_rejections (word TEXT, option TEXT, outcome TEXT)')
                self.db.execute("INSERT INTO legacy_collocation_rejections SELECT word,option,outcome FROM collocations WHERE outcome='wrong'")
                self.db.execute("DELETE FROM collocations WHERE outcome='wrong'")
                self.db.execute('INSERT INTO desktop_migrations VALUES(?)',('settled-collocation-feedback-v1',))
        self.ocr = None
        rules=HERE/'meaning-rules.json'
        self.meaning_rules=json.loads(rules.read_text(encoding='utf-8')) if rules.exists() else []
        self.qa=None;self.qa_error=''
        # Only an explicit per-profile opt-in may load a private database.
        # Never discover sibling files or revive legacy import settings.
        config=self.data/'local-reference.json'
        if config.is_file():
            try:
                from unified_bank import UnifiedBank
                path=Path(json.loads(config.read_text(encoding='utf-8-sig'))['path'])
                if not path.is_absolute() or path.suffix.lower()!='.sqlite3' or str(path).startswith('\\\\'):
                    raise ValueError('Expected a local SQLite file')
                self.qa=UnifiedBank(path)
            except (OSError,ValueError,KeyError,TypeError,sqlite3.Error):
                self.qa_error='本机参考文件不可用，继续使用词卡和模型'
        self.remote_feedback=OrderedDict()
        self.remote_collocations=OrderedDict()
        self.collocation_round=None
        self.reset_lesson()

    def reset_lesson(self):
        self.lesson_cards={}
        self.lesson_confirmed=set()
        self.lesson_open=True

    def restore_lesson(self,started):
        from datetime import datetime
        from unified_bank import meaning_key
        if not isinstance(started,int) or started<=0:return
        try:
            with (self.data/'session.jsonl').open('rb') as stream:
                offset=max(0,stream.seek(0,2)-4_000_000)
                stream.seek(offset)
                if offset:stream.readline()
                for line in stream:
                    event=json.loads(line)
                    if datetime.fromisoformat(event['at']).timestamp()*1000<started:continue
                    rows=event['questionRows']
                    texts=[r['text'].strip() for r in rows]
                    if '词义' in texts and any('查看详细释义' in t for t in texts) and not any(r.get('modal') for r in rows):
                        words=[v for v in texts[:texts.index('词义')] if re.fullmatch("[a-zA-Z][a-zA-Z '-]{1,50}",v)]
                        if len(words)!=1:raise ValueError('ambiguous card')
                        self.add_lesson_card(words[0].lower(),texts)
                    if event['plan']['kind']=='choice' and not event['plan'].get('heard'):
                        self.lesson_open=False
                        if event.get('outcome')=='correct':
                            self.lesson_confirmed.add(meaning_key(texts[event['plan']['ids'][0]]))
        except (OSError,ValueError,TypeError,KeyError,IndexError,AttributeError):
            self.reset_lesson()

    def add_lesson_card(self,word,texts):
        from unified_bank import meaning_key
        if not self.lesson_open:self.reset_lesson()
        meanings=texts[texts.index('词义')+1:next(i for i,t in enumerate(texts) if '查看详细释义' in t)]
        # A word with multiple pronunciations can have another US/UK audio
        # block between its verb and noun senses.
        keys={meaning_key(t) for t in meanings if t and t not in ('美','英','播放按钮','播放','词义')
              and not re.fullmatch(r'\[[^\]]+\]',t)}
        self.lesson_cards[word]=keys

    def unique_lesson_word(self,options):
        from unified_bank import meaning_key
        if self.lesson_open or not self.lesson_cards or not 3<=len(options)<=12:return None
        if any(not senses or any(not p or not m for p,m in senses) for senses in self.lesson_cards.values()):return None
        keys=[meaning_key(t) for t in options]
        if len(set(keys))!=len(keys) or any(not p or not t for p,t in keys):return None
        # Distractors may belong to this lesson too. Include every card sense
        # in the ambiguity check, even those we have not seen in a sentence.
        hits=[(word,key) for word,senses in self.lesson_cards.items() for key in keys if key in senses]
        if len(hits)!=1 or hits[0][1] not in self.lesson_confirmed:return None
        return hits[0][0]

    def collocation_identity(self,rows,page):
        return (word_grid_memory_key(page),tuple(sorted(norm(rows[i]['text']) for i in page['options'])))

    def collocation_cached(self,rows,page,k):
        state=self.collocation_round
        if not state:return None
        if (state['identity']!=self.collocation_identity(rows,page) or time.monotonic()-state['created']>120
                or page['needed']>state['needed'] or page['remaining']>state['remaining']):
            self.collocation_round=None;return None
        state.update(needed=page['needed'],remaining=page['remaining'])
        memory=self.collocation_memory(word_grid_memory_key(page))
        for target in state['targets']:
            hits=[i for i in page['options'] if norm(rows[i]['text'])==target and not rows[i].get('marked') and memory.get(target)!='wrong']
            if len(hits)==1:
                retry_key='collocation:'+word_grid_memory_key(page)+':'+hashlib.sha256('|'.join(sorted(norm(rows[i]['text']) for i in page['options'])).encode()).hexdigest()
                return dict(validate(dict(kind='collocation',ids=hits,reason='复用本题候选队列，逐项核对反馈'),rows),source=state['source'],key=k,batchReused=True,retryKey=retry_key)
        self.collocation_round=None;return None

    def collocation_batch(self,rows,page,indices,source,k):
        if (not isinstance(indices,list) or not indices
                or any(type(i) is not int or i not in page['options'] or rows[i].get('marked') for i in indices)
                or len(indices)!=len(set(indices))):
            raise ValueError('搭配题批量候选无效，未提交')
        indices=indices[:min(page['needed'],len(page['options']))]
        self.collocation_round=dict(identity=self.collocation_identity(rows,page),targets=[norm(rows[i]['text']) for i in indices],
                                    source=source,created=time.monotonic(),needed=page['needed'],remaining=page['remaining'])
        plan=self.collocation_cached(rows,page,k)
        if plan:plan.update(batchReused=False,batchSize=len(indices),reason='本题已规划 '+str(len(indices))+' 个候选；逐项核对，达到页面要求即停止')
        return plan

    def wrong_payloads(self,k):
        values=[p[0] for p in self.db.execute("SELECT payload FROM evidence WHERE key=? AND outcome='wrong'",(k,))]
        values.extend(getattr(self,'remote_feedback',{}).get(k,[]))
        return values

    def collocation_memory(self,word):
        memory=dict(self.db.execute('SELECT option,outcome FROM collocations WHERE word=?',(word,)))
        memory.update(getattr(self,'remote_collocations',{}).get(word,{}))
        return memory

    def solve_synonyms(self,req,rows,page,k):
        queued=self.collocation_cached(rows,page,k)
        if queued:return queued
        memory=self.collocation_memory(word_grid_memory_key(page))
        candidates=[i for i in page['options'] if not rows[i].get('marked') and memory.get(norm(rows[i]['text']))!='wrong']
        known=[i for i in candidates if memory.get(norm(rows[i]['text']))=='correct']
        if known:
            plan=self.collocation_batch(rows,page,known,'feedback-confirmed',k)
            if plan:return plan
        endpoint=req.get('endpoint','').strip()
        reason='近义词无法确认'
        if not candidates or not endpoint:return dict(kind='unknown',ids=[],reason=reason,key=k)
        if urllib.parse.urlparse(endpoint).hostname not in ('127.0.0.1','localhost','::1'):
            raise ValueError('此版只接受本机模型地址，避免上传练习截图和账号信息')
        limit=min(page['needed'],len(candidates))
        attempt=req.get('retry') if req.get('last_error')==reason else None
        prompt=('Select English synonyms of the target. They must share a specific meaning and part of speech. '
                'Exclude collocations, antonyms and merely related words.\nTarget: '+page['word']+'\n'+
                '\n'.join(f'{i}: {rows[i]["text"]}' for i in candidates))
        if attempt in (1,2):
            prompt+=('\nCheck the strongest candidate by substituting it for the target in a short phrase.' if attempt==1 else
                     '\nCompare alternate dictionary senses and choose a candidate only if a specific sense is shared.')
            prompt+=' Return {"answer": option index, "sense": "shared meaning"} or answer -1 if uncertain.'
            schema=dict(type='object',properties=dict(answer=dict(type='integer',enum=[-1]+candidates),
                sense=dict(type='string',maxLength=100)),required=['answer','sense'],additionalProperties=False)
            result=self.infer(req,prompt,schema,80)
            sense=result.get('sense') if isinstance(result,dict) else None
            selected=[result.get('answer')] if isinstance(sense,str) and 0<len(sense.strip())<=100 else []
        else:
            prompt+=f'\nReturn {{"answers":[option indices]}} with up to {limit} reliable answers, or an empty list.'
            schema=dict(type='object',properties=dict(answers=dict(type='array',items=dict(type='integer',enum=candidates),
                maxItems=limit,uniqueItems=True)),required=['answers'],additionalProperties=False)
            result=self.infer(req,prompt,schema,max(50,limit*8+16))
            selected=result.get('answers',[]) if isinstance(result,dict) else []
        if (isinstance(selected,list) and 0<len(selected)<=limit and all(type(i) is int and i in candidates for i in selected)
                and len(set(selected))==len(selected)):
            plan=self.collocation_batch(rows,page,selected,'model-unverified',k)
            if plan:return dict(plan,reason='近义词候选已选定；逐项核对页面反馈')
        return dict(kind='unknown',ids=[],reason=reason,key=k)

    def bank_status(self):
        return self.qa.status() if self.qa is not None else dict(loaded=False,pairs=0,error=self.qa_error)

    def rejected_choices(self,rows,heard=''):
        rejected={v for v, in self.db.execute('SELECT option FROM rejected_choices WHERE question=?',(choice_identity(rows,heard),))}
        for payload in self.wrong_payloads(question_key(rows,heard)):
            rejected.update(norm(v) for v in json.loads(payload).get('targets',[]))
        rejected.update(norm(r['text']) for r in rows if r.get('feedback')==-1)
        return rejected

    def read(self, path, review=False):
        if self.ocr is None:
            from rapidocr_onnxruntime import RapidOCR
            self.ocr = RapidOCR(intra_op_num_threads=4, inter_op_num_threads=1,
                                det_limit_side_len=640, det_limit_type='max')
        start = time.perf_counter()
        image=str(path);scale=1
        if review:
            import cv2
            import numpy as np
            image=cv2.imdecode(np.fromfile(path,dtype=np.uint8),cv2.IMREAD_GRAYSCALE)
            if image is None:raise ValueError('无法读取文字复核画面')
            scale=2;image=cv2.resize(image,None,fx=scale,fy=scale,interpolation=cv2.INTER_CUBIC)
            image=cv2.cvtColor(image,cv2.COLOR_GRAY2BGR)
        result, _ = self.ocr(image, use_cls=False)
        rows = []
        for box, text, score in result or []:
            xs, ys = [p[0]/scale for p in box], [p[1]/scale for p in box]
            rows.append(dict(text=text, score=float(score), x=int(min(xs)), y=int(min(ys)),
                             w=int(max(xs)-min(xs)), h=int(max(ys)-min(ys))))
        rows.sort(key=lambda r: (round(r['y']/12), r['x']))
        return dict(rows=rows, key=key(rows), ocrMs=round((time.perf_counter()-start)*1000, 1))

    def solve(self, req):
        rows = req['rows']; k = question_key(rows,req.get('transcript',''))
        labels={r['text'].strip() for r in rows}
        if any('安全验证' in text or '安全检测' in text or '验证码' in text for text in labels):
            return dict(kind='unknown',ids=[],reason='等待用户本人完成安全验证，未操作验证按钮',source='verification',key=k)
        notice=tutorial_confirmation(rows)
        if notice:return dict(notice,source='page',key=k)
        if notice_context(rows):return dict(kind='unknown',ids=[],reason='练习提示的确认按钮缺失或不唯一，已暂停',source='page',key=k)
        nexts=[i for i,r in enumerate(rows) if r['text'].strip() in ('继续','下一题','继续学习')]
        if '恭喜您' in labels and labels.intersection({'积分','能量包'}):
            return dict(kind='wait',ids=[],reason='等待奖励结算弹层消失',source='page',key=k)
        if '今日打卡成功' in labels:
            return dict(kind='unknown',ids=[],reason='打卡提示遮挡页面，请关闭提示后继续',source='page',key=k)
        if any(any(v in label for v in ('本次学习已完成','今日学习任务已完成','本次练习已完成')) for label in labels):
            return dict(kind='done',ids=[],reason='检测到明确的学习完成文字',source='page',key=k)
        if labels.intersection({'回答正确','答对了'}):
            if len(nexts)==1:return dict(validate(dict(kind='continue',ids=nexts),rows),source='page',reason='当前题目已答对，继续下一题',key=k)
            return dict(kind='wait',ids=[],reason='当前题目已答对，等待页面推进',source='page',key=k)
        modal=[r for r in rows if r.get('modal')]
        if modal and '词义' in [r['text'] for r in modal] and '用法' in [r['text'] for r in modal]:
            self.learn_card(modal)
            nexts=[i for i,r in enumerate(rows) if r.get('modal') and r['text'].strip()=='下一题']
            if len(nexts)==1:return dict(kind='continue',ids=nexts,text='',reason='已采集词义弹窗，继续下一题',source='page',key=k)
            return dict(kind='unknown',ids=[],reason='词义弹窗没有唯一下一题按钮',key=k)
        collocation=collocation_page(rows)
        if collocation is None and any(word_grid_heading(r['text'])=='synonym' for r in rows):
            self.collocation_round=None
            return dict(kind='unknown',ids=[],source='page',key=k,reason='近义词题未识别到完整词块和计数，已暂停')
        if collocation is None and any('commonly used' in r['text'].lower() for r in rows):
            return dict(kind='wait',ids=[],source='page',key=k,reason='搭配题仍在当前页面，等待题干、选项和计数完整；不把释义当成新题')
        if collocation and (collocation['remaining']<=0 or collocation['needed']==0):
            self.collocation_round=None
            # An exhausted page still exposes the original chips and examples.
            # Its continuation control must take priority over cached answers.
            if len(nexts)==1:
                return dict(validate(dict(kind='continue',ids=nexts),rows),source='page',key=k,reason='搭配题已结束，继续下一题')
            return dict(kind='wait',ids=[],source='page',key=k,reason='搭配题已结束，等待继续按钮')
        if collocation:
            if collocation['relation']=='synonym':return self.solve_synonyms(req,rows,collocation,k)
            queued=self.collocation_cached(rows,collocation,k)
            if queued:return queued
            memory=self.collocation_memory(collocation['word'])
            eligible=[i for i in collocation['options'] if not rows[i].get('marked') and memory.get(norm(rows[i]['text']))!='wrong']
            known=[i for i in eligible if memory.get(norm(rows[i]['text']))=='correct']
            if known:return self.collocation_batch(rows,collocation,known,'confirmed-collocation',k)
            card=self.db.execute('SELECT payload FROM cards WHERE word=?',(collocation['word'],)).fetchone()
            phrases=[u['english'] for u in json.loads(card[0])['usages']] if card else []
            known=[i for i in eligible if any(collocation_contains(p,collocation['word'],rows[i]['text']) for p in phrases)]
            if known:return self.collocation_batch(rows,collocation,known,'course-card',k)
        else:self.collocation_round=None
        sentence=sentence_page(rows)
        def matches_sentence_grid(candidate):
            if not sentence or sentence['slots'] is not None:return True
            ids=candidate.get('ids')
            return (candidate.get('kind')=='sentence' and isinstance(ids,list) and len(ids)>=2
                    and all(type(i) is int and i in sentence['options'] for i in ids) and len(set(ids))==len(ids))
        stored = self.db.execute('SELECT payload,source FROM answers WHERE key=?', (k,)).fetchone()
        if stored and collocation:
            entry=json.loads(stored[0])
            if entry['kind']=='collocation' and any(
                not any(norm(rows[i]['text'])==norm(target) and not rows[i].get('marked') for i in collocation['options'])
                for target in entry['targets']):stored=None
        if stored and (not sentence or sentence['slots'] is not None or json.loads(stored[0])['kind']=='sentence'):
            entry = json.loads(stored[0]); ids = []
            for target in entry['targets']:
                matches = [i for i,r in enumerate(rows) if norm(r['text']) == norm(target)]
                if len(matches) != 1: return dict(kind='unknown', ids=[], reason='题库目标存在歧义')
                ids.append(matches[0])
            candidate=dict(kind=entry['kind'],ids=ids,text=entry.get('text',''))
            if matches_sentence_grid(candidate):return dict(validate(candidate,rows),source=stored[1],key=k)
        text = '\n'.join(r['text'] for r in rows)
        if any(r['text'].strip() in ('选择单词','开始选词','开始练习') for r in rows):
            return dict(kind='unknown',ids=[],reason='请先手动选择要练习的单词并开始练习',key=k)
        confirmed=[i for i,r in enumerate(rows) if r.get('feedback')==1]
        nexts=[i for i,r in enumerate(rows) if r['text'].strip() in ('继续','下一题','继续学习')]
        if confirmed and len(nexts)==1:return dict(kind='continue',ids=nexts,text='',reason='页面显示已判对的选项',source='page',key=k)
        if req.get('feedback')=='correct' and len(meaning_options(rows))>=3:
            nexts=[i for i,r in enumerate(rows) if r['text'].strip() in ('继续','下一题','继续学习')]
            if len(nexts)==1:return dict(kind='continue',ids=nexts,text='',reason='已确认反馈，继续下一题',source='page',key=k)
            return dict(kind='wait',ids=[],reason='等待继续按钮',source='page',key=k)
        if '查看详细释义' in text and '词义' in text:
            choices=[i for i,r in enumerate(rows) if r['text'].strip()=='继续']
            if len(choices)==1:
                learned=self.learn_card(rows)
                self.add_lesson_card(learned['word'],[r['text'].strip() for r in rows])
                return dict(kind='continue',ids=choices,text='',reason='已保存当前词卡释义',source='page',key=k)
        if self.qa is not None:
            from unified_bank import answer_page
            unified=answer_page(self.qa,rows,self,req.get('transcript',''),k,
                                meaning_options,sentence_page,collocation_page,phrase_order)
            if unified and matches_sentence_grid(unified):return dict(validate(unified,rows),source='qa-bank',key=k,bankPairs=self.qa.count)
        course = self.course_answer(rows, req.get('transcript',''))
        if course and matches_sentence_grid(course):return dict(validate(course,rows),source='course-card',key=k)
        if sentence:
            references=json.loads((HERE/'phrase-rules.json').read_text(encoding='utf-8')) if (HERE/'phrase-rules.json').exists() else []
            for reference in references:
                if norm(reference['translation'])!=norm(sentence['translation']):continue
                tokens=re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",reference['english'].lower());ordered=[]
                for token in tokens:
                    found=[i for i in sentence['options'] if norm(rows[i]['text'])==norm(token) and i not in ordered]
                    if len(found)!=1:break
                    ordered.append(found[0])
                else:
                    if len(ordered)==sentence['slots']:return dict(validate(dict(kind='sentence',ids=ordered),rows),source='reference-phrase',key=k)
        if any(v in text for v in ('本次学习已完成', '今日学习任务已完成','本次练习已完成')):
            return dict(kind='done', ids=[], reason='检测到完成文字', source='page', key=k)
        # Never treat a daily check-in as completion; never navigate arbitrary pages.
        choices = [i for i,r in enumerate(rows) if r['text'].strip() in ('继续', '下一题', '继续学习')]
        feedback = req.get('feedback')=='correct' or any(v in text for v in ('回答正确', '答对了', '正确答案', '今日打卡成功'))
        if len(choices) == 1 and feedback:
            return dict(validate(dict(kind='continue', ids=choices), rows), source='page', key=k)
        endpoint = req.get('endpoint', '').strip()
        if not endpoint:
            return dict(kind='unknown', ids=[], reason='题库未命中：可人工标注，或配置本地模型', key=k)
        parsed = urllib.parse.urlparse(endpoint)
        if parsed.hostname not in ('127.0.0.1', 'localhost', '::1'):
            raise ValueError('此版只接受本机模型地址，避免上传练习截图和账号信息')
        sentence=sentence_page(rows)
        if sentence:
            from sentence_solver import solve as solve_sentence
            result=solve_sentence(self,req,rows,k,sentence)
            return dict(validate(result,rows),source=result.get('source',''),key=k)
        if any(r['text'].strip()=='提交' for r in rows):
            fields=[i for i,r in enumerate(rows) if r.get('editable')]
            if not fields:fields=[i for i,r in enumerate(rows) if r.get('inputHint')]
            if len(fields)!=1:return dict(kind='unknown',ids=[],reason='未确认唯一填词输入框',key=k)
            field=fields[0]
            hint=rows[field]['text'].strip().lower()
            prefix_match=re.match(r'([a-z]+)',hint)
            prefix=prefix_match[1] if prefix_match else ''
            blanks=len(re.findall(r'[-_－—﹣]',hint))
            expected_length=len(prefix)+blanks if blanks else None
            if not prefix:return dict(kind='unknown',ids=[],reason='填词提示字母缺失',key=k)
            wrong=[]
            for payload in self.wrong_payloads(k):
                wrong.append(json.loads(payload).get('text','').strip().lower())
            def fits(word):
                return word.startswith(prefix) and (expected_length is None or len(word)==expected_length) and word not in wrong
            from collections import Counter
            visible=[token for i,r in enumerate(rows) if i!=field and re.fullmatch("[A-Za-z][A-Za-z' .…-]*",r['text'].strip()) for token in re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",r['text'].lower())]
            translations=[norm(r['text']) for r in rows if re.search('[\u4e00-\u9fff]',r['text'])]
            known=set()
            for payload, in self.db.execute('SELECT payload FROM cards'):
                card=json.loads(payload)
                # A standalone definition asks for the card word, not a usage phrase.
                if not visible and fits(card['word']) and any(same_meaning(r['text'],meaning) for r in rows if re.search('[\u4e00-\u9fff]',r['text']) for meaning in card['meanings']):
                    known.add(card['word'])
                for usage in card['usages']:
                    if norm(usage['chinese']) not in translations:continue
                    tokens=re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",usage['english'].lower())
                    for token in tokens:
                        remaining=tokens.copy();remaining.remove(token)
                        if fits(token) and Counter(remaining)==Counter(visible):known.add(token)
            if len(known)==1:return dict(validate(dict(kind='fill',ids=[field],text=known.pop()),rows),source='course-card',key=k)
            prompt='根据中文释义和英文上下文补全一个英文单词。必须以 '+prefix+' 开头'+('，总长度必须是 '+str(expected_length)+' 个字母' if expected_length else '')+'。\n题目：'+' '.join(r['text'] for r in rows if r['text'].strip() not in ('返回','提交','跳过'))+'\n已判错答案：'+', '.join(wrong)+'\n只输出 JSON，word 字段填写完整英文答案，不要复述格式说明。'
            # UI Automation enumerates the edit before adjacent text, e.g.
            # "dom______ be by". Rebuild its visual line from coordinates.
            box=rows[field]
            cy=box.get('y',0)+box.get('h',0)/2
            line=[(i,r) for i,r in enumerate(rows) if i==field or (
                re.fullmatch("[A-Za-z][A-Za-z' .…-]*",r['text'].strip()) and
                abs(r.get('y',0)+r.get('h',0)/2-cy)<max(1,min(box.get('h',0),r.get('h',0))/2))]
            if len(line)>1:
                context=' '.join('[待填完整单词]' if i==field else r['text'].strip() for i,r in sorted(line,key=lambda item:item[1].get('x',0)))
                prompt+='\n按画面从左到右的英文上下文：'+context+'。请填入符合该上下文语法的词形。'
                if re.fullmatch(r'(?:be|am|is|are|was|were|been|being) \[待填完整单词\] by(?: .*|)',context,re.I):
                    prompt+='\n这是被动语态（be + 动词过去分词 + by），空格必须填过去分词，不能填动词原形或名词。'
            # A deterministic model otherwise returns the same invalid word on every
            # outer retry. Keep only this question's failed proposal, never teach it
            # as a page-confirmed wrong answer or reuse it on a different question.
            failure=getattr(self,'fill_constraint_failure',None)
            if failure and failure[0]==k:
                previous=failure[1]
                prompt+='\n纠正上次输出：'+previous+' 有 '+str(len(previous))+' 个字母，不满足本题要求。请重新核对前缀、空格数量和上下文语法，注意过去分词、复数等词形，返回符合全部要求的完整单词。'
            else:
                self.fill_constraint_failure=None
            word_schema=dict(type='string',minLength=expected_length or len(prefix),maxLength=expected_length or 40,pattern='^'+prefix+'[a-z]*$')
            schema=dict(type='object',properties=dict(word=word_schema),required=['word'],additionalProperties=False)
            word=self.infer(req,prompt,schema,25).get('word','').strip().lower()
            if word in wrong:return dict(kind='unknown',ids=[],reason='模型重复了已判错填词：'+word,key=k)
            if not fits(word):
                self.fill_constraint_failure=(k,word)
                return dict(kind='unknown',ids=[],reason='模型返回“'+word+'”，不符合前缀 '+prefix+(' 或长度 '+str(expected_length) if expected_length else ''),key=k)
            self.fill_constraint_failure=None
            return dict(validate(dict(kind='fill',ids=[field],text=word),rows),source='model-unverified',key=k)
        options=meaning_options(rows)
        collocation=collocation_page(rows)
        if collocation:
            word=collocation['word']
            retry_key='collocation:'+word+':'+hashlib.sha256('|'.join(sorted(norm(rows[i]['text']) for i in collocation['options'])).encode()).hexdigest()
            with self.db:
                for i in collocation['options']:
                    if rows[i].get('marked'):
                        self.db.execute('INSERT OR REPLACE INTO collocations VALUES(?,?,?)',(word,norm(rows[i]['text']),'correct'))
            if collocation['needed']==0:
                nexts=[i for i,r in enumerate(rows) if r['text'].strip()=='继续']
                return dict(kind='continue',ids=nexts,text='',source='page',key=k) if len(nexts)==1 else dict(kind='wait',ids=[],source='page',key=k)
            if collocation['remaining']<=0:return dict(kind='unknown',ids=[],reason='搭配题剩余机会不足',key=k)
            memory=self.collocation_memory(word)
            candidates=[i for i in collocation['options'] if not rows[i].get('marked') and memory.get(norm(rows[i]['text']))!='wrong']
            for i in candidates:
                if memory.get(norm(rows[i]['text']))=='correct':return dict(validate(dict(kind='collocation',ids=[i]),rows),source='confirmed-collocation',key=k,retryKey=retry_key)
            card=self.db.execute('SELECT payload FROM cards WHERE word=?',(word,)).fetchone()
            if card:
                phrases=[u['english'] for u in json.loads(card[0])['usages']]
                for i in candidates:
                    if any(collocation_contains(phrase,word,rows[i]['text']) for phrase in phrases):
                        return dict(validate(dict(kind='collocation',ids=[i]),rows),source='course-card',key=k,retryKey=retry_key)
            limit=min(collocation['needed'],len(candidates))
            if limit<=0:return dict(kind='unknown',ids=[],reason='搭配没有可确认的未选候选',key=k)
            unconfirmed='搭配无法确认'
            # The local model is deterministic. Repeating the same batch prompt
            # after an abstention often repeats the empty list. Ask for one
            # evidenced option, without relaxing the candidate/feedback fences.
            retry=req.get('retry')
            if retry in (1,2) and req.get('last_error')==unconfirmed:
                direction=(
                    'Find one common short expression containing the target and one candidate. '
                    'Pick the strongest collocation, not just words that can occur in the same sentence.' if retry==1 else
                    'Check the candidates again as conventional expressions in both word orders, '
                    'including expressions with an article or preposition between the words. '
                    'Choose one established expression only if you can give a clear example.')
                prompt=direction+'\nTarget: '+word+'\nCandidates:\n'+'\n'.join(f'{i}: {rows[i]["text"]}' for i in candidates)
                prompt+='\nReturn {"answer": option index, "phrase": "short expression containing both words"}; if uncertain return {"answer": -1, "phrase": ""}.'
                schema=dict(type='object',properties=dict(answer=dict(type='integer',enum=[-1]+candidates),
                    phrase=dict(type='string',maxLength=100)),required=['answer','phrase'],additionalProperties=False)
                result=self.infer(req,prompt,schema,80)
                answer=result.get('answer') if isinstance(result,dict) else None
                phrase=result.get('phrase') if isinstance(result,dict) else None
                if (type(answer) is int and answer in candidates and isinstance(phrase,str) and 0<len(phrase)<=100
                        and collocation_contains(phrase,word,rows[answer]['text'])):
                    plan=self.collocation_batch(rows,collocation,[answer],'model-unverified',k)
                    if plan:return dict(plan,retryKey=retry_key,reason='重试找到一条有例证的搭配；选中后核对反馈')
                return dict(kind='unknown',ids=[],reason=unconfirmed,key=k)
            prompt='Plan this ONE multi-answer English collocation question. Target: "'+word+'". Still needed: '+str(collocation['needed'])+'. Remaining wrong-answer chances: '+str(collocation['remaining'])+'. Select up to '+str(limit)+' most reliable options in confidence order, all in ONE response. Normal inflections, either word order and compound words are allowed. Do not guess just to fill the count. Return {"answers":[option indices]}, or an empty list if uncertain.\n'+'\n'.join(f'{i}: {rows[i]["text"]}' for i in candidates)
            schema=dict(type='object',properties=dict(answers=dict(type='array',items=dict(type='integer',enum=candidates),maxItems=limit,uniqueItems=True)),required=['answers'],additionalProperties=False)
            result=self.infer(req,prompt,schema,max(50,limit*8+16));selected=result.get('answers',[])
            if not selected:return dict(kind='unknown',ids=[],reason=unconfirmed,key=k)
            return dict(self.collocation_batch(rows,collocation,selected,'model-unverified',k),retryKey=retry_key)
        if len(options)>=3:
            wrong=self.rejected_choices(rows,req.get('transcript',''))
            candidates=[i for i in options if norm(rows[i]['text']) not in wrong]
            if not candidates:return dict(kind='unknown',ids=[],reason='本题所有释义选项均已判错，需要核对页面反馈',key=k)
            context=' '.join(r['text'] for r in rows[:min(options)] if re.search('[a-zA-Z]',r['text']) or r['text'].strip() in (',','.','—'))
            marked=' '.join(r['text'] for r in rows if r.get('marked'))
            pos=required_pos(context,marked)
            categories={rows[i]['text'].strip().split()[0] for i in candidates}
            if pos and {'noun','verb'}<=categories:candidates=[i for i in candidates if rows[i]['text'].strip().startswith(pos)]
            for rule in self.meaning_rules:
                if not marked or not re.fullmatch(rule['word'],marked,re.I) or not re.search(rule['context'],context,re.I):continue
                if rule.get('requireGrammar') and pos!=rule['requireGrammar']:continue
                hits=[i for i in candidates if rows[i]['text'].strip().startswith(rule['pos']) and re.search(rule['option'],rows[i]['text'])]
                if len(hits)==1:return dict(validate(dict(kind='choice',ids=hits,reason=rule['id']),rows),source='linguistic-rule',key=k)
            if req.get('transcript'):context='Spoken word: '+req['transcript']
            if not re.search('[a-zA-Z]',context):return dict(kind='unknown',ids=[],reason='听力没有可靠转录',key=k)
            prompt=('Select the correct Chinese meaning of the marked English word in this complete sentence. '
                    'First explain its specific sense here in a short English phrase, including figurative usage, then select the option. '
                    'Respect the grammatical part of speech. Return {"sense":"short contextual sense","answer": option_index}, -1 if uncertain.\nMarked word: '+marked+
                    '\nAlready rejected by actual page feedback: '+', '.join(rows[i]['text'] for i in options if norm(rows[i]['text']) in wrong)+
                    '\nContext: '+context+'\n'+'\n'.join(f'{i}: {rows[i]["text"]}' for i in candidates))
            schema=dict(type='object',properties=dict(sense=dict(type='string',maxLength=90),answer=dict(type='integer',enum=[-1]+candidates)),required=['sense','answer'],additionalProperties=False)
            result=self.infer(req,prompt,schema,80)
            selected=result.get('answer',-1)
            if selected not in candidates:return dict(kind='unknown',ids=[],reason='模型未确认释义',key=k)
            return dict(validate(dict(kind='choice',ids=[selected]),rows),source='model-unverified',key=k)
        prompt = ('你是英语练习助手。仅在明确是单选题时选择一项。只输出JSON：'
                  '{"kind":"choice|unknown","ids":[整数],"text":""}。'
                  'ids是下方OCR行索引。无法确认题型时返回unknown，不要把词块排序当作单选或填词。'
                  '不能确定、没有足够题干、听力没有可靠转录时返回unknown。不要操作返回、退出、账号、任务列表。'
                  '不要将普通正文当作输入框。听力转录：'+req.get('transcript','')+'\n'+
                  '\n'.join(f'{i}: {r["text"]} ({r["x"]},{r["y"]})' for i,r in enumerate(rows)))
        schema=dict(type='object',properties=dict(kind=dict(type='string',enum=['choice','unknown']),
                    ids=dict(type='array',items=dict(type='integer',minimum=0,maximum=max(0,len(rows)-1)),maxItems=1),
                    text=dict(type='string',maxLength=40)),required=['kind','ids','text'],additionalProperties=False)
        result=self.infer(req,prompt,schema,100)
        if not isinstance(result,dict) or result.get('kind')!='choice':
            return dict(kind='unknown',ids=[],reason='未识别到可安全操作的题型',key=k)
        return dict(validate(result,rows),source='model-unverified',key=k)

    def infer(self,req,prompt,schema,limit):
        if req.get('allow_model') is False:raise ValueError('词库未命中，已暂停；模型自动答题默认关闭')
        events=getattr(self,'model_events',None)
        self.last_model_output=None
        call_id=uuid.uuid4().hex;started=time.perf_counter()
        if events is not None:events.append(dict(type='model_started',at=int(time.time()*1000),callId=call_id,model=req.get('model') or 'local',modelInput=prompt))
        try:
            result,raw=self._infer(req,prompt,schema,limit)
            if events is not None:events.append(dict(type='model_completed',at=int(time.time()*1000),callId=call_id,rawOutput=raw,durationMs=round((time.perf_counter()-started)*1000,2),success=True))
            return result
        except Exception as error:
            if events is not None:events.append(dict(type='model_failed',at=int(time.time()*1000),callId=call_id,errorClass=type(error).__name__,rawOutput=self.last_model_output,durationMs=round((time.perf_counter()-started)*1000,2),success=False))
            raise

    def _infer(self,req,prompt,schema,limit):
        if req.get('allow_model') is False:raise ValueError('词库未命中，已暂停；模型自动答题默认关闭')
        body = json.dumps(dict(model=req.get('model') or 'local', temperature=0, max_tokens=limit,
                               response_format={'type':'json_object','schema':schema},
                               messages=[dict(role='user', content=prompt)])).encode()
        request = urllib.request.Request(req['endpoint'].rstrip('/')+'/chat/completions', data=body,
                                         headers={'Content-Type':'application/json'})
        try:
            # The model is local; system capture proxies must not intercept it.
            with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(request, timeout=req.get('timeout', 8)) as response:
                completion=json.load(response)['choices'][0]
                self.last_model_output=completion.get('message',{}).get('content')
                if completion.get('finish_reason')=='length':raise ValueError('模型输出达到上限，未提交答案')
                output = completion['message']['content']
        except urllib.error.HTTPError:raise
        except urllib.error.URLError as exc:
            if isinstance(exc.reason,ConnectionError) or getattr(exc.reason,'winerror',None) in (10053,10054,10061):
                raise ModelUnavailableError('本地模型服务连接中断或未启动') from exc
            raise
        except ConnectionError as exc:
            raise ModelUnavailableError('本地模型服务连接中断或未启动') from exc
        output = re.sub(r'^```(?:json)?\s*|\s*```$', '', output.strip())
        return json.loads(output),output

    def learn_card(self, rows):
        texts=[r['text'].strip() for r in rows]
        if '词义' not in texts or not ('用法' in texts or '例句' in texts or any('查看详细释义' in t for t in texts)): raise ValueError('当前页面不是课程词卡')
        m=texts.index('词义');u=min(i for i,t in enumerate(texts) if t in ('用法','例句') or '查看详细释义' in t)
        words=[v for v in texts[:m] if re.fullmatch(r"[a-zA-Z][a-zA-Z '-]{1,50}",v)]
        if len(words)!=1: raise ValueError('无法唯一确认词卡单词')
        word=words[0].lower();meanings=[v for v in texts[m+1:u] if re.search('[\u4e00-\u9fff]',v)]
        end=texts.index('例句') if '例句' in texts else len(rows)
        def annotation(t):return t.strip() in ('播放按钮','播放','暂停','词义','用法','例句') or '课文例句' in t or bool(re.fullmatch(r'\[[^\]]{1,100}\]',t.strip()))
        def bilingual(section):
            result=[];parts=[]
            for t in section:
                if t in ('上一个','下一个','下一题','继续'):break
                if annotation(t):continue
                if re.search('[\u4e00-\u9fff]',t):
                    if parts:result.append(dict(english=' '.join(parts),chinese=t));parts=[]
                elif re.search('[a-zA-Z]',t):parts.append(t)
            return result
        usages=bilingual(texts[u+1:end]) if texts[u]=='用法' else []
        examples=bilingual(texts[end+1:]) if end<len(rows) else []
        selected=[r['text'].strip() for r in rows[m+1:u] if r.get('selectedMeaning')]
        senses=[dict(meaning=selected[0],usages=usages,examples=examples)] if len(selected)==1 else []
        payload=dict(word=word,meanings=meanings,usages=usages,examples=examples,senses=senses)
        old=self.db.execute('SELECT payload FROM cards WHERE word=?',(word,)).fetchone()
        if old:
            previous=json.loads(old[0]);payload['meanings']=list(dict.fromkeys(previous['meanings']+meanings))
            def unique(items):
                return list({json.dumps(v,sort_keys=True,ensure_ascii=False):v for v in items if not annotation(v.get('chinese',''))}.values())
            payload['usages']=unique(previous.get('usages',[])+usages)
            payload['examples']=unique(previous.get('examples',[])+examples)
            merged={v['meaning']:v for v in previous.get('senses',[])}
            for sense in senses:
                prior=merged.get(sense['meaning'],{})
                merged[sense['meaning']]=dict(meaning=sense['meaning'],usages=unique(prior.get('usages',[])+sense['usages']),examples=unique(prior.get('examples',[])+sense['examples']))
            payload['senses']=list(merged.values())
        with self.db:self.db.execute('INSERT OR REPLACE INTO cards VALUES(?,?)',(word,json.dumps(payload,ensure_ascii=False)))
        return dict(word=word,meanings=len(payload['meanings']),usages=len(payload['usages']),examples=len(payload['examples']),senses=len(payload['senses']),cards=self.db.execute('SELECT COUNT(*) FROM cards').fetchone()[0])

    def export_cards(self,req):
        wanted=set(req.get('words',[]));cards=[]
        for word,payload in self.db.execute('SELECT word,payload FROM cards ORDER BY word'):
            if not wanted or word in wanted:cards.append(json.loads(payload))
        output=dict(format='wordstudy-course-bank-v1',source='vocabgo-visible-course-cards',createdAt=time.time(),cards=cards,
                    coverage=dict(words=len(cards),meanings=sum(len(c['meanings']) for c in cards),usages=sum(len(c['usages']) for c in cards),examples=sum(len(c.get('examples',[])) for c in cards),senses=sum(len(c.get('senses',[])) for c in cards)))
        path=self.data/('course-bank-'+time.strftime('%Y%m%d-%H%M%S')+'-'+str(time.time_ns())[-6:]+'.json')
        path.write_text(json.dumps(output,ensure_ascii=False,indent=2),encoding='utf-8')
        return dict(path=str(path),coverage=output['coverage'])

    def course_answer(self, rows, transcript):
        text='\n'.join(r['text'] for r in rows)
        if '词义' in [r['text'].strip() for r in rows] and '用法' in text:return None
        # Restrict deterministic answers to explicit exercise instructions.
        if len(meaning_options(rows))<3 and not sentence_page(rows) and not any(v in text for v in ('选择','词义','填写','填入','组句','拼写','commonly used','机会','释义')):return None
        chinese=[(i,r['text']) for i,r in enumerate(rows) if re.search('[\u4e00-\u9fff]',r['text'])]
        rejected=self.rejected_choices(rows,transcript)
        sentence=sentence_page(rows);whole_phrase_orders=set();wrong_orders=set()
        if sentence:
            for payload in self.wrong_payloads(question_key(rows,transcript)):
                entry=json.loads(payload)
                if entry.get('kind')=='sentence':wrong_orders.add(tuple(norm(t) for t in entry.get('targets',[])))
        for word,payload in self.db.execute('SELECT word,payload FROM cards'):
            card=json.loads(payload)
            english=' '.join(r['text'] for r in rows if re.search('[a-zA-Z]',r['text']))
            marked=[r['text'].strip().lower() for r in rows if r.get('marked') and re.fullmatch("[A-Za-z][A-Za-z'-]*",r['text'].strip())]
            if marked and word not in marked and transcript.strip().lower()!=word:continue
            if not re.search(r'\b'+re.escape(word)+r'\b',english,re.I) and transcript.strip().lower()!=word:continue
            options=meaning_options(rows)
            if options and transcript.strip().lower()!=word:
                context=norm(' '.join(r['text'] for r in rows[:min(options)] if re.search('[a-zA-Z]',r['text'])))
                meanings=set()
                for sense in card.get('senses',[]):
                    for example in sense.get('examples',[]):
                        sample=norm(example['english'])
                        if len(sample)>=24 and sample in context:meanings.add(sense['meaning'])
                if len(meanings)==1:
                    matched=[i for i in options if norm(rows[i]['text']) not in rejected and same_meaning(rows[i]['text'],next(iter(meanings)))]
                    if len(matched)==1:return dict(kind='choice',ids=matched,reason='课程完整例句与义项匹配')
            hits=[]
            for i,option in chinese:
                clean=POS_PREFIX.sub('',option)
                matches=[m for m in card['meanings'] if same_meaning(option,m)]
                if matches:hits.append(i)
            eliminated=any(norm(rows[i]['text']) in rejected for i in hits)
            hits=[i for i in hits if norm(rows[i]['text']) not in rejected]
            if len(hits)==1 and (len(card['meanings'])==1 or transcript.strip().lower()==word or eliminated) and (len(meaning_options(rows))>=3 or any('选择' in t or '释义' in t or '词义' in t for _,t in chinese)):
                return dict(kind='choice',ids=hits,reason='课程词卡释义唯一匹配')
            # Exact, course-provided phrase translations determine sentence order.
            for usage in card['usages']:
                if sentence and sentence['slots']==len(sentence['options']):
                    complete=phrase_order(usage['english'],rows,sentence['options'])
                    if complete and len(complete)==sentence['slots'] and tuple(norm(rows[i]['text']) for i in complete) not in wrong_orders:
                        whole_phrase_orders.add(tuple(complete))
                if not any(norm(t)==norm(usage['chinese']) for _,t in chinese):continue
                wanted=re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",usage['english']); ids=[]
                for token in wanted:
                    matches=[i for i,r in enumerate(rows) if norm(r['text'])==norm(token) and i not in ids]
                    if len(matches)!=1:break
                    ids.append(matches[0])
                else:
                    if len(ids)>1 and tuple(norm(rows[i]['text']) for i in ids) not in wrong_orders and (('组句' in text or '组成' in text) or (sentence and len(ids)==sentence['slots'])):return dict(kind='sentence',ids=ids,reason='课程原文组句匹配')
        if len(whole_phrase_orders)==1:return dict(kind='sentence',ids=list(next(iter(whole_phrase_orders))),reason='课程原文完整词块集合唯一匹配')
        return None

    def record(self, req):
        rows, plan = req['rows'], validate(req['plan'], req['rows'])
        outcome = req['outcome']
        if outcome not in ('correct','wrong'): raise ValueError('反馈无效')
        if plan['kind']=='collocation' and self.collocation_round:
            if outcome=='wrong':self.collocation_round=None
            else:
                chosen={norm(rows[i]['text']) for i in plan['ids']}
                self.collocation_round['targets']=[t for t in self.collocation_round['targets'] if t not in chosen]
        payload = dict(kind=plan['kind'], targets=[rows[i]['text'] for i in plan['ids']], text=plan['text'])
        heard=req['plan'].get('heard','');k=question_key(rows,heard)
        if plan['kind']=='choice' and not heard:
            from unified_bank import meaning_key
            self.lesson_open=False
            if outcome=='correct':
                self.lesson_confirmed.add(meaning_key(payload['targets'][0]))
        if req['plan'].get('source')=='server-bank':
            # Server answers never become an exportable local feedback bank.
            if outcome=='wrong':
                self.remote_feedback.setdefault(k,[]).append(json.dumps(payload,ensure_ascii=False))
                self.remote_feedback[k]=self.remote_feedback[k][-3:]
                self.remote_feedback.move_to_end(k)
                while len(self.remote_feedback)>32:self.remote_feedback.popitem(last=False)
                collocation=collocation_page(rows)
                if plan['kind']=='collocation' and collocation:
                    word=word_grid_memory_key(collocation)
                    self.remote_collocations.setdefault(word,{})[norm(rows[plan['ids'][0]]['text'])]='wrong'
                    self.remote_collocations.move_to_end(word)
                    while len(self.remote_collocations)>64:self.remote_collocations.popitem(last=False)
            else:self.remote_feedback.pop(k,None)
            return dict(count=self.count(),persistent=False)
        with self.db:
            self.db.execute('INSERT INTO evidence(key,payload,outcome,created) VALUES(?,?,?,?)',
                            (k,json.dumps(payload, ensure_ascii=False),outcome,time.time()))
            if outcome == 'correct' and (not audio_question(rows) or heard):
                self.db.execute('INSERT OR REPLACE INTO answers VALUES(?,?,?)',
                                (k,json.dumps(payload,ensure_ascii=False),'feedback-confirmed'))
            else: self.db.execute('DELETE FROM answers WHERE key=?',(k,))
            identity=choice_identity(rows,heard)
            if plan['kind']=='choice' and identity:
                for target in payload['targets']:
                    if outcome=='wrong':self.db.execute('INSERT OR IGNORE INTO rejected_choices VALUES(?,?)',(identity,norm(target)))
                    else:self.db.execute('DELETE FROM rejected_choices WHERE question=? AND option=?',(identity,norm(target)))
            collocation=collocation_page(rows)
            if plan['kind']=='collocation' and collocation:
                self.db.execute('INSERT OR REPLACE INTO collocations VALUES(?,?,?)',(word_grid_memory_key(collocation),norm(rows[plan['ids'][0]]['text']),outcome))
        return dict(count=self.count())

    def count(self): return self.db.execute('SELECT COUNT(*) FROM answers').fetchone()[0]

    def import_bank(self, path):
        path=Path(path)
        with path.open('rb') as stream:sqlite_header=stream.read(16)==b'SQLite format 3\x00'
        if sqlite_header or path.suffix.lower() in ('.sqlite3','.sqlite','.db'):
            from unified_bank import UnifiedBank
            candidate=UnifiedBank(path)
            settings=self.data/'unified-bank.json';temporary=settings.with_suffix('.tmp')
            try:
                temporary.write_text(json.dumps(dict(path=str(candidate.path)),ensure_ascii=False),encoding='utf-8')
                temporary.replace(settings)
            except Exception:
                candidate.close();raise
            old=self.qa;self.qa=candidate;self.qa_error=''
            if old is not None:old.close()
            return dict(format='wordstudy-unified-qa-v1',imported=candidate.count,count=self.count(),questionBank=self.bank_status())
        entries = json.loads(Path(path).read_text(encoding='utf-8-sig'))
        if isinstance(entries,dict) and entries.get('format')=='wordstudy-course-bank-v1':
            return self.import_course_bank(entries)
        if not isinstance(entries,list): raise ValueError('题库必须是JSON数组')
        checked=[]
        for e in entries:
            if not isinstance(e.get('rows'),list) or not e['rows']: raise ValueError('题库缺少完整页面OCR文本rows')
            rows=[dict(text=t,score=1) for t in e['rows']]
            targets=e.get('targets',[]); ids=[]
            for target in targets:
                found=[i for i,r in enumerate(rows) if norm(r['text'])==norm(target)]
                if len(found)!=1: raise ValueError('题库答案在页面中不唯一')
                ids.append(found[0])
            p=validate(dict(kind=e['kind'],ids=ids,text=e.get('text','')),rows)
            if p['kind'] not in ('choice','collocation','sentence','fill'): raise ValueError('题库只接受答题操作')
            checked.append((key(rows),json.dumps(dict(kind=p['kind'],targets=targets,text=p['text']),ensure_ascii=False),'imported'))
        with self.db: self.db.executemany('INSERT OR REPLACE INTO answers VALUES(?,?,?)',checked)
        return dict(imported=len(checked),count=self.count())

    def import_course_bank(self,bank):
        cards=bank.get('cards')
        if not isinstance(cards,list) or not cards or len(cards)>20000:raise ValueError('课程词库cards必须是非空数组，最多20000词')
        checked=[];seen=set()
        def pairs(values):
            if not isinstance(values,list) or len(values)>1000:raise ValueError('短语或例句列表无效')
            result=[]
            for value in values:
                if not isinstance(value,dict) or any(not isinstance(value.get(k),str) or not value[k].strip() or len(value[k])>4000 for k in ('english','chinese')):raise ValueError('短语或例句缺少中英文')
                result.append(dict(english=value['english'].strip(),chinese=value['chinese'].strip()))
            return result
        for card in cards:
            if not isinstance(card,dict):raise ValueError('词卡必须是JSON对象')
            word=card.get('word','')
            if not isinstance(word,str) or not re.fullmatch("[a-zA-Z][a-zA-Z '-]{0,50}",word):raise ValueError('课程词条无效')
            word=word.lower().strip()
            if word in seen:raise ValueError('课程词库存在重复词条')
            seen.add(word);meanings=card.get('meanings')
            if not isinstance(meanings,list) or not meanings or len(meanings)>100 or any(not isinstance(m,str) or not m.strip() or len(m)>2000 for m in meanings):raise ValueError('课程词卡释义无效')
            senses=card.get('senses',[])
            if not isinstance(senses,list) or any(not isinstance(s,dict) or s.get('meaning') not in meanings for s in senses):raise ValueError('义项与释义不匹配')
            checked.append(dict(word=word,meanings=meanings,usages=pairs(card.get('usages',[])),examples=pairs(card.get('examples',[])),senses=[dict(meaning=s['meaning'],usages=pairs(s.get('usages',[])),examples=pairs(s.get('examples',[]))) for s in senses]))
        def unique(values):return list({json.dumps(v,sort_keys=True,ensure_ascii=False):v for v in values}.values())
        with self.db:
            for card in checked:
                old=self.db.execute('SELECT payload FROM cards WHERE word=?',(card['word'],)).fetchone()
                if old:
                    prior=json.loads(old[0])
                    for key in ('meanings','usages','examples'):card[key]=unique(prior.get(key,[])+card[key])
                    senses={s['meaning']:s for s in prior.get('senses',[])}
                    for sense in card['senses']:
                        previous=senses.get(sense['meaning'],{})
                        senses[sense['meaning']]=dict(meaning=sense['meaning'],usages=unique(previous.get('usages',[])+sense['usages']),examples=unique(previous.get('examples',[])+sense['examples']))
                    card['senses']=list(senses.values())
                self.db.execute('INSERT OR REPLACE INTO cards VALUES(?,?)',(card['word'],json.dumps(card,ensure_ascii=False)))
        return dict(imported=len(checked),count=self.count(),cards=self.db.execute('SELECT COUNT(*) FROM cards').fetchone()[0],format='wordstudy-course-bank-v1')

    def warm_speech(self):
        import vosk
        vosk.SetLogLevel(-1)
        model_path = Path(os.environ['WORDSTUDY_SPEECH_MODEL']) if os.environ.get('WORDSTUDY_SPEECH_MODEL') else HERE/'models/vosk-model-small-en-us-0.15'
        if not model_path.exists(): model_path=ROOT/'models/vosk-model-small-en-us-0.15'
        if not hasattr(self,'speech'):
            previous=Path.cwd()
            try:os.chdir(model_path.parent);self.speech=vosk.Model(model_path.name)
            finally:os.chdir(previous)
        return dict(ready=True)

    def process_candidates(self,options):
        # Build the grammar only with coverage of every option in this profile.
        from unified_bank import meaning_key
        groups={meaning_key(option):set() for option in options}
        if len(groups)<3:return []
        for word,payload in self.db.execute('SELECT word,payload FROM cards'):
            for text in json.loads(payload).get('meanings',[]):
                key=meaning_key(text)
                if key in groups:groups[key].add(word.lower())
        if self.qa:
            for option in options:groups[meaning_key(option)].update(self.qa.listening_candidates([option]))
        return sorted(set().union(*groups.values())) if all(groups.values()) else []

    def audio_choice(self,word,options):
        from unified_bank import meaning_key
        if not word or not 3<=len(options)<=12:return False
        if self.lesson_cards and not self.lesson_open:
            senses=self.lesson_cards.get(word,set())
        else:
            row=self.db.execute('SELECT payload FROM cards WHERE word=?',(word,)).fetchone()
            senses={meaning_key(t) for t in json.loads(row[0])['meanings']} if row else set()
            if self.qa:senses.update(meaning_key(t) for t in self.qa.word_meanings(word))
        return sum(meaning_key(t) in senses for t in options)==1

    def listen_process(self,pid,notify_ready=False,options=None,seconds=3,hwnd=None):
        import process_audio as audio
        import numpy as np
        import vosk
        if type(pid) is not int or pid<=0:raise ValueError('微信窗口已失效')
        self.warm_speech()
        candidates=self.process_candidates(options or [])
        vocabulary=speech_vocabulary(candidates,self.speech)
        if not vocabulary or len(vocabulary)!=len(candidates):
            rec=vosk.KaldiRecognizer(self.speech,48000)
        else:
            rec=vosk.KaldiRecognizer(self.speech,48000,json.dumps(vocabulary+['[unk]']))
        rec.SetWords(True)
        results=[];count=0;last_voice=0;voiced=0;energy=0.
        start=time.monotonic()
        audio.ensure_quiet(pid,hwnd)
        with audio.loopback(pid) as read:
            audio.ensure_quiet(pid,hwnd)
            if notify_ready:(self.data/'listen-ready.txt').write_text('ready',encoding='ascii')
            while time.monotonic()-start<seconds:
                data=read()
                if not data:continue
                mono=np.frombuffer(data,dtype=np.int16).reshape(-1,2).mean(axis=1).astype(np.int16)
                count+=len(mono)
                power=float(np.mean(mono.astype(np.float32)**2))
                energy+=power*len(mono)
                if power>30**2:
                    last_voice=count
                    voiced+=len(mono)
                if rec.AcceptWaveform(mono.tobytes()):results.append(json.loads(rec.Result()))
                if voiced>=4800 and count-last_voice>=14400:break
        results.append(json.loads(rec.FinalResult()))
        words=[word for segment in results for word in segment.get('result',[])]
        heard=' '.join(segment.get('text','') for segment in results).strip()
        return dict(transcript=heard if voiced>=4800 else '',confidence=min((w.get('conf',0) for w in words),default=0),
                    uniqueChoice=self.audio_choice(heard,options or []),
                    rms=round((energy/max(count,1))**.5,1),samples=count,source='process',
                    captureMs=round((time.monotonic()-start)*1000))

    def listen(self, seconds=3, notify_ready=False, options=None):
        import pyaudiowpatch as pa
        import vosk
        self.warm_speech()
        with pa.PyAudio() as audio:
            device=audio.get_default_wasapi_loopback()
            rate=int(device['defaultSampleRate']); channels=int(device['maxInputChannels'])
            candidates=self.qa.listening_candidates(options or []) if self.qa else []
            vocabulary=speech_vocabulary(candidates,self.speech)
            # If Vosk lacks any candidate, use its full dictionary instead of
            # silently excluding an option from recognition.
            if len(vocabulary)!=len(candidates):vocabulary=[]
            rec=vosk.KaldiRecognizer(self.speech,rate,json.dumps(vocabulary+['[unk]'])) if vocabulary else vosk.KaldiRecognizer(self.speech,rate)
            rec.SetWords(True);segments=[]
            import numpy as np
            import queue
            chunks=queue.Queue();captured=[]
            def callback(data,frame_count,time_info,status):
                chunks.put(data)
                return (None,pa.paContinue)
            with audio.open(format=pa.paInt16,channels=channels,rate=rate,input=True,
                            input_device_index=device['index'],frames_per_buffer=1024,stream_callback=callback) as stream:
                if notify_ready:(self.data/'listen-ready.txt').write_text('ready',encoding='ascii')
                deadline=time.monotonic()+seconds
                while time.monotonic()<deadline:
                    try:data=chunks.get(timeout=min(.1,max(.001,deadline-time.monotonic())))
                    except queue.Empty:continue
                    samples=np.frombuffer(data,dtype=np.int16)
                    mono=samples.reshape(-1,channels).mean(axis=1).astype(np.int16)
                    captured.append(mono)
                    if rec.AcceptWaveform(mono.tobytes()):segments.append(json.loads(rec.Result()))
            segments.append(json.loads(rec.FinalResult()))
            words=[w for s in segments for w in s.get('result',[])]
            pcm=np.concatenate(captured) if captured else np.empty(0,dtype=np.int16)
            rms=float(np.sqrt(np.mean(pcm.astype(np.float32)**2))) if len(pcm) else 0.0
            import wave
            with wave.open(str(self.data/'last-listen.wav'),'wb') as wav:
                wav.setnchannels(1);wav.setsampwidth(2);wav.setframerate(rate);wav.writeframes(pcm.tobytes())
            result=dict(transcript=' '.join(s.get('text','') for s in segments).strip(),confidence=sum(w.get('conf',0) for w in words)/max(1,len(words)),rms=round(rms,1),samples=len(pcm))
            (self.data/'last-listen.json').write_text(json.dumps(result),encoding='utf-8')
            return result

    def handle(self, req):
        op=req['op']
        if op=='reset_lesson':
            self.reset_lesson()
            self.restore_lesson(req.get('started'))
            return dict(ready=True)
        if op=='notice':return dict(plan=tutorial_confirmation(req['rows']),visible=bool(notice_context(req['rows'])))
        if op=='read': return self.read(req['path'],req.get('review') is True)
        if op=='solve':
            self.model_events=[]
            started=time.perf_counter()
            result=self.solve(req)
            if req.get('transcript'):result['heard']=req['transcript']
            result['modelEvents']=self.model_events
            result.update(solverDurationMs=round((time.perf_counter()-started)*1000,2),remoteRequests=0,remoteDurationMs=0.0)
            return result
        if op=='validate': return validate(req['plan'],req['rows'])
        if op=='record': return self.record(req)
        if op=='listen':
            seconds=req.get('seconds',3)
            if type(seconds) not in (int,float) or not 3<=seconds<=5:raise ValueError('录音时长必须在3到5秒之间')
            attempt=req.get('attempt',1)
            if type(attempt) is not int or attempt not in (1,2,3):raise ValueError('录音重试次数无效')
            if 'pid' in req:
                try:
                    return self.listen_process(req['pid'],req.get('notify_ready',False),req.get('options'),seconds,req.get('hwnd'))
                except (OSError,RuntimeError,ImportError) as exc:
                    return dict(unavailable=True,reason=str(exc))
            result=self.listen(seconds=seconds,notify_ready=req.get('notify_ready',False),options=req.get('options'))
            import shutil
            for extension in ('wav','json'):
                source=self.data/('last-listen.'+extension)
                if source.exists():shutil.copy2(source,self.data/('listen-attempt-'+str(attempt)+'.'+extension))
            return result
        if op=='warm_speech':
            self.warm_speech()
            if not getattr(self,'speech_ready',False):
                import numpy
                import vosk
                if sys.platform=='win32':import process_audio
                # Prime native recognition and the optional meaning index without opening an audio device.
                probe=vosk.KaldiRecognizer(self.speech,48000)
                probe.AcceptWaveform(bytes(9600))
                probe.FinalResult()
                if self.qa:self.qa.listening_candidates([])
                self.speech_ready=True
            return dict(ready=True)
        if op=='device_status':
            import pyaudiowpatch as pa
            audio=pa.PyAudio()
            try:
                device=audio.get_default_wasapi_loopback()
                return dict(audio=str(device.get('name','默认 WASAPI 内部播放设备')))
            finally:audio.terminate()
        if op=='resolve_audio':
            from silent_audio import resolve_current_audio
            if not audio_question(req['rows']):return dict(found=False,reason='当前不是可确认的听音选释义页面')
            options=[req['rows'][i]['text'] for i in meaning_options(req['rows'])]
            current=resolve_current_audio(options)
            if current.get('found') or current.get('diagnostics',{}).get('ambiguous_profiles'):return current
            word=self.unique_lesson_word(options)
            if not word:return current
            return dict(found=True,word=word,source='lesson-confirmed',
                        identity='lesson:'+hashlib.sha256(json.dumps([word,options]).encode()).hexdigest())
        if op=='learn_card': return self.learn_card(req['rows'])
        if op=='export_cards':return self.export_cards(req)
        if op=='status': return dict(count=self.count(),cards=self.db.execute('SELECT COUNT(*) FROM cards').fetchone()[0],questionBank=self.bank_status())
        raise ValueError('未知请求')

if __name__ == '__main__':
    sys.stdin.reconfigure(encoding='utf-8')
    sys.stdout.reconfigure(encoding='utf-8',newline='\n',write_through=True)
    svc=Service(sys.argv[1],sys.argv[2] if len(sys.argv)>2 else None)
    (svc.data/'ipc-status.txt').write_text('ready',encoding='utf-8')
    for line in sys.stdin:
        (svc.data/'ipc-status.txt').write_text('request',encoding='utf-8')
        req={}
        try:
            req=json.loads(line)
            result=dict(ok=True,**svc.handle(req))
        except Exception as exc:
            code='model-unavailable' if isinstance(exc,ModelUnavailableError) else ''
            result=dict(ok=False,error=str(exc),errorCode=code,modelEvents=getattr(svc,'model_events',[]) if isinstance(req,dict) and req.get('op')=='solve' else [])
        print(json.dumps(result,ensure_ascii=True),flush=True)
        (svc.data/'ipc-status.txt').write_text('replied',encoding='utf-8')
