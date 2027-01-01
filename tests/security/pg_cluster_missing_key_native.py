#!/usr/bin/env python3
"""Native-only reference: add an absent ordinary PK/UNIQUE, mark, rewrite.

Runs solely on fresh random labelled, pinned PostgreSQL 17.12 containers.
This is not a Bluegate writer or a product-gate witness. It intentionally
keeps creation, preference and physical rewrite in separate transactions.
"""
import copy
import hashlib
import json
import os
import pathlib
import subprocess
import sys

SELECTOR = "BLUEGATE_PG_CLUSTER_MISSING_KEY_NATIVE_ONLY"
SCHEMA = "bg_cluster_missing"
CASES = (("selected_pk", "selected_pk_key", "PRIMARY KEY", "p"),
         ("selected_unique", "selected_unique_key", "UNIQUE", "u"))


def preflight():
    active = {k for k,v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v == "1"}
    if active != {SELECTOR} or os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED") != "1" or not __debug__:
        raise SystemExit("Select only the approved disposable PostgreSQL native fixture")
    if os.environ.get("BLUEGATE_DML_IDENTITY_ENGINE"):
        raise SystemExit("No other fixture selection is supported")


# Catalog and rows are independently read from both fresh admin sessions and
# from the actual non-admin owner transaction, not inferred from command success.
SNAPSHOT = f"""
SELECT jsonb_build_object(
 'relations', (SELECT jsonb_agg(to_jsonb(r) ORDER BY relname) FROM (
   SELECT c.relname,c.oid::bigint,c.relfilenode::bigint,c.relkind::text,c.relowner::bigint,
   c.relacl,c.reltype::bigint,c.relpersistence::text,c.reltablespace::bigint,
   c.relreplident::text,c.reloptions,c.relrowsecurity,c.relforcerowsecurity,c.relam::bigint
   FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}') r),
 'attrs', (SELECT jsonb_agg(to_jsonb(a) ORDER BY relname,attnum) FROM (
   SELECT c.relname, a.attnum,a.attname,a.atttypid::bigint,a.atttypmod,a.attnotnull,a.attisdropped,
   a.attidentity::text,a.attgenerated::text,a.attacl,a.attcollation::bigint,a.atthasdef
   FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
   WHERE n.nspname='{SCHEMA}' AND a.attnum>0) a),
 'constraints', COALESCE((SELECT jsonb_agg(to_jsonb(k) ORDER BY conname) FROM (
   SELECT k.oid::bigint,k.conname,k.conrelid::bigint,k.conindid::bigint,k.contype::text,
   k.convalidated,k.condeferrable,k.condeferred,k.conkey,pg_get_constraintdef(k.oid) AS definition
   FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace
   WHERE n.nspname='{SCHEMA}') k),'[]'::jsonb),
 'indexes', COALESCE((SELECT jsonb_agg(to_jsonb(i) ORDER BY relname) FROM (
   SELECT x.relname,i.indexrelid::bigint,i.indrelid::bigint,i.indisprimary,i.indisunique,i.indisclustered,
   i.indisvalid,i.indisready,i.indislive,i.indimmediate,i.indnullsnotdistinct,i.indisreplident,
   i.indnatts,i.indnkeyatts,i.indkey::text,i.indclass::text,i.indcollation::text,i.indoption::text,
   i.indexprs::text,i.indpred::text,pg_get_indexdef(i.indexrelid) AS definition
   FROM pg_index i JOIN pg_class c ON c.oid=i.indrelid JOIN pg_namespace n ON n.oid=c.relnamespace
   JOIN pg_class x ON x.oid=i.indexrelid WHERE n.nspname='{SCHEMA}') i),'[]'::jsonb),
 'schema', (SELECT to_jsonb(n) FROM (SELECT oid::bigint,nspname,nspowner::bigint,nspacl FROM pg_namespace WHERE nspname='{SCHEMA}') n),
 'roles', (SELECT jsonb_agg(to_jsonb(r) ORDER BY rolname) FROM (
   SELECT oid::bigint,rolname,rolsuper,rolinherit,rolcreaterole,rolcreatedb,rolcanlogin,rolreplication,rolbypassrls
   FROM pg_roles WHERE rolname IN ('dbcmp_writer','dbcmp_reader','postgres')) r),
 'role_memberships', COALESCE((SELECT jsonb_agg(to_jsonb(m) ORDER BY roleid,member,grantor) FROM (
   SELECT roleid::bigint,member::bigint,grantor::bigint,admin_option,inherit_option,set_option FROM pg_auth_members
   WHERE member IN (SELECT oid FROM pg_roles WHERE rolname IN ('dbcmp_writer','dbcmp_reader'))) m),'[]'::jsonb),
 'rows', jsonb_build_object(
   'selected_pk',(SELECT jsonb_agg(jsonb_build_array(id,ctid::text) ORDER BY ctid) FROM {SCHEMA}.selected_pk),
   'selected_unique',(SELECT jsonb_agg(jsonb_build_array(id,ctid::text) ORDER BY ctid) FROM {SCHEMA}.selected_unique),
   'sentinel',(SELECT jsonb_agg(jsonb_build_array(id,ctid::text) ORDER BY ctid) FROM {SCHEMA}.sentinel),
   'marker',(SELECT value FROM {SCHEMA}.marker))
)::text;
"""
PUBLIC_ORACLE = """
SELECT jsonb_build_object(
 'relations',(SELECT jsonb_agg(to_jsonb(r) ORDER BY relname) FROM (
 SELECT c.relname,c.oid::bigint,c.relfilenode::bigint,c.relkind::text,c.relacl,c.relowner::bigint,
 c.relreplident::text,c.relrowsecurity,c.relforcerowsecurity FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public') r),
 'keys',(SELECT jsonb_agg(to_jsonb(k) ORDER BY conname) FROM (
 SELECT k.oid::bigint,k.conname,k.conrelid::bigint,k.conindid::bigint,k.contype::text,pg_get_constraintdef(k.oid) AS definition
 FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public') k),
 'rows',jsonb_build_object('cascade_parent',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM public.cascade_parent t),
 'cascade_child',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM public.cascade_child t),
 'restrict_parent',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM public.restrict_parent t),
 'restrict_child',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM public.restrict_child t)))::text;
"""
OWNER = f"""SELECT (current_user='dbcmp_writer' AND session_user=current_user
 AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole AND NOT r.rolreplication AND NOT r.rolbypassrls
 AND (SELECT count(*)=4 AND bool_and(c.relowner=r.oid AND has_table_privilege(c.oid,'MAINTAIN'))
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}' AND c.relkind='r'))::text
 FROM pg_roles r WHERE rolname=current_user;"""


