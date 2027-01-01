import unittest
from pg_additional_nullable_append_normal_web import WebLab,expected_sql,LEGACY,EVIDENCE,TERMINAL,VARIABLE_CASES,chosen_cases
import pg_additional_nullable_append_native as P
class H:LAB='offline'
class AdditionalWebTests(unittest.TestCase):
    def test_exact_five_or_six_ordered(self):
        lab=WebLab(H(),'PostgreSql')
        a=expected_sql(lab,P.CASES[0]);b=expected_sql(lab,P.CASES[1])
        self.assertEqual(len(a.splitlines()),5);self.assertEqual(len(b.splitlines()),6)
        self.assertIn('pg_catalog.float4 NULL;',a)
        self.assertIn('interval day to second(3) NULL;',a)
        self.assertIn('interval year to month NULL;',a)
        self.assertTrue(b.endswith('pg_catalog.text NULL;'))
    def test_legacy_int_control_excluded(self):
        lab=WebLab(H(),'PostgreSql')
        self.assertIn('integer NULL',lab.exact_expected_sql(LEGACY,True))
        self.assertIn(LEGACY,lab.cases)
        self.assertIn('id int NOT NULL',lab.create_case(LEGACY,False))
        self.assertIn(LEGACY.columns[0].name+' integer NULL',lab.create_case(LEGACY,True))
        self.assertEqual(EVIDENCE,'pgAdditionalAppendEvidenceSha256')
        self.assertEqual(TERMINAL,'pg_additional_nullable_append_commit_verified')
    def test_opt_in_variable_shapes(self):
        lab=WebLab(H(),'PostgreSql')
        a,b=VARIABLE_CASES
        self.assertEqual(len(lab.base(a)),3);self.assertEqual(len(lab.base(b)),4)
        self.assertEqual(len(lab.tail(a)),2);self.assertEqual(len(lab.tail(b)),3)
        self.assertEqual(lab.tail(a)[0][1],'interval year to month')
        self.assertEqual(lab.tail(a)[1][1],'time(3) with time zone')
        self.assertEqual(lab.tail(b)[0][1],'interval day to second(3)')
        self.assertEqual(lab.tail(b)[1][1],'text')
        self.assertEqual(lab.tail(b)[2][1],'double precision')
        self.assertFalse(lab.creates_toast(a));self.assertTrue(lab.creates_toast(b))
        self.assertEqual(len(expected_sql(lab,a).splitlines()),2)
        self.assertEqual(len(expected_sql(lab,b).splitlines()),3)
        self.assertIn('next_span,next_clock',lab.probe_insert(a))
        self.assertIn('new_interval,new_text,new_double',lab.probe_insert(b))
    def test_variable_never_implicit_or_repeats_legacy(self):
        self.assertEqual(chosen_cases(None),(P.CASES,True))
        self.assertEqual(chosen_cases([VARIABLE_CASES[0]]),((VARIABLE_CASES[0],),False))
        self.assertEqual(chosen_cases(list(VARIABLE_CASES)),(VARIABLE_CASES,False))
        self.assertEqual(chosen_cases([P.CASES[1]]),((P.CASES[1],),True))
        with self.assertRaises(AssertionError):chosen_cases([VARIABLE_CASES[0],VARIABLE_CASES[0]])
if __name__=='__main__':unittest.main()
