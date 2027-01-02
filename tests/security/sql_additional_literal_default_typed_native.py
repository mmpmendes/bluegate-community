#!/usr/bin/env python3
"""Closed additional SQL literal DEFAULT native driver + independent full native oracle."""
import argparse
from contextlib import ExitStack
from dataclasses import dataclass
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile
from pathlib import Path
from sql_typed_default_native import TypedLab,GUARD
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_SQL_ADDITIONAL_DEFAULT_NATIVE_ONLY'
DRIVER='--additional-default-native-lab'
COLL='Latin1_General_100_CI_AS_SC'
@dataclass(frozen=True)
class Case:
    name:str
    typ:str
    literal:str
    explicit:str
    explicit2:str
    required:bool
    coll:str|None=None
    reject:bool=False
    full1:bytes|None=None
    full2:bytes|None=None

FAMILIES=(
 ('real','real','-1.25','16.5','-1.25E-30','1.25E30',None,None,None),
 ('float','float(53)','9007199254740992','-1024.125','1.25E-300','-1.25E300',None,None,None),
 ('money','money','-922337203685477.5808','0.0001','922337203685477.5807','-123.4567',None,None,None),
 ('smallmoney','smallmoney','214748.3647','-214748.3648','-214748.3647','214748.3646',None,None,None),
 ('datetime','datetime',"'1753-01-01T00:00:00.010'","'2024-02-29T23:59:59.990'","'1753-01-01T00:00:00.000'","'9999-12-31T23:59:59.997'",None,None,None),
 ('smalldatetime','smalldatetime',"'2079-06-06T23:59:00'","'1900-01-01T00:00:00'","'1900-01-01T00:01:00'","'2079-06-06T23:58:00'",None,None,None),
 ('vmax','varchar(max)',"'ASCII '') '","''","REPLICATE(CONVERT(varchar(max),'A'),9000)+'Z'","REPLICATE(CONVERT(varchar(max),'B'),9000)+'Y'",COLL,b'A'*9000+b'Z',b'B'*9000+b'Y'),
 ('nvmax','nvarchar(max)',"N'Å漢𝄞 '","N'尾'","REPLICATE(CONVERT(nvarchar(max),N'漢'),4500)+N'𝄞 '","REPLICATE(CONVERT(nvarchar(max),N'尾'),4500)+N'Å '",COLL,('漢'*4500+'𝄞 ').encode('utf-16-le'),('尾'*4500+'Å ').encode('utf-16-le')),
 ('bmax','varbinary(max)','0x00AF','0x',"CONVERT(varbinary(max),REPLICATE(CONVERT(varchar(max),'X'),9000)+'Y')","CONVERT(varbinary(max),REPLICATE(CONVERT(varchar(max),'Q'),9000)+'R')",None,b'X'*9000+b'Y',b'Q'*9000+b'R'),
)
CASES=tuple(Case('bg_ad_'+suffix+('_req' if required else '_null'),typ,req if required else null,e1,e2,required,coll,False,full1,full2)
 for suffix,typ,req,null,e1,e2,coll,full1,full2 in FAMILIES for required in (True,False))+(
 Case('bg_ad_round_real','real','0.1','-1.25','16.5',True,reject=True),
 Case('bg_ad_round_dt','datetime',"'2024-01-01T00:00:00.003'","'1753-01-01T00:00:00.000'","'9999-12-31T23:59:59.997'",True,reject=True),
 Case('bg_ad_expr','money','ABS(-7)','1.0010','-2.0020',True,reject=True),
)
CERT=re.compile(r'N|V[0-9]+:[0-9A-F]{64}')
def certificate(value):
    return 'V'+str(len(value))+':'+hashlib.sha256(value).hexdigest().upper()
def decode_chunks(lines,length):
    # Fixed bounded SQL chunks: no SQLCMD variable-column truncation can
    # masquerade as complete payload. Require exact contiguous offsets/length.
    cursor=1;data=bytearray()
    for line in lines:
        offset,hexvalue=line.split('|',1)
        assert int(offset)==cursor and re.fullmatch(r'(?:[0-9A-Fa-f]{2}){1,100}',hexvalue)
        raw=bytes.fromhex(hexvalue);assert len(raw)==min(100,length-len(data))
        data.extend(raw);cursor+=len(raw)
    assert len(data)==length
    return bytes(data)

def chunks_for_seed(lines,seed):
    # The oracle scans all rows without a WHERE on a data column, then
    # chooses the known independent synthetic seed here. SQL Server could
    # otherwise create optimizer statistics on the unrelated seed *during*
    # an observation, preventing a valid exact stats-free review.
    selected=[]
    for line in lines:
        m=re.fullmatch(r'(-?[0-9]+)\|([0-9]+)\|((?:[0-9A-Fa-f]{2})*|N)',line)
        assert m is not None
        if int(m[1])==seed:
            assert m[3] and m[3]!='N'
            selected.append(m[2]+'|'+m[3])
    return selected

