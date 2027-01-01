import unittest
from pg_broad_default_normal_web import CASES,CANONICAL,expected_commands,expected_effect,missing_payload,reviewed_body
class Lab:schema='bg_id_scope'
class BroadDefaultWebTests(unittest.TestCase):
    def test_only_add_scopes_and_exact_literals(self):
        self.assertEqual(CASES,('bg_col_default_broad','bg_col_default_nullable'))
        for i,name in enumerate(CASES):
            commands=expected_commands(Lab(),name)
            self.assertEqual(len(commands),9)
            self.assertTrue(all('DEFAULT ' in x and x.endswith(' NOT NULL;' if i==0 else ' NULL;') for x in commands))
            self.assertIn("E'Å漢𝄞 O''Reilly '::pg_catalog.text",commands[2])
            self.assertIn(r"E'\\xff000100'::pg_catalog.bytea",commands[3])
            self.assertIn("E'2024-02-29T07:04:56.123456+00'::pg_catalog.timestamptz",commands[-1])
        with self.assertRaises(AssertionError):expected_commands(Lab(),'bg_col_default_future')
    def test_historical_effect_required_both(self):
        for name in CASES:
            effect=expected_effect(name)
            self.assertIn('todas as linhas existentes',effect)
            for _,literal in CANONICAL:self.assertIn(literal,effect)
            self.assertIn('Não são copiados dados da origem',effect)
        req={'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'c'}
        self.assertTrue(reviewed_body(req,'writer')['existingRowsConfirmed'])
        self.assertFalse(reviewed_body(req,'writer',existingRowsConfirmed=False)['existingRowsConfirmed'])
    def test_exact_native_missing_binary_array(self):
        def array(typ,value,header=None):
            fields=header or [1,0,typ,1,1,len(value)]
            return {'missing':True,'missingBytes':(''.join(x.to_bytes(4,'big',signed=True).hex() for x in fields)+value.hex()),'raw':{'atttypid':typ}}
        self.assertTrue(missing_payload(array(16,b'\x01'),'V01'))
        self.assertFalse(missing_payload(array(16,b'\x00'),'V01'))
        self.assertFalse(missing_payload(array(16,b'\x01',[1,0,23,1,1,1]),'V01'))
        self.assertFalse(missing_payload(array(16,b'\x01',[1,0,16,2,1,1]),'V01'))
        self.assertFalse(missing_payload(array(16,b'\x01',[1,0,16,1,1,2]),'V01'))
if __name__=='__main__':unittest.main()
