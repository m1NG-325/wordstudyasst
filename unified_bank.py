"""Read-only runtime matching for the unified Q+A bank; no network or AI calls."""
import hashlib
import json
from pathlib import Path
import re
import sqlite3
import unicodedata

POS_NAMES={'noun':'n','verb':'v','adjective':'adj','adverb':'adv',
           'preposition':'prep','pronoun':'pron','conjunction':'conj',
           'interjection':'interj','determiner':'det','numeral':'num',
           'article':'art','auxiliary':'aux','vt':'v','vi':'v','a':'adj'}
POS_PREFIX=re.compile(r'^(adjective|adverb|preposition|pronoun|conjunction|interjection|determiner|numeral|article|auxiliary|noun|verb|adj|adv|prep|pron|conj|interj|det|num|art|aux|modal|vt|vi|n|v|a)\.?(?=\s|[\u4e00-\u9fff])\s*',re.I)


def context_key(text):
    text=unicodedata.normalize('NFKC',text or '').casefold().replace('’',"'")
    return ' '.join(re.findall(r"[^\W_]+(?:'[^\W_]+)*",text,re.UNICODE))


def meaning_key(text):
    text=text.strip()
    match=POS_PREFIX.match(text)
    pos=''
    if match:
        pos=POS_NAMES.get(match[1].lower(),match[1].lower())
        text=text[match.end():]
    text=re.sub(r'（[^）]*）|\([^)]*\)','',text)
    return pos,frozenset(context_key(v) for v in re.split('[;；,，、/]',text) if context_key(v))


def meanings_equal(first,second):
    a,x=meaning_key(first);b,y=meaning_key(second)
    return bool(x and y) and not (a and b and a!=b) and x==y


def collocation_contains(phrase,word,option):
    normalized=context_key(phrase)
    tokens=set(normalized.split())
    def present(value):
        value=value.casefold().strip()
        if re.fullmatch("[a-z]+(?:[- ][a-z]+)+",value):
            return ' '+context_key(value)+' ' in ' '+normalized+' '
        forms={value}
        if value=='antenna':forms.add('antennae')
        if re.fullmatch('[a-z]{3,}',value):
            forms.add(value+'s')
            if value.endswith('e'):
                forms.update((value+'d',value[:-1]+'ing'))
            elif value.endswith('y') and value[-2] not in 'aeiou':
                forms.update((value[:-1]+'ied',value+'ing'))
            else:
                forms.update((value+'ed',value+'ing'))
            if value.endswith(('s','x','z','ch','sh')):forms.add(value+'es')
            if value.endswith('y') and value[-2] not in 'aeiou':forms.add(value[:-1]+'ies')
        return bool(forms & tokens)
    return present(word) and present(option)


