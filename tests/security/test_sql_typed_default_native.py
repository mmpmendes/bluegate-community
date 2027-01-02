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
        lab.all_rows=Mock(return_value='-7|N\n-7|N\n9|N')
        self.assertTrue(lab.historical('dst',c,old))
        lab.all_rows.return_value='-7|N\n9|N\n9|N'
        self.assertFalse(lab.historical('dst',c,old))

    def test_full_finite_matrix_both_append_operations_and_null_literal(self):
        positive=[c for c in CASES if not c.reject]
        families={c.typ.split('(')[0] for c in positive}
        self.assertEqual(families,{'tinyint','smallint','bit','uniqueidentifier','char','varchar','nchar','nvarchar','binary','varbinary','decimal','numeric','date','time','datetime2','datetimeoffset'})
        self.assertTrue(all({c.required for c in positive if c.typ.split('(')[0]==typ}=={True,False} for typ in families))
        self.assertTrue(any(c.literal=='NULL' and not c.required for c in positive))
        self.assertTrue({c.reject for c in CASES if c.reject}>={'collision','expression','encoding','padding','rounding'})
    def test_required_varchar_trailing_negative_and_exact_positive_profiles(self):
        for suffix in ('vc','utf8'):
            bad=next(c for c in CASES if c.name=='bg_td_'+suffix+'_req')
            good=next(c for c in CASES if c.name=='bg_td_'+suffix+'_req_exact')
            self.assertTrue(bad.required and bad.literal.endswith(" '") and bad.reject=='trailing-space')
            self.assertTrue(good.required and not good.literal.endswith(" '") and good.reject is None)
        self.assertTrue(all(not c.reject and not c.required and c.literal.endswith(" '") for c in CASES if c.name in ('bg_td_vc_null','bg_td_utf8_vc_null')))
    def test_ascii_fixed_native_reference_and_association(self):
        lab=object.__new__(TypedLab)
        c=next(c for c in CASES if c.name=='bg_td_char_req')
        lab.admin=Mock(return_value="A'B ".encode('ascii').hex().upper())
        self.assertEqual(lab.expected_hex('dst',c,c.literal),"A'B ".encode('ascii').hex().upper())
        lab.admin.return_value='2 2 123 123 DF_'+c.name+' 0'
        self.assertTrue(lab.association_exact('dst',c))
        lab.admin.return_value='2 2 123 124 DF_'+c.name+' 0'
        self.assertFalse(lab.association_exact('dst',c))
    def test_wrong_selector_refused_before_host_or_build(self):
        with patch.dict(os.environ,{'BLUEGATE_SQL_INTEGER_DEFAULT_NATIVE_ONLY':'1','BLUEGATE_LAB_TERMS_ACCEPTED':'1'},clear=True),patch.object(
            sys,'argv',['fixture','--candidate','/nonexistent','--src','unused']),patch('sql_typed_default_native.exact_candidate') as build:
            with self.assertRaises(SystemExit):
                main()
            build.assert_not_called()


if __name__=='__main__':
    unittest.main()
