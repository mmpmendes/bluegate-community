"""Offline controls for dedicated schema Apply adapter, no actual database access."""
import unittest
from schema_variable_normal_apply import ROUTE, apply, assert_capability, payload, native_codes
from schema_composition_variable_native import CASES, EXISTING_CASES


class FakeApi:
    def __init__(self,state='committed',changes=1,admitted=True,replay_code=409,replay_error='schema_group_execution_confirmation',reason=None):
        self.state,self.changes,self.admitted,self.replay_code,self.replay_error=state,changes,admitted,replay_code,replay_error
        self.calls=[];self.reason=reason or ('ordinary_schema_commit_verified' if state=='committed' else 'ordinary_schema_stale')
    def req(self,path,body=None):
        self.calls.append((path,body))
        if path==ROUTE+'capability':return 200,{'mode':'ordinary_schema_group','canPreview':True,'canPreviewExecution':self.admitted,'canApply':self.admitted,'canExport':False}
        if path==ROUTE+'apply':return (202,{}) if len(self.calls)==1 else (self.replay_code,{'code':self.replay_error})
        raise AssertionError('unexpected endpoint')
    def wait(self):return {'applyOutcome':{'state':self.state,'changes':self.changes,'code':self.reason}}

class Check:
    def check(self,ok,msg):assert ok,msg

class ApplyAdapter(unittest.TestCase):
    committed=('ordinary_schema_commit_verified',);stale=('ordinary_schema_stale',)
    def test_closed_gate(self):self.assertRaises(AssertionError,assert_capability,FakeApi(admitted=False))
    def test_open_gate(self):assert_capability(FakeApi())
    def test_payload_contains_single_opaque_review_and_specific_consent(self):
        v={'revisionId':'revision','executionReviewSha256':'exe','preview':{'reviewSha256':'read'},'confirmation':'CreateOrdinarySchemaGroup lab -> dbcmp'}
        b=payload(v,'test-reader-connection');self.assertEqual(b,{'revisionId':'revision','reviewSha256':'read','executionReviewSha256':'exe','confirmation':'CreateOrdinarySchemaGroup lab -> dbcmp','reviewed':True,'backupConfirmed':True,'maintenanceConfirmed':True,'wholeGroupConfirmed':True,'writer':'test-reader-connection'})
        self.assertNotIn('sql',b)
    def test_commit_exact_route(self):
        a=FakeApi();b={'revisionId':'revision'};r=apply(a,Check(),b,'committed',self.committed,1);self.assertEqual(r['state'],'committed');self.assertEqual(a.calls,[(ROUTE+'apply',b),(ROUTE+'apply',b)])
    def test_rejected_consumed(self):apply(FakeApi(state='rejected',changes=0),Check(),{},'rejected',self.stale)
    def test_unknown_never_commit(self):self.assertRaises(AssertionError,apply,FakeApi(state='unknown'),Check(),{},'committed',self.committed,1)
    def test_reject_with_mutation_not_success(self):self.assertRaises(AssertionError,apply,FakeApi(state='rejected',changes=1),Check(),{},'rejected',self.stale)
    def test_replay_must_refuse(self):self.assertRaises(AssertionError,apply,FakeApi(replay_code=202),Check(),{},'committed',self.committed,1)
    def test_replay_requires_exact_error(self):self.assertRaises(AssertionError,apply,FakeApi(replay_error='other'),Check(),{},'committed',self.committed,1)
    def test_committed_requires_positive_changes(self):self.assertRaises(AssertionError,apply,FakeApi(changes=0),Check(),{},'committed',self.committed,1)
    def test_wrong_receipt_reason(self):self.assertRaises(AssertionError,apply,FakeApi(reason='generic_commit'),Check(),{},'committed',self.committed,1)
    def test_engine_specific_receipt_codes(self):
        self.assertEqual(native_codes('PostgreSql',CASES[1])[0],('pg_composed_schema_commit_verified',))
        self.assertEqual(native_codes('PostgreSql',CASES[-1])[0],('pg_related_schema_commit_verified',))
        self.assertEqual(native_codes('PostgreSql',EXISTING_CASES[0])[0],('pg_populated_related_commit_verified',))
    def test_wrong_change_count(self):self.assertRaises(AssertionError,apply,FakeApi(changes=2),Check(),{},'committed',self.committed,1)
