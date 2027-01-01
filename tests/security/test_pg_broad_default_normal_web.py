import unittest,json,copy
from pg_broad_default_normal_web import CASES,CANONICAL,expected_commands,expected_effect,missing_payload,reviewed_body,terminal_diagnostic,endpoint_diagnostic,failure_readback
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

class BroadDefaultFailureTests(unittest.TestCase):
    def sample(self,rows=('V01:N',),cols=None):
        cols=cols or [{'ordinal':1,'name':'id','type':'integer','nullable':False,'default':None}]
        toast={'main':101,'mainFile':102,'rowType':103,'mainOwner':'dbcmp_writer','toast':0,'index':None,'ownerEdge':0,'nativeDependencies':[]}
        return ((('SECRET-CATALOG',('security',),'keep',()),'SECRET-MARKER'),cols,toast,rows)
    def test_terminal_preserves_safe_actual_code_and_no_message(self):
        result=terminal_diagnostic({'state':'rolled_back','changes':0,'code':'pg_broad_default_rollback_verified:locked_canonical','message':'SECRET-PASSWORD'})
        self.assertEqual(result['expected']['changes'],9)
        self.assertEqual(result['actual']['state'],'rolled_back')
        self.assertEqual(result['actual']['code'],'pg_broad_default_rollback_verified:locked_canonical')
        self.assertNotIn('SECRET-PASSWORD',json.dumps(result))
        bad=terminal_diagnostic({'state':'unknown','changes':0,'code':'SECRET-PASSWORD'})
        self.assertIsNone(bad['actual']['code'])
        self.assertIsNotNone(bad['actual']['unrecognizedCodeSha256'])
        self.assertNotIn('SECRET-PASSWORD',json.dumps(bad))
    def test_complete_native_observation_no_raw_data(self):
        a=self.sample();b=self.sample(('SECRET-ROW',))
        d=endpoint_diagnostic(a,b)
        self.assertFalse(d['fullStateEqual']);self.assertFalse(d['completeRowsEqual'])
        self.assertTrue(d['rawColumnsEqual'])
        self.assertNotIn('SECRET',json.dumps(d))
    def test_read_failure_does_not_skip_remaining_endpoints(self):
        a=self.sample();calls=[]
        class Fail:
            names=('s','t')
            def metadata(self,node,name):
                calls.append(node)
                if node=='t':raise RuntimeError('SECRET')
                return a
        d=failure_readback(Fail(),'fixture',a,a,a,'r',['V01'])
        self.assertEqual(calls,['t','s','r'])
        self.assertFalse(d['target']['observed'])
        self.assertEqual(d['target']['errorType'],'RuntimeError')
        self.assertTrue(d['source']['fullStateEqual'] and d['restore']['fullStateEqual'])
        self.assertNotIn('SECRET',json.dumps(d))
    def test_target_projection_not_equal_does_not_claim_pass(self):
        a=self.sample();cols=copy.deepcopy(a[1])+[{'ordinal':2,'name':'flag','type':'boolean','nullable':False,'default':'true'}]
        desired=self.sample(('V99:N:V00',),cols)
        after=self.sample(('V01:N:V01',),cols)
        class Read:
            names=('s','t')
            def metadata(self,node,name):return {'s':desired,'t':after,'r':a}[node]
        evidence=failure_readback(Read(),'fixture',a,desired,a,'r',['V01'])
        self.assertFalse(evidence['target']['fullStateEqual'])
        self.assertTrue(evidence['target']['completeRowsMatchExpectedHistoricalProjection'])
        self.assertTrue(evidence['target']['logicalDeclarationMatchesDesiredSource'])
        self.assertTrue(evidence['target']['nativeToastAbsent'])

if __name__=='__main__':unittest.main()
