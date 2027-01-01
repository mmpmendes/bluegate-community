import unittest
from pg_additional_default_normal_web import CANONICAL,CASES,expected_commands,expected_effect,reviewed_body,missing_payload
from pg_additional_default_typed_native import AdditionalDefaultLab,FIELDS
class H:LAB='offline'
class AdditionalDefaultNormalWeb(unittest.TestCase):
    def test_independent_four_ordered_literal_commands(self):
        lab=AdditionalDefaultLab(H(),'PostgreSql')
        for n in CASES:
            cmds=expected_commands(lab,n)
            self.assertEqual(len(cmds),4)
            self.assertIn("'2.5'::pg_catalog.float4",cmds[0])
            self.assertIn("'-0'::pg_catalog.float8",cmds[1])
            self.assertIn("'24:00:00.000000+05:30:00'::pg_catalog.timetz",cmds[2])
            self.assertIn("'-2 mons 3 days -1234567 microseconds'::pg_catalog.interval",cmds[3])
            self.assertTrue(all(c.endswith(' NOT NULL;' if n==CASES[0] else ' NULL;') for c in cmds))
    def test_current_not_source_historical_effect(self):
        for n in CASES:
            effect=expected_effect(n)
            self.assertIn('f32 = \'2.5\'::pg_catalog.float4',effect)
            self.assertNotIn('1.25',effect)
            self.assertIn('histórico anteriores',effect)
    def test_native_array_token_not_substitution(self):
        def w(v):return v.to_bytes(4,'big',signed=True)
        value=bytes.fromhex('40200000')
        raw=b''.join(w(x) for x in (1,0,700,1,1,len(value)))+value
        column={'missing':True,'missingBytes':raw.hex(),'raw':{'atttypid':'700'}}
        self.assertTrue(missing_payload(column,'V40200000'))
        self.assertFalse(missing_payload(column,'V3fa00000'))
if __name__=='__main__':unittest.main()
