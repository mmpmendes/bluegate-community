import unittest
from pg_mixed_additional_default_normal_web import expected_commands,expected_effect,CASES,LABEL,OP,PENDING,EMPTY
from pg_mixed_additional_default_typed_native import Lab

class H:LAB='offline'
class MixedNormalWeb(unittest.TestCase):
    def test_exact_mixed_sql_for_all_native_cases(self):
        lab=Lab(H(),'PostgreSql')
        for n in CASES:
            cmds=expected_commands(lab,n)
            self.assertEqual(len(cmds),4)
            self.assertIn("pg_catalog.int4 DEFAULT '7'::pg_catalog.int4 NULL;",cmds[0])
            self.assertIn("pg_catalog.float4 DEFAULT '2.5'::pg_catalog.float4 NOT NULL;",cmds[1])
            self.assertIn("pg_catalog.int8 DEFAULT '8'::pg_catalog.int8 NOT NULL;",cmds[2])
            self.assertNotIn('DEFAULT',cmds[3])
            self.assertTrue(cmds[3].endswith(' NOT NULL;' if lab.required_no_default(n) else ' NULL;'))
    def test_exact_effect_current_literals_and_pending_empty(self):
        lab=Lab(H(),'PostgreSql')
        for n in CASES:
            effect=expected_effect(lab,n)
            self.assertIn('new_int NULL DEFAULT 7::pg_catalog.int4',effect)
            self.assertIn("new_real NOT NULL DEFAULT '2.5'::pg_catalog.float4",effect)
            self.assertNotIn('1.25',effect)
            self.assertIn('new_flag '+('NOT NULL' if lab.required_no_default(n) else 'NULL')+' sem DEFAULT',effect)
            self.assertEqual('contagem ainda não foi verificada' in effect,lab.required_no_default(n))
    def test_distinct_closed_spec(self):
        self.assertIn('mixed',LABEL)
        self.assertEqual((OP,PENDING,EMPTY),('pgAdditionalDefaultOperation','pgMixedDefaultOwnerRowsPending','pgMixedDefaultRequiresEmpty'))

if __name__=='__main__':unittest.main()
