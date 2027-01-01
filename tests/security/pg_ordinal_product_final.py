"""Ordinary positive dedicated PostgreSQL final reconstruction only.
Three fresh labelled disposable synthetic databases; never generic Apply.
"""
import os, json, shutil, secrets, subprocess, tempfile, urllib.request, hashlib
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
SELECTOR='BLUEGATE_PG_ORDINAL_PRODUCT_FINAL_ONLY'
assert __debug__ and os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')=='1'
assert {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}=={SELECTOR}
tmp=Path(os.environ['DB_SECURITY_TMP']).resolve()
assert tmp.is_dir() and tmp!=ROOT and ROOT not in tmp.parents
assert shutil.disk_usage(tmp).free>=120*1024**3 and shutil.disk_usage('/').free>=35*1024**3
assert int(next(x.split()[1] for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))) >=12*1024**2
import run as h
h.cmd(['docker','image','inspect',h.PG_IMAGE]); names=[h.LAB+'-postgresql-'+s for s in ('src','dst','backup')]; made=False
nonce=secrets.token_hex(24)
ROWS='SELECT json_agg(json_build_array(a,b) ORDER BY a,b) FROM ord_rebuild.items;'
SHAPE="""SELECT json_build_array(c.oid::bigint,c.relfilenode::bigint,c.reltype::bigint,c.relowner::bigint,c.relacl,c.relreplident,c.reloptions,
  (SELECT json_agg(json_build_array(a.attname,a.attnum,a.atttypid,a.attnotnull,a.atthasdef,a.attacl) ORDER BY a.attnum) FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped))
  FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='ord_rebuild' AND c.relname='items' AND c.relkind='r';"""
UNSELECTED="""SELECT json_build_array(
 (SELECT json_agg(row_to_json(c) ORDER BY c.relname) FROM (SELECT oid,relname,relfilenode,relowner,relacl,reltype FROM pg_class WHERE relnamespace='ord_rebuild'::regnamespace AND relname IN ('sentinel','marker')) c),
 (SELECT json_agg(v ORDER BY v) FROM ord_rebuild.sentinel),(SELECT json_agg(marker ORDER BY marker) FROM ord_rebuild.marker),
 (SELECT json_agg(row_to_json(r) ORDER BY r.rolname) FROM pg_roles r),
 (SELECT json_agg(row_to_json(m) ORDER BY m.roleid,m.member,m.grantor) FROM pg_auth_members m),
 (SELECT json_build_array(n.oid,n.nspowner,n.nspacl) FROM pg_namespace n WHERE n.nspname='ord_rebuild'));"""
