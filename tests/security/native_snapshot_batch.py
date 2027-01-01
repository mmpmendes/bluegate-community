"""Opt-in test-only batching of exact fixed fixture read snapshots.

Test-only; optional fixture integration, never used by the product. A plan is acquired from the
original read-only oracle, then replayed only if every query/endpoint/database
and call order is exactly the same. A changed shape demands a new proof.
"""
from dataclasses import dataclass
import hashlib
import re
import secrets
import time

class BatchPlanChanged(RuntimeError):pass
class UnsafeSnapshotQuery(BatchPlanChanged):pass

@dataclass(frozen=True)
class Query:
    node:str
    db:str
    sql:str
    def __post_init__(self):
        assert self.node and self.db and self.sql

@dataclass(frozen=True)
class SnapshotPlan:
    queries:tuple
    def __post_init__(self):
        assert self.queries and len(self.queries)<=512
        assert len({q.node for q in self.queries})==1,'one owned endpoint at a time'
    @property
    def endpoint(self):
        assert len({q.db for q in self.queries})==1
        return self.queries[0].node,self.queries[0].db

# Static fixture query safety; this is not a generic SQL parser or a product
# admission mechanism. Reject a conservatively broad set of mutations,
# including sequence advancement, SELECT INTO and explicit transaction syntax.
_BANNED=re.compile(r'\b(?:INSERT|UPDATE|DELETE|MERGE|ALTER|DROP|CREATE|TRUNCATE|GRANT|REVOKE|EXEC|EXECUTE|CALL|DO|COPY|INTO|NEXTVAL|SETVAL|SET_CONFIG|PG_ADVISORY_LOCK|PG_TERMINATE_BACKEND|DBCC|KILL|SHUTDOWN|BACKUP|RESTORE|BEGIN|COMMIT|ROLLBACK)\b',re.I)
_LITERAL=re.compile(r"'(?:''|[^'])*'|\[(?:\]\]|[^\]])*\]|\"(?:\"\"|[^\"])*\"|--[^\n]*|/\*.*?\*/",re.S)
def readonly(q):
    masked=_LITERAL.sub('?',q)
    if _BANNED.search(masked):return False
    # Only the known fixture SELECT/CTE/local variable/guard and session
    # formatting statements; no arbitrary connection/session commands.
    for part in re.split(r';|(?im:^\s*GO\s*$)',masked):
        s=part.strip()
        if not s:continue
        if re.match(r'^(?:SELECT\b|WITH\b|DECLARE\s+@|IF\s+@\w+\s+IS\s+NULL\s+THROW\b)',s,re.I):continue
        if re.fullmatch(r'SET\s+(?:NOCOUNT\s+ON|TIME\s+ZONE\s+\?|search_path\s+TO\s+pg_catalog)',s,re.I):continue
        return False
    return True

def marker(token,index,side):
    assert re.fullmatch('[0-9a-f]{24}',token) and side in ('BEGIN','END') and 0<=index<512
    return f'BG_SNAP_{token}_{index:03d}_{side}'

def frame(engine,plan,token):
    assert engine in ('SqlServer','PostgreSql') and all(readonly(q.sql) for q in plan.queries)
    segments=[]
    for i,q in enumerate(plan.queries):
        a,b=(marker(token,i,x) for x in ('BEGIN','END'))
        assert a not in q.sql and b not in q.sql
        if engine=='SqlServer':
            # GO scopes DECLARE exactly like original individual sqlcmd calls.
            # NOCOUNT remains the same as Lab.admin query mode.
            segments.append(f"SET NOCOUNT ON;\nSELECT N'{a}';\nGO\n{q.sql.rstrip()}\nGO\nSELECT N'{b}';\nGO")
        else:
            # Reset formatting state from a preceding query; each one is
            # separately read-only and pinned search_path, like Lab.admin.
            sql=q.sql.rstrip()
            if not sql.endswith(';'):sql+=';'
            segments.append(f"RESET ALL; SET search_path TO pg_catalog; SELECT '{a}';\nBEGIN READ ONLY;\n{sql}\nCOMMIT;\nSELECT '{b}';")
    return '\n'.join(segments)+'\n'

