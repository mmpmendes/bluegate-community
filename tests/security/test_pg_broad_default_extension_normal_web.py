import unittest
import pg_broad_default_typed_native as P
import pg_broad_default_extension_native as N
import pg_broad_default_extension_normal_web as W
import pg_broad_null_fill_typed_native as F
from column_existing_default_fill_normal_web import PG_LITERALS

class H:LAB='offline'
class PgBroadDefaultExtension(unittest.TestCase):
    def test_existing_cohorts_preserved_and_extension_is_explicit(self):
        self.assertEqual(len(P.CASES),3);self.assertEqual(len(P.FIELDS),9)
        self.assertEqual(len(N.CASES),2);self.assertEqual(len(N.FIELDS),5)
        self.assertFalse(set(P.CASES)&set(N.CASES))
        self.assertEqual(len(F.STANDARD_CASES),9);self.assertEqual(len(F.EXTENSION_CASES),5)
        self.assertFalse(set(F.STANDARD_CASES)&set(F.EXTENSION_CASES))
    def test_exact_native_bounds_and_utf8_padding_oracle(self):
        self.assertEqual(N.CURRENT_WIRE,('V7fff','V7fffffffffffffff','V'+('é   '.encode('utf-8')).hex(),'V'+("Å'漢  ".encode('utf-8')).hex(),'V'+('Ω尾 '.encode('utf-8')).hex()))
        self.assertEqual(N.OLD_WIRE[:2],('V8000','V8000000000000000'))
        self.assertEqual(tuple('V'+v[0] for v in F.EXTENSION_WIRE.values()),N.OLD_WIRE)
        self.assertEqual(tuple('V'+v[1] for v in F.EXTENSION_WIRE.values()),N.CURRENT_WIRE)
    def test_whole_suffix_sql_and_effect_for_required_nullable(self):
        lab=N.Lab(H(),'PostgreSql')
        for name in N.CASES:
            commands=W.expected_commands(lab,name);effect=W.expected_effect(name)
            self.assertEqual(len(commands),5)
            self.assertIn("DEFAULT '32767'::pg_catalog.int2",commands[0])
            self.assertIn("DEFAULT '9223372036854775807'::pg_catalog.int8",commands[1])
            self.assertIn("E'é   '::pg_catalog.bpchar(4)",commands[2])
            self.assertIn("E'Å''漢  '::pg_catalog.varchar(12)",commands[3])
            self.assertIn("E'Ω尾 '::pg_catalog.varchar",commands[4])
            self.assertTrue(all(c.endswith(' NOT NULL;' if W.required(name) else ' NULL;') for c in commands))
            self.assertIn('small_value = 32767::pg_catalog.int2',effect)
            self.assertNotIn('-32768',effect)
        self.assertEqual(tuple(PG_LITERALS[k] for k in F.EXTENSION_CASES),tuple(v[1] for v in W.CANONICAL))

if __name__=='__main__':unittest.main()
