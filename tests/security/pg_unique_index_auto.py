"""Disposable PostgreSQL 17 independent standalone UNIQUE btree, not a PK/constraint."""
import hashlib, urllib.parse, urllib.request, threading,time
TABLES=('one','other','ui','duplicate','stale','source_stale','locked','rollback','event','physical','owner','acl','late','tabletrigger',
        'nullable','multi','multi_blocked','descending_key','sorted','nulls','include','filter','expr','fillfactor','cluster','replica','otherindex','checked','pk','colacl',
        'viewdep','rowdep','commented','small_key','wide_key','mixed_key','wrongtype','defaulted','collision','referenced','existing')
COMMON="""
CREATE SCHEMA p0_uixspace;
GRANT USAGE ON SCHEMA p0_uixspace TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
GRANT CREATE ON SCHEMA p0_uixspace TO dbcmp_writer;
"""
for t in TABLES:
    typ={'small_key':'smallint','wide_key':'bigint','mixed_key':'smallint','wrongtype':'numeric'}.get(t,'int')
    nullability='' if t in ('nullable','nulls','ui') else ' NOT NULL'
    code='int NOT NULL' if t in ('pk','replica') else 'bigint' if t=='mixed_key' else 'int'
    default=' DEFAULT 7' if t=='defaulted' else ''
    second='20' if t in ('pk','replica') else 'NULL'
    COMMON+=f"CREATE TABLE p0_uixspace.{t}(id {typ}{nullability}{default},code {code}); ALTER TABLE p0_uixspace.{t} OWNER TO dbcmp_writer; INSERT INTO p0_uixspace.{t} VALUES(1,10),(2,{second});\n"
COMMON+="""
INSERT INTO p0_uixspace.small_key VALUES(-32768,3),(32767,4);
INSERT INTO p0_uixspace.wide_key VALUES(-9223372036854775808,3),(9223372036854775807,4);
INSERT INTO p0_uixspace.mixed_key VALUES(32767,9223372036854775807),(-32768,-9223372036854775808);
INSERT INTO p0_uixspace.multi VALUES(1,20),(2,NULL);
INSERT INTO p0_uixspace.nullable VALUES(NULL,41),(NULL,42);
INSERT INTO p0_uixspace.nulls VALUES(NULL,41);
INSERT INTO p0_uixspace.ui VALUES(NULL,41);
CREATE INDEX other_idx ON p0_uixspace.otherindex(code);
ALTER TABLE p0_uixspace.checked ADD CONSTRAINT base_ck CHECK(id>=0);
ALTER TABLE p0_uixspace.pk ADD CONSTRAINT base_pk PRIMARY KEY(code);
GRANT SELECT(id) ON p0_uixspace.colacl TO dbcmp_reader;
CREATE VIEW p0_uixspace.dep_view AS SELECT id FROM p0_uixspace.viewdep;
ALTER VIEW p0_uixspace.dep_view OWNER TO dbcmp_writer;
CREATE FUNCTION p0_uixspace.dep_row(p0_uixspace.rowdep) RETURNS p0_uixspace.rowdep LANGUAGE sql IMMUTABLE AS 'SELECT $1';
CREATE TABLE p0_uixspace.fk_child(id int NOT NULL);
ALTER TABLE p0_uixspace.fk_child OWNER TO dbcmp_writer;
INSERT INTO p0_uixspace.fk_child VALUES(1);
CREATE TABLE p0_uixspace.untouched(id int NOT NULL,code int,CONSTRAINT sentinel_pk PRIMARY KEY(id),CONSTRAINT sentinel_ck CHECK(code>=0));
ALTER TABLE p0_uixspace.untouched OWNER TO dbcmp_writer;
CREATE INDEX sentinel_idx ON p0_uixspace.untouched(code);
INSERT INTO p0_uixspace.untouched VALUES(1,11),(2,22);
CREATE TABLE p0_uixspace.spy(id int);
GRANT SELECT ON ALL TABLES IN SCHEMA p0_uixspace TO dbcmp_reader,dbcmp_otherwriter;
"""
# Native UUID keys: no random/default expressions in the eligible heaps.
UUID_A="00000000-0000-0000-0000-000000000000"
UUID_B="ffffffff-ffff-ffff-ffff-ffffffffffff"
UUID_TABLES=("uuid_one","uuid_other","uuid_ui","uuid_duplicate","uuid_late","uuid_source_stale",
             "uuid_nullable","uuid_desc","uuid_nnd","uuid_composite","uuid_defaulted","uuid_include")
