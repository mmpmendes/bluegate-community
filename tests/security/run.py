#!/usr/bin/env python3
"""Defensive fixtures only: own randomly named disposable DB containers/networks.
Never use real databases or existing container names. No secrets in outputs."""
import http.cookiejar, json, os, pathlib, secrets, select, signal, socket, subprocess, tempfile, time, urllib.error, urllib.request
from contextlib import contextmanager
if __name__=="__main__" and os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED")!="1":
    raise SystemExit("Review the local synthetic lab images and their terms first; set BLUEGATE_LAB_TERMS_ACCEPTED=1 only if you accept them for this development/test run.")
ROOT=pathlib.Path(__file__).resolve().parents[2]
DOTNET=pathlib.Path(os.environ["DB_SECURITY_DOTNET"])
APP=pathlib.Path(os.environ.get("DB_SECURITY_APP",str(ROOT/"src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll"))).resolve()
HARNESS=ROOT/"tests/DbCompare.Data.Tests/bin/Release/net10.0/DbCompare.Data.Tests.dll"
PG_CHECK_OBSERVER_HARNESS=ROOT/"tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll"
LAB="bluegate-sec-"+secrets.token_hex(5)
NETS=[LAB+"-net",LAB+"-alias"]
PASSWORD="Synth!8a"+secrets.token_hex(18)
READ="SynthR!8a"+secrets.token_hex(18)
WRITE="SynthW!8a"+secrets.token_hex(18)
LABEL="bluegate.security="+LAB
PG_IMAGE="postgres@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325"
SQL_IMAGE="mcr.microsoft.com/mssql/server@sha256:aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff"
N=0
def check(ok,msg):
    global N
    assert ok,msg
    N+=1;print(f"PASS {N} {msg}",flush=True)
def cmd(args,**kw):
    try:return subprocess.run(args,check=True,text=True,capture_output=True,**kw).stdout.strip()
    except subprocess.CalledProcessError as e:
        # Never expose fixture credentials or connection strings.
        error=(e.stderr or e.stdout or "").replace(PASSWORD,"[redacted]").replace(READ,"[redacted]").replace(WRITE,"[redacted]")
        raise RuntimeError("fixture command failed: "+error[:1500]+" ... "+error[-500:]) from None
