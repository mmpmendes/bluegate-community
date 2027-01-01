"""Opt-in test-only batching of exact fixed fixture read snapshots.

Not wired into existing fixtures or any product. A plan is acquired from the
original read-only oracle, then replayed only if every query/endpoint/database
and call order is exactly the same. A changed shape demands a new proof.
"""
from dataclasses import dataclass
import hashlib
import re
import secrets
import time

class BatchPlanChanged(RuntimeError):pass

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
        assert query and readonly(statement),'only original fixed read-only fixture queries'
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
