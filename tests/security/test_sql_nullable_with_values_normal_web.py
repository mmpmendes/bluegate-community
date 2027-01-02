"""Offline-only checks of explicit mode preview/approval fixture."""
import unittest
import shutil,subprocess
from pathlib import Path
from unittest.mock import Mock
from sql_nullable_with_values_normal_web import CASES,INTENT,EFFECT,ROWS,expected_sql,expected_display,explicit_preview,explicit_body,terminal_diagnostic
class ExplicitIntentTests(unittest.TestCase):
    def test_exact_separate_ddl(self):
        for c in CASES[:7]:
            sql=expected_sql(c)
            self.assertIn(' NULL CONSTRAINT [DF_'+c.name+'] DEFAULT',sql)
            self.assertTrue(sql.endswith(' WITH VALUES;'))
            self.assertNotIn(' NOT NULL',sql)
            self.assertIn("THROW 50000, 'Application-only review",expected_display(c))
        self.assertIn('DEFAULT (-9223372036854775808) WITH VALUES',expected_sql(CASES[1]))
    def test_explicit_preview_binds_mode_not_apply(self):
        api=Mock();api.req.side_effect=[(202,{}),(200,{'planSha256':'p'}),(200,{'planHash':'p'})]
        api.wait.return_value={'state':'complete'}
        status,_,p,r=explicit_preview(api,'column')
        self.assertEqual(status,202);self.assertEqual(p['planSha256'],r['planHash'])
        self.assertEqual(api.req.call_args_list[0].args,('preview',{'mode':'ddl','selected':['column'],'historicalDefaultIntent':INTENT}))
        api=Mock();api.req.return_value=(409,{'code':'historical_default_intent'})
        self.assertEqual(explicit_preview(api,'column','unsupported')[0],409)
        api.wait.assert_not_called()
    @unittest.skipUnless(shutil.which('node'),'Node not available for offline selection UI test')
    def test_server_qualification_switches_selection_hint_and_preserves_pg(self):
        root=Path(__file__).resolve().parents[2];app=(root/'src/DbCompare.Web/wwwroot/app.js').read_text()
        begin=app.index('function selectionSummary(){');end=app.index('function invalidateLocal()',begin)
        logic=app[begin:end]
        harness="""
const assert=require('node:assert/strict');
const dom=new Map();const $=id=>{if(!dom.has(id))dom.set(id,{textContent:'',hidden:false,disabled:false,value:''});return dom.get(id);};
let mode='ddl',configuredEngine='SqlServer',selection=new Map([['column','n']]),visibleIds=new Set(['column']),reorderIds=new Set(),executionReview=null;
const withValuesIds=new Set(['column']),withValuesQualifiedIds=new Set(),preserveHistoryIds=new Set(),preserveQualifiedIds=new Set();
"""+logic+"""
selectionSummary();assert.match($('historicalDefaultHint').textContent,/sem aplicação automática/);
withValuesQualifiedIds.add('column');selectionSummary();assert.doesNotMatch($('historicalDefaultHint').textContent,/sem aplicação automática/);assert.match($('historicalDefaultHint').textContent,/contagem exata/);
assert.equal($('historicalDefaultSqlFill').hidden,false);assert.equal($('historicalDefaultPgPreserve').hidden,true);
configuredEngine='PostgreSql';preserveHistoryIds.add('column');selectionSummary();assert.match($('historicalDefaultHint').textContent,/sem aplicação automática/);
preserveQualifiedIds.add('column');selectionSummary();assert.doesNotMatch($('historicalDefaultHint').textContent,/sem aplicação automática/);assert.match($('historicalDefaultHint').textContent,/preservação de NULL/);
assert.equal($('historicalDefaultSqlFill').hidden,true);assert.equal($('historicalDefaultPgPreserve').hidden,false);
"""
        subprocess.run([shutil.which('node'),'-e',harness],check=True,capture_output=True,text=True)
        self.assertIn('historicalDefaultFillWebQualified===true',app)
    def test_safe_terminal_diagnostic(self):
        d=terminal_diagnostic({'state':'rejected','code':'nullable_with_values_stale','changes':0,'message':'credential-secret'})
        self.assertEqual(d['code'],'nullable_with_values_stale');self.assertEqual(d['changes'],0);self.assertNotIn('credential-secret',str(d))
        d=terminal_diagnostic({'state':'unknown','code':'secret-text','changes':True})
        self.assertIsNone(d['code']);self.assertIsNone(d['changes']);self.assertEqual(len(d['unrecognizedCodeSha256']),64)
    def test_apply_requires_echo_of_exact_review_intent_effect_count(self):
        review={'revisionId':'rev','reviewHash':'hash','planHash':'p','confirmation':'confirm','ddl':{EFFECT:'a'*64,ROWS:3}}
        valid=explicit_body(review,'writer')
        self.assertEqual(valid['historicalDefaultIntent'],INTENT)
        self.assertEqual((valid[EFFECT],valid[ROWS],valid['existingRowsConfirmed']),('a'*64,3,True))
        self.assertEqual(explicit_body(review,'writer',historicalDefaultIntent=None)['historicalDefaultIntent'],None)
        self.assertEqual(explicit_body(review,'writer',sqlNullableWithValuesHistoricalRows=4)[ROWS],4)
if __name__=='__main__':unittest.main()