def check_comparison_observer_probe(phase,source,target,check,on_open=None):
    args=[str(DOTNET),str(PG_CHECK_OBSERVER_HARNESS),"--check-comparison-observer-lab"]
    request=json.dumps({"phase":phase,"source":source,"target":target})
    if phase=="normal":
        if on_open is not None:raise RuntimeError("Unexpected CHECK observer callback")
        return json.loads(cmd(args,input=request+"\n",timeout=55))
    if phase!="permission" or on_open is None:raise RuntimeError("Invalid CHECK observer phase")
    p=subprocess.Popen(args,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
    try:
        p.stdin.write(request+"\n");p.stdin.flush()
        if not select.select([p.stdout],[],[],25)[0] or p.stdout.readline().strip()!="CHECK_OBSERVER_CONNECTIONS_OPEN":
            raise RuntimeError("CHECK observer connection readiness failed")
        check(True,"CHECK observer connection opened before synthetic revocation")
        on_open()
        p.stdin.write("CHECK_OBSERVER_PRIVILEGE_REVOKED\n");p.stdin.flush()
        output,error=p.communicate(timeout=55)
        if p.returncode!=0:
            safe=(error or "").replace(PASSWORD,"[redacted]").replace(READ,"[redacted]").replace(WRITE,"[redacted]")
            raise RuntimeError("CHECK observer permission driver failed: "+safe[:500])
        return json.loads(output)
    finally:
        if p.poll() is None:
            p.terminate()
            try:p.communicate(timeout=5)
            except subprocess.TimeoutExpired:p.kill();p.communicate(timeout=5)
def assert_own(name):
    assert cmd(["docker","inspect",name,"--format",'{{index .Config.Labels "bluegate.security"}}'])==LAB
def freeport():
    with socket.socket() as s:s.bind(("127.0.0.1",0));return s.getsockname()[1]
def cleanup_container(name):
    try:assert_own(name);cmd(["docker","rm","-f","-v",name])
    except Exception:pass
def waitfor(fn,seconds=120):
    until=time.monotonic()+seconds
    while time.monotonic()<until:
        try:
            if x:=fn():return x
        except (RuntimeError, OSError):pass
        time.sleep(.5)
    raise RuntimeError("fixture timeout")
def dbcmd(engine,name,statement,database="dbcmp",query=False,observed_interface=False):
    assert_own(name)
    if engine=="PostgreSql":
        args=["docker","exec","-i",name,"psql","-X","-v","ON_ERROR_STOP=1","-U","postgres","-d",database]
        if query:args+=["-Atq"]
        return cmd(args,input=statement)
    server="127.0.0.1,1433"
    if observed_interface:
        import ipaddress
        ip=cmd(["docker","inspect",name,"--format","{{(index .NetworkSettings.Networks \""+NETS[0]+"\").IPAddress}}"])
        assert ipaddress.ip_address(ip).is_private
        server=ip+",1433"
    args=["docker","exec","-i","-e","SQLCMDPASSWORD",name,"/opt/mssql-tools18/bin/sqlcmd","-S",server,"-U","sa","-C","-b","-d",database]
    if query:args+=["-h","-1","-W"]
    return cmd(args,input=statement,env={**os.environ,"SQLCMDPASSWORD":PASSWORD})
@contextmanager
def lab_actor(engine,name):
    # Interactive administrative session belongs only to our labelled lab.
    assert_own(name)
    pg=engine=="PostgreSql"
    args=(["docker","exec","-i",name,"psql","-X","-q","-t","-A","-U","postgres","-d","dbcmp"] if pg else
          ["docker","exec","-i","-e","SQLCMDPASSWORD",name,"/opt/mssql-tools18/bin/sqlcmd","-S","127.0.0.1,1433","-U","sa","-C","-b","-d","dbcmp","-h","-1","-W"])
    p=subprocess.Popen(args,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,env={**os.environ,"SQLCMDPASSWORD":PASSWORD})
    class Actor:
        buffered=b""
        def send(self,script):
            p.stdin.write(script.encode());p.stdin.flush()
        def until(self,marker,seconds=10):
            marker=marker.encode();deadline=time.monotonic()+seconds
            while marker not in self.buffered:
                timeout=deadline-time.monotonic()
                if timeout<=0 or not select.select([p.stdout],[],[],timeout)[0]:raise RuntimeError("Fixture actor timeout")
                data=os.read(p.stdout.fileno(),4096)
                if not data:raise RuntimeError("Fixture actor exited")
                self.buffered+=data
            before,_,self.buffered=self.buffered.partition(marker)
            return before.decode(errors="replace")
    try:yield Actor()
    finally:
        if p.poll() is None:
            p.terminate()
            try:p.wait(timeout=5)
            except subprocess.TimeoutExpired:p.kill();p.wait(timeout=5)
def connection(engine,port,user,password):
    if engine=="PostgreSql":return f"Host=127.0.0.1;Port={port};Database=dbcmp;Username={user};Password={password};SSL Mode=Disable;Timeout=5"
    return f"Server=127.0.0.1,{port};Database=dbcmp;User Id={user};Password={password};Encrypt=true;TrustServerCertificate=true;Connect Timeout=5"
def launch(engine,side):
    name=LAB+"-"+engine.lower()+"-"+side
    pg=engine=="PostgreSql";remote=5432 if pg else 1433
    env={**os.environ,"POSTGRES_PASSWORD":PASSWORD,"MSSQL_SA_PASSWORD":PASSWORD}
    args=["docker","run","-d","--rm","--name",name,"--network",NETS[0],"--label",LABEL,"--memory","1g" if pg else "3g","--cpus","1" if pg else "2"]
    args+=["-e","POSTGRES_PASSWORD","-e","POSTGRES_DB=dbcmp",PG_IMAGE] if pg else ["-e","ACCEPT_EULA=Y","-e","MSSQL_PID=Developer","-e","MSSQL_SA_PASSWORD",SQL_IMAGE]
    cmd(args,env=env);assert_own(name)
    waitfor(lambda:dbcmd(engine,name,"SELECT 1;\n",database="dbcmp" if pg else "master",query=True))
    return name,0
def pg_fixture(name,src):
    dbcmd("PostgreSql",name,f"""
CREATE ROLE dbcmp_reader LOGIN PASSWORD '{READ}';
CREATE ROLE dbcmp_writer LOGIN PASSWORD '{WRITE}';
REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;
CREATE TABLE public.cascade_parent(id int PRIMARY KEY, code int UNIQUE, label text);
CREATE TABLE public.cascade_child(id int PRIMARY KEY, code int REFERENCES public.cascade_parent(code) ON DELETE CASCADE ON UPDATE CASCADE);
ALTER TABLE public.cascade_child ENABLE ROW LEVEL SECURITY;
CREATE POLICY invisible_child ON public.cascade_child FOR SELECT TO dbcmp_reader,dbcmp_writer USING (false);
CREATE TABLE public.restrict_parent(id int PRIMARY KEY);
CREATE TABLE public.restrict_child(id int PRIMARY KEY, pid int REFERENCES public.restrict_parent(id) ON DELETE RESTRICT);
ALTER TABLE public.restrict_child ENABLE ROW LEVEL SECURITY;
CREATE POLICY invisible_restrict_child ON public.restrict_child FOR SELECT TO dbcmp_reader,dbcmp_writer USING (false);
INSERT INTO public.cascade_parent VALUES (1,{20 if src else 10},'{ "new" if src else "old"}');
{"" if src else "INSERT INTO public.cascade_parent VALUES (2,30,'hidden child'); INSERT INTO public.cascade_child VALUES (1,10),(2,30); INSERT INTO public.restrict_parent VALUES (2); INSERT INTO public.restrict_child VALUES (1,2);"}
GRANT SELECT ON ALL TABLES IN SCHEMA public TO dbcmp_reader,dbcmp_writer;
GRANT UPDATE,DELETE ON public.cascade_parent,public.restrict_parent TO dbcmp_writer;
""")
def sql_fixture(name,src):
    dbcmd("SqlServer",name,f"""
CREATE DATABASE dbcmp;
GO
ALTER DATABASE dbcmp SET ALLOW_SNAPSHOT_ISOLATION ON;
GO
CREATE LOGIN dbcmp_reader WITH PASSWORD='{READ}',CHECK_POLICY=OFF;
CREATE LOGIN dbcmp_lowreader WITH PASSWORD='{READ}',CHECK_POLICY=OFF;
CREATE LOGIN dbcmp_writer WITH PASSWORD='{WRITE}',CHECK_POLICY=OFF;
CREATE LOGIN dbcmp_lowwriter WITH PASSWORD='{WRITE}',CHECK_POLICY=OFF;
GRANT VIEW ANY DEFINITION TO dbcmp_reader;
GRANT VIEW ANY DEFINITION TO dbcmp_writer;
GO
USE dbcmp;
CREATE USER dbcmp_reader FOR LOGIN dbcmp_reader;
CREATE USER dbcmp_lowreader FOR LOGIN dbcmp_lowreader;
CREATE USER dbcmp_writer FOR LOGIN dbcmp_writer;
CREATE USER dbcmp_lowwriter FOR LOGIN dbcmp_lowwriter;
GRANT SELECT,VIEW DEFINITION TO dbcmp_reader,dbcmp_lowreader,dbcmp_writer,dbcmp_lowwriter;
CREATE TABLE dbo.ddl_probe(id int PRIMARY KEY{", approved int NULL" if src else ""});
CREATE TABLE dbo.ddl_ui(id int PRIMARY KEY{", approved int NULL" if src else ""});
CREATE TABLE dbo.audit_probe(id int NOT NULL);
GRANT ALTER ON dbo.ddl_probe TO dbcmp_writer,dbcmp_lowwriter;
GRANT SELECT ON OBJECT::sys.sql_expression_dependencies TO dbcmp_writer,dbcmp_lowwriter;
GO
""",database="master")
class Api:
    def __init__(self,url):
        self.url=url;self.op=urllib.request.build_opener(urllib.request.ProxyHandler({}),urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
        self.token="";status,self.session=self.req("session");assert status==200;self.token=self.session["token"]
    def req(self,path,body=None):
        headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":self.token}
        if body is not None:headers["Content-Type"]="application/json"
        req=urllib.request.Request(self.url+"/api/"+path,data=None if body is None else json.dumps(body).encode(),headers=headers)
        try:
            with self.op.open(req,timeout=10) as r:
                raw=r.read();return r.status,json.loads(raw) if raw and "json" in r.headers.get("Content-Type","") else None
        except urllib.error.HTTPError as e:
            return e.code,json.loads(e.read() or b"{}")
    def wait(self):
        return waitfor(lambda:(lambda x:x if x["state"]!="running" else None)(self.req("status")[1]))
    def connect(self,engine,src,dst):
        status,_=self.req("connect",{"engine":engine,"source":src,"target":dst,"localLab":True});check(status==200,engine+" fixture connections")
    def compare(self,mode,body=None):
        check(self.req(mode+"/compare",body or {})[0]==202,"comparison accepted")
        status=self.wait();check(status["state"]=="complete","comparison complete");return status
    def review(self,mode,selected,destructive=False):
        check(self.req("preview",{"mode":mode,"selected":selected,"includeDependencies":True,"allowDestructive":destructive})[0]==202,"preview accepted")
        status=self.wait();check(status["state"]=="complete","preview completed")
        return self.req("review")[1]
    def apply(self,r,writer,expected):
        status,_=self.req("apply",{"revisionId":r["revisionId"],"reviewHash":r["reviewHash"],"planHash":r["planHash"],"confirmation":r["confirmation"],"destructiveConfirmation":r.get("destructiveConfirmation"),"reviewed":True,"backupConfirmed":True,"maintenanceConfirmed":True,"writer":writer})
        if expected=="export-only":check(status==409,"export-only apply rejected");return None
        check(status==202,"apply accepted")
        outcome=self.wait()["applyOutcome"]
        if outcome["state"]!=expected:
            # Keep test failures diagnosable without printing raw driver messages or secrets.
            import re
            state=outcome.get("state");code=outcome.get("code")
            state=state if state in {"committed","rejected","rolled_back","unknown"} else "unrecognised"
            code=code if isinstance(code,str) and re.fullmatch(r"[a-zA-Z0-9_:]{1,128}",code) else "redacted"
            print(f"DIAGNOSTIC terminal expected={expected} actual={state} code={code}",flush=True)
        check(outcome["state"]==expected,"apply terminal "+expected);return outcome
    def assert_consumed(self,r,writer):
        status,error=self.req("apply",{"revisionId":r["revisionId"],"reviewHash":r["reviewHash"],"planHash":r["planHash"],"confirmation":r["confirmation"],"destructiveConfirmation":r.get("destructiveConfirmation"),"reviewed":True,"backupConfirmed":True,"maintenanceConfirmed":True,"writer":writer})
        check(status==409 and error.get("code")=="approval_invalid","consumed revision cannot be submitted again")
    def data_rows(self,table):
        self.compare("data",{"schema":"public","table":table,"allowLockingRead":True})
        return self.req("data/page?filter=Different&after=0&limit=100")[1]["rows"]
    def ddl_review(self):
        self.compare("ddl")
        rows=self.req("ddl/page?filter=Different&offset=0&limit=100&search=ddl_probe")[1]["rows"]
        ids=[x["row"]["differenceId"] for x in rows if x.get("detail") and x["detail"].get("exportable") and x["row"]["key"]["kind"]=="Column" and x["row"]["key"]["name"]=="approved"]
        # Exportable property may be named selectable; use exact column identity with a difference.
        if not ids:ids=[x["row"]["differenceId"] for x in rows if x.get("detail") and x["row"]["key"]["kind"]=="Column" and x["row"]["key"]["name"]=="approved"]
        assert len(ids)==1,"fixture column selection not unique"
        return self.review("ddl",ids)
    def close(self):check(self.req("close",{})[0]==200,"session closed")
def run_pg(api,engine,src,dst,ports):
    sr,dr=ports;api.connect(engine,connection(engine,sr,"dbcmp_reader",READ),connection(engine,dr,"dbcmp_reader",READ))
    rows=api.data_rows("cascade_parent")
    target=next(r for r in rows if r["state"]=="TargetOnly")
    r=api.review("data",[target["id"]],True);check(not r["eligible"] and "cascade" in r["reason"].lower(),"hidden child ON DELETE CASCADE export-only")
    api.apply(r,connection(engine,dr,"dbcmp_writer",WRITE),"export-only")
    modified=next(r for r in rows if r["state"]=="Different")
    col=next(c for c in modified["changes"] if c["column"]=="code")
    r=api.review("data",[col["id"]]);check(not r["eligible"] and "cascade" in r["reason"].lower(),"hidden child ON UPDATE CASCADE export-only")
    api.apply(r,connection(engine,dr,"dbcmp_writer",WRITE),"export-only")
    rows=api.data_rows("restrict_parent");r=api.review("data",[rows[0]["id"]],True)
    check(not r["eligible"] and "row security" in r["reason"].lower(),"restrictive FK with RLS child export-only")
    api.apply(r,connection(engine,dr,"dbcmp_writer",WRITE),"export-only")
    rows=api.data_rows("cascade_parent");modified=next(r for r in rows if r["state"]=="Different")
    r=api.review("data",[next(c["id"] for c in modified["changes"] if c["column"]=="label")]);check(r["eligible"],"unrelated cell remains eligible")
    api.apply(r,connection(engine,dr,"dbcmp_writer",WRITE),"committed")
    check(dbcmd(engine,dst,"SELECT string_agg(code::text,',' ORDER BY id) FROM public.cascade_child;\n",query=True)=="10,30","independent admin sees both hidden child rows unchanged")
    check(dbcmd(engine,dst,"SELECT count(*) FROM public.restrict_child;\n",query=True)=="1","independent restrictive child unchanged")
    check(dbcmd(engine,dst,"SELECT label FROM public.cascade_parent WHERE id=1;\n",query=True)=="new","only selected parent label updated")
    rows=api.data_rows("cascade_parent");modified=next(r for r in rows if r["state"]=="Different")
    r=api.review("data",[next(c["id"] for c in modified["changes"] if c["column"]=="code")])
    check("WARNING: FK cascade" in api.req("preview")[1]["script"],"manual SQL explicitly warns of unselected FK effects")
    check(api.req("export/sql?hash="+r["planHash"])[0]==200,"fresh SQL export available")
    time.sleep(31)
    for endpoint in ("preview","review","export/sql?hash="+r["planHash"],"export/plan?hash="+r["planHash"]):
        status,error=api.req(endpoint);check(status==409 and error["code"]=="approval_expired","expired "+endpoint.split("?")[0]+" refused at API")
    api.close()
def run_sql(api,engine,src,dst,ports):
    sr,dr=ports;reader=connection(engine,dr,"dbcmp_reader",READ);writer=connection(engine,dr,"dbcmp_writer",WRITE)
    api.connect(engine,connection(engine,sr,"dbcmp_reader",READ),connection(engine,dr,"dbcmp_lowreader",READ))
    r=api.ddl_review();check(not r["eligible"] and "visibility" in r["reason"].lower(),"DDL preview with unproven server metadata export-only")
    api.apply(r,writer,"export-only")
    api.connect(engine,connection(engine,sr,"dbcmp_reader",READ),reader)
    r=api.ddl_review();check(r["eligible"],"DDL positive preview with proven metadata")
    lowwriter=connection(engine,dr,"dbcmp_lowwriter",WRITE)
    o=api.apply(r,lowwriter,"rejected");check("ddl_trigger_visibility" in o["code"],"actual writer missing server metadata rejected")
    api.assert_consumed(r,lowwriter)
    # Server trigger appears after approved preview; it cannot execute even if
    # ordinary database catalogue fingerprint is unchanged.
    r=api.ddl_review();check(r["eligible"],"preview before server trigger added")
    dbcmd(engine,dst,"CREATE TRIGGER bluegate_sec_ddl ON ALL SERVER FOR ALTER_TABLE AS BEGIN SET NOCOUNT ON; INSERT dbcmp.dbo.audit_probe VALUES(1); END;\nGO\n",database="master")
    o=api.apply(r,writer,"rejected");check("ddl_triggers" in o["code"],"new server-scoped trigger caught at actual writer")
    api.assert_consumed(r,writer)
    r=api.ddl_review();check(not r["eligible"] and "trigger" in r["reason"].lower(),"existing server trigger prevents eligible review")
    api.apply(r,writer,"export-only")
    check(dbcmd(engine,dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.audit_probe;\n",query=True)=="0","server trigger never fired")
    check(dbcmd(engine,dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.ddl_probe') AND name='approved';\n",query=True)=="0","unapproved DDL never modified table")
    dbcmd(engine,dst,"DROP TRIGGER bluegate_sec_ddl ON ALL SERVER;\nGO\n",database="master")
    r=api.ddl_review();check(r["eligible"],"safe DDL re-enabled after trigger removed")
    # Fixture writer has only DB metadata/ALTER and scoped SELECT, not sysadmin.
    api.apply(r,writer,"committed")
    api.assert_consumed(r,writer)
    check(dbcmd(engine,dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.ddl_probe') AND name='approved';\n",query=True)=="1","selected nullable column committed")
    api.close()
@contextmanager
def relay_endpoint(engine,name,network):
    assert_own(name)
    ip=cmd(["docker","inspect",name,"--format","{{(index .NetworkSettings.Networks \""+network+"\").IPAddress}}"])
    import ipaddress; assert ipaddress.ip_address(ip).is_private
    port=freeport();remote=5432 if engine=="PostgreSql" else 1433
    relay=subprocess.Popen(["socat",f"TCP-LISTEN:{port},bind=127.0.0.1,reuseaddr,fork",f"TCP:{ip}:{remote}"],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,start_new_session=True)
    try:
        waitfor(lambda:socket.create_connection(("127.0.0.1",port),1).close() is None,10)
        yield port
    finally:
        os.killpg(relay.pid,signal.SIGTERM);relay.wait(timeout=5)
def dual_alias(engine,name,mainport):
    assert_own(name);cmd(["docker","network","connect",NETS[1],name])
    try:
        with relay_endpoint(engine,name,NETS[1]) as port:
            fixture_env={**os.environ,"DB_SECURITY_ENGINE":engine,"DB_SECURITY_FIRST":connection(engine,mainport,"dbcmp_reader",READ),"DB_SECURITY_SECOND":connection(engine,port,"dbcmp_reader",READ),"DB_SECURITY_EXPECT":"same_database"}
            output=cmd([str(DOTNET),str(HARNESS),"--audit-identity-lab"],env=fixture_env)
            print(output,flush=True);check("Real aliased same database rejected (same_database)" in output,"real dual-interface alias gate "+engine)
            if engine=="PostgreSql":
                dbcmd(engine,name,"REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM dbcmp_reader;\n")
                try:
                    output=cmd([str(DOTNET),str(HARNESS),"--audit-identity-lab"],env={**fixture_env,"DB_SECURITY_EXPECT":"identity_indeterminate"})
                    print(output,flush=True);check("Real aliased same database rejected (identity_indeterminate)" in output,"real PG insufficient cluster visibility fail-closed")
                finally:dbcmd(engine,name,"GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader;\n")
    finally:
        cmd(["docker","network","disconnect",NETS[1],name])
def main():
    pg_check_observer_only=os.environ.get("BLUEGATE_PG_CHECK_COMPARISONS_OBSERVER_ONLY")=="1"
    if pg_check_observer_only and not PG_CHECK_OBSERVER_HARNESS.is_file():
        raise SystemExit("Compile the exact PostgreSQL CHECK observer driver before starting the disposable lab")
    # No pulls: require existing approved pinned lab images.
    for image in (PG_IMAGE,SQL_IMAGE):cmd(["docker","image","inspect",image])
    for net in NETS:cmd(["docker","network","create","--label",LABEL,net])
    try:
        with tempfile.TemporaryDirectory(prefix="bluegate-sec-",dir=os.environ.get("DB_SECURITY_TMP","/tmp")) as path:
            port=freeport()
            env={**os.environ,"DBCOMPARE_WEB_PORT":str(port),"DBCOMPARE_WEB_CONTAINER":"0","DBCOMPARE_WEB_LOCAL_LAB":"1","DBCOMPARE_REVIEW_SECONDS":"30","DBCOMPARE_WEB_WORK":path}
            with open(path+"/web.log","w+") as log:
                proc=subprocess.Popen([str(DOTNET),str(APP)],cwd=ROOT/"src/DbCompare.Web",env=env,stdout=log,stderr=log)
                try:
                    api_url=f"http://127.0.0.1:{port}"
                    waitfor(lambda:urllib.request.urlopen(api_url,timeout=2).status==200,20)
                    catalog_only=os.environ.get("BLUEGATE_CATALOG_P1_ONLY")=="1"
                    modules_only=os.environ.get("BLUEGATE_SQL_MODULES_ONLY")=="1"
                    enum_only=os.environ.get("BLUEGATE_PG_ENUM_ONLY")=="1"
                    routine_only=os.environ.get("BLUEGATE_PG_ROUTINE_ONLY")=="1"
                    relaxation_only=os.environ.get("BLUEGATE_SQL_RELAXATION_ONLY")=="1"
                    enum_auto_only=os.environ.get("BLUEGATE_PG_ENUM_AUTO_ONLY")=="1"
                    schema_auto_only=os.environ.get("BLUEGATE_SCHEMA_AUTO_ONLY")=="1"
                    extended_only=os.environ.get("BLUEGATE_EXTENDED_TABLE_ONLY")=="1"
                    pg_index_auto_only=os.environ.get("BLUEGATE_PG_INDEX_AUTO_ONLY")=="1"
                    pg_unique_index_only=os.environ.get("BLUEGATE_PG_UNIQUE_INDEX_AUTO_ONLY")=="1"
                    pg_check_only=os.environ.get("BLUEGATE_PG_CHECK_AUTO_ONLY")=="1"
                    pg_default_only=os.environ.get("BLUEGATE_PG_DEFAULT_AUTO_ONLY")=="1"
                    pg_nullability_only=os.environ.get("BLUEGATE_PG_NULLABILITY_AUTO_ONLY")=="1"
                    pg_view_only=os.environ.get("BLUEGATE_PG_VIEW_AUTO_ONLY")=="1"
                    pg_unique_only=os.environ.get("BLUEGATE_PG_UNIQUE_AUTO_ONLY")=="1"
                    pg_primary_only=os.environ.get("BLUEGATE_PG_PRIMARY_AUTO_ONLY")=="1"
                    pg_fk_only=os.environ.get("BLUEGATE_PG_FK_AUTO_ONLY")=="1"
                    pg_fk_pk_only=os.environ.get("BLUEGATE_PG_FK_PK_AUTO_ONLY")=="1"
                    pg_fk_index_only=os.environ.get("BLUEGATE_PG_FK_INDEX_AUTO_ONLY")=="1"
                    index_auto_only=os.environ.get("BLUEGATE_INDEX_AUTO_ONLY")=="1"
                    sql_unique_index_only=os.environ.get("BLUEGATE_SQL_UNIQUE_INDEX_ONLY")=="1"
                    sql_unique_guid_only=os.environ.get("BLUEGATE_SQL_UNIQUE_GUID_ONLY")=="1"
                    sql_unique_composite_only=os.environ.get("BLUEGATE_SQL_UNIQUE_COMPOSITE_ONLY")=="1"
                    sql_existing_default_only=os.environ.get("BLUEGATE_SQL_EXISTING_DEFAULT_ENGINE_ONLY")=="1"
                    sql_existing_default_typed_only=os.environ.get("BLUEGATE_SQL_EXISTING_DEFAULT_TYPED_ONLY")=="1"
                    sql_existing_default_apply_only=os.environ.get("BLUEGATE_SQL_EXISTING_DEFAULT_APPLY_ONLY")=="1"
                    pg_schema_auto_only=os.environ.get("BLUEGATE_PG_SCHEMA_AUTO_ONLY")=="1"
                    relation_only=os.environ.get("BLUEGATE_DML_RELATION_IDENTITY_ONLY")=="1"
                    relation_engine=os.environ.get("BLUEGATE_DML_IDENTITY_ENGINE","")
                    if relation_engine not in ("", "PostgreSql", "SqlServer") or relation_engine and not relation_only:
                        raise ValueError("BLUEGATE_DML_IDENTITY_ENGINE requires the relation identity selector and PostgreSql or SqlServer")
                    if sum((catalog_only,modules_only,enum_only,enum_auto_only,schema_auto_only,extended_only,index_auto_only,pg_index_auto_only,pg_unique_index_only,pg_schema_auto_only,routine_only,relaxation_only,pg_check_only,pg_check_observer_only,pg_default_only,pg_nullability_only,pg_view_only,pg_unique_only,pg_primary_only,pg_fk_only,pg_fk_pk_only,pg_fk_index_only,sql_unique_index_only,sql_unique_composite_only,sql_unique_guid_only,sql_existing_default_only,sql_existing_default_typed_only,sql_existing_default_apply_only,relation_only))>1:raise ValueError("Select exactly one optional fixture mode")
                    for engine in ((relation_engine,) if relation_only and relation_engine else ("PostgreSql",) if enum_only or enum_auto_only or pg_index_auto_only or pg_unique_index_only or pg_schema_auto_only or routine_only or pg_check_only or pg_check_observer_only or pg_default_only or pg_nullability_only or pg_view_only or pg_unique_only or pg_primary_only or pg_fk_only or pg_fk_pk_only or pg_fk_index_only else ("SqlServer",) if catalog_only or modules_only or schema_auto_only or extended_only or index_auto_only or relaxation_only or sql_unique_index_only or sql_unique_composite_only or sql_unique_guid_only or sql_existing_default_only or sql_existing_default_typed_only or sql_existing_default_apply_only else ("PostgreSql","SqlServer")):
                        names=[LAB+"-"+engine.lower()+"-"+side for side in ("src","dst")]
                        try:
                            src,sr=launch(engine,"src");dst,dr=launch(engine,"dst")
                            for name,side in ((src,True),(dst,False)):
                                (pg_fixture if engine=="PostgreSql" else sql_fixture)(name,side)
                            # Use host-local relays to each exact container interface.
                            with relay_endpoint(engine,src,NETS[0]) as sr, relay_endpoint(engine,dst,NETS[0]) as dr:
                                if pg_check_observer_only:
                                    import pg_check_comparison_observer
                                    sread=connection(engine,sr,"dbcmp_reader",READ);tread=connection(engine,dr,"dbcmp_reader",READ)
                                    pg_check_comparison_observer.run(src=src,dst=dst,dbcmd=dbcmd,check=check,
                                        probe=lambda phase,on_open=None:check_comparison_observer_probe(phase,sread,tread,check,on_open))
                                    continue
                                if relation_only:
                                    import dml_relation_identity
                                    dml_relation_identity.run(engine=engine,api_url=api_url,api_type=Api,src=src,dst=dst,
                                        source_connection=connection(engine,sr,"dbcmp_reader",READ),target_connection=connection(engine,dr,"dbcmp_reader",READ),
                                        writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),dbcmd=dbcmd,check=check,actor=lambda:lab_actor(engine,dst),
                                        identity_probe=lambda:cmd([str(DOTNET),str(HARNESS),"--relation-identity-unavailable-lab"],
                                            env={**os.environ,"DB_SECURITY_ENGINE":engine,"DB_SECURITY_FIRST":connection(engine,dr,"dbcmp_reader",READ)}))
                                    continue
                                if routine_only:
                                    import pg_routines
                                    def routine_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_routine_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ)})
                                        print(output,flush=True);check("PASS PG routine UI" in output,"PG routine browser workflow")
                                    pg_routines.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),dbcmd=dbcmd,check=check,browser=routine_browser)
                                    continue
                                if relaxation_only:
                                    import catalog_nullability
                                    # Synthetic setup only: a separate authenticated positive writer
                                    # already has the native ALTER, SELECT and UPDATE rights. The
                                    # normal dbcmp_writer remains the ALTER-only negative control.
                                    for side in (src,dst):
                                        dbcmd(engine,side,f"CREATE LOGIN dbcmp_tightenwriter WITH PASSWORD='{WRITE}',CHECK_POLICY=OFF; GRANT VIEW ANY DEFINITION TO dbcmp_tightenwriter;",database="master")
                                        dbcmd(engine,side,"CREATE USER dbcmp_tightenwriter FOR LOGIN dbcmp_tightenwriter; GRANT SELECT, VIEW DEFINITION, ALTER, UPDATE TO dbcmp_tightenwriter; GRANT SELECT ON OBJECT::sys.sql_expression_dependencies TO dbcmp_tightenwriter; GRANT SELECT ON OBJECT::sys.synonyms TO dbcmp_tightenwriter;")
                                    def relaxation_browser(tighten=False):
                                        output=cmd(["node",str(ROOT/"tests/security/catalog_nullability_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_tightenwriter" if tighten else "dbcmp_writer",WRITE),"DB_SECURITY_NULLABILITY_TIGHTEN":"1" if tighten else "0"})
                                        print(output,flush=True);check("PASS nullability real UI" in output,"Relaxation browser workflow")
                                    catalog_nullability.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),source_writer_connection=connection(engine,sr,"dbcmp_writer",WRITE),low_writer_connection=connection(engine,dr,"dbcmp_lowwriter",WRITE),tighten_writer_connection=connection(engine,dr,"dbcmp_tightenwriter",WRITE),dbcmd=dbcmd,check=check,browser=relaxation_browser)
                                    continue
                                if sql_unique_composite_only:
                                    import sql_unique_composite
                                    def unique_composite_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/sql_unique_composite_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),
                                            "DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS SQL UNIQUE composite UI" in output,"SQL UNIQUE composite automatic browser workflow")
                                    sql_unique_composite.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),source_writer_connection=connection(engine,sr,"dbcmp_writer",WRITE),low_writer_connection=connection(engine,dr,"dbcmp_lowwriter",WRITE),dbcmd=dbcmd,check=check,browser=unique_composite_browser)
                                    continue
                                if sql_existing_default_apply_only:
                                    import sql_existing_default_product
                                    def existing_default_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/sql_existing_default_product_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),
                                            "DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check(output=="PASS existing DEFAULT real UI exact wrapper, actual command pair, mandatory inspection and no apply","DEFAULT browser review without approval")
                                    sql_existing_default_product.run(api_url=api_url,api_type=Api,src=src,dst=dst,
                                        source_connection=connection(engine,sr,"dbcmp_reader",READ),target_connection=connection(engine,dr,"dbcmp_reader",READ),
                                        writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),low_writer_connection=connection(engine,dr,"dbcmp_lowwriter",WRITE),
                                        low_reader_connection=connection(engine,dr,"dbcmp_lowreader",READ),dbcmd=dbcmd,check=check,actor=lambda name:lab_actor(engine,name),browser=existing_default_browser)
                                    continue
                                if sql_existing_default_typed_only:
                                    import sql_existing_default_typed
                                    harness=ROOT/"tests/DbCompare.SqlServer.Tests/bin/Release/net10.0/DbCompare.SqlServer.Tests.dll"
                                    if not harness.is_file():raise RuntimeError("Build the typed DEFAULT test harness before the lab")
                                    assert_own(src);assert_own(dst)
                                    def typed_driver(nonce):
                                        assert_own(src);assert_own(dst)
                                        return cmd([str(DOTNET),str(harness),"--existing-default-typed-lab"],env={**os.environ,
                                            "DB_SECURITY_TYPED_DEFAULT_NONCE":nonce,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),
                                            "DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),
                                            "DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                    sql_existing_default_typed.run(api_url=api_url,api_type=Api,src=src,dst=dst,
                                        source_connection=connection(engine,sr,"dbcmp_reader",READ),target_connection=connection(engine,dr,"dbcmp_reader",READ),
                                        dbcmd=dbcmd,check=check,driver=typed_driver)
                                    continue
                                if sql_existing_default_only:
                                    import sql_existing_default
                                    sql_existing_default.run(api_url=api_url,api_type=Api,src=src,dst=dst,
                                        source_connection=connection(engine,sr,"dbcmp_reader",READ),target_connection=connection(engine,dr,"dbcmp_reader",READ),
                                        low_reader_connection=connection(engine,dr,"dbcmp_lowreader",READ),dbcmd=dbcmd,check=check)
                                    continue
                                if sql_unique_guid_only:
                                    import sql_unique_guid_candidate
                                    def guid_unique_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/sql_unique_guid_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS SQL GUID UNIQUE index UI" in output,"SQL GUID actual browser workflow")
                                    sql_unique_guid_candidate.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),source_writer_connection=connection(engine,sr,"dbcmp_writer",WRITE),low_writer_connection=connection(engine,dr,"dbcmp_lowwriter",WRITE),dbcmd=dbcmd,check=check,browser=guid_unique_browser)
                                    continue
                                if sql_unique_index_only:
                                    import sql_unique_index
                                    def unique_index_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/sql_unique_index_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),
                                            "DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS SQL UNIQUE index auto UI" in output,"SQL UNIQUE index automatic browser workflow")
                                    sql_unique_index.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),source_writer_connection=connection(engine,sr,"dbcmp_writer",WRITE),low_writer_connection=connection(engine,dr,"dbcmp_lowwriter",WRITE),dbcmd=dbcmd,check=check,browser=unique_index_browser)
                                    continue
                                if index_auto_only:
                                    import index_auto
                                    def index_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/index_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),
                                            "DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS index auto UI" in output,"index automatic browser workflow")
                                    index_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),dbcmd=dbcmd,check=check,browser=index_browser)
                                    continue
                                if schema_auto_only:
                                    import schema_auto
                                    # Provision a genuine database owner only in this disposable fixture before
                                    # any comparison. The product never assigns ownership or grants permissions.
                                    # This dedicated login is not a server sysadmin; only existing metadata
                                    # visibility is provisioned (same as the ordinary fixture writer).
                                    dbcmd(engine,dst,f"CREATE LOGIN dbcmp_dbo_writer WITH PASSWORD='{WRITE}',CHECK_POLICY=OFF; GRANT VIEW ANY DEFINITION TO dbcmp_dbo_writer; ALTER AUTHORIZATION ON DATABASE::dbcmp TO dbcmp_dbo_writer;",database="master")
                                    def schema_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/schema_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),
                                            "DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS schema auto UI" in output,"schema automatic browser workflow")
                                    schema_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),
                                        wrong_writer_connection=connection(engine,dr,"dbcmp_lowwriter",WRITE),dbo_writer_connection=connection(engine,dr,"dbcmp_dbo_writer",WRITE),dbcmd=dbcmd,check=check,browser=schema_browser)
                                    continue
                                if extended_only:
                                    import extended_tables
                                    def extended_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/extended_tables_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ)})
                                        print(output,flush=True);check("PASS extended table UI" in output,"Extended table browser workflow")
                                    extended_tables.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),dbcmd=dbcmd,check=check,browser=extended_browser)
                                    continue
                                if modules_only:
                                    import catalog_modules
                                    def browser():
                                        output=cmd(["node",str(ROOT/"tests/security/catalog_modules_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ)})
                                        print(output,flush=True);check("PASS P2 real UI" in output,"P2 browser workflow")
                                    catalog_modules.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),dbcmd=dbcmd,check=check,browser=browser)
                                    continue
                                if pg_schema_auto_only:
                                    import pg_schema_auto
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def pg_schema_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_schema_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS PG automatic schema UI" in output,"PG automatic schema browser workflow")
                                    pg_schema_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=pg_schema_browser)
                                    continue
                                if pg_fk_only or pg_fk_pk_only or pg_fk_index_only:
                                    import pg_fk_auto
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def fk_auto_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_fk_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS PG automatic FK UI" in output,"PG automatic FK browser workflow")
                                    pg_fk_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=fk_auto_browser)
                                    continue
                                if pg_primary_only:
                                    import pg_primary_auto
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def primary_auto_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_primary_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS PG automatic PRIMARY KEY UI" in output,"PG automatic PRIMARY KEY browser workflow")
                                    pg_primary_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=primary_auto_browser)
                                    continue
                                if pg_unique_only:
                                    import pg_unique_auto
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def unique_auto_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_unique_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS PG automatic UNIQUE UI" in output,"PG automatic UNIQUE browser workflow")
                                    pg_unique_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=unique_auto_browser)
                                    continue
                                if pg_view_only:
                                    import pg_view_auto
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def view_auto_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_view_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS PG automatic view UI" in output,"PG automatic view browser workflow")
                                    pg_view_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=view_auto_browser)
                                    continue
                                if pg_default_only or pg_nullability_only:
                                    if pg_nullability_only:
                                        import pg_nullability_auto as column_fixture
                                        column_mode, marker = "nullability", "nullability"
                                    else:
                                        import pg_default_auto as column_fixture
                                        column_mode, marker = "default", "DEFAULT"
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def column_browser():
                                        output=cmd(["node",str(ROOT/f"tests/security/pg_{column_mode}_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check(f"PASS PG automatic {marker} UI" in output,f"PG automatic {marker} browser workflow")
                                    column_fixture.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=column_browser)
                                    continue
                                if pg_check_only:
                                    import pg_check_auto
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def check_auto_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_check_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS PG automatic CHECK UI" in output,"PG automatic CHECK browser workflow")
                                    pg_check_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=check_auto_browser)
                                    continue
                                if pg_unique_index_only:
                                    import pg_unique_index_auto
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def unique_index_auto_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_unique_index_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS PG automatic standalone UNIQUE index UI" in output,"PG automatic standalone UNIQUE index browser workflow")
                                    pg_unique_index_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=unique_index_auto_browser)
                                    continue
                                if pg_index_auto_only:
                                    import pg_index_auto
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def index_auto_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_index_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS PG automatic index UI" in output,"PG automatic index browser workflow")
                                    pg_index_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=index_auto_browser)
                                    continue
                                if enum_auto_only:
                                    import pg_enum_auto
                                    for side in (src,dst):dbcmd(engine,side,f"CREATE ROLE dbcmp_otherwriter LOGIN PASSWORD '{WRITE}'; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_otherwriter;")
                                    def enum_auto_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_enum_auto_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS PG automatic enum UI" in output,"PG automatic enum browser workflow")
                                    pg_enum_auto.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),other_writer_connection=connection(engine,dr,"dbcmp_otherwriter",WRITE),dbcmd=dbcmd,check=check,browser=enum_auto_browser)
                                    continue
                                if enum_only:
                                    import pg_enum
                                    def enum_browser():
                                        output=cmd(["node",str(ROOT/"tests/security/pg_enum_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ)})
                                        print(output,flush=True);check("PASS PG enum UI" in output,"PG enum browser workflow")
                                    pg_enum.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),dbcmd=dbcmd,check=check,browser=enum_browser)
                                    continue
                                if catalog_only:
                                    import catalog_p1
                                    def browser():
                                        output=cmd(["node",str(ROOT/"tests/security/catalog_p1_ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,
                                            "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),"DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader",READ),"DB_SECURITY_WRITER":connection(engine,dr,"dbcmp_writer",WRITE)})
                                        print(output,flush=True);check("PASS P1 real UI" in output,"P1 browser workflow")
                                    catalog_p1.run(api_url=api_url,api_type=Api,src=src,dst=dst,source_connection=connection(engine,sr,"dbcmp_reader",READ),
                                        target_connection=connection(engine,dr,"dbcmp_reader",READ),writer_connection=connection(engine,dr,"dbcmp_writer",WRITE),low_writer_connection=connection(engine,dr,"dbcmp_lowwriter",WRITE),dbcmd=dbcmd,check=check,browser=browser)
                                    continue
                                dual_alias(engine,dst,dr)
                                api=Api(api_url)
                                (run_pg if engine=="PostgreSql" else run_sql)(api,engine,src,dst,(sr,dr))
                                ui_out=cmd(["node",str(ROOT/"tests/security/ui.cjs")],env={**os.environ,"DB_SECURITY_URL":api_url,"DB_SECURITY_ENGINE":engine,
                                    "DB_SECURITY_SOURCE":connection(engine,sr,"dbcmp_reader",READ),
                                    "DB_SECURITY_TARGET":connection(engine,dr,"dbcmp_reader" if engine=="PostgreSql" else "dbcmp_lowreader",READ)})
                                print(ui_out,flush=True);check("PT-PT safety review and hidden apply verified" in ui_out,"browser controls cannot bypass "+engine+" safety block")
                        finally:
                            for name in names:cleanup_container(name)
                finally:
                    proc.send_signal(signal.SIGINT);proc.wait(timeout=15)
                    log.seek(0);data=log.read();check(not any(secret in data for secret in (READ,WRITE,PASSWORD)),"no fixture secrets in Web log")
    finally:
        leftovers=cmd(["docker","ps","-a","--filter","label="+LABEL,"--format","{{.Names}}"]).splitlines()
        for name in leftovers:cleanup_container(name)
        check(not cmd(["docker","ps","-a","--filter","label="+LABEL,"--format","{{.Names}}"]),"all own fixture containers removed")
        for net in NETS:
            if cmd(["docker","network","inspect",net,"--format",'{{index .Labels "bluegate.security"}}'])==LAB:cmd(["docker","network","rm",net])
        check(not cmd(["docker","network","ls","--filter","label="+LABEL,"--format","{{.Name}}"]),"all own fixture networks removed")
    label="PostgreSQL scoped CHECK comparison read-only observer proof" if pg_check_observer_only else "SQL Server automatic GUID UNIQUE index checks" if os.environ.get("BLUEGATE_SQL_UNIQUE_GUID_ONLY")=="1" else "SQL Server existing DEFAULT genuine approved application checks" if os.environ.get("BLUEGATE_SQL_EXISTING_DEFAULT_APPLY_ONLY")=="1" else "SQL Server existing DEFAULT typed transaction test-driver checks" if os.environ.get("BLUEGATE_SQL_EXISTING_DEFAULT_TYPED_ONLY")=="1" else "SQL Server existing DEFAULT engine and product-block checks" if os.environ.get("BLUEGATE_SQL_EXISTING_DEFAULT_ENGINE_ONLY")=="1" else "SQL Server automatic composite UNIQUE index checks" if os.environ.get("BLUEGATE_SQL_UNIQUE_COMPOSITE_ONLY")=="1" else "PostgreSQL automatic PRIMARY KEY checks" if os.environ.get("BLUEGATE_PG_PRIMARY_AUTO_ONLY")=="1" else "SQL Server automatic standalone UNIQUE index checks" if os.environ.get("BLUEGATE_SQL_UNIQUE_INDEX_ONLY")=="1" else "PostgreSQL automatic FK on standalone UNIQUE index checks" if os.environ.get("BLUEGATE_PG_FK_INDEX_AUTO_ONLY")=="1" else "PostgreSQL automatic FK existing PK checks" if os.environ.get("BLUEGATE_PG_FK_PK_AUTO_ONLY")=="1" else "PostgreSQL automatic FK checks" if os.environ.get("BLUEGATE_PG_FK_AUTO_ONLY")=="1" else "PostgreSQL automatic UNIQUE checks" if os.environ.get("BLUEGATE_PG_UNIQUE_AUTO_ONLY")=="1" else "PostgreSQL automatic direct view checks" if os.environ.get("BLUEGATE_PG_VIEW_AUTO_ONLY")=="1" else "PostgreSQL nullability checks" if os.environ.get("BLUEGATE_PG_NULLABILITY_AUTO_ONLY")=="1" else "PostgreSQL automatic DEFAULT checks" if os.environ.get("BLUEGATE_PG_DEFAULT_AUTO_ONLY")=="1" else "PostgreSQL automatic CHECK checks" if os.environ.get("BLUEGATE_PG_CHECK_AUTO_ONLY")=="1" else "SQL nullability fixture checks" if os.environ.get("BLUEGATE_SQL_RELAXATION_ONLY")=="1" else "PostgreSQL routine fixture checks" if os.environ.get("BLUEGATE_PG_ROUTINE_ONLY")=="1" else "PostgreSQL automatic schema checks" if os.environ.get("BLUEGATE_PG_SCHEMA_AUTO_ONLY")=="1" else "PostgreSQL standalone UNIQUE index checks" if os.environ.get("BLUEGATE_PG_UNIQUE_INDEX_AUTO_ONLY")=="1" else "PostgreSQL automatic index checks" if os.environ.get("BLUEGATE_PG_INDEX_AUTO_ONLY")=="1" else "PostgreSQL automatic enum checks" if os.environ.get("BLUEGATE_PG_ENUM_AUTO_ONLY")=="1" else "SQL Server automatic index fixture checks" if os.environ.get("BLUEGATE_INDEX_AUTO_ONLY")=="1" else "SQL Server automatic schema fixture checks" if os.environ.get("BLUEGATE_SCHEMA_AUTO_ONLY")=="1" else "SQL Server extended table fixture checks" if os.environ.get("BLUEGATE_EXTENDED_TABLE_ONLY")=="1" else "SQL module coverage fixture checks" if os.environ.get("BLUEGATE_SQL_MODULES_ONLY")=="1" else "PostgreSQL enum fixture checks" if os.environ.get("BLUEGATE_PG_ENUM_ONLY")=="1" else "Catalog coverage fixture checks" if os.environ.get("BLUEGATE_CATALOG_P1_ONLY")=="1" else "Security defensive fixture checks"
    print(f"{label}: {N}",flush=True)
if __name__=="__main__":main()
