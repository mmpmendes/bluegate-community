"""Offline fixture wiring controls; no Docker or native execution."""
import os
import sys
import unittest
from unittest.mock import Mock, patch
from sql_integer_default_typed_native import CASES, DefaultLab, main


class DefaultFixtureTests(unittest.TestCase):
    def test_fixed_source_and_target_ddl(self):
        lab=object.__new__(DefaultLab)
        lab.pg=False
        lab.schema='dbo'
        for case in CASES:
            with self.subTest(case=case.name):
                source=lab.create_case(case,True)
                target=lab.create_case(case,False)
                self.assertIn('CONSTRAINT DF_'+case.name+' DEFAULT',source)
                self.assertEqual('CONSTRAINT DF_'+case.name+' DEFAULT' in target,case.kind=='replace')
                self.assertEqual('seed bigint NOT NULL' in target,case.append)
                self.assertEqual('n '+case.typ in target,not case.append)
                self.assertNotIn('WITH VALUES',source+target)
                if case.reject=='expression':
                    self.assertIn('1+2',source)
                else:
                    self.assertIn(str(case.literal),source)

    def test_historical_oracle_distinguishes_required_and_nullable(self):
        lab=object.__new__(DefaultLab)
        lab.admin=Mock(side_effect=['-7\n-7\n9','0'])
        old='-7\n-7\n9'
        required=CASES[0]
        self.assertTrue(lab.expected_history('dst',required,old))
        self.assertIn('n IS NULL OR n <> CONVERT(int, 0)',lab.admin.call_args.args[1])
        lab.admin=Mock(side_effect=[old,'0'])
        nullable=next(c for c in CASES if c.kind=='nullable')
        self.assertTrue(lab.expected_history('dst',nullable,old))
        self.assertIn('n IS NOT NULL',lab.admin.call_args.args[1])
        lab.admin=Mock(side_effect=['-7\n9\n9'])
        self.assertFalse(lab.expected_history('dst',required,old))

    def test_missing_or_wrong_selector_stops_before_executor(self):
        for env in ({}, {'BLUEGATE_SQL_APPEND_NULLABLE_NATIVE_ONLY':'1','BLUEGATE_LAB_TERMS_ACCEPTED':'1'}):
            with patch.dict(os.environ,env,clear=True),patch.object(sys,'argv',['fixture','--candidate','/not-a-checkout','--src','unused']),patch('sql_integer_default_typed_native.exact_candidate') as build:
                with self.assertRaises(SystemExit):
                    main()
                build.assert_not_called()


if __name__=='__main__':
    unittest.main()