def inventory(h):
    # Preserve exact IDs of all existing objects; never alter an existing object.
    return {kind: sorted(h.cmd(args).splitlines()) for kind,args in (
        ('containers',['docker','ps','-aq','--no-trunc']),('networks',['docker','network','ls','-q','--no-trunc']),
        ('volumes',['docker','volume','ls','-q']),('images',['docker','image','ls','-q','--no-trunc']))}


def run(h):
    check = h.check
    own = h.assert_own
    def admin(side,statement):
        own(side)
        return h.dbcmd('PostgreSql',side,'SET search_path TO pg_catalog; '+statement,query=True)
    def owner(side,statement):
        own(side)
        args=['docker','exec','-i','-e','PGPASSWORD',side,'psql','-h','127.0.0.1','-U','dbcmp_writer','-d','dbcmp','-X','-v','ON_ERROR_STOP=1','-Atq']
        return h.cmd(args,input='SET search_path TO pg_catalog; '+statement,env={**os.environ,'PGPASSWORD':h.WRITE})
    def state(side): return json.loads(admin(side,SNAPSHOT))
    def public(side): return json.loads(admin(side,PUBLIC_ORACLE))
    def transaction(side,mutation,outcome):
        result=owner(side,"BEGIN ISOLATION LEVEL SERIALIZABLE; SET LOCAL lock_timeout='3s'; SET LOCAL statement_timeout='15s';"+OWNER+mutation+SNAPSHOT+outcome+';').splitlines()
        check(len(result)==2 and result[0]=='true','non-admin authenticated source/target ordinary owner and MAINTAIN')
        return json.loads(result[1])
    def rows(s,table): return [x[0] for x in s['rows'][table]]
    def relation(s,name): return next(r for r in s['relations'] if r['relname']==name)
    def strip_key(s,key):
        s=copy.deepcopy(s)
        s['constraints']=[v for v in s['constraints'] if v['conname']!=key]
        for name in ('relations','attrs','indexes'):
            s[name]=[v for v in s[name] if v['relname']!=key]
        return s
    src,_=h.launch('PostgreSql','src');dst,_=h.launch('PostgreSql','dst')
    for side,is_src in ((src,True),(dst,False)):
        h.pg_fixture(side,is_src)
        check(admin(side,'SHOW server_version_num;')=='170012','pinned lab PostgreSQL 17.12')
        h.dbcmd('PostgreSql',side,f'CREATE SCHEMA {SCHEMA} AUTHORIZATION dbcmp_writer;')
        values='(9),(1),(5)' if is_src else '(8),(2),(6)'
        owner(side,f"""CREATE TABLE {SCHEMA}.marker(value text NOT NULL);
          INSERT INTO {SCHEMA}.marker VALUES ('{'source' if is_src else 'target'}');
          CREATE TABLE {SCHEMA}.sentinel(id integer);
          INSERT INTO {SCHEMA}.sentinel VALUES (11),(32),(32),(NULL);
          CREATE TABLE {SCHEMA}.selected_pk(id integer NOT NULL);
          CREATE TABLE {SCHEMA}.selected_unique(id integer NOT NULL);
          INSERT INTO {SCHEMA}.selected_pk VALUES {values}; INSERT INTO {SCHEMA}.selected_unique VALUES {values};
          GRANT SELECT ON {SCHEMA}.sentinel TO dbcmp_reader;
          """ + ''.join(f'ALTER TABLE {SCHEMA}.{table} ADD CONSTRAINT {key} {type_sql}(id); ALTER TABLE {SCHEMA}.{table} CLUSTER ON {key};' for table,key,type_sql,_ in CASES if is_src))
        check(owner(side,OWNER)=='true','actual owner authenticated as session user; ordinary no elevated role')
    source=state(src); target=state(dst); public_before={side:public(side) for side in (src,dst)}
    check(admin(src,'SELECT system_identifier::text FROM pg_control_system();')!=admin(dst,'SELECT system_identifier::text FROM pg_control_system();'),'distinct physical PostgreSQL lab clusters')
    check(len(source['constraints'])==len(source['indexes'])==2 and all(v['indisclustered'] for v in source['indexes']), 'source PK and UNIQUE have the actual clustering marker')
    check(target['constraints']==target['indexes']==[], 'target tables exist, both logical keys absent')
    check(all(rows(source,t)==[9,1,5] and rows(target,t)==[8,2,6] for t,*_ in CASES),'distinct exact source/target physical rows before creation')
    for table,key,type_sql,kind in CASES:
        before=state(dst); lock=f'LOCK TABLE {SCHEMA}.{table} IN ACCESS EXCLUSIVE MODE;'
        add=f'ALTER TABLE {SCHEMA}.{table} ADD CONSTRAINT {key} {type_sql}(id);'
        def validate_created(after):
            c=next(v for v in after['constraints'] if v['conname']==key)
            i=next(v for v in after['indexes'] if v['relname']==key)
            source_c=next(v for v in source['constraints'] if v['conname']==key)
            source_i=next(v for v in source['indexes'] if v['relname']==key)
            check(c['definition']==source_c['definition']==f'{type_sql} (id)' and c['contype']==kind and c['convalidated'] and not c['condeferrable'] and c['conrelid']==relation(after,table)['oid'] and c['conindid']==i['indexrelid']==relation(after,key)['oid'],f'{kind}: exact constraint-owned index identity and logical definition')
            # Index options and key shape equal source, except physical identifiers and deliberate marker.
            scrub=lambda x:{k:v for k,v in x.items() if k not in ('indexrelid','indrelid','indisclustered')}
            check(scrub(i)==scrub(source_i) and i['indisprimary']==(kind=='p') and i['indisunique'] and not i['indisclustered'],f'{kind}: matching native index semantics; only marker absent')
            check(strip_key(after,key)==before,f'{kind}: creation preserves all preexisting catalog, ACL and rows exactly')
        after=transaction(dst,lock+add,'ROLLBACK'); validate_created(after)
        check(state(dst)==before,f'{kind}: fresh admin confirms key creation rolled back, heap unchanged')
        after=transaction(dst,lock+add,'COMMIT'); validate_created(after)
        check(state(dst)==after,f'{kind}: fresh admin confirms key creation committed and no other recorded changes')
        before=after
        marked=transaction(dst,lock+f'ALTER TABLE {SCHEMA}.{table} CLUSTER ON {key};','COMMIT')
        expected=copy.deepcopy(before);next(i for i in expected['indexes'] if i['relname']==key)['indisclustered']=True
        check(marked==expected and state(dst)==expected,f'{kind}: marker alone changes preference, not physical files, rows or ACL')
        before=marked
        cluster=f'CLUSTER {SCHEMA}.{table} USING {key};'
        def validate_rewrite(after):
            expected=copy.deepcopy(before)
            for name in (table,key):
                orig=relation(expected,name);new=relation(after,name)
                check(new['oid']==orig['oid'] and new['relfilenode']>0 and new['relfilenode']!=orig['relfilenode'],f'{kind}: {name} identity retained, physical file rewritten')
                orig['relfilenode']=new['relfilenode']
            check(rows(after,table)==sorted(rows(before,table)) and sorted(rows(after,table))==[2,6,8],f'{kind}: native one-time physical order, exact values')
            expected['rows'][table]=after['rows'][table]
            check(after==expected,f'{kind}: rewrite changes only selected physical files and row locations')
        after=transaction(dst,lock+cluster,'ROLLBACK');validate_rewrite(after)
        check(state(dst)==before,f'{kind}: fresh admin confirms rewrite rolled back exactly')
        after=transaction(dst,lock+cluster,'COMMIT');validate_rewrite(after)
        check(state(dst)==after,f'{kind}: fresh admin confirms rewrite committed exactly')
        inserted=transaction(dst,lock+f'INSERT INTO {SCHEMA}.{table} VALUES (1);','ROLLBACK')
        check(rows(inserted,table)==[2,6,8,1] and next(i for i in inserted['indexes'] if i['relname']==key)['indisclustered'],f'{kind}: later insertion not physically maintained despite marker')
        check(state(dst)==after,f'{kind}: future insert rollback preserves committed selected and unrelated objects')
        check(state(src)==source and all(public(side)==public_before[side] for side in (src,dst)),f'{kind}: independent admin confirms whole recorded source and unrelated public objects/rows unchanged')
    final=state(dst)
    check(len(final['constraints'])==len(final['indexes'])==2 and all(i['indisclustered'] for i in final['indexes']), 'final distinct PK and UNIQUE markers, no other key created')
    check(all(rows(final,t)==[2,6,8] for t,*_ in CASES), 'final target keeps its own data; source rows never copied')


def main():
    preflight()
    os.environ.setdefault('DB_SECURITY_DOTNET','/usr/bin/dotnet') # only run.py import; no build/web start here
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE])
    before=inventory(h)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]])
        run(h)
    finally:
        for side in ('src','dst'):
            h.cleanup_container(h.LAB+'-postgresql-'+side)
        if h.cmd(['docker','network','ls','--filter','label='+h.LABEL,'--format','{{.Name}}'])==h.NETS[0]:
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact independent Docker inventory unchanged after cleanup')
    print(f'PostgreSQL missing PK and UNIQUE native checks: {h.N}',flush=True)

if __name__=='__main__':
    main()
