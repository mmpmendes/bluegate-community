import hashlib
import unittest
from column_append_normal_web import command_exact,script_contains,refused,exact_review,body,WebColumnLab,SQL_LABEL
from column_family_native_reference import SQL_CASES

class H:
    LAB='offline'
    def check(self,v,msg):
        if not v:raise AssertionError(msg)

class FakeApi:
    def __init__(self,preview_status=202,state='blocked',review=None,plan=None):
        self.preview_status=preview_status;self.state=state;self.review=review;self.plan=plan;self.calls=[]
    def req(self,path,payload=None):
        self.calls.append((path,payload))
        if path=='preview' and payload is not None:return self.preview_status,{'code':'append_selection'}
        if path=='preview':return 200,self.plan
        if path=='review':return 200,self.review
        if path=='apply':return 409,{'code':'approval_invalid'}
        if path=='status':return 200,{'applyOutcome':None}
        raise AssertionError(path)
    def wait(self):return {'state':self.state,'hasPreview':self.state=='complete'}

class FixtureTests(unittest.TestCase):
    def test_exact_sql_rejects_reversed_or_extra(self):
        expected='ALTER TABLE dbo.t ADD a int NULL, b bigint NULL;'
        self.assertTrue(command_exact('ALTER TABLE [dbo].[t] ADD [a] int NULL, [b] bigint NULL;',expected,'SqlServer'))
        self.assertFalse(command_exact('ALTER TABLE dbo.t ADD b bigint NULL,a int NULL;',expected,'SqlServer'))
        self.assertFalse(command_exact(expected+' DROP TABLE dbo.t;',expected,'SqlServer'))
        self.assertFalse(command_exact(expected.replace('a int','a bigint'),expected,'SqlServer'))
    def test_exact_pg_requires_actual_typed_command_order(self):
        expected='ALTER TABLE bg_id_scope.t ADD COLUMN a pg_catalog.int2 NULL;\nALTER TABLE bg_id_scope.t ADD COLUMN b pg_catalog.int4 NULL;'
        self.assertTrue(command_exact(expected,expected,'PostgreSql'))
        self.assertFalse(command_exact(expected.replace('pg_catalog.int2','pg_catalog.int4'),expected,'PostgreSql'))
        self.assertTrue(script_contains('-- '+expected.replace('\n','\n-- '),expected,'PostgreSql'))
        self.assertTrue(command_exact('ALTER TABLE s.t ADD COLUMN a pg_catalog.int4 NULL;','ALTER TABLE s.t ADD COLUMN a integer NULL;','PostgreSql',True))
    def test_legacy_pg_only_accepts_nullable_keyword_omission(self):
        expected='ALTER TABLE s.t ADD COLUMN a integer NULL;'
        omitted='ALTER TABLE "s"."t" ADD COLUMN "a" integer;'
        self.assertTrue(command_exact(omitted,expected,'PostgreSql',True))
        self.assertTrue(script_contains('BEGIN;\n'+omitted+'\nCOMMIT;',expected,'PostgreSql',True))
        self.assertFalse(command_exact(omitted,expected,'PostgreSql',False))
        self.assertFalse(command_exact(omitted.replace('integer;','integer NOT NULL;'),expected,'PostgreSql',True))
        self.assertFalse(command_exact(omitted.replace('integer;','integer DEFAULT 1;'),expected,'PostgreSql',True))
        self.assertFalse(command_exact(omitted+' ALTER TABLE s.t ADD COLUMN b integer;',expected,'PostgreSql',True))
        self.assertFalse(command_exact(omitted.replace('integer;','bigint;'),expected,'PostgreSql',True))
    def test_negative_blocked_and_http_rejection(self):
        for fake in (FakeApi(),FakeApi(409)):
            refused(fake,H(),['bad'],'writer','ordinal')
            self.assertFalse(any(path=='apply' for path,_ in fake.calls))
    def test_negative_never_dispatch_eligible_review(self):
        fake=FakeApi(state='complete',plan={},review={'eligible':True,'ddl':{}})
        with self.assertRaises(AssertionError):refused(fake,H(),['bad'],'writer','ordinal')
        self.assertFalse(any(path=='apply' for path,_ in fake.calls))
    def test_proof_rejects_generic_fallback(self):
        case=SQL_CASES[0];sql='ALTER TABLE dbo.bg_append_one ADD tail_int int NULL;'
        selected=['id'];script="THROW 50000, 'Application-only review';\n"+sql
        p={'requested':selected,'included':selected,'changes':[{'selectionGranularity':SQL_LABEL}],'addedDependencies':[],'dependenciesAllowed':False,'destructiveAllowed':False,'planSha256':'digest','scriptSha256':hashlib.sha256(script.encode()).hexdigest(),'script':script}
        r={'eligible':True,'destructive':False,'planHash':'digest','ddl':{'sql':sql,'sqlAppendNullableEvidenceSha256':'a'*64},'source':'s','target':'t'}
        class Lab:
            engine='SqlServer';pg=False
            def exact_expected_sql(self,*args):return sql
        f=FakeApi(state='complete',review=r,plan=p)
        exact_review(f,H(),Lab(),case,selected,True)
        del r['ddl']['sqlAppendNullableEvidenceSha256']
        with self.assertRaises(AssertionError):exact_review(f,H(),Lab(),case,selected,True)
    def test_legacy_and_collision_are_independent_cases(self):
        for engine in ('SqlServer','PostgreSql'):
            lab=WebColumnLab(H(),engine)
            self.assertEqual(lab.legacy.name,'bg_col_append_legacy')
            self.assertEqual(lab.collision.name,'bg_col_append_collision')
            self.assertEqual(len(lab.legacy.columns),1)
            self.assertEqual(len(lab.collision.columns),3)

if __name__=='__main__':unittest.main()