class AdditionalDefaultLab(TypedLab):
    def __init__(self,h):super().__init__(h);self.cases=CASES
    def qname(self,name):
        assert name in {c.name for c in CASES}|{GUARD}
        return 'dbo.'+name
    def create_case(self,c,source):
        assert c in CASES
        defs='seed bigint NOT NULL'
        if source:defs+=f', n {c.typ}'+(' COLLATE '+c.coll if c.coll else '')+(' NOT NULL' if c.required else ' NULL')+f' CONSTRAINT DF_{c.name} DEFAULT ({c.literal})'
        return self.batch(f'CREATE TABLE {self.qname(c.name)} ({defs});')
    def insert_case(self,node,c,source):
        t=self.qname(c.name)
        statement=(f'INSERT {t}(seed,n) VALUES (91,{c.explicit}),(92,{c.explicit2});' if source else f'INSERT {t}(seed) VALUES (-7),(-7),(9);')
        self.tx(node,self.batch(statement),'COMMIT')
    @staticmethod
    def cert_expr(expr):
        binary=f'CONVERT(varbinary(max),({expr}))'
        return f"CASE WHEN ({expr}) IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(20),DATALENGTH({binary}))+':'+CONVERT(varchar(64),HASHBYTES('SHA2_256',{binary}),2) END"
    def native_cert(self,node,c,expression):
        assert expression in (c.literal,c.explicit,c.explicit2)
        expr=f'CONVERT({c.typ},{expression})'+(' COLLATE '+c.coll if c.coll else '')
        result=self.admin(node,'SELECT '+self.cert_expr(expr)+';')
        assert CERT.fullmatch(result)
        return result
    def all_rows(self,node,name):
        t=self.qname(name)
        if name==GUARD:return self.admin(node,f'SELECT id FROM {t} ORDER BY id;')
        if len(self.ordinal(node,name))==1:return self.admin(node,f'SELECT seed FROM {t} ORDER BY seed;')
        # Whole native binary bytes hashed in the engine with exact byte count.
        # Never CONVERT(varbinary(8000)) or CAST a numeric to display text.
        output=self.admin(node,f"SELECT CONVERT(varchar(30),seed)+'|'+({self.cert_expr('n')}) AS witness FROM {t} ORDER BY seed,witness;")
        assert all(re.fullmatch(r'-?[0-9]+\|(?:N|V[0-9]+:[0-9A-F]{64})',x) for x in output.splitlines())
        return output
    def chunk_query(self,c,seed,length):
        assert c.full1 is not None and isinstance(seed,int) and 0<length<=10000
        positions=','.join(f'({x})' for x in range(1,length+1,100))
        return f"SELECT CONVERT(varchar(30),t.seed)+'|'+CONVERT(varchar(20),v.pos)+'|'+COALESCE(CONVERT(varchar(200),SUBSTRING(CONVERT(varbinary(max),t.n),v.pos,100),2),'N') FROM {self.qname(c.name)} t CROSS JOIN (VALUES {positions}) v(pos) ORDER BY t.seed,v.pos;"
    def statistics_inventory(self,node,names):
        # Independent complete statistics and statistic-column inventory for
        # fixture-owned tables. This queries only native catalog views.
        assert names and all(re.fullmatch(r'[a-z0-9_]+',n) for n in names)
        terms=','.join("N'"+n+"'" for n in names)
        return self.admin(node,f"""SELECT t.name,st.stats_id,st.name,CONVERT(int,st.auto_created),CONVERT(int,st.user_created),CONVERT(int,st.no_recompute),CONVERT(int,st.has_filter),
 sc.stats_column_id,sc.column_id,c.name FROM sys.stats st JOIN sys.tables t ON t.object_id=st.object_id
 JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id
 JOIN sys.columns c ON c.object_id=sc.object_id AND c.column_id=sc.column_id
 WHERE s.name=N'dbo' AND t.name IN ({terms}) ORDER BY t.name,st.stats_id,sc.stats_column_id;""")
    def source_exact(self,node,c):
        a=self.native_cert(node,c,c.explicit);b=self.native_cert(node,c,c.explicit2)
        d=self.native_cert(node,c,c.literal)
        assert a!=d and b!=d
        self.h.check(self.all_rows(node,c.name)==f'91|{a}\n92|{b}','two distinct source fixtures use non-default exact native binary values')
        if c.full1 is not None:
            for seed,value,cert in ((91,c.full1,a),(92,c.full2,b)):
                raw=decode_chunks(chunks_for_seed(self.admin(node,self.chunk_query(c,seed,len(value))).splitlines(),seed),len(value))
                self.h.check(raw==value and certificate(raw)==cert,'full >8000 MAX source bytes independently reconstructed, no prefix/truncation')
    def historical(self,node,c,old):
        wanted=self.native_cert(node,c,c.literal) if c.required else 'N'
        rows='\n'.join(seed+'|'+wanted for seed in old.splitlines())
        return self.all_rows(node,c.name)==rows
    def future(self,node,c):
        t=self.qname(c.name);old=self.all_rows(node,c.name);cert=self.cert_expr('inserted.n')
        for mode,expr in (('omitted',c.literal),('default',c.literal),('explicit',c.explicit)):
            stmt=f'INSERT {t}(seed) OUTPUT {cert} VALUES(111);' if mode=='omitted' else f'INSERT {t}(seed,n) OUTPUT {cert} VALUES(111,'+('DEFAULT' if mode=='default' else expr)+');'
            if c.full1 is not None and mode=='explicit':
                output=self.tx(node,self.batch(stmt)+self.batch(self.chunk_query(c,111,len(c.full1))),'ROLLBACK').splitlines()
                value=decode_chunks(chunks_for_seed(output[1:],111),len(c.full1))
                self.h.check(value==c.full1 and certificate(value)==output[0]==self.native_cert(node,c,expr),'future explicit >8000 MAX complete byte reconstruction')
            else:
                self.h.check(self.tx(node,self.batch(stmt),'ROLLBACK')==self.native_cert(node,c,expr),'future '+mode+' exact independent native length/binary digest')
            self.h.check(self.all_rows(node,c.name)==old,'native future probe rolled back without changing old rows')
        stmt=f'INSERT {t}(seed,n) OUTPUT {cert} VALUES(111,NULL);'
        if c.required:self.reject(node,self.batch(stmt),OWNER,'515')
        else:self.h.check(self.tx(node,self.batch(stmt),'ROLLBACK')=='N','nullable future explicit NULL remains NULL')
        self.h.check(self.all_rows(node,c.name)==old,'future explicit NULL does not change historical data')

