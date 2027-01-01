"""Offline fixture controls only, never starts Docker."""
import os
import sys
import unittest
from unittest.mock import Mock,patch
from sql_typed_default_native import CASES, TypedLab, main


class TypedDefaultFixtureTests(unittest.TestCase):
    def test_fixed_literal_cases_build_only_source_default(self):
        lab=object.__new__(TypedLab)
        lab.pg=False
        for c in CASES:
            with self.subTest(case=c.name):
                source=lab.create_case(c,True)
                target=lab.create_case(c,False)
                self.assertIn('CONSTRAINT DF_'+c.name+' DEFAULT ('+c.literal+')',source)
                self.assertNotIn('DEFAULT',target)
                self.assertIn('seed bigint NOT NULL',target)
                self.assertNotIn('WITH VALUES',source)
                if c.coll:
                    self.assertIn('COLLATE '+c.coll,source)

    def test_unicode_native_reference_must_equal_actual_utf16(self):
        lab=object.__new__(TypedLab)
        c=next(c for c in CASES if c.name=='bg_td_nv_req')
        lab.admin=Mock(return_value='Å漢𝄞 '.encode('utf-16-le').hex().upper())
        self.assertEqual(lab.expected_hex('dst',c,c.literal),'Å漢𝄞 '.encode('utf-16-le').hex().upper())
        lab.admin.return_value='3F'
        with self.assertRaises(AssertionError):
            lab.expected_hex('dst',c,c.literal)

    def test_history_never_uses_default_for_nullable_append(self):
        lab=object.__new__(TypedLab)
        c=next(c for c in CASES if c.name=='bg_td_nv_null')
        old='-7\n-7\n9'
        lab.admin=Mock(side_effect=[old,'0'])
        self.assertTrue(lab.historical('dst',c,old))
        self.assertIn('n IS NOT NULL',lab.admin.call_args.args[1])

    def test_wrong_selector_refused_before_host_or_build(self):
        with patch.dict(os.environ,{'BLUEGATE_SQL_INTEGER_DEFAULT_NATIVE_ONLY':'1','BLUEGATE_LAB_TERMS_ACCEPTED':'1'},clear=True),patch.object(
            sys,'argv',['fixture','--candidate','/nonexistent','--src','unused']),patch('sql_typed_default_native.exact_candidate') as build:
            with self.assertRaises(SystemExit):
                main()
            build.assert_not_called()


if __name__=='__main__':
    unittest.main()
