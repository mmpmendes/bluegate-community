import unittest
from pg_broad_append_normal_web import CASE,TYPES,expected_sql,EVIDENCE,TERMINAL
from column_append_normal_web import command_exact

class BroadWebTests(unittest.TestCase):
    def test_complete_native_ten_columns(self):
        sql=expected_sql('bg_id_scope.bg_col_append_other')
        self.assertEqual(len(TYPES),10)
        self.assertEqual(len(sql.splitlines()),10)
        self.assertEqual([x.split(' ADD COLUMN ')[1].split()[0] for x in sql.splitlines()],[c.name for c in CASE.columns])
        self.assertIn('pg_catalog.bpchar(4) NULL;',sql)
        self.assertIn('pg_catalog.timestamptz(3) NULL;',sql)
    def test_no_missing_or_extra_commands(self):
        sql=expected_sql('bg_id_scope.bg_col_append_other')
        for mutant in ('\n'.join(sql.splitlines()[1:]),sql+'\nDROP TABLE x;',sql.replace(' NULL;',' NOT NULL;',1),sql.replace('numeric(18,4)','numeric(18,3)')):
            self.assertFalse(command_exact(mutant,sql,'PostgreSql'))
    def test_distinct_bridge(self):
        self.assertEqual(EVIDENCE,'pgBroadAppendEvidenceSha256')
        self.assertEqual(TERMINAL,'pg_broad_nullable_append_commit_verified')

if __name__=='__main__':unittest.main()
