"""Offline controls only; no server, Docker or native mutations."""
import unittest
from unittest.mock import Mock, patch
from pg_empty_required_append_normal_web import *
from pg_empty_required_append_typed_native import SELECTOR as NATIVE_SELECTOR

class WebFixture(unittest.TestCase):
    def setUp(self):
        self.lab=Lab(Mock(LAB='unit'),'PostgreSql')
    def test_all_commands_are_exact_no_default(self):
        for name in CASES:
            sql=expected_sql(self.lab,name)
            self.assertEqual(len(sql.splitlines()),len(columns(name)))
            self.assertTrue(all(line.endswith(' NOT NULL;') for line in sql.splitlines()))
            self.assertNotIn('DEFAULT',sql)
            self.assertNotIn('INSERT',sql)
            self.assertTrue(command_exact(sql,sql,'PostgreSql'))
        self.assertIn('pg_catalog.timestamptz(6)',expected_sql(self.lab,BROAD))
        self.assertIn('pg_catalog.int2',expected_sql(self.lab,INTS))
        self.assertIn('pg_catalog.int8',expected_sql(self.lab,INTS))
    def test_no_unqualified_selector(self):
        self.assertNotEqual(SELECTOR,NATIVE_SELECTOR)
        args=['fixture','--candidate','/nonexistent','--src','0'*40,'--mode','closed','--case',BROAD]
        with patch('sys.argv',args),patch.dict('os.environ',{},clear=True):
            with self.assertRaises(SystemExit):main()
        with patch('sys.argv',args),patch.dict('os.environ',{NATIVE_SELECTOR:'1','BLUEGATE_LAB_TERMS_ACCEPTED':'1'},clear=True):
            with self.assertRaises(SystemExit):main()
    def test_review_fixture_does_not_assert_owner_proof_at_preview(self):
        self.assertEqual(PENDING,'pgEmptyRequiredAppendOwnerRowsPending')
        self.assertEqual(EVIDENCE,'pgEmptyRequiredAppendEvidenceSha256')
        self.assertNotIn('DEFAULT',expected_sql(self.lab,LATE))
    def test_closed_exercise_never_dispatches(self):
        lab=self.lab;lab.raw_case=Mock(return_value={'rows':()})
        api=Mock()
        rows={c.name:{'state':'SourceOnly','differenceId':str(i)} for i,c in enumerate(columns(INTS))}
        with patch('pg_empty_required_append_normal_web.selected_rows',return_value=rows),patch('pg_empty_required_append_normal_web.refused') as refuse:
            exercise(api,lab,INTS,{'rows':()},'closed','writer','reader')
            self.assertEqual(refuse.call_count,2)
            api.apply.assert_not_called()
if __name__=='__main__':unittest.main()
