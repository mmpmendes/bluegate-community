"""Offline exact Web adapter contract tests; no actual database or product dispatch."""
from datetime import datetime, timedelta, timezone
import unittest

from pg_cluster_normal_physical_apply import PhysicalClusterWeb


class Fake:
    def __init__(self,action='MarkPreference'):
        self.action=action;self.calls=[];self.admitted=True;self.terminal=('committed','cluster_commit_verified');self.apply_response=(202,{})
        self.row={'id':'Constraint:fixed','state':'Equal'}
        rewrite=action=='RewriteHeapOnce'
        self.review={'preview':{'catalogId':self.row['id'],'action':action,'targetDatabase':'dbcmp','restoredDatabase':'dbcmp',
                     'reviewSha256':'a'*64,'spaceRequired':rewrite,'physicalRewriteRequired':rewrite},
                     'revisionId':'a'*32,'confirmation':action+' dbcmp','expiresUtc':(datetime.now(timezone.utc)+timedelta(minutes=2)).isoformat()}
    def req(self,path,body=None):
        self.calls.append((path,body))
        if path.endswith('capability'):return 200,{'mode':'postgresql_cluster','canPreview':True,'canPreviewExecution':self.admitted,
             'canApply':self.admitted,'actions':['MarkPreference','RewriteHeapOnce'],'canExport':False,'canPreviewLogicalKey':False}
        if path.endswith('review-execution'):return 202,{}
        if path.endswith('preview'):return 200,self.review
        if path.endswith('apply'):return self.apply_response
        raise AssertionError('unexpected route')
    def wait(self):
        return {'state':'complete','applyOutcome':{'state':self.terminal[0],'code':self.terminal[1],'changes':int(self.terminal[0]=='committed')}}


class Protocol(unittest.TestCase):
    def test_independent_physical_gate(self):
        api=Fake();client=PhysicalClusterWeb(api);client.require_admitted()
        api.admitted=False
        with self.assertRaises(RuntimeError):client.require_admitted()
        self.assertTrue(all(p.endswith('capability') for p,_ in api.calls))

    def test_exact_review_request_and_consent_shape(self):
        for action in ('MarkPreference','RewriteHeapOnce'):
            with self.subTest(action=action):
                api=Fake(action);client=PhysicalClusterWeb(api);v=client.review(api.row,action,'backup-secret')
                self.assertEqual(api.calls[0],('ddl/postgresql-cluster/review-execution',{'catalogId':api.row['id'],'action':action,'restoredBackup':'backup-secret'}))
                body=client.request(v,'writer-secret');self.assertEqual(set(body),{'revisionId','reviewSha256','action','confirmation','reviewed','backupConfirmed','maintenanceConfirmed','spaceConfirmed','physicalRewriteConfirmed','writer'})
                self.assertEqual(body['spaceConfirmed'],action=='RewriteHeapOnce');self.assertEqual(body['physicalRewriteConfirmed'],action=='RewriteHeapOnce')
                self.assertNotIn('restoredBackup',body)

    def test_rewrite_requires_both_distinct_consents(self):
        api=Fake('RewriteHeapOnce');api.apply_response=(409,{'code':'cluster_execution_confirmation'});client=PhysicalClusterWeb(api)
        self.assertEqual(client.apply(api.review,'writer-secret',consented=False),'not_dispatched')
        requests=[body for p,body in api.calls if p.endswith('/apply')];self.assertEqual(len(requests),7)
        self.assertTrue(any(not x['spaceConfirmed'] and x['physicalRewriteConfirmed'] for x in requests))
        self.assertTrue(any(not x['physicalRewriteConfirmed'] and x['spaceConfirmed'] for x in requests))
        full=client.request(api.review,'writer-secret');self.assertNotIn(full,requests)

    def test_exact_review_required_rejects_wrong_confirmation(self):
        api=Fake();api.review['confirmation']='wrong';client=PhysicalClusterWeb(api)
        with self.assertRaises(AssertionError):client.review(api.row,api.action,'backup-secret')

    def test_committed_wrong_writer_stale_distinct_codes(self):
        api=Fake();client=PhysicalClusterWeb(api)
        self.assertEqual(client.apply(api.review,'writer-secret',expected='committed'),'committed')
        api.terminal=('rejected','cluster_stale_review')
        with self.assertRaises(AssertionError):client.apply(api.review,'writer-secret',expected='wrong_writer')
        self.assertEqual(client.apply(api.review,'writer-secret',expected='stale'),'rejected')
        api.terminal=('unknown','cluster_completion_unconfirmed')
        with self.assertRaises(AssertionError):client.apply(api.review,'writer-secret',expected='committed')

    def test_replay_exact_denial(self):
        api=Fake();api.apply_response=(409,{'code':'cluster_execution_confirmation'});client=PhysicalClusterWeb(api);client.replay(api.review,'writer-secret')
        api.apply_response=(409,{'code':'unrelated'})
        with self.assertRaises(AssertionError):client.replay(api.review,'writer-secret')

if __name__=='__main__':unittest.main()