for t in UUID_TABLES:
    nullable="" if t=="uuid_nullable" else " NOT NULL"
    default=f" DEFAULT '{UUID_A}'::uuid" if t=="uuid_defaulted" else ""
    COMMON+=f"CREATE TABLE p0_uixspace.{t}(id uuid{nullable}{default},code int); ALTER TABLE p0_uixspace.{t} OWNER TO dbcmp_writer; INSERT INTO p0_uixspace.{t} VALUES('{UUID_A}',10),('{UUID_B}',NULL);\n"
COMMON+=f"""
CREATE TABLE p0_uixspace.uuid_payload(id int NOT NULL,code uuid NOT NULL);
ALTER TABLE p0_uixspace.uuid_payload OWNER TO dbcmp_writer;
INSERT INTO p0_uixspace.uuid_payload VALUES(1,'{UUID_A}'),(2,'{UUID_B}');
GRANT SELECT ON ALL TABLES IN SCHEMA p0_uixspace TO dbcmp_reader,dbcmp_otherwriter;
"""
SOURCE=""
for t in TABLES:
    body={'mixed_key':'(code,id)','multi':'(code,id)','multi_blocked':'(id,code) NULLS NOT DISTINCT','descending_key':'(id DESC NULLS LAST)','sorted':'(id DESC,code NULLS FIRST)','nulls':'(id) NULLS NOT DISTINCT','ui':'(code DESC NULLS LAST,id NULLS FIRST) NULLS NOT DISTINCT','include':'(id) INCLUDE(code)','filter':'(id) WHERE id>0',
          'expr':'((id+1))','fillfactor':'(id) WITH(fillfactor=90)'}.get(t,'(id)')
    SOURCE+=f"CREATE UNIQUE INDEX ux_pg_{t} ON p0_uixspace.{t} USING btree {body};\n"
for t in UUID_TABLES:
    body={"uuid_desc":"(id DESC)","uuid_nnd":"(id) NULLS NOT DISTINCT","uuid_composite":"(id,code)",
          "uuid_include":"(id) INCLUDE(code)"}.get(t,"(id)")
    SOURCE+=f"CREATE UNIQUE INDEX ux_pg_{t} ON p0_uixspace.{t} USING btree {body};\n"
