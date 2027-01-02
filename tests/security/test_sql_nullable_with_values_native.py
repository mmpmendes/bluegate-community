"""Offline-only checks for explicit native WITH VALUES fixture."""
import unittest
from unittest.mock import Mock
from sql_nullable_with_values_native import CASES, WithValuesLab, LATE

class H:
    LAB='offline'
class NativeWithValuesFixtureTests(unittest.TestCase):
    def test_source_has_same_ordinary_nullable_catalogue(self):
        lab=WithValuesLab(H())
        for case in CASES:
            source=lab.create_case(case,True);target=lab.create_case(case,False)
            self.assertIn(' NULL CONSTRAINT DF_'+case.name+' DEFAULT',source)
            self.assertNotIn('WITH VALUES',source)
            self.assertNotIn('DEFAULT',target)
            self.assertFalse(case.required)
        self.assertEqual({c.reject for c in CASES if c.reject},{'null','expression','empty'})
        self.assertEqual(sum(c.name==LATE for c in CASES),1)
    def test_historical_values_never_source_copy_or_null(self):
        lab=WithValuesLab(H());c=CASES[0]
        lab.expected_hex=Mock(return_value='FFFFFFF9')
        lab.all_rows=Mock(return_value='-7|FFFFFFF9\n-7|FFFFFFF9\n9|FFFFFFF9')
        self.assertTrue(lab.historical('dst',c,'-7\n-7\n9'))
        lab.all_rows.return_value='-7|N\n-7|FFFFFFF9\n9|FFFFFFF9'
        self.assertFalse(lab.historical('dst',c,'-7\n-7\n9'))
        lab.all_rows.return_value='-7|FFFFFFF9\n9|FFFFFFF9'
        self.assertFalse(lab.historical('dst',c,'-7\n-7\n9'))

if __name__=='__main__':unittest.main()
