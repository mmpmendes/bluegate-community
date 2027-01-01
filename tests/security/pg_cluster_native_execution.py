"""Closed actual typed writer qualification on own labelled disposable PG17 triples.
Never points at external databases. The actual backup is pg_dump/pg_restore.
The public product route and historical gates are not enabled by this fixture.
"""
import hashlib
import json
import os
import pathlib
import secrets
import shutil
import subprocess
import tempfile

ROOT = pathlib.Path(__file__).resolve().parents[2]
SELECTOR = "BLUEGATE_PG_CLUSTER_NATIVE_WRITER_ONLY"
CASES = ("pk-mark", "unique-mark", "pk-rewrite", "unique-rewrite", "pk-rewrite-marked", "unique-rewrite-marked")
if (not __debug__ or os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED") != "1" or
    {k for k,v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v == "1"} != {SELECTOR}):
    raise SystemExit("Explicit dedicated disposable native writer selector and lab terms required; no engines started")
case = os.environ.get("BLUEGATE_PG_CLUSTER_WRITER_CASE", "")
if case and case not in CASES:
    raise SystemExit("Unknown fixed native writer case")
cases = (case,) if case else CASES
for file, gate in (("PostgreSqlClusterPreferenceObservation.cs","ClusterPreferenceNativeGatePassed"),
                   ("PostgreSqlClusterWriterDraft.cs","ClusterPreferenceWriterNativeGatePassed")):
    if gate + "=>false;" not in (ROOT/"src/DbCompare.PostgreSql"/file).read_text():
        raise SystemExit("Historical gates must remain closed")
DRIVER = ROOT/"tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll"
assert DRIVER.is_file()
assert shutil.disk_usage(ROOT).free >= 120*2**30 and shutil.disk_usage("/").free >= 35*2**30
assert next(int(x.split()[1]) for x in pathlib.Path("/proc/meminfo").read_text().splitlines() if x.startswith("MemAvailable:")) >= 12*1024**2
import run as h

def inventory():
    return {k: sorted(h.cmd(["docker",*v]).splitlines()) for k,v in
            {"containers":["ps","-aq","--no-trunc"],"networks":["network","ls","-q","--no-trunc"],
             "volumes":["volume","ls","-q"],"images":["image","ls","-aq","--no-trunc"]}.items()}