SOURCE+="""
CREATE UNIQUE INDEX ux_pg_uuid_payload ON p0_uixspace.uuid_payload USING btree (id);
CLUSTER p0_uixspace.cluster USING ux_pg_cluster;
ALTER TABLE p0_uixspace.replica REPLICA IDENTITY USING INDEX ux_pg_replica;
COMMENT ON INDEX p0_uixspace.ux_pg_commented IS 'synthetic comment not copied';
ALTER TABLE p0_uixspace.fk_child ADD CONSTRAINT dependent_fk FOREIGN KEY(id) REFERENCES p0_uixspace.referenced(id);
"""
DEST=f"""
INSERT INTO p0_uixspace.uuid_duplicate VALUES('{UUID_A}',99);
INSERT INTO p0_uixspace.duplicate VALUES(1,30);
INSERT INTO p0_uixspace.nulls VALUES(NULL,42);
INSERT INTO p0_uixspace.multi_blocked VALUES(2,NULL);
CREATE TABLE p0_uixspace.ux_pg_collision(id int);
CREATE UNIQUE INDEX ux_pg_existing ON p0_uixspace.existing USING btree(code);
"""
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,other_writer_connection,dbcmd,check,browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    def count(t,target=dst,database="dbcmp"):
        return dbcmd(engine,target,f"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='p0_uixspace' AND c.relname='ux_pg_{t}' AND c.relkind='i';",database=database,query=True)
    def rows(t,target=dst,database="dbcmp"):
        return dbcmd(engine,target,f"SELECT string_agg(COALESCE(id::text,'NULL')||':'||COALESCE(code::text,'NULL'),',' ORDER BY id,code) FROM p0_uixspace.{t};",database=database,query=True)
    def heap_state(t,target=dst,database="dbcmp"):
        return dbcmd(engine,target,f"SELECT t.oid::text||'|'||t.relreplident::text||'|'||pg_get_userbyid(t.relowner)||'|'||(SELECT count(*) FROM pg_constraint k WHERE k.conrelid=t.oid)::text FROM pg_class t WHERE t.oid='p0_uixspace.{t}'::regclass;",database=database,query=True)
    def index_state(t,target=dst):
        return sql(target,f"SET search_path=pg_catalog; SELECT x.oid::text||'|'||pg_get_userbyid(x.relowner)||'|'||i.indisunique::text||'|'||i.indisprimary::text||'|'||i.indisreplident::text||'|'||i.indisclustered::text||'|'||i.indisvalid::text||'|'||i.indisready::text||'|'||i.indislive::text||'|'||i.indimmediate::text||'|'||i.indcheckxmin::text||'|'||x.relreplident::text||'|'||pg_get_indexdef(x.oid)||'|'||(SELECT count(*) FROM pg_constraint c WHERE c.conindid=x.oid)::text||'|'||(SELECT count(*) FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=x.oid AND d.refclassid='pg_class'::regclass AND d.refobjid=i.indrelid AND d.refobjsubid=i.indkey[0] AND d.deptype='a')::text FROM pg_index i JOIN pg_class x ON x.oid=i.indexrelid WHERE x.oid='p0_uixspace.ux_pg_{t}'::regclass;",query=True)
    def null_policy(t,target=dst):
        return sql(target,f"""
SELECT a.attnotnull::text||'|'||i.indnullsnotdistinct::text
FROM pg_index i JOIN pg_attribute a ON a.attrelid=i.indrelid AND a.attnum=i.indkey[0]
WHERE i.indexrelid='p0_uixspace.ux_pg_{t}'::regclass;
""",query=True)
    def sentinel(target):
        return sql(target,"SET search_path=pg_catalog; SELECT string_agg(c.oid::text||':'||c.relname||':'||pg_get_indexdef(c.oid),',' ORDER BY c.relname) FROM pg_class c JOIN pg_index i ON i.indexrelid=c.oid WHERE i.indrelid='p0_uixspace.untouched'::regclass;",query=True),heap_state("untouched",target),rows("untouched",target)
    sql(src,COMMON+SOURCE);sql(dst,COMMON+DEST)
    src_sentinel=sentinel(src);dst_sentinel=sentinel(dst)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(t):
        name='ux_pg_'+t
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Index&search="+urllib.parse.quote(name));assert status==200
        rs=[x["row"] for x in result["rows"] if x["row"]["key"]["name"]==name];assert len(rs)==1,t
        return rs[0]
    def review(*names,auto=True):
        rs=[lookup(n) for n in names];check(all(x["selectable"] for x in rs),"PG standalone UNIQUE source-only selected")
        r=api.review("ddl",[x["differenceId"] for x in rs]);check(r["eligible"]==auto,"PG standalone UNIQUE exact eligibility: "+",".join(names))
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"PG standalone UNIQUE exact reviewed/download SQL")
        if auto:
            n=names[0]
            check(r["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and r["ddl"]["sql"] in p["script"],"PG standalone UNIQUE writer and typed execution command")
            check(len(p["requested"])==len(p["included"])==1 and not p["addedDependencies"],"PG standalone UNIQUE logical index only")
            check(r["ddl"]["tables"]==[{"schema":"p0_uixspace","table":n}],"PG standalone UNIQUE exclusive relation lock")
        return r,p
    compare()
    for t in ("include","filter","expr","fillfactor","otherindex","checked","pk","colacl","viewdep","rowdep","commented","wrongtype","defaulted","collision","referenced"):
        r,_=review(t,auto=False);check(r["reason"].startswith("pg_unique_index_proof:"),"PG standalone UNIQUE unsafe shape/metadata/dependency stays manual");api.apply(r,writer_connection,"export-only")
    for t in ("cluster","replica","existing"):
        check(not lookup(t)["selectable"],"PG standalone UNIQUE clustered/replica identity/replacement stays blocked")
    r,_=review("one","other",auto=False);api.apply(r,writer_connection,"export-only")
    r,p=review("one")
    check('CREATE UNIQUE INDEX "ux_pg_one" ON "p0_uixspace"."one" USING btree ("id");' in p["script"] and "ux_pg_other" not in p["script"] and "PRIMARY KEY" not in p["script"] and "ADD CONSTRAINT" not in p["script"] and "REPLICA IDENTITY" not in p["script"],"PG standalone UNIQUE exact typed SQL selection, no PK/constraint/identity alteration")
    rejected=api.apply(r,other_writer_connection,"rejected");check("index_owner" in rejected["code"] and count("one")=="0","PG standalone UNIQUE wrong owner rejected")
    before=rows("one");heap_before=heap_state("one");source_heap=heap_state("one",src);source_index=index_state("one",src)
    check(before=="1:10,2:NULL" and rows("one",src)==before and "|d|dbcmp_writer|0" in heap_before,"PG standalone UNIQUE heap identity and data before write")
    compare();r,_=review("one");api.apply(r,writer_connection,"committed");compare()
    check(lookup("one")["state"]=="Equal" and lookup("other")["state"]=="SourceOnly","PG standalone UNIQUE selected equal and unselected preserved")
    check(count("one")=="1" and count("other")=="0","PG standalone UNIQUE no extra index")
    native=index_state("one")
    check(native.split("|",1)[1]=="dbcmp_writer|true|false|false|false|true|true|true|true|false|n|CREATE UNIQUE INDEX ux_pg_one ON p0_uixspace.one USING btree (id)|0|1","PG standalone UNIQUE exact native index flags, ordinary dependency, no constraint or replica identity")
    check(rows("one")==before and rows("one",src)==before and heap_state("one")==heap_before and heap_state("one",src)==source_heap and index_state("one",src)==source_index,"PG standalone UNIQUE source, heap/index OID and data preserved")
    try:sql(dst,"INSERT INTO p0_uixspace.one VALUES(1,30);")
    except Exception as e:check("duplicate key value violates unique constraint" in str(e).lower(),"PG standalone UNIQUE rejects later duplicate INSERT")
    else:raise AssertionError("standalone UNIQUE did not enforce future uniqueness")
    check(rows("one")==before,"PG standalone UNIQUE rejected INSERT leaves existing rows intact")
    nullable_rows=rows("nullable");nullable_heap=heap_state("nullable")
    compare();r,p=review("nullable")
    check('USING btree ("id");' in p["script"],"PG nullable UNIQUE uses default NULLS DISTINCT")
    api.apply(r,writer_connection,"committed");compare()
    check(lookup("nullable")["state"]=="Equal" and null_policy("nullable")==null_policy("nullable",src)=="false|false"
        and rows("nullable")==rows("nullable",src)==nullable_rows=="1:10,2:NULL,NULL:41,NULL:42"
        and heap_state("nullable")==nullable_heap,"PG NULLS DISTINCT preserves both NULL rows and the nullable column")
    sql(dst,"BEGIN; INSERT INTO p0_uixspace.nullable VALUES(NULL,43); ROLLBACK;")
    check(rows("nullable")==nullable_rows,"PG NULLS DISTINCT permits a new NULL and the fixture rolls it back")

    nulls_rows=rows("nulls");nulls_heap=heap_state("nulls");nulls_source_index=index_state("nulls",src)
    compare();r,p=review("nulls")
    check('USING btree ("id") NULLS NOT DISTINCT;' in p["script"],"PG NULLS NOT DISTINCT flag present in exact reviewed SQL")
    result=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body:pg_23505" in result["code"] and count("nulls")=="0" and rows("nulls")==nulls_rows
        and heap_state("nulls")==nulls_heap,"PG NULLS NOT DISTINCT detects duplicate NULL and rolls back")
    sql(dst,"DELETE FROM p0_uixspace.nulls WHERE id IS NULL AND code=42;")
    compare();r,_=review("nulls");api.apply(r,writer_connection,"committed");compare()
    check(lookup("nulls")["state"]=="Equal" and null_policy("nulls")==null_policy("nulls",src)=="false|true"
        and rows("nulls")==rows("nulls",src)=="1:10,2:NULL,NULL:41" and heap_state("nulls")==nulls_heap
        and index_state("nulls",src)==nulls_source_index,"PG NULLS NOT DISTINCT matches source and preserves rows after fresh review")
    try:sql(dst,"INSERT INTO p0_uixspace.nulls VALUES(NULL,43);")
    except Exception as e:check("duplicate key value violates unique constraint" in str(e).lower(),"PG NULLS NOT DISTINCT rejects a future duplicate NULL")
    else:raise AssertionError("NULLS NOT DISTINCT allowed a second NULL")
    multi_heap=heap_state("multi");multi_rows=rows("multi")
    compare();r,p=review("multi")
    check('USING btree ("code", "id");' in p["script"],"PG composite UNIQUE reviews the source key order")
    api.apply(r,writer_connection,"committed");compare()
    check(lookup("multi")["state"]=="Equal" and rows("multi")==rows("multi",src)==multi_rows
        and heap_state("multi")==multi_heap,"PG composite UNIQUE permits repeated individual keys and preserves heap and rows")
    observed=sql(dst,"""
SELECT string_agg(d.refobjsubid::text,',' ORDER BY d.refobjsubid)
FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid='p0_uixspace.ux_pg_multi'::regclass
AND d.refclassid='pg_class'::regclass AND d.refobjid='p0_uixspace.multi'::regclass AND d.deptype='a';
""",query=True)
    check(observed=="1,2","PG composite UNIQUE has one native dependency per key column")
    try:sql(dst,"INSERT INTO p0_uixspace.multi VALUES(1,10);")
    except Exception as e:check("duplicate key value violates unique constraint" in str(e).lower(),"PG composite UNIQUE rejects a duplicate full tuple")
    else:raise AssertionError("Composite UNIQUE allowed a duplicate tuple")
    check(rows("multi")==multi_rows,"PG composite UNIQUE leaves previous rows intact after duplicate rejection")

    blocked_rows=rows("multi_blocked");blocked_heap=heap_state("multi_blocked")
    compare();r,p=review("multi_blocked")
    check('USING btree ("id", "code") NULLS NOT DISTINCT;' in p["script"],"PG composite NULLS NOT DISTINCT uses exact reviewed tuple definition")
    result=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body:pg_23505" in result["code"] and count("multi_blocked")=="0" and rows("multi_blocked")==blocked_rows
        and heap_state("multi_blocked")==blocked_heap,"PG composite NULLS NOT DISTINCT rolls back on duplicated tuple with NULL")
    for t,opclasses,extreme in (
        ("small_key","int2_ops","-32768:3,1:10,2:NULL,32767:4"),
        ("wide_key","int8_ops","-9223372036854775808:3,1:10,2:NULL,9223372036854775807:4"),
        ("mixed_key","int8_ops,int2_ops","-32768:-9223372036854775808,1:10,2:NULL,32767:9223372036854775807"),
    ):
        before=rows(t);heap=heap_state(t);source_index=index_state(t,src)
        compare();r,_=review(t);api.apply(r,writer_connection,"committed");compare()
        native=sql(dst,f"""
SELECT string_agg(o.opcname::text,',' ORDER BY k.ordinal)
FROM pg_index i CROSS JOIN LATERAL generate_series(0,i.indnkeyatts-1) k(ordinal)
JOIN pg_opclass o ON o.oid=i.indclass[k.ordinal]
WHERE i.indexrelid='p0_uixspace.ux_pg_{t}'::regclass;
""",query=True)
        check(native==opclasses and lookup(t)["state"]=="Equal" and rows(t)==rows(t,src)==before==extreme
            and heap_state(t)==heap and index_state(t,src)==source_index,"PG UNIQUE uses exact native integer opclasses and preserves extreme values: "+t)
    for t,keys,options in (
        ("descending_key",'"id" DESC NULLS LAST',"1"),
        ("sorted",'"id" DESC, "code" NULLS FIRST',"3 2"),
    ):
        before=rows(t);heap=heap_state(t);source_index=index_state(t,src)
        compare();r,p=review(t)
        check(f' USING btree ({keys});' in p["script"],"PG UNIQUE orders keys with exact reviewed NULL placement: "+t)
        api.apply(r,writer_connection,"committed");compare()
        native=sql(dst,f"SELECT indoption::text FROM pg_index WHERE indexrelid='p0_uixspace.ux_pg_{t}'::regclass;",query=True)
        check(native==options and lookup(t)["state"]=="Equal" and rows(t)==rows(t,src)==before
            and heap_state(t)==heap and index_state(t,src)==source_index,"PG UNIQUE verifies native sort flags and preserves data: "+t)
    for t in ("uuid_nullable","uuid_desc","uuid_nnd","uuid_composite","uuid_defaulted","uuid_include","uuid_payload"):
        compare();r,_=review(t,auto=False)
        check(r["reason"].startswith("pg_unique_index_proof:"),"PG UUID standalone UNIQUE outside single ordinary NOT NULL key remains manual: "+t)
        api.apply(r,writer_connection,"export-only")
        check(count(t)=="0","PG UUID refused variant did not create an index")
    compare();r,p=review("uuid_one")
    typed='CREATE UNIQUE INDEX "ux_pg_uuid_one" ON "p0_uixspace"."uuid_one" USING btree ("id");'
    check(typed in p["script"] and all(x not in p["script"] for x in ("ux_pg_uuid_other","PRIMARY KEY","ADD CONSTRAINT","REPLICA IDENTITY","NULLS NOT DISTINCT")),
          "PG UUID single selection exact reviewed SQL and default opclass without any constraint/replica identity change")
    wrong=api.apply(r,other_writer_connection,"rejected")
    check("index_owner" in wrong["code"] and count("uuid_one")=="0","PG UUID distinct wrong owner rejected")
    uuid_rows=rows("uuid_one");uuid_heap=heap_state("uuid_one");uuid_src_heap=heap_state("uuid_one",src);uuid_src_ix=index_state("uuid_one",src)
    check(uuid_rows==f"{UUID_A}:10,{UUID_B}:NULL" and rows("uuid_one",src)==uuid_rows,"PG UUID exact native values before write")
    compare();r,_=review("uuid_one");api.apply(r,writer_connection,"committed");compare()
    def uuid_native(t,target=dst):
        return sql(target,f"""
SELECT ons.nspname||'|'||op.opcname||'|'||op.opcdefault::text||'|'||(op.opcintype='pg_catalog.uuid'::regtype)::text||
       '|'||(op.opcmethod=x.relam)::text||'|'||(op.oid<16384)::text||'|'||(a.atttypid='pg_catalog.uuid'::regtype)::text||
       '|'||a.attnotnull::text||'|'||a.atttypmod::text||'|'||i.indnkeyatts::text||'|'||i.indnatts::text||
       '|'||i.indoption[0]::text||'|'||i.indcollation[0]::text||'|'||i.indnullsnotdistinct::text
FROM pg_index i JOIN pg_class x ON x.oid=i.indexrelid JOIN pg_attribute a ON a.attrelid=i.indrelid AND a.attnum=i.indkey[0]
JOIN pg_opclass op ON op.oid=i.indclass[0] JOIN pg_namespace ons ON ons.oid=op.opcnamespace
WHERE i.indexrelid='p0_uixspace.ux_pg_{t}'::regclass;
""",query=True)
    check(uuid_native("uuid_one")==uuid_native("uuid_one",src)=="pg_catalog|uuid_ops|true|true|true|true|true|true|-1|1|1|0|0|false",
          "PG UUID exact native built-in default uuid_ops identity, NOT NULL, no collation/alternate key option")
    check(index_state("uuid_one").split("|",1)[1]=="dbcmp_writer|true|false|false|false|true|true|true|true|false|n|CREATE UNIQUE INDEX ux_pg_uuid_one ON p0_uixspace.uuid_one USING btree (id)|0|1",
          "PG UUID native standalone index flags and one automatic attribute dependency, no constraint")
    check(lookup("uuid_one")["state"]=="Equal" and lookup("uuid_other")["state"]=="SourceOnly" and count("uuid_other")=="0"
          and rows("uuid_one")==rows("uuid_one",src)==uuid_rows and heap_state("uuid_one")==uuid_heap and heap_state("uuid_one",src)==uuid_src_heap
          and index_state("uuid_one",src)==uuid_src_ix,"PG UUID preserves source and unselected index, heap identities and all native values")
    try:sql(dst,f"INSERT INTO p0_uixspace.uuid_one VALUES('{UUID_A}',123);")
    except Exception as e:check("duplicate key value violates unique constraint" in str(e).lower(),"PG UUID index rejects future duplicate UUID")
    else:raise AssertionError("standalone UUID UNIQUE allowed a duplicate")
    check(rows("uuid_one")==uuid_rows,"PG UUID duplicate future INSERT did not change rows")
    uuid_dup_rows=rows("uuid_duplicate");uuid_dup_heap=heap_state("uuid_duplicate");uuid_dup_src=rows("uuid_duplicate",src);uuid_dup_ix=index_state("uuid_duplicate",src)
    compare();r,_=review("uuid_duplicate");rolled=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body:pg_23505" in rolled["code"] and count("uuid_duplicate")=="0" and rows("uuid_duplicate")==uuid_dup_rows and heap_state("uuid_duplicate")==uuid_dup_heap
          and rows("uuid_duplicate",src)==uuid_dup_src and index_state("uuid_duplicate",src)==uuid_dup_ix,"PG UUID duplicate preexisting data fails with full rollback and preserves both endpoints")
    sql(dst,"DELETE FROM p0_uixspace.uuid_duplicate WHERE code=99;")
    compare();r,_=review("uuid_duplicate");api.apply(r,writer_connection,"committed");compare()
    check(lookup("uuid_duplicate")["state"]=="Equal" and uuid_native("uuid_duplicate")==uuid_native("uuid_duplicate",src)
          and rows("uuid_duplicate")==uuid_dup_src and heap_state("uuid_duplicate")==uuid_dup_heap,"PG UUID fresh review after explicit fixture repair")
    compare();r,_=review("uuid_late");uuid_late_rows=rows("uuid_late")
    sql(dst,"ALTER TABLE p0_uixspace.uuid_late ALTER COLUMN id DROP NOT NULL;")
    api.apply(r,writer_connection,"rejected")
    check(count("uuid_late")=="0" and rows("uuid_late")==uuid_late_rows,"PG UUID late destination nullability drift rejected")
    compare();r,_=review("uuid_source_stale");uuid_stale_rows=rows("uuid_source_stale")
    sql(src,"DROP INDEX p0_uixspace.ux_pg_uuid_source_stale; CREATE UNIQUE INDEX ux_pg_uuid_source_stale ON p0_uixspace.uuid_source_stale(id DESC);")
    api.apply(r,writer_connection,"rejected")
    check(count("uuid_source_stale")=="0" and rows("uuid_source_stale")==uuid_stale_rows,"PG UUID late source ordering drift rejected")

    duplicate=rows("duplicate");dup_heap=heap_state("duplicate");compare();r,_=review("duplicate");result=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body:pg_23505" in result["code"] and count("duplicate")=="0" and rows("duplicate")==duplicate and heap_state("duplicate")==dup_heap,"PG standalone UNIQUE real duplicate rollback, no index/constraint/row/identity mutation")
    sql(dst,"DELETE FROM p0_uixspace.duplicate WHERE id=1 AND code=30;")
    compare();r,_=review("duplicate");api.apply(r,writer_connection,"committed");compare()
    check(count("duplicate")=="1" and lookup("duplicate")["state"]=="Equal" and heap_state("duplicate")==dup_heap,"PG standalone UNIQUE fresh review after explicit fixture data repair")
    compare();r,_=review("physical");physical_heap=heap_state("physical");physical_rows=rows("physical")
    original_oid=dbcmd(engine,dst,"SELECT oid FROM pg_database WHERE datname='dbcmp';",database="postgres",query=True)
    dbcmd(engine,dst,"ALTER DATABASE dbcmp RENAME TO bluegate_uix_original;",database="postgres")
    try:
        dbcmd(engine,dst,"CREATE DATABASE dbcmp TEMPLATE bluegate_uix_original;",database="postgres")
        try:
            clone_oid=dbcmd(engine,dst,"SELECT oid FROM pg_database WHERE datname='dbcmp';",database="postgres",query=True)
            check(original_oid!=clone_oid,"PG standalone UNIQUE logical clone physically distinct")
            result=api.apply(r,writer_connection,"rejected")
            check("endpoint_changed" in result["code"] and count("physical")=="0" and rows("physical")==physical_rows and heap_state("physical")==physical_heap,"PG standalone UNIQUE same-endpoint clone rejected, unchanged")
            check(count("physical",database="bluegate_uix_original")=="0" and rows("physical",database="bluegate_uix_original")==physical_rows and heap_state("physical",database="bluegate_uix_original")==physical_heap,"PG standalone UNIQUE original physical DB unchanged")
        finally:dbcmd(engine,dst,"DROP DATABASE dbcmp;",database="postgres")
    finally:dbcmd(engine,dst,"ALTER DATABASE bluegate_uix_original RENAME TO dbcmp;",database="postgres")
    for t,ddl in (
        ("stale","ALTER TABLE p0_uixspace.stale ALTER COLUMN id DROP NOT NULL;"),
        ("owner","ALTER TABLE p0_uixspace.owner OWNER TO dbcmp_otherwriter;"),
        ("acl","GRANT SELECT(id) ON p0_uixspace.acl TO dbcmp_reader;"),
        ("late","CREATE SEQUENCE p0_uixspace.ux_pg_late;"),
        ("tabletrigger","CREATE FUNCTION p0_uixspace.spy_row() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO p0_uixspace.spy VALUES(1); RETURN NEW; END $$; CREATE TRIGGER late_row BEFORE INSERT ON p0_uixspace.tabletrigger FOR EACH ROW EXECUTE FUNCTION p0_uixspace.spy_row();")
    ):
        compare();r,_=review(t);old_rows=rows(t);sql(dst,ddl);api.apply(r,writer_connection,"rejected")
        check(count(t)=="0" and rows(t)==old_rows,"PG standalone UNIQUE late target "+t+" rejected")
    compare();r,_=review("source_stale")
    sql(src,"DROP INDEX p0_uixspace.ux_pg_source_stale; CREATE INDEX ux_pg_source_stale ON p0_uixspace.source_stale(id);")
    api.apply(r,writer_connection,"rejected");check(count("source_stale")=="0","PG standalone UNIQUE source drift to nonunique rejected")
    def with_lock(t,relation,expected,stage):
        compare();r,_=review(t);errors=[];old_rows=rows(t);old_heap=heap_state(t)
        def holder():
            try:sql(dst,f"BEGIN; LOCK TABLE {relation} IN SHARE MODE; SELECT pg_sleep(15); ROLLBACK;")
            except Exception as e:errors.append(str(e))
        thread=threading.Thread(target=holder);thread.start()
        try:
            until=time.monotonic()+8
            while time.monotonic()<until:
                if sql(dst,f"SELECT count(*) FROM pg_locks WHERE relation='{relation}'::regclass AND mode='ShareLock' AND granted;",query=True)!="0":break
                time.sleep(.1)
            else:raise RuntimeError("disposable lock not established")
            result=api.apply(r,writer_connection,expected)
            check(stage in result["code"] and count(t)=="0" and rows(t)==old_rows and heap_state(t)==old_heap,"PG standalone UNIQUE concurrent lock timeout leaves no mutation")
        finally:thread.join(timeout=25)
        check(not thread.is_alive() and not errors,"PG standalone UNIQUE disposable lock released")
    with_lock("locked","p0_uixspace.locked","rejected","locks")
    with_lock("rollback","pg_catalog.pg_class","rolled_back","ddl_body")
    compare();r,_=review("rollback");api.apply(r,writer_connection,"committed");check(count("rollback")=="1","PG standalone UNIQUE known rollback and fresh review")
    compare();r,_=review("event")
    sql(dst,"CREATE FUNCTION public.p0_uix_event() RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO p0_uixspace.spy VALUES(1); END $$; CREATE EVENT TRIGGER p0_uix_spy ON ddl_command_end WHEN TAG IN ('CREATE INDEX') EXECUTE FUNCTION public.p0_uix_event();")
    try:
        api.apply(r,writer_connection,"rejected")
        check(count("event")=="0" and sql(dst,"SELECT count(*) FROM p0_uixspace.spy;",query=True)=="0","PG standalone UNIQUE late event trigger blocked")
    finally:sql(dst,"DROP EVENT TRIGGER p0_uix_spy; DROP FUNCTION public.p0_uix_event();")
    api.close();ui_heap=heap_state("ui");uuid_ui_heap=heap_state("uuid_ui");uuid_ui_src_ix=index_state("uuid_ui",src);browser()
    check(count("uuid_ui")=="1" and count("uuid_other")=="0" and count("uuid_other",src)=="1"
          and heap_state("uuid_ui")==uuid_ui_heap and rows("uuid_ui")==rows("uuid_ui",src)==uuid_rows
          and uuid_native("uuid_ui")==uuid_native("uuid_ui",src) and index_state("uuid_ui",src)==uuid_ui_src_ix,
          "PG UUID real UI applied only approved index and preserved native keys, heap and source")
    check(count("ui")=="1" and heap_state("ui")==ui_heap and rows("ui")==rows("ui",src)=="1:10,2:NULL,NULL:41" and null_policy("ui")=="false|true" and count("other")=="0" and count("other",src)=="1","PG standalone UNIQUE UI source/unselected/rows and heap identity preserved")
    check(sentinel(src)==src_sentinel and sentinel(dst)==dst_sentinel,"PG standalone UNIQUE unrelated existing PK, CHECK, index OIDs, rows and identity unchanged")
