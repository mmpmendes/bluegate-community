import unittest
import pg_existing_schema_normal_apply as fixture


class H:
    WRITE='fixture-write'
    READ='fixture-read'
    def connection(self,engine,port,user,password): return user


class Lab:
    h=H()
    names=('source','target')
    def snapshot(self,*args,**kwargs): return ('synthetic',)
    def parent_raw(self,*args): return 'parent'
    def rows(self,*args): return ('target rows',)


class Api:
    def __init__(self):self.paths=[]
    def req(self,path,body=None):
        self.paths.append(path)
        return 200,{'mode':'ordinary_schema_group','canPreview':False,'canPreviewExecution':False,'canApply':False,'canExport':False}


class Contract(unittest.TestCase):
    def test_closed_capability_never_submits_review_or_apply(self):
        for case in fixture.CASES:
            with self.subTest(case=case):
                api=Api()
                with self.assertRaises(AssertionError):
                    fixture.run_case(api,Lab(),case,'restore','dbcmp',('synthetic',),'backup',1234,False,True)
                self.assertEqual(api.paths,[fixture.ROUTE+'capability'])
    def test_empty_cases_retain_namespace_and_only_source_has_tables(self):
        for case in fixture.CASES[:2]:
            target=fixture.fixture_sql(case,False);source=fixture.fixture_sql(case,True)
            self.assertIn('CREATE SCHEMA',target)
            self.assertNotIn('CREATE TABLE',target)
            self.assertEqual(source.count('CREATE TABLE'),case[1])
    def test_populated_cases_have_distinct_reference_and_rows(self):
        for case in fixture.CASES[2:]:
            source=fixture.fixture_sql(case,True);target=fixture.fixture_sql(case,False)
            self.assertIn('VALUES (37,101),(99,202)',target)
            self.assertIn('REFERENCES '+case[0]+'.parent('+('code' if case[0].endswith('_uq') else 'id')+')',source)
            self.assertIn('ON UPDATE NO ACTION ON DELETE NO ACTION',source)
            self.assertNotIn('CREATE TABLE '+case[0]+'.child',target)
    def test_stale_and_writer_codes_are_specific(self):
        for case in fixture.CASES:
            committed,wrong,stale=fixture.codes(case)
            self.assertTrue(committed[0].endswith('_commit_verified'))
            self.assertTrue(wrong[0].endswith('_preflight'))
            self.assertTrue(stale[0].endswith('_stale_review'))


if __name__=='__main__': unittest.main()
