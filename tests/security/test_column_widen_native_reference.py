import unittest
from column_widen_native_reference import WidenLab, SQL_CASES, PG_CASES, canonical_rows, digest, MAX_ROWS

class H:
    LAB = 'offline'

class WidenManifestTests(unittest.TestCase):
    def test_unique_and_family_coverage(self):
        for engine,cases in [('SqlServer',SQL_CASES),('PostgreSql',PG_CASES)]:
            self.assertGreaterEqual(len(cases),8)
            self.assertEqual(len(cases),len({c.name for c in cases}))
            self.assertTrue({'integer','numeric','temporal','character'}<={c.family for c in cases})
            if engine=='SqlServer':
                self.assertTrue({'unicode','binary'}<={c.family for c in cases})
            else:
                self.assertTrue({'bg_col_widen_varchar','bg_col_widen_int'}<={c.name for c in cases})
            self.assertTrue(any(not c.nullable for c in cases))
            self.assertTrue(any(c.nullable for c in cases))

    def test_ddl_only_selected_column(self):
        for engine,cases in [('SqlServer',SQL_CASES),('PostgreSql',PG_CASES)]:
            lab=WidenLab(H(),engine)
            for c in cases:
                source,target=lab.create_widen(c,True),lab.create_widen(c,False)
                self.assertIn('payload '+c.new_type,source);self.assertIn('payload '+c.old_type,target)
                ddl=lab.widen(c);self.assertIn('ALTER COLUMN payload',ddl)
                self.assertIn(c.new_type,ddl);self.assertNotIn('DROP',ddl)
                self.assertEqual(c.with_id, 'id int NOT NULL' in source)
                if engine=='SqlServer':self.assertIn(' NULL' if c.nullable else ' NOT NULL',ddl)
                else:self.assertIn(' TYPE ',ddl)
                with self.assertRaises(AssertionError):lab.qname('not_allowlisted')

    def test_seed_is_different_and_duplicate_nullable(self):
        for engine,cases in [('SqlServer',SQL_CASES),('PostgreSql',PG_CASES)]:
            lab=WidenLab(H(),engine)
            for c in cases:
                dest,n=lab.seed_rows(c,False);source,m=lab.seed_rows(c,True)
                self.assertEqual(m,1);self.assertEqual(n,len(c.old_values)+1+int(c.nullable))
                self.assertGreaterEqual(dest.count(c.old_values[0]),2)
                for value in c.old_values:self.assertIn(value,dest)
                self.assertIn(c.new_value,source)
                if c.nullable:self.assertIn('NULL',dest)
                else:self.assertNotIn('NULL',dest)

    def test_native_projection_and_roundtrip(self):
        for engine,cases in [('SqlServer',SQL_CASES),('PostgreSql',PG_CASES)]:
            lab=WidenLab(H(),engine)
            for c in cases:
                desired=lab.query_rows(c)
                roundtrip=lab.query_rows(c,False,True)
                self.assertIn('CAST(payload AS '+c.new_type+')',desired)
                self.assertIn('CAST(CAST(payload AS '+c.new_type+') AS '+c.old_type+')',roundtrip)
                self.assertIn("'N' ELSE 'V'",desired)
                if lab.pg:
                    self.assertIn('pg_catalog.'+c.new_send+'(',desired)
                    self.assertIn('pg_catalog.'+c.old_send+'(',roundtrip)
                    self.assertIn("id::text||':'",desired)
                else:
                    self.assertIn('CONVERT(varbinary(max)',desired)
                self.assertNotIn('float',desired.lower())

    def test_exact_multiset_token_and_null(self):
        a=canonical_rows('1:Vff00\n1:VFF00\n2:N\n3:V',True,4)
        b=canonical_rows('3:V\n2:N\n1:VFF00\n1:Vff00',True,4)
        self.assertEqual(a,b)
        self.assertEqual(digest(a),digest(b))
        self.assertEqual(a.count('1:VFF00'),2)
        self.assertNotEqual(a,canonical_rows('1:VFF00\n2:N\n3:V',True,3))
        self.assertNotEqual(canonical_rows('N',False,1),canonical_rows('V',False,1))
        self.assertNotEqual(canonical_rows('1:V0001\n2:V0002',True),canonical_rows('2:V0001\n1:V0002',True))

    def test_no_tolerating_partial_or_unexpected_output(self):
        for output in ('SQL error','1:V0','01:V00','1:N\n\n2:V','V','1:Vgg'):
            with self.assertRaises(AssertionError):canonical_rows(output,True)
        with self.assertRaises(AssertionError):canonical_rows('N',False,2)
        with self.assertRaises(AssertionError):canonical_rows(('V\n'*MAX_ROWS)+'V',False)
        with self.assertRaises(AssertionError):canonical_rows('1:V00',False)

if __name__=='__main__':unittest.main()