def run(h,cases,root,frozen,out,results,batch_snapshots):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=AdditionalDefaultLab(h);src,dst=lab.names;names=tuple(c.name for c in cases)+(GUARD,);before=inventory(h);made=False;batcher=None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_case(c,source),'COMMIT');lab.insert_case(node,c,source)
            lab.source_exact(src,c)
        h.check(lab.counter(src)==lab.counter(dst)=='12','independent live allocator witness before native operations')
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if batch_snapshots:
            from native_snapshot_batch import SnapshotBatcher
            batcher=SnapshotBatcher(lab);lab.state_columns=batcher
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independently restored old native catalog/rows/counter and distinct source')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',n,h.NETS[0])) for n in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                start=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,c.name);identity=lab.table_identity(dst,c.name);physical=lab.physical(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
                h.check(old.splitlines()==['-7','-7','9'],'native target duplicate old seeds, not source rows')
                params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'table':c.name,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectRejected':c.reject}
                result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=260)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(c.name+'-driver.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines())
                h.check(result.returncode==0 and count==(3 if c.reject else 6),c.name+' exact actual closed typed native driver proof count')
                if c.reject:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' native rejected scope never mutates target')
                else:
                    h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.ordinal(dst,c.name)==lab.ordinal(src,c.name) and lab.table_identity(dst,c.name)==identity and lab.physical(dst,c.name)==physical,'exact native definition/type/codepage/ordinal/default and physical table identity')
                    h.check(lab.historical(dst,c,old),'old duplicate historical tuples, required exact native literal / nullable NULL')
                    lab.future(dst,c)
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1] and lab.counter(dst)=='12','unselected native metadata/ACL/data/allocator intact')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and lab.counter(src)==lab.counter(backup)=='12','source and physically independent restored original exact')
                results.append({'case':c.name,'driverPassLines':count,'harnessChecks':h.N-start,'expectedRejected':c.reject,'driverLogSha256':sha(log)})
    finally:
        if batcher is not None:(out/'snapshot-batching.json').write_text(json.dumps(batcher.receipt(),indent=2)+'\n')
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed additional typed DEFAULT selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-sql-additional-default-native-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];failure=None
    try:run(h,cases,root,frozen,out,results,a.batch_snapshots)
    except Exception as e:failure=type(e).__name__;raise
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'failure':failure,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed actual typed additional DEFAULT native proof only; no normal Web admission'}
        if (out/'snapshot-batching.json').exists():receipt['snapshotBatching']=json.loads((out/'snapshot-batching.json').read_text())
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