class UnifiedBank:
    def __init__(self,path):
        self.path=Path(path).resolve()
        self.db=sqlite3.connect(self.path.as_uri()+'?mode=ro',uri=True)
        try:
            self.db.execute('PRAGMA query_only=ON')
            self.db.execute('PRAGMA trusted_schema=OFF')
            self.summary=json.loads(self.db.execute("SELECT value FROM metadata WHERE key='summary'").fetchone()[0])
            if self.summary.get('format')!='wordstudy-unified-qa-v1':raise ValueError('不支持的统一题库格式')
            count=self.db.execute('SELECT COUNT(*) FROM questions').fetchone()[0]
            if count<=0 or count!=self.summary.get('questionAnswerPairs'):raise ValueError('统一题库数量校验失败')
            self.db.execute('SELECT stem_key,target_key,translation_key,fixed_key FROM corpus_lookup LIMIT 0')
            self.db.execute('SELECT question_key,priority,answer_json,kind,word,verification FROM questions LIMIT 0')
            self.count=count
        except Exception:
            self.db.close()
            raise

    def close(self):self.db.close()

    def status(self):
        return dict(loaded=True,path=str(self.path),pairs=self.count,
                    sourceCounts=self.summary.get('byOrigin',{}),unverifiedAnswersEnabled=False)

    def context_meanings(self,stem,target):
        matches=list(self.db.execute('''SELECT DISTINCT c.target_key,q.answer FROM corpus_lookup c
            JOIN questions q ON q.id=c.meaning_question_id WHERE c.stem_key=? AND q.priority>=2''',
            (context_key(stem),)))
        if target:matches=[row for row in matches if row[0]==context_key(target)]
        elif len({row[0] for row in matches})!=1:return []
        return sorted({answer for _,answer in matches})

    def word_meanings(self,word):
        return [r[0] for r in self.db.execute('''SELECT DISTINCT answer FROM questions
            WHERE word=? AND kind='meaning-in-context' AND priority>=2''',(word.casefold(),))]

    def listening_candidates(self,options):
        # Include every visible meaning, so the recognizer cannot be biased by
        # the subset of cards previously learned on this particular computer.
        if not hasattr(self,'_listening_words'):
            self._listening_words={}
            for word,meaning in self.db.execute("SELECT DISTINCT word,answer FROM questions WHERE kind='meaning-in-context' AND priority>=2"):
                self._listening_words.setdefault(meaning_key(meaning),set()).add(word)
        groups=[self._listening_words.get(meaning_key(option),set()) for option in options]
        return sorted(set().union(*groups)) if groups and all(groups) else []

    def fill_answers(self,fixed,chinese,prefix,length):
        result=set()
        for (raw,) in self.db.execute('''SELECT DISTINCT c.targets_json FROM corpus_lookup c
            JOIN questions q ON q.id=c.fill_question_id WHERE c.translation_key=? AND c.fixed_key=? AND q.priority>=2''',
            (context_key(chinese),context_key(fixed))):
            targets=json.loads(raw)
            if len(targets)==1:
                word=targets[0].casefold()
                if word.startswith(prefix) and (length is None or len(word)==length):result.add(word)
        return result

    def definition_fill(self,chinese,prefix,length):
        # Existing (word,kind) index limits this to the prompted prefix.
        return {word for word,meaning in self.db.execute('''SELECT DISTINCT word,answer FROM questions
            WHERE word>=? AND word<? AND kind='meaning-in-context' AND priority>=2''',(prefix,prefix+'{'))
            if (length is None or len(word)==length) and meanings_equal(chinese,meaning)}

    def phrases(self,chinese):
        return [r[0] for r in self.db.execute('''SELECT DISTINCT c.stem FROM corpus_lookup c
            JOIN questions q ON q.id=c.meaning_question_id WHERE c.translation_key=? AND q.priority>=2''',
            (context_key(chinese),))]

    def collocations(self,word):
        return [r[0] for r in self.db.execute('''SELECT DISTINCT c.stem FROM questions q
            JOIN corpus_lookup c ON c.meaning_question_id=q.id
            WHERE q.word=? AND q.kind='meaning-in-context' AND q.priority>=2
              AND c.corpus_kind IN ('usage_infos','phrases_infos')''',(word.casefold(),))]

    def confirmed(self,rows):
        prompt='\n'.join(r['text'] for r in rows if r['text'].strip() not in ('返回','提交','跳过'))
        normalized=' '.join(unicodedata.normalize('NFKC',prompt).casefold().split())
        for kind in ('observed-choice','fill-blank','sentence-order'):
            identity=[kind,normalized,'',[]]
            encoded=json.dumps(identity,ensure_ascii=False,sort_keys=True,separators=(',',':'))
            key=hashlib.sha256(encoded.encode()).hexdigest()
            for answer,verification in self.db.execute('''SELECT answer_json,verification FROM questions
                WHERE question_key=? AND priority>=3''',(key,)):
                yield kind,json.loads(answer),verification