FF="""SELECT count(*) FROM pg_class WHERE relnamespace='ord_rebuild'::regnamespace AND relname ~ '^bg_(new|old)_[0-9a-f]{20}$';"""
try:
 h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]); made=True
 src,_=h.launch('PostgreSql','src'); dst,_=h.launch('PostgreSql','dst'); restored,_=h.launch('PostgreSql','backup'); assert [src,dst,restored]==names
 def sql(n,s,database='dbcmp'):h.assert_own(n);return h.dbcmd('PostgreSql',n,s,database=database,query=True)
 def owner(n,s):
  h.assert_own(n)
  return h.cmd(['docker','exec','-i','-e','PGPASSWORD',n,'psql','-X','-qAt','-v','ON_ERROR_STOP=1','-h','127.0.0.1','-U','dbcmp_writer','-d','dbcmp'],input=s,env={**os.environ,'PGPASSWORD':h.WRITE})
 for n,left in ((src,True),(dst,False)):
  # New isolated role and objects, no modification to existing roles/privileges.
  sql(n,f"""CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}';
CREATE ROLE dbcmp_writer LOGIN PASSWORD '{h.WRITE}';
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;
CREATE SCHEMA ord_rebuild AUTHORIZATION dbcmp_writer;
SET ROLE dbcmp_writer;
CREATE TABLE ord_rebuild.items({ 'a int NOT NULL,b int NOT NULL' if left else 'b int NOT NULL,a int NOT NULL' });
CREATE TABLE ord_rebuild.sentinel(v int NOT NULL); INSERT INTO ord_rebuild.sentinel VALUES (17),(29),(29);
CREATE TABLE ord_rebuild.marker(marker text NOT NULL); INSERT INTO ord_rebuild.marker VALUES ('{nonce+(':source' if left else ':target')}');
INSERT INTO ord_rebuild.items(a,b) VALUES { '(2,8),(3,7)' if left else '(-2147483648,2147483647),(2,8),(2,8),(2147483647,-2147483648)' };
GRANT USAGE ON SCHEMA ord_rebuild TO dbcmp_reader;
GRANT SELECT ON ord_rebuild.items TO dbcmp_reader;
RESET ROLE;""")
 h.check(all(sql(n,'SHOW server_version_num;')=='170012' for n in names),'three fresh labelled PostgreSQL 17.12 databases')
 def snap(n,database='dbcmp'):return json.loads(sql(n,SHAPE,database)),json.loads(sql(n,ROWS,database))
 a,b=snap(src),snap(dst); protect=(sql(src,UNSELECTED),sql(dst,UNSELECTED)); h.check([x[0] for x in a[0][-1]]==['a','b'] and [x[0] for x in b[0][-1]]==['b','a'],'source/destination inverse native ordinal positions')
 h.check(a[1]==[[2,8],[3,7]] and b[1]==[[-2147483648,2147483647],[2,8],[2,8],[2147483647,-2147483648]],'distinct source and destination complete row multisets incl duplicate and extremes')
 # Independent restored server, using the existing normal dbcmp local-lab
 # connection restriction without broadening it. Only initial synthetic roles.
 sql(restored,f"CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}';CREATE ROLE dbcmp_writer LOGIN PASSWORD '{h.WRITE}';GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;")
 h.assert_own(dst);h.assert_own(restored)
 with tempfile.TemporaryDirectory(prefix='pg-ordinal-preview-',dir=tmp) as work:
  backup='/tmp/bg_ordinal_review.dump';h.cmd(['docker','exec',dst,'pg_dump','-U','postgres','-Fc','-f',backup,'dbcmp']);h.cmd(['docker','cp',dst+':'+backup,work+'/recovery.dump']);h.cmd(['docker','cp',work+'/recovery.dump',restored+':'+backup]);h.cmd(['docker','exec',restored,'pg_restore','-U','postgres','--exit-on-error','-d','dbcmp',backup]);saved=snap(restored)
  h.check(saved[0][-1]==b[0][-1] and saved[0][4]==b[0][4] and saved[1]==b[1] and sql(restored,FF)=='0','backup restored independently, exact original columns/rows/ACL')
  backup_protect=sql(restored,UNSELECTED)
  app=(ROOT/'src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll').resolve();assert app==h.APP and app.is_file()
  with h.relay_endpoint('PostgreSql',src,h.NETS[0]) as sr,h.relay_endpoint('PostgreSql',dst,h.NETS[0]) as dr,h.relay_endpoint('PostgreSql',restored,h.NETS[0]) as br:
   port=h.freeport();env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'60','DBCOMPARE_WEB_WORK':work}
   with open(Path(work)/'web.log','w+') as log:
    proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=ROOT/'src/DbCompare.Web',env=env,stdout=log,stderr=log)
    try:
     url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,20);api=h.Api(url)
     try:
      api.connect('PostgreSql',h.connection('PostgreSql',sr,'dbcmp_reader',h.READ),h.connection('PostgreSql',dr,'dbcmp_reader',h.READ));api.compare('ddl')
      status,page=api.req('ddl/page?filter=All&offset=0&limit=100&search=items');assert status==200
      row,=[r for r in page['rows'] if r['row']['key']['kind']=='Table' and r['row']['key']['schema']=='ord_rebuild' and r['row']['key']['name']=='items' and r['row']['key'].get('parent') is None]
      h.check(row['row']['selectable'] and row['row']['state']=='Different' and row['detail']['selectionGranularity']=='PostgreSQL ordinal rebuild review (non-executable)','normal comparison groups two ordinal changes under a single selectable table')
      columns=[r['row'] for r in page['rows'] if r['row']['key'].get('parent')=='items' and r['row']['key']['kind']=='Column'];h.check(len(columns)==2 and all(r['state']=='Different' and not r['selectable'] for r in columns),'both changed columns remain visible but not separately selectable')
      selected=[row['row']['differenceId']];body={'mode':'ddl','selected':selected,'includeDependencies':False,'allowDestructive':False,'restoredBackup':h.connection('PostgreSql',br,'dbcmp_reader',h.READ)}
      h.check(api.req('preview',body)[0]==202,'normal destination backup review accepted');del body['restoredBackup'];status=api.wait();h.check(status['state']=='complete','normal typed recovery preview completed')
      status,review=api.req('review');h.check(status==200 and not review['eligible'] and review.get('reconstruction',{}).get('spaceRequired') and not review.get('preparation'),'dedicated final review only, no generic Apply')
      status,plan=api.req('preview');h.check(status==200 and plan['requested']==plan['included']==selected and not plan['addedDependencies'] and plan['planSha256']==review['planHash'],'exact single table selection and plan checksum')
      h.check('RAISE EXCEPTION' in plan['script'] and all(x.startswith('-- ') for x in plan['script'].splitlines()[2:]) and any('Restored selected table verified independently' in x for x in plan['warnings']),'backup recovery digest and stopped typed commands visible, no executable DDL')
      final=review['reconstruction'];h.check(final['rows']==4 and [x[3:] for x in plan['script'].splitlines()[2:]]==final['commands'].splitlines() and len(final['commands'].splitlines())==6,'exact dedicated final commands and reviewed destination row count')
      h.check(snap(src)==a and snap(dst)==b and snap(restored)==saved,'normal review leaves all three databases untouched')
      request={'revisionId':review['revisionId'],'reviewHash':review['reviewHash'],'planHash':review['planHash'],'finalHash':final['finalHash'],'confirmation':final['confirmation'],'backupConfirmed':True,'reviewed':True,'maintenanceConfirmed':True,'replaceConfirmed':True,'spaceConfirmed':True,'writer':h.connection('PostgreSql',dr,'dbcmp_writer',h.WRITE),'restoredBackup':h.connection('PostgreSql',br,'dbcmp_reader',h.READ)}
      h.check(api.req('reorder/replace',request)[0]==202,'dedicated final reconstruction accepted with exact separate confirmation');del request['writer'];del request['restoredBackup'];outcome=api.wait()['applyOutcome'];print('Final outcome:',outcome['state'],outcome['code'],flush=True)
      h.check(outcome['state']=='committed' and outcome['code']=='pg_ordinal_final_verified' and outcome['changes']==1,'normal final reconstruction committed and independently verified')
      api.compare('ddl');status,page=api.req('ddl/page?filter=All&offset=0&limit=100&search=items');assert status==200
      selected_rows=[x['row'] for x in page['rows'] if x['row']['key']['schema']=='ord_rebuild' and (x['row']['key']['kind']=='Table' and x['row']['key']['name']=='items' or x['row']['key']['kind']=='Column' and x['row']['key'].get('parent')=='items')]
      h.check(len(selected_rows)==3 and all(x['state']=='Equal' for x in selected_rows),'fresh normal comparison table and both ordinal columns equal')
     finally:api.close()
    finally:
     if proc.poll() is None:proc.terminate()
     try:proc.wait(timeout=10)
     except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
 after=snap(dst);h.check(snap(src)==a and after[1]==b[1] and [x[0] for x in after[0][-1]]==['a','b'] and all(after[0][i]!=b[0][i] for i in (0,1,2)) and after[0][3:7]==b[0][3:7],'new physical identity and ordinal order; exact original destination values, ACL and owner preserved')
 h.check((sql(src,UNSELECTED),sql(dst,UNSELECTED))==protect and sql(dst,FF)=='0','unselected native identities, rows, roles, membership and ACL unchanged; no helpers')
 h.check(snap(restored)==saved and sql(restored,UNSELECTED)==backup_protect,'independent restored backup remains intact')
finally:
 for n in names:h.cleanup_container(n)
 if made:
  assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
  h.cmd(['docker','network','rm',h.NETS[0]])
h.check(not h.cmd(['docker','ps','-a','--filter','label='+h.LABEL,'--format','{{.Names}}']),'own lab containers removed')
h.check(not h.cmd(['docker','network','ls','--filter','label='+h.LABEL,'--format','{{.Name}}']),'own lab network removed')
print(f'PostgreSQL ordinary ordinal dedicated final checks: {h.N}',flush=True)