def parse(output,plan,token):
    expected=[marker(token,i,s) for i in range(len(plan.queries)) for s in ('BEGIN','END')]
    marker_set=set(expected);seen=[];values=[];buf=[];inside=False
    for line in output.split('\n'):
        match=line.strip()
        if match in marker_set:
            if len(seen)>=len(expected) or match!=expected[len(seen)]:raise BatchPlanChanged('snapshot delimiter missing, duplicated or reordered')
            seen.append(match)
            if match.endswith('_BEGIN'):
                if inside:raise BatchPlanChanged('nested snapshot delimiter')
                inside=True;buf=[]
            else:
                if not inside:raise BatchPlanChanged('unexpected snapshot end delimiter')
                # h.cmd's individual query output is .strip(); preserve all
                # other characters/lines, empty values and duplicates.
                values.append('\n'.join(buf).strip());inside=False
        elif inside:buf.append(line)
        elif line.strip():raise BatchPlanChanged('unframed snapshot output')
    if seen!=expected or inside or len(values)!=len(plan.queries):raise BatchPlanChanged('snapshot batch truncated or incomplete')
    return tuple(values)

def read_batch(lab,plan,token=None):
    groups={}
    for i,q in enumerate(plan.queries):groups.setdefault((q.node,q.db),[]).append((i,q))
    result=[None]*len(plan.queries)
    for (node,db),indexed in groups.items():
        current=SnapshotPlan(tuple(q for _,q in indexed))
        delimiter=token or secrets.token_hex(12)
        values=parse(lab.admin(node,frame(lab.engine,current,delimiter),db=db),current,delimiter)
        for (i,_),v in zip(indexed,values):result[i]=v
    assert all(isinstance(x,str) for x in result)
    return tuple(result)

def capture_sequential(lab,callback):
    """Record exact existing oracle query strings and outputs once."""
    original=lab.admin;queries=[];values=[]
    def observe(node,statement,query=True,db='dbcmp'):
        if not query or not readonly(statement):raise UnsafeSnapshotQuery('only original fixed read-only fixture queries')
        result=original(node,statement,query=query,db=db)
        assert isinstance(result,str)
        queries.append(Query(node,db,statement));values.append(result)
        return result
    lab.admin=observe
    try:result=callback()
    finally:lab.admin=original
    return SnapshotPlan(tuple(queries)),tuple(values),result

def replay(lab,callback,plan,values):
    assert len(values)==len(plan.queries)
    original=lab.admin;index=0
    def cached(node,statement,query=True,db='dbcmp'):
        nonlocal index
        if not query or index>=len(values) or Query(node,db,statement)!=plan.queries[index]:
            raise BatchPlanChanged('fixture query plan changed; acquire and prove a new plan')
        value=values[index];index+=1;return value
    lab.admin=cached
    try:result=callback()
    finally:lab.admin=original
    if index!=len(values):raise BatchPlanChanged('fixture skipped original snapshot query')
    return result

def prove(lab,callback):
    """One real representative opt-in proof; no mutation during comparison.

    Returns audited plan only after exact underlying query output bytes AND
    full original oracle object are equal. Future batching calls may use
    replay/read_batch with this plan; a changed query is rejected.
    """
    start=time.monotonic();plan,original,result=capture_sequential(lab,callback);sequential=time.monotonic()-start
    start=time.monotonic();values=read_batch(lab,plan);batched=time.monotonic()-start
    if values!=original or replay(lab,callback,plan,values)!=result:
        raise BatchPlanChanged('batch bytes or reconstructed native oracle differ')
    def digest(values):
        h=hashlib.sha256()
        for v in values:
            data=v.encode('utf-8');h.update(len(data).to_bytes(8,'big'));h.update(data)
        return h.hexdigest()
    return plan,{'queryCount':len(plan.queries),'sequentialCalls':len(plan.queries),'batchedCalls':len({(q.node,q.db) for q in plan.queries}),
                 'sequentialSeconds':sequential,'batchedSeconds':batched,'exactOutputSha256':digest(values),'byteAndOracleEqual':True}


