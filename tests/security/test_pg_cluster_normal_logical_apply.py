"""Offline exact logical-only Web adapter checks; no product or Docker activity."""
import unittest

from pg_cluster_normal_logical_apply import MissingClusterWeb
from test_pg_cluster_normal_physical_apply import Fake as PhysicalFake


class LogicalFake(PhysicalFake):
    def __init__(self,key='PrimaryKey'):
        super().__init__('CreateLogicalKey');self.row['state']='SourceOnly';self.logical_admitted=True
        self.review['preview'].update(mode='postgresql_cluster_logical_key',keyKind=key,
            replicaIdentityRequired=key=='PrimaryKey',spaceRequired=False,physicalRewriteRequired=False)
        self.terminal=('committed','cluster_missing_key_commit_verified')
        self.logical_response=(202,{})
    def req(self,path,body=None):
        if path.endswith('capability'):
            code,cap=super().req(path,body);cap.update(canPreviewLogicalKey=True,canPreviewLogicalExecution=self.logical_admitted,
                 canApplyLogicalKey=self.logical_admitted,logicalKeyAction='CreateLogicalKey');return code,cap
        if path.endswith('review-key-execution'):
            self.calls.append((path,body));return 202,{}
        if path.endswith('apply-key'):
            self.calls.append((path,body));return self.logical_response
        return super().req(path,body)


class LogicalProtocol(unittest.TestCase):
    def test_distinct_logical_admission_required(self):
        api=LogicalFake();client=MissingClusterWeb(api);client.require_admitted()
        api.logical_admitted=False
        with self.assertRaises(RuntimeError):client.require_admitted()
        self.assertTrue(all(path.endswith('capability') for path,_ in api.calls))

    def test_exact_logical_preview_and_body(self):
        for key in ('PrimaryKey','UniqueConstraint'):
            with self.subTest(key=key):
                api=LogicalFake(key);client=MissingClusterWeb(api)
                p=client.review(api.row,'CreateLogicalKey','backup-secret')
                self.assertEqual(api.calls[0],('ddl/postgresql-cluster/review-key-execution',{'catalogId':api.row['id'],'restoredBackup':'backup-secret'}))
                body=client.request(p,'writer-secret')
                self.assertEqual(set(body),{'revisionId','reviewSha256','confirmation','reviewed','backupConfirmed','maintenanceConfirmed','replicaIdentityAcknowledged','writer'})
                self.assertIs(body['replicaIdentityAcknowledged'],key=='PrimaryKey')
                self.assertNotIn('action',body);self.assertNotIn('spaceConfirmed',body)

    def test_pk_requires_explicit_identity_ack(self):
        api=LogicalFake();client=MissingClusterWeb(api);api.logical_response=(409,{'code':'cluster_logical_key_confirmation'})
        api.apply_response=(409,{'code':'cluster_execution_confirmation'})
        self.assertEqual(client.apply(api.review,'writer-secret',consented=False),'not_dispatched')
        bodies=[b for p,b in api.calls if p.endswith('/apply-key')]
        self.assertEqual(len(bodies),6)
        self.assertTrue(any(not b['replicaIdentityAcknowledged'] and b['reviewed'] and b['backupConfirmed'] and b['maintenanceConfirmed'] for b in bodies))
        self.assertNotIn(client.request(api.review,'writer-secret'),bodies)
        self.assertEqual(len([b for p,b in api.calls if p.endswith('/apply')]),1)

    def test_unique_ack_not_required_physical_flags_absent(self):
        api=LogicalFake('UniqueConstraint');client=MissingClusterWeb(api);api.logical_response=(409,{'code':'cluster_logical_key_confirmation'})
        api.apply_response=(409,{'code':'cluster_execution_confirmation'})
        self.assertEqual(client.apply(api.review,'writer-secret',consented=False),'not_dispatched')
        bodies=[b for p,b in api.calls if p.endswith('/apply-key')]
        self.assertEqual(len(bodies),5);self.assertTrue(all(b['replicaIdentityAcknowledged'] is False for b in bodies))
        self.assertNotIn(client.request(api.review,'writer-secret'),bodies)

    def test_rejects_false_physical_or_identity_claim(self):
        api=LogicalFake('UniqueConstraint');client=MissingClusterWeb(api)
        api.review['preview']['replicaIdentityRequired']=True
        with self.assertRaises(AssertionError):client.review(api.row,'CreateLogicalKey','backup-secret')
        api.review['preview']['replicaIdentityRequired']=False;api.review['preview']['spaceRequired']=True
        with self.assertRaises(AssertionError):client.review(api.row,'CreateLogicalKey','backup-secret')

    def test_exact_terminal_codes_and_consumption(self):
        api=LogicalFake();client=MissingClusterWeb(api)
        self.assertEqual(client.apply(api.review,'writer-secret',expected='committed'),'committed')
        api.terminal=('rejected','cluster_missing_key_preflight');self.assertEqual(client.apply(api.review,'writer-secret',expected='wrong_writer'),'rejected')
        api.terminal=('rejected','cluster_missing_key_stale_review');self.assertEqual(client.apply(api.review,'writer-secret',expected='stale'),'rejected')
        with self.assertRaises(AssertionError):client.apply(api.review,'writer-secret',expected='wrong_writer')
        api.logical_response=(409,{'code':'cluster_logical_key_confirmation'});client.replay(api.review,'writer-secret')
        api.logical_response=(409,{'code':'cluster_execution_confirmation'})
        with self.assertRaises(AssertionError):client.replay(api.review,'writer-secret')

    def test_followup_physical_uses_existing_adapter(self):
        api=PhysicalFake('RewriteHeapOnce');client=MissingClusterWeb(api)
        reviewed=client.review(api.row,api.action,'backup-secret')
        self.assertEqual(client.apply(reviewed,'writer-secret',expected='committed'),'committed')
        self.assertTrue(any(p.endswith('/review-execution') for p,_ in api.calls))
        self.assertTrue(any(p.endswith('/apply') for p,_ in api.calls))
        self.assertFalse(any(p.endswith('/apply-key') for p,_ in api.calls))

if __name__=='__main__':unittest.main()
