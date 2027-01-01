import unittest
from column_signed_default_normal_web import Bridge,sql_commands,pg_commands,exact_commands,approved,check_sql_effect,SQL_EVIDENCE,SQL_EFFECT,SQL_ROWS,no_fixture_credentials
from sql_integer_default_typed_native import CASES

class SignedDefaultWebTests(unittest.TestCase):
    def test_exact_sql_signed_and_zero_commands(self):
        for c in CASES:
            cmds=sql_commands(c)
            self.assertIn('DEFAULT ('+str(c.literal)+')',cmds[-1])
            self.assertEqual(len(cmds),2 if c.kind=='replace' else 1)
            if c.append:self.assertIn(' NOT NULL ' if c.kind=='required' else ' NULL ',cmds[-1])
            self.assertTrue(exact_commands('\n'.join(cmds),cmds))
    def test_exact_pg_order_and_int_min(self):
        c=pg_commands()
        self.assertIn('DEFAULT 0 NOT NULL',c[0])
        self.assertIn("DEFAULT '-7'::pg_catalog.int4 NOT NULL",c[1])
        self.assertIn("DEFAULT '-2147483648'::pg_catalog.int4 NOT NULL",c[2])
        self.assertTrue(exact_commands('\n'.join('-- '+x for x in c),c,True))
        self.assertFalse(exact_commands('\n'.join(reversed(c)),c))
        self.assertFalse(exact_commands(c[0]+'\n'+c[1]+'\n'+c[2].replace(' NOT NULL',' NULL'),c))
    def test_no_extra_mutation_or_default_substitute(self):
        c=sql_commands(CASES[0])
        self.assertFalse(exact_commands(c[0]+'\nUPDATE dbo.bg_df_req_int_zero SET n=3;',c))
        self.assertFalse(exact_commands(c[0].replace('DEFAULT (0)','DEFAULT (1+2)'),c))
        self.assertFalse(exact_commands(c[0].replace('NOT NULL','NULL'),c))
        self.assertTrue(exact_commands('THROW 50000;\n'+c[0],c,True))
    def test_sql_required_echo_and_future_only_no_history(self):
        b=Bridge('label',SQL_EVIDENCE,'ok')
        required=CASES[0]
        r={'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'c','ddl':{'sqlIntegerDefaultOperation':'AppendRequired','sqlIntegerDefaultLiteral':'0',SQL_EFFECT:'a'*64,SQL_ROWS:3}}
        self.assertTrue(check_sql_effect(r,required,3))
        with self.assertRaises(AssertionError):check_sql_effect(r,required,4)
        payload=approved(r,'w',b,True)
        self.assertEqual(payload[SQL_EFFECT],'a'*64);self.assertEqual(payload[SQL_ROWS],3)
        c=next(x for x in CASES if x.kind=='nullable')
        r['ddl']={'sqlIntegerDefaultOperation':'AppendNullable','sqlIntegerDefaultLiteral':str(c.literal)}
        self.assertTrue(check_sql_effect(r,c,3))
        payload=approved(r,'w',b,False)
        self.assertNotIn(SQL_EFFECT,payload);self.assertNotIn(SQL_ROWS,payload)
        r['ddl'][SQL_ROWS]=3
        with self.assertRaises(AssertionError):check_sql_effect(r,c,3)
    def test_public_payload_credential_and_private_journal_detection(self):
        secrets=('synthetic-reader-secret','synthetic-writer-secret')
        self.assertTrue(no_fixture_credentials({'evidenceSha256':'a'*64,'source':'127.0.0.1'},secrets))
        self.assertFalse(no_fixture_credentials({'nested':{'code':secrets[1]}},secrets))
        self.assertFalse(no_fixture_credentials({'message':'Host=local;Password=unexpected'},secrets))
        self.assertFalse(no_fixture_credentials({'targetJournal':{'digest':'a'*64}},secrets))
        self.assertFalse(no_fixture_credentials({'connectionString':'Host=local;Database=dbcmp'},secrets))
    def test_separate_required_effect_consent(self):
        b=Bridge('label','evidenceSha','ok')
        r={'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'c'}
        self.assertTrue(approved(r,'w',b,True)['existingRowsConfirmed'])
        self.assertFalse(approved(r,'w',b,True,False)['existingRowsConfirmed'])
        self.assertFalse(approved(r,'w',b,False)['existingRowsConfirmed'])
if __name__=='__main__':unittest.main()
