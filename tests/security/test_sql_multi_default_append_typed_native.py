import unittest
from sql_multi_default_append_typed_native import CASES,MultiLab,tokens,safe_driver_log,PASS_POS,PASS_NEG

class H:LAB='offline'

class MultiDefaultTests(unittest.TestCase):
    def test_fixed_matrix(self):
        self.assertEqual([c.required_cells for c in CASES[:3]],[6,0,9])
        self.assertEqual([c.required_cells for c in CASES[-2:]],[6,6])
        self.assertTrue(CASES[3].negative and CASES[4].negative)
        self.assertEqual(CASES[0].selected,('tail_default','tail_required_unicode','tail_required_big','tail_plain'))
        self.assertNotIn('tail_later',CASES[0].selected)
        self.assertEqual(CASES[0].source_cols[-1].name,'tail_later')
    def test_old_prefix_and_source_suffix(self):
        l=MultiLab(H())
        for c in CASES:
            src,dst=l.create(c,True),l.create(c,False)
            for col in c.source_cols:
                self.assertIn(col.name,src)
                self.assertNotIn(col.name,dst)
            for name in c.prefix:self.assertIn(name,dst)
        mixed=l.create(CASES[0],True)
        self.assertIn('IDENTITY(10,1)',mixed)
        self.assertIn('PRIMARY KEY NONCLUSTERED',mixed)
        self.assertIn('Latin1_General_100_CI_AS_SC',mixed)
        self.assertIn("N'Å漢 '",mixed)
    def test_future_omission_all_selected_no_unselected(self):
        l=MultiLab(H())
        for c in CASES[:3]:
            probe=l.omit_statement(c)
            for n in c.selected:self.assertIn('inserted.'+n,probe)
            self.assertNotIn('tail_later',probe)
    def test_mixed_future_modes_exact_selected_columns(self):
        l=MultiLab(H());c=CASES[-2]
        for mode in ('default','explicit','nullable_null','required_null'):
            probe=l.probe_statement(c,mode)
            self.assertNotIn('tail_later',probe)
            self.assertTrue(all('inserted.'+n in probe for n in c.selected))
        self.assertIn('DEFAULT,DEFAULT,DEFAULT,DEFAULT',l.probe_statement(c,'default'))
        self.assertIn("0,32767,'ABCD',0xFF000011",l.probe_statement(c,'explicit'))
        self.assertIn('0,NULL,NULL,0xFF000011',l.probe_statement(c,'nullable_null'))
        self.assertIn("NULL,32767,'ABCD',NULL",l.probe_statement(c,'required_null'))
    def test_driver_output_only_fixed_proof_and_diagnostic_codes(self):
        output=safe_driver_log('\n'.join(PASS_POS),'credential-secret')
        self.assertEqual(tuple(x for x in output.splitlines() if x.startswith('PASS ')),PASS_POS)
        self.assertNotIn('credential-secret',output);self.assertEqual(len(PASS_NEG),3)
        code='multi_default_native_blocked:multi_default_postcondition_after_target_graph_catalog_table'
        self.assertIn(code,safe_driver_log(code,''))
    def test_complete_tuple_tokens_preserve_duplicates_and_null(self):
        self.assertEqual(tokens('V00|N\nV00|N\nVff|V\n',2),('V00|N','V00|N','VFF|V'))
        with self.assertRaises(AssertionError):tokens('V00|bad',2)
        with self.assertRaises(AssertionError):tokens('V0',1)
        with self.assertRaises(AssertionError):tokens('V00|N',1)
if __name__=='__main__':unittest.main()