def answer_page(bank,rows,service,transcript,page_key,meaning_options,sentence_page,collocation_page,phrase_order):
    """Return a unique, validated action candidate, or let the original solver run."""
    options=meaning_options(rows)
    rejected=service.rejected_choices(rows,transcript)
    def compact(text):return ''.join(c for c in text.casefold() if c.isalnum())
    wrong_feedback=[json.loads(p[0]) for p in service.db.execute(
        "SELECT payload FROM evidence WHERE key=? AND outcome='wrong'",(page_key,))]
    wrong_fills={p.get('text','').casefold() for p in wrong_feedback if p.get('kind')=='fill'}
    wrong_orders={tuple(compact(t) for t in p.get('targets',[])) for p in wrong_feedback if p.get('kind')=='sentence'}
    def result(kind,ids,text='',reason=''):
        return dict(kind=kind,ids=ids,text=text,reason='统一题库：'+reason)
    fields=[i for i,r in enumerate(rows) if r.get('editable')]
    if not fields:fields=[i for i,r in enumerate(rows) if r.get('inputHint')]
    # Match actual feedback-confirmed full pages, excluding unverified public data.
    confirmed=[]
    for kind,answers,verification in bank.confirmed(rows):
        if kind=='fill-blank':
            if len(fields)==1 and len(answers)==1 and answers[0].casefold() not in wrong_fills:
                confirmed.append(result('fill',fields,answers[0],'已确认完整题面'))
        else:
            ids=[]
            for answer in answers:
                matches=[i for i,r in enumerate(rows) if r['text'].strip()==answer.strip()]
                if len(matches)!=1:break
                ids+=matches
            else:
                if kind=='observed-choice' and len(ids)==1 and compact(rows[ids[0]]['text']) not in rejected:
                    confirmed.append(result('choice',ids,reason='已确认完整题面'))
                elif kind=='sentence-order' and ids and tuple(compact(rows[i]['text']) for i in ids) not in wrong_orders:
                    confirmed.append(result('sentence',ids,reason='已确认完整题面'))
    if confirmed:
        unique={(v['kind'],tuple(v['ids']),v['text']) for v in confirmed}
        if len(unique)==1:return confirmed[0]
    if len(options)>=3:
        before=rows[:min(options)]
        stem=' '.join(r['text'] for r in before if re.search('[A-Za-z0-9]',r['text']) or re.fullmatch(r'\W+',r['text']))
        target=' '.join(r['text'] for r in before if r.get('marked'))
        meanings=bank.word_meanings(transcript.strip()) if transcript else bank.context_meanings(stem,target)
        if not transcript and not meanings and len(re.findall(r"[A-Za-z]+",stem))==1:meanings=bank.word_meanings(stem.strip())
        hits=[i for i in options if compact(rows[i]['text']) not in rejected
              and any(meanings_equal(rows[i]['text'],m) for m in meanings)]
        if len(hits)==1:return result('choice',hits,reason='完整语境及唯一释义选项匹配')
    if len(fields)==1 and any(r['text'].strip()=='提交' for r in rows):
        field=fields[0];hint=rows[field]['text'].strip().casefold()
        match=re.match('[a-z]+',hint)
        if match:
            prefix=match[0];blanks=len(re.findall('[-_－—﹣]',hint));length=len(prefix)+blanks if blanks else None
            fixed=' '.join(r['text'] for i,r in enumerate(rows) if i!=field and re.fullmatch(r"[A-Za-z' .,…!?;:—-]+",r['text'].strip()) and re.search('[A-Za-z]',r['text']))
            chinese=[r['text'] for r in rows if re.search('[\u4e00-\u9fff]',r['text']) and r['text'].strip() not in ('返回','提交','跳过')]
            answers=set()
            for text in chinese:
                answers.update(bank.fill_answers(fixed,text,prefix,length))
                if not fixed:answers.update(bank.definition_fill(text,prefix,length))
            answers={a for a in answers if re.fullmatch(r"[a-z][a-z'-]{0,39}",a) and a not in wrong_fills}
            if len(answers)==1:return result('fill',[field],answers.pop(),'中文、固定英文、前缀及长度匹配')
    page=sentence_page(rows)
    if page:
        orders=set()
        for phrase in bank.phrases(page['translation']):
            order=phrase_order(phrase.replace('{','').replace('}',''),rows,page['options'])
            if not order or len(order)<2:continue
            # The underline detector can miss a short article or a wrapped
            # line. Override an undercount only with a complete grid match.
            if page['slots'] is not None and len(order)!=page['slots']:
                if not page['slots']<len(order)==len(page['options']):continue
            if tuple(compact(rows[i]['text']) for i in order) not in wrong_orders:
                orders.add(tuple(order))
        if len(orders)==1:return result('sentence',list(orders.pop()),reason='中文提示及全部所选词块顺序匹配')
    page=collocation_page(rows)
    if page and page['needed']>0 and page['remaining']>0:
        memory=dict(service.db.execute('SELECT option,outcome FROM collocations WHERE word=?',(page['word'],)))
        phrases=bank.collocations(page['word'])
        for i in page['options']:
            option=rows[i]['text'].strip().casefold()
            if rows[i].get('marked') or memory.get(''.join(c for c in option if c.isalnum()))=='wrong':continue
            if any(len(context_key(p).split())<=8 and collocation_contains(p,page['word'],option) for p in phrases):
                return result('collocation',[i],reason='官方短搭配原文包含目标词与选项')
    return None
