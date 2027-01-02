"""Offline fixture wiring only. No Docker or database commands."""
import os
import sys
import unittest
from unittest.mock import Mock,patch
from sql_broad_existing_default_fill_native import CASES, REMAINING_CASES, ALL_CASES, FillLab, main, expected_text_or_binary, exact_stats_effect


class FixtureTests(unittest.TestCase):
    def test_fixed_cases_seed_distinct_history_and_named_default(self):
        lab=object.__new__(FillLab)
        lab.pg=False
        lab.h=Mock()
        lab.tx=Mock()
        lab.admin=Mock()
        for c in ALL_CASES:
            with self.subTest(c=c.name):
                lab.tx.reset_mock()
                lab.seed('src',c,True)
                lab.seed('dst',c,False)
                source_ddl=lab.tx.call_args_list[0].args[1]
                target_ddl=lab.tx.call_args_list[2].args[1]
                source_data=lab.tx.call_args_list[1].args[1]
                target_data=lab.tx.call_args_list[3].args[1]
                self.assertIn('NOT NULL',source_ddl)
                self.assertIn('payload '+c.typ,target_ddl)
                self.assertEqual('CONSTRAINT df_'+c.name in source_ddl,c.reject!='missing')
                self.assertNotIn('WITH VALUES',source_ddl+target_ddl)
                self.assertIn(c.explicit,source_data)
                if c.reject!='no_null':
                    self.assertEqual(target_data.count('(1,NULL,9)'),2)

    def test_remaining_finite_manifest_and_native_padded_bytes(self):
        positive=[c for c in REMAINING_CASES if not c.reject]
        self.assertEqual(len(positive),7)
        self.assertEqual({c.typ.split('(')[0] for c in positive},{'varchar','char','nchar','binary','numeric'})
        self.assertFalse(set(CASES)&set(REMAINING_CASES))
        expected={'bg_tf_vc':'E920','bg_tf_vc_utf8':'C3A920','bg_tf_char':'E9202020','bg_tf_char_utf8':'C3A92020','bg_tf_nchar':'580020002000200020002000','bg_tf_fixedbin':'AB000000'}
        for c in positive:
            if c.name in expected:self.assertEqual(expected_text_or_binary(c,c.explicit),expected[c.name])
        self.assertEqual({c.reject for c in REMAINING_CASES if c.reject},{'padding','rounding','encoding'})
    def test_exact_selected_auto_statistic_scope(self):
        auto=('selected','10','2','_WA_Sys','1','0','0','0','0','1','2','payload','1')
        other=('other','11','2','other_stat','1','0','0','0','0','1','2','payload','1')
        self.assertTrue(exact_stats_effect((other,),(auto,other),'selected'))
        self.assertTrue(exact_stats_effect((),(),'selected'))
        self.assertFalse(exact_stats_effect((other,),(auto,),'selected'))
        self.assertFalse(exact_stats_effect((),(auto[:10]+('1','id','1'),),'selected'))
        self.assertFalse(exact_stats_effect((),(auto[:4]+('0','1')+auto[6:],),'selected'))
    def test_exact_null_count_from_whole_tuple_tokens(self):
        lab=object.__new__(FillLab)
        c=CASES[0]
        lab.rows=Mock(return_value=('V01:N:V09','V01:N:V09','V02:V00:N','V03:V01:V04'))
        self.assertEqual(lab.num_null('dst',c),2)
        lab.rows.assert_called_once_with('dst',c.name)

    def test_wrong_selector_rejects_before_candidate_or_host(self):
        with patch.dict(os.environ,{'BLUEGATE_SQL_NATIVE_NULL_FILL_ONLY':'1','BLUEGATE_LAB_TERMS_ACCEPTED':'1'},clear=True),patch.object(
            sys,'argv',['fixture','--candidate','/not-a-checkout','--src','unused']),patch('sql_broad_existing_default_fill_native.exact_candidate') as build:
            with self.assertRaises(SystemExit):
                main()
            build.assert_not_called()


if __name__=='__main__':
    unittest.main()