class SnapshotBatcher:
    """Optional exact state_columns accelerator for a *quiescent owned lab*.

    Every endpoint+table-shape gets a real sequential sample and a fresh
    batched sample, with exact raw outputs and reconstructed oracle equal.
    Only the static query plan survives between calls, never data. An observed
    dynamic query change triggers new proof. If framing/byte proof fails,
    disable batching for that endpoint/key; keep the exact sequential oracle.
    The callback must have no external mutations or concurrent callers.
    """
    def __init__(self,lab,callback=None):
        self.lab=lab;self.original=callback or lab.state_columns
        self.plans={};self.disabled=set();self.active=False
        self.stats={'enabled':True,'snapshots':0,'proofs':0,'provedQueries':0,'replays':0,'shapeChanges':0,'fallbacks':0,
                    'unsupportedPlans':0,'exactSequentialEquivalentCalls':0,'actualAdminCalls':0,
                    'sequentialAdminCalls':0,'batchedAdminCalls':0,'sequentialAdminSeconds':0.0,'batchedAdminSeconds':0.0,
                    'proofReceipts':[]}
    def receipt(self):
        # No query text, result data, endpoint names or credentials. Hashes
        # of exact proof outputs are retained as receipts, not cached bytes.
        return {**self.stats,'enabled':True,'disabledKeys':len(self.disabled),
                'observedSavedAdminCalls':self.stats['exactSequentialEquivalentCalls']-self.stats['actualAdminCalls']}
    def __call__(self,node,names):
        key=(node,tuple(names));lab=self.lab
        if self.active:raise AssertionError('snapshot batching requires a single quiescent caller')
        if hasattr(lab,'names') and hasattr(lab,'restore_name'):
            assert node in (*lab.names,lab.restore_name),'only fixture-owned endpoints'
        self.active=True;self.stats['snapshots']+=1
        actual=lab.admin;phase='sequential'
        def counted(n,sql,query=True,db='dbcmp'):
            if n!=node or not query:raise UnsafeSnapshotQuery('snapshot must use one read-only owned endpoint')
            t=time.monotonic();self.stats['actualAdminCalls']+=1;self.stats[phase+'AdminCalls']+=1
            try:return actual(n,sql,query=query,db=db)
            finally:self.stats[phase+'AdminSeconds']+=time.monotonic()-t
        lab.admin=counted
        callback=lambda:self.original(node,key[1])
        def original_fallback():
            nonlocal phase
            phase='sequential';before=self.stats['actualAdminCalls'];result=callback()
            self.stats['exactSequentialEquivalentCalls']+=self.stats['actualAdminCalls']-before
            return result
        try:
            if key in self.disabled:
                self.stats['fallbacks']+=1
                return original_fallback()
            previous=self.plans.get(key)
            if previous is not None:
                phase='batched'
                try:
                    values=read_batch(lab,previous)
                    result=replay(lab,callback,previous,values)
                    self.stats['replays']+=1
                    self.stats['exactSequentialEquivalentCalls']+=len(previous.queries)
                    return result
                except BatchPlanChanged:
                    # Fresh catalog observations can change the downstream
                    # SELECT column list. Do not trust the obsolete oracle.
                    self.stats['shapeChanges']+=1;self.plans.pop(key)
                except RuntimeError:
                    # The former read-only SELECT may no longer exist after
                    # the intended DDL. A fresh exact sequential proof decides
                    # eligibility; never reuse failed/partial batch values.
                    self.stats['shapeChanges']+=1;self.plans.pop(key)
            phase='sequential';start=time.monotonic()
            try:plan,original,result=capture_sequential(lab,callback)
            except UnsafeSnapshotQuery:
                self.disabled.add(key);self.stats['unsupportedPlans']+=1;self.stats['fallbacks']+=1
                return original_fallback()
            elapsed=time.monotonic()-start
            self.stats['exactSequentialEquivalentCalls']+=len(plan.queries)
            # If the previously qualified SQL shape itself failed without a
            # changed query, don't keep retrying the same broken frame.
            if previous is not None and plan==previous:
                self.disabled.add(key);self.stats['fallbacks']+=1
                return result
            phase='batched';start=time.monotonic()
            try:
                values=read_batch(lab,plan)
                if values!=original or replay(lab,callback,plan,values)!=result:
                    raise BatchPlanChanged('batch bytes or original oracle differ')
            except (BatchPlanChanged,RuntimeError):
                # Sequential result was read in the same quiescent interval.
                # Proven original is retained; no unverified batch data used.
                self.disabled.add(key);self.stats['fallbacks']+=1
                return result
            self.plans[key]=plan;self.stats['proofs']+=1;self.stats['provedQueries']+=len(plan.queries)
            digest=hashlib.sha256()
            for value in values:
                raw=value.encode('utf-8');digest.update(len(raw).to_bytes(8,'big'));digest.update(raw)
            role='owned'
            if hasattr(lab,'names') and hasattr(lab,'restore_name'):
                role='source' if node==lab.names[0] else 'target' if node==lab.names[1] else 'restore'
            shape=hashlib.sha256()
            for q in plan.queries:
                for field in (q.db,q.sql):
                    raw=field.encode('utf-8');shape.update(len(raw).to_bytes(8,'big'));shape.update(raw)
            self.stats['proofReceipts'].append({'endpointRole':role,'tableCount':len(key[1]),'queryPlanSha256':shape.hexdigest(),'queryCount':len(plan.queries),
                'batchCalls':len({(q.node,q.db) for q in plan.queries}),'sequentialSeconds':elapsed,
                'batchedSeconds':time.monotonic()-start,'exactOutputSha256':digest.hexdigest(),'byteAndOracleEqual':True})
            return result
        finally:
            lab.admin=actual;self.active=False
