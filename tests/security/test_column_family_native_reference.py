import unittest
from column_family_native_reference import ColumnLab, SQL_CASES, PG_CASES, NEGATIVE, DEFAULT_PLAN, WIDEN_PLAN

class H:
    LAB='offline'

class ColumnFixtureTests(unittest.TestCase):
    def test_exact_append_order(self):
        for engine,cases in [('SqlServer',SQL_CASES),('PostgreSql',PG_CASES)]:
            lab=ColumnLab(H(),engine)
            for case in cases:
                command=lab.append_sql(case.name,case.columns)
                offsets=[command.index(c.name) for c in case.columns]
                self.assertEqual(offsets,sorted(offsets))
                self.assertEqual(len(set(offsets)),len(case.columns))
                self.assertEqual(command.count(' NULL'),len(case.columns))
                self.assertNotIn('DEFAULT',command)
                if lab.pg:self.assertEqual(command.count('ADD COLUMN'),len(case.columns))
    def test_source_shape_only(self):
        for engine,cases in [('SqlServer',SQL_CASES),('PostgreSql',PG_CASES)]:
            lab=ColumnLab(H(),engine)
            for case in cases:
                source,target=lab.create_case(case,True),lab.create_case(case,False)
                for col in case.columns:
                    self.assertIn(col.name,source)
                    self.assertNotIn(col.name,target)
                if case.prefix=='identity':
                    self.assertIn('IDENTITY(10,1)',source)
                    self.assertIn('PRIMARY KEY NONCLUSTERED',target)
                    self.assertIn('CREATE NONCLUSTERED INDEX',source)
    def test_native_reference_values(self):
        for engine,cases in [('SqlServer',SQL_CASES),('PostgreSql',PG_CASES)]:
            lab=ColumnLab(H(),engine)
            for case in cases:
                sql=lab.witness_insert(case)
                for col in case.columns:
                    self.assertIn(col.lower,sql)
                    self.assertIn(col.upper,sql)
    def test_negative_names_disjoint(self):
        self.assertEqual(len(set(NEGATIVE)),3)
        self.assertTrue(set(NEGATIVE).isdisjoint(c.name for c in SQL_CASES+PG_CASES))
    def test_future_plan_never_executes(self):
        for engine in ('SqlServer','PostgreSql'):
            self.assertGreaterEqual(len(DEFAULT_PLAN[engine]),8)
            self.assertGreaterEqual(len(WIDEN_PLAN[engine]),6)
            self.assertTrue(any('-' in x[1] and '0' in x for x in DEFAULT_PLAN[engine] if x[0] in ('integer','int')))
    def test_unapproved_object_name_rejected(self):
        for engine in ('SqlServer','PostgreSql'):
            with self.assertRaises(AssertionError):
                ColumnLab(H(),engine).qname('not_a_fixture')

if __name__=='__main__':unittest.main()
