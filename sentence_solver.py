"""Order visible phrase tiles, including distinct copies of repeated words."""
import json,re,time
from collections import Counter


def solve(service,req,rows,key,page):
    from worker import norm,validate
    def visible_order(text):
        tokens=re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",text.lower())
        def visit(rest,order):
            if not rest:return order if len(order)==page['slots'] else None
            if len(order)>=page['slots']:return None
            for i in page['options']:
                chunk=re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",rows[i]['text'].lower())
                if i not in order and chunk and rest[:len(chunk)]==chunk:
                    found=visit(rest[len(chunk):],order+[i])
                    if found is not None:return found
            return None
        return visit(tokens,[])
    def audited_infer(request,prompt,schema,limit):
        result=service.infer(request,prompt,schema,limit)
        if not hasattr(service,'sentence_failures'):service.sentence_failures={}
        service.sentence_failures[key]=result
        while len(service.sentence_failures)>64:service.sentence_failures.pop(next(iter(service.sentence_failures)))
        with (service.data/'sentence-model.jsonl').open('a',encoding='utf-8') as stream:
            stream.write(json.dumps(dict(at=time.time(),key=key,translation=page['translation'],prompt=prompt,response=result,retry=req.get('retry',0)),ensure_ascii=False)+'\n')
        return result

    candidates=page['options']
    object_placeholder=bool(re.search(r'(?:给|使|让|替|向|为|对|把|将|与|和).{0,2}某[人物事]',page['translation']))
    first_candidates=[i for i in candidates if not (object_placeholder and rows[i]['text'].strip().lower() in ('somebody','someone','something','sb','sth'))]
    rejected=[]
    for payload in service.wrong_payloads(key):
        previous=json.loads(payload)
        if previous.get('kind')=='sentence':rejected.append(' '.join(previous.get('targets',[])))
    rejected_orders={norm(value) for value in rejected}

    def missing_comparison_tile(phrase):
        # For adjective clues and a complete five-tile comparison, the model
        # can collapse the two copies of "as" into an "as a ..." phrase.
        # Retain its adjective/noun pair and map each "as" to a different tile.
        clue=page['translation'].strip()
        if page['slots']!=5 or len(candidates)!=5 or not clue.endswith('的') or re.search('作为|当作|身为',clue):return None
        match=re.fullmatch(r'as (a|an) ([a-z]+) ([a-z]+)',phrase.strip().casefold())
        if not match:return None
        article,adjective,noun=match.groups()
        if {adjective,noun}&{'a','an','the','as','and','or','of','to','in','on','at','for','with','by','is','be'}:return None
        words=['as',adjective,'as',article,noun]
        if Counter(words)!=Counter(rows[i]['text'].strip().casefold() for i in candidates):return None
        phrase=' '.join(words)
        return visible_order(phrase) if norm(phrase) not in rejected_orders else None

    if page['slots'] is None:
        # An enum keeps the original tiles intact, including plural forms.
        # An unmeasured blank count is not the total number of visible tiles.
        tiles=[rows[i]['text'].strip() for i in candidates]
        prompt=('Chinese meaning: '+page['translation']+'\nTiles: '+', '.join(tiles)+
                '\nChoose and arrange exact tiles into one short English expression. Omit unrelated tiles. '
                'Output {"words":["first tile","next tile"]} in order.')
        if rejected:prompt+='\nRejected orders: '+' | '.join(rejected)
        if req.get('retry'):prompt+='\nRecheck the meaning and grammatical word order; return an empty list if uncertain.'
        schema=dict(type='object',properties=dict(words=dict(type='array',items=dict(type='string',enum=list(dict.fromkeys(tiles))),
            maxItems=len(tiles),uniqueItems=True)),required=['words'],additionalProperties=False)
        result=audited_infer(req,prompt,schema,100)
        words=result.get('words') if isinstance(result,dict) else None
        if (isinstance(words,list) and 2<=len(words)<=len(tiles) and all(isinstance(w,str) and tiles.count(w)==1 for w in words)
                and len(set(words))==len(words)):
            remaining=[w for w in tiles if w not in words]
            # For the instrument pattern "用…", retain the single visible
            # object placeholder if the model omitted only that tile from
            # a verb + with + material construction.
            if (page['translation'].strip().startswith('用') and len(remaining)==1
                    and remaining[0].casefold() in ('somebody','someone','something','sb','sth')
                    and len(words)>=4 and words[1].casefold()=='with' and re.fullmatch(r'[A-Za-z]+',words[0])):
                words=words[:1]+remaining+words[1:]
            order=[candidates[tiles.index(w)] for w in words]
            if (order[0] in first_candidates and words[-1].casefold() not in ('a','an','the')
                    and norm(' '.join(words)) not in {norm(v) for v in rejected}):
                return dict(validate(dict(kind='sentence',ids=order,reason='按中文提示排列可见词块'),rows),source='model-unverified',key=key)
        return dict(kind='unknown',ids=[],reason='已识别词块排序，但未确认完整短语，未提交',key=key)
    prompt='英文词块排序题。选择并排列恰好'+str(page['slots'])+'个词块构成英文短语。可能有干扰词，不必全选，每个词块最多用一次。不得添加词。中文提示：'+page['translation']+'。候选词块：'+', '.join(rows[i]['text'] for i in candidates)+'。输出 JSON {"phrase":"完整英文短语"}，允许连字符。已判错的顺序：'+', '.join(rejected)
    if object_placeholder:prompt+='。中文中的某人/某物是宾语，somebody/something 不应放在主语位置，必须保留并放在合适的动词或介词之后。'
    if req.get('retry'):prompt+='。这是重新识别后的第'+str(req['retry'])+'次重试。之前失败原因：'+str(req.get('last_error',''))+'。上次输出：'+json.dumps(getattr(service,'sentence_failures',{}).get(key),ensure_ascii=False)+'。必须重新考虑现有词块。'
    base_prompt=prompt
    deadline=time.monotonic()+20
    def sentence_infer(prompt,schema,limit):
        remaining=deadline-time.monotonic()
        if remaining<=0:raise ValueError('组句纠错已达到20秒时限，已暂停')
        return audited_infer(dict(req,timeout=min(req.get('timeout',8),remaining)),prompt,schema,limit)
    schema=dict(type='object',properties=dict(phrase=dict(type='string',maxLength=150)),required=['phrase'],additionalProperties=False)
    for attempt in range(3):
        response=sentence_infer(prompt,schema,65)
        direct=response.get('ids')
        if isinstance(direct,list) and len(direct)==page['slots'] and all(type(i) is int and i in candidates for i in direct) and len(set(direct))==len(direct):
            if direct[0] in first_candidates and rows[direct[-1]]['text'].strip().lower() not in ('a','an','the') and norm(' '.join(rows[i]['text'] for i in direct)) not in [norm(v) for v in rejected]:
                return dict(validate(dict(kind='sentence',ids=direct),rows),source='model-unverified',key=key)
        phrase=response.get('phrase','')
        if not isinstance(phrase,str):phrase=''
        comparison=missing_comparison_tile(phrase)
        if comparison:
            return dict(validate(dict(kind='sentence',ids=comparison,reason='按 as…as 比较结构补齐第二张可见 as 词块'),rows),source='model-unverified',key=key)
        tokens=re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",phrase.lower());ordered=[]
        while tokens:
            matches=[(i,re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",rows[i]['text'].lower())) for i in candidates if i not in ordered]
            matches=[(i,v) for i,v in matches if v and tokens[:len(v)]==v]
            if len(matches)!=1:break
            i,chunk=matches[0];ordered.append(i);tokens=tokens[len(chunk):]
        if tokens:
            exact=visible_order(phrase)
            if exact:ordered=exact;tokens=[]
            known={token for i in candidates for token in re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",rows[i]['text'].lower())}
            removed=[token for token in re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",phrase.lower()) if token not in known and token in ('to','that','a','an','the','somebody','someone','something','do')]
            if removed:
                filtered=' '.join(token for token in re.findall("[A-Za-z]+(?:'[A-Za-z]+)?",phrase.lower()) if not (token not in known and token in removed))
                repaired=visible_order(filtered)
                if repaired and len(repaired)==page['slots']:
                    ordered=repaired;tokens=[]
            if tokens:
                prompt=base_prompt+'。上次输出包含题面没有的词：'+phrase+'。只使用屏幕现有词块，不得补充 to 等缺失词。'
                continue
        if len(ordered)==page['slots']:
            if ordered[0] not in first_candidates:
                prompt=base_prompt+'。刚才把宾语占位词误放在开头：'+phrase+'。必须改正词序，不要把宾语当主语。'
                continue
            repeated=norm(' '.join(rows[i]['text'] for i in ordered)) in [norm(v) for v in rejected]
            terminal_article=rows[ordered[-1]]['text'].strip().lower() in ('a','an','the')
            if not repeated and not terminal_article:break
            movable=[i for i in ordered if rows[i]['text'].strip().lower() in ('a','an','the')]
            if len(movable)==1:
                ordered.remove(movable[0]);phrase=' '.join(rows[i]['text'] for i in ordered)
            else:
                prompt=base_prompt+'。你刚才再次给出了已判错词序或句尾冠词：'+phrase+'。必须更正语法并返回另一种词序，不得重复。'
                continue
        articles=[i for i in candidates if i not in ordered and rows[i]['text'].strip().lower() in ('a','an','the')]
        if len(ordered)==page['slots']-1 and len(articles)==1:
            article=rows[articles[0]]['text'].strip()
            # An inserted article needs a following word; never leave it at the end.
            positions=[position for position in range(len(ordered)) if norm(' '.join(rows[i]['text'] for i in ordered[:position]+[articles[0]]+ordered[position:])) not in [norm(v) for v in rejected]]
            if not positions:break
            alternatives=[' '.join(rows[i]['text'] for i in ordered[:position]+[articles[0]]+ordered[position:]) for position in positions]
            gapPrompt='Insert the required English article "'+article+'" into "'+phrase+'". Chinese meaning: '+page['translation']+'. Return {"position":N}, where 0 is before the first word, 1 is after the first word, etc. Choose natural English grammar from: '+json.dumps(dict(zip(positions,alternatives)),ensure_ascii=False)+'. Never use these rejected orders: '+', '.join(rejected)
            gapSchema=dict(type='object',properties=dict(position=dict(type='integer',enum=positions)),required=['position'],additionalProperties=False)
            position=positions[0] if len(positions)==1 else sentence_infer(gapPrompt,gapSchema,15).get('position',-1)
            if type(position) is int and position in positions:
                ordered.insert(position,articles[0]);break
            prompt=base_prompt+'。必须包含冠词并遵循英文语法，避开所有已判错顺序。'
            continue
        if page['slots']!=len(candidates):
            selection_prompt='英文词块排序纠错。中文提示：'+page['translation']+'。必须按语法顺序选出恰好'+str(page['slots'])+'个词块，不能遗漏 somebody/something 等占位词。候选编号：'+json.dumps({i:rows[i]['text'] for i in candidates},ensure_ascii=False)+'。之前的输出缺少词块：'+phrase+'。返回 {"ids":[按顺序排列的候选编号]}。已判错词序：'+', '.join(rejected)
            selection_schema=dict(type='object',properties=dict(ids=dict(type='array',items=dict(type='integer',enum=candidates),minItems=page['slots'],maxItems=page['slots'],uniqueItems=True)),required=['ids'],additionalProperties=False)
            if object_placeholder:
                import math,itertools
                if math.perm(len(candidates),page['slots'])<=512:
                    allowed=[list(order) for order in itertools.permutations(candidates,page['slots']) if order[0] in first_candidates
                             and rows[order[-1]]['text'].strip().lower() not in ('a','an','the')
                             and norm(' '.join(rows[i]['text'] for i in order)) not in [norm(v) for v in rejected]]
                    if not allowed:break
                    selection_schema['properties']['ids']['enum']=allowed
                selection_prompt+='。somebody/something 在本题是宾语，禁止把它放在开头。'
            selected=sentence_infer(selection_prompt,selection_schema,65).get('ids',[])
            if (isinstance(selected,list) and len(selected)==page['slots'] and all(type(i) is int and i in candidates for i in selected) and len(set(selected))==len(selected)
                and selected[0] in first_candidates
                and rows[selected[-1]]['text'].strip().lower() not in ('a','an','the')
                and norm(' '.join(rows[i]['text'] for i in selected)) not in [norm(v) for v in rejected]):
                ordered=selected;break
            prompt=base_prompt+'。上次输出词块不足，必须恰好选择指定数量，包含中文提示需要的占位词。'
            continue
        missing=[rows[i]['text'] for i in candidates if i not in ordered]
        prompt='Fix the incomplete English phrase "'+phrase+'". You MUST insert these missing words: '+', '.join(missing)+'. Keep every existing word. Return {"phrase":"complete phrase"}.'
    if tokens:return dict(kind='unknown',ids=[],reason='模型组句包含无法对应现有词块的内容',key=key)
    if len(ordered)!=page['slots']:return dict(kind='unknown',ids=[],reason='组句词块数量与空位不一致',key=key)
    if norm(' '.join(rows[i]['text'] for i in ordered)) in [norm(v) for v in rejected]:return dict(kind='unknown',ids=[],reason='模型重复了已判错词序',key=key)
    return dict(validate(dict(kind='sentence',ids=ordered),rows),source='model-unverified',key=key)