assert not h.cmd(["docker","ps","-q"])
h.cmd(["docker","image","inspect",h.PG_IMAGE])
before=inventory()
out=pathlib.Path(tempfile.mkdtemp(prefix="cluster-native-writer-evidence.",dir=ROOT.parent))
results=[]
for name in cases:
    h.N=0
    h.LAB="bluegate-sec-"+secrets.token_hex(6)
    h.LABEL="bluegate.security="+h.LAB
    net=h.LAB+"-net"
    names=[h.LAB+"-postgresql-"+s for s in ("src","dst","restored")]
    ports=[]
    nonce=secrets.token_hex(24)
    made=False
    try:
        h.cmd(["docker","network","create","--label",h.LABEL,net]);made=True
        for node in names:
            port=h.freeport();ports.append(port)
            h.cmd(["docker","run","-d","--rm","--name",node,"--network",net,"--label",h.LABEL,
                   "--memory","1g","--cpus","1","-p",f"127.0.0.1:{port}:5432","-e","POSTGRES_PASSWORD","-e","POSTGRES_DB=dbcmp",h.PG_IMAGE],
                  env={**os.environ,"POSTGRES_PASSWORD":h.PASSWORD})
            h.assert_own(node)
            h.waitfor(lambda:h.dbcmd("PostgreSql",node,"SELECT 1;",query=True))
            assert h.dbcmd("PostgreSql",node,"SHOW server_version_num;",query=True)=="170012"
            h.dbcmd("PostgreSql",node,f"""CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE dbcmp_owner LOGIN PASSWORD '{h.WRITE}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_owner;""")
        a,b,c=names
        kind="PRIMARY KEY" if name.startswith("pk-") else "UNIQUE"
        for node,side,values in ((a,"source","(9),(1),(5)"),(b,"target","(8),(2),(6)")):
            h.dbcmd("PostgreSql",node,"CREATE SCHEMA bg_cluster_writer AUTHORIZATION dbcmp_owner;")
            setup=f"""CREATE TABLE bg_cluster_writer.fixture_marker(marker text NOT NULL);
INSERT INTO bg_cluster_writer.fixture_marker VALUES ('{nonce}:{side}');
CREATE TABLE bg_cluster_writer.sentinel(n integer);
INSERT INTO bg_cluster_writer.sentinel VALUES (11),(32),(32),(NULL);
CREATE TABLE bg_cluster_writer.selected_table(id integer NOT NULL CONSTRAINT selected_key {kind});
INSERT INTO bg_cluster_writer.selected_table VALUES {values};
GRANT USAGE ON SCHEMA bg_cluster_writer TO dbcmp_reader;
GRANT SELECT ON ALL TABLES IN SCHEMA bg_cluster_writer TO dbcmp_reader;
"""
            if side=="source" or name.endswith("-marked"):
                setup+="ALTER TABLE bg_cluster_writer.selected_table CLUSTER ON selected_key;"
            h.assert_own(node)
            h.cmd(["docker","exec","-i","-e","PGPASSWORD",node,"psql","-X","-v","ON_ERROR_STOP=1","-h","127.0.0.1","-U","dbcmp_owner","-d","dbcmp"],
                  input=setup,env={**os.environ,"PGPASSWORD":h.WRITE})
        for node in names:h.assert_own(node)
        # Actual restored backup, not another independently seeded copy. Binary
        # transfer only between these two own labelled containers.
        dump=subprocess.run(["docker","exec",b,"pg_dump","-U","postgres","-Fc","dbcmp"],check=True,capture_output=True,timeout=40).stdout
        assert 0<len(dump)<=16*2**20
        subprocess.run(["docker","exec","-i",c,"pg_restore","-U","postgres","--exit-on-error","-d","dbcmp"],input=dump,check=True,capture_output=True,timeout=40)
        def snapshot(node):
            return json.loads(h.dbcmd("PostgreSql",node,"""SET search_path TO pg_catalog;
SELECT jsonb_build_object(
 'relations',(SELECT jsonb_agg(jsonb_build_object('name',c.relname,'oid',c.oid::bigint,'file',c.relfilenode::bigint,'owner',r.rolname,'acl',c.relacl,'type',c.reltype::bigint,'kind',c.relkind) ORDER BY c.relname) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_roles r ON r.oid=c.relowner WHERE n.nspname='bg_cluster_writer'),
 'constraint',(SELECT jsonb_build_object('oid',c.oid::bigint,'table',c.conrelid::bigint,'index',c.conindid::bigint,'type',c.contype,'definition',pg_get_constraintdef(c.oid,true),'marked',i.indisclustered) FROM pg_constraint c JOIN pg_index i ON i.indexrelid=c.conindid JOIN pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='bg_cluster_writer' AND c.conname='selected_key'),
 'schema',(SELECT jsonb_build_object('oid',n.oid::bigint,'owner',r.rolname,'acl',n.nspacl) FROM pg_namespace n JOIN pg_roles r ON r.oid=n.nspowner WHERE n.nspname='bg_cluster_writer'),
 'roles',(SELECT jsonb_agg(to_jsonb(r)-'rolpassword' ORDER BY r.oid) FROM pg_roles r),
 'members',(SELECT coalesce(jsonb_agg(to_jsonb(m) ORDER BY m.roleid,m.member,m.grantor),'[]') FROM pg_auth_members m),
 'rows',(SELECT jsonb_agg(id ORDER BY id) FROM bg_cluster_writer.selected_table),
 'physical_order',(SELECT jsonb_agg(id ORDER BY ctid) FROM bg_cluster_writer.selected_table),
 'sentinel',(SELECT jsonb_agg(n ORDER BY n NULLS FIRST) FROM bg_cluster_writer.sentinel),
 'marker',(SELECT marker FROM bg_cluster_writer.fixture_marker)
)::text;""",query=True))
        old={x:snapshot(x) for x in names}
        h.check(old[a]["rows"]==[1,5,9] and old[b]["rows"]==[2,6,8] and old[c]["rows"]==old[b]["rows"] and
                old[b]["constraint"]["marked"]==old[c]["constraint"]["marked"]==name.endswith("-marked") and old[a]["constraint"]["marked"],
                "source marked, exact independent target values, actual restored backup")
        def conn(port,owner=False):
            return f"Host=127.0.0.1;Port={port};Database=dbcmp;Username={'dbcmp_owner' if owner else 'dbcmp_reader'};Password={h.WRITE if owner else h.READ};SSL Mode=Disable;Timeout=5"
        req={"source":conn(ports[0]),"target":conn(ports[1]),"restored":conn(ports[2]),"writer":conn(ports[1],True),"nonce":nonce,"case":name}
        result=subprocess.run([str(h.DOTNET),str(DRIVER),"--cluster-native-execution-lab"],input=json.dumps(req)+"\n",text=True,capture_output=True,timeout=245)
        safe=(result.stdout+"\n"+result.stderr).replace(h.PASSWORD,"[redacted]").replace(h.READ,"[redacted]").replace(h.WRITE,"[redacted]")
        log=out/(name+".log");log.write_text(safe)
        print(safe,flush=True)
        driver_count=sum(x.startswith("PASS native cluster writer:") for x in result.stdout.splitlines())
        h.check(result.returncode==0 and driver_count==7,"actual internal typed writer commit/rollback/approval and replay checks")
        now={x:snapshot(x) for x in names}
        h.check(now[a]==old[a] and now[c]==old[c],"independent source and actual restored copy intact")
        expected=json.loads(json.dumps(old[b]))
        expected["constraint"]["marked"]=True
        if "-rewrite" in name:
            expected["physical_order"]=[2,6,8]
            current={x["name"]:x for x in now[b]["relations"]}
            for relation in expected["relations"]:
                if relation["name"] in ("selected_table","selected_key"):
                    new=current[relation["name"]]["file"]
                    assert isinstance(new,int) and new>0 and new!=relation["file"]
                    relation["file"]=new
        h.check(now[b]==expected,"exact independent raw destination selected marker/files and rows; unrelated catalog/ACL intact")
        results.append({"case":name,"driverChecks":driver_count,"outerChecks":h.N,"logSha256":hashlib.sha256(log.read_bytes()).hexdigest()})
    finally:
        for node in names:h.cleanup_container(node)
        if made:
            assert h.cmd(["docker","network","inspect",net,"--format",'{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(["docker","network","rm",net])
        assert not h.cmd(["docker","ps","-a","--filter","label="+h.LABEL,"--format","{{.Names}}"])
        assert not h.cmd(["docker","network","ls","--filter","label="+h.LABEL,"--format","{{.Name}}"])
    assert inventory()==before,"Docker inventory changed"
receipt={"head":subprocess.check_output(["git","rev-parse","HEAD"],cwd=ROOT,text=True).strip(),
         "src":subprocess.check_output(["git","rev-parse","HEAD:src"],cwd=ROOT,text=True).strip(),
         "results":results,"inventoryUnchanged":inventory()==before}
p=out/"receipt.json";p.write_text(json.dumps(receipt,indent=2)+"\n")
print("Native writer receipt:",p,"SHA256:",hashlib.sha256(p.read_bytes()).hexdigest(),flush=True)
