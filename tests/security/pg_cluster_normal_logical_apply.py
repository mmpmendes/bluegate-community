#!/usr/bin/env python3
"""Normal Web acceptance: absent native PK/UNIQUE, then separate MARK/REWRITE.

Both dedicated logical and physical product admissions must be true. No
fallback to generic DDL Apply, native SQL execution or a test-only writer.
"""
from datetime import datetime,timezone
import re

from pg_cluster_normal_physical_apply import PhysicalClusterWeb
from pg_cluster_normal_runner import run_normal


class MissingClusterWeb(PhysicalClusterWeb):
    def require_admitted(self):
        super().require_admitted()
        code,cap=self.api.req(self.prefix+'capability')
        assert code==200 and cap['mode']=='postgresql_cluster'
        if (cap.get('canPreviewLogicalKey') is not True or cap.get('canPreviewLogicalExecution') is not True
                or cap.get('canApplyLogicalKey') is not True or cap.get('logicalKeyAction')!='CreateLogicalKey'):
            raise RuntimeError('Native logical cluster product writer not independently admitted; no lab mutation')

    def review(self,row,action,backup):
        if action!='CreateLogicalKey':return super().review(row,action,backup)
        assert row['state']=='SourceOnly'
        body={'catalogId':row['id'],'restoredBackup':backup}
        assert self.api.req(self.prefix+'review-key-execution',body)[0]==202
        status=self.api.wait()
        if status['state']!='complete':
            print('Logical execution review refused:',status['state'],flush=True)
            raise AssertionError('typed logical execution review must complete')
        code,env=self.api.req(self.prefix+'preview');assert code==200
        p=env['preview'];assert p['action']==action and p['mode']=='postgresql_cluster_logical_key'
        assert re.fullmatch('[0-9a-f]{32}',env['revisionId'])
        assert datetime.fromisoformat(env['expiresUtc'].replace('Z','+00:00'))>datetime.now(timezone.utc)
        assert p['catalogId']==row['id'] and p['targetDatabase']==p['restoredDatabase']=='dbcmp'
        assert p['keyKind'] in ('PrimaryKey','UniqueConstraint') and p['replicaIdentityRequired'] is (p['keyKind']=='PrimaryKey')
        assert p['spaceRequired'] is False and p['physicalRewriteRequired'] is False
        assert env['confirmation']=='CreateLogicalKey dbcmp'
        return env

    @staticmethod
    def request(review,writer):
        p=review['preview']
        if p['action']!='CreateLogicalKey':return PhysicalClusterWeb.request(review,writer)
        assert p['replicaIdentityRequired'] is (p['keyKind']=='PrimaryKey')
        return {'revisionId':review['revisionId'],'reviewSha256':p['reviewSha256'],'confirmation':review['confirmation'],
                'reviewed':True,'backupConfirmed':True,'maintenanceConfirmed':True,
                'replicaIdentityAcknowledged':p['replicaIdentityRequired'],'writer':writer}

    def _expect_key_blocked(self,body):
        code,error=self.api.req(self.prefix+'apply-key',body)
        assert code==409 and error.get('code')=='cluster_logical_key_confirmation','specific exact logical key review/consent rejection'

    def apply(self,review,writer,consented=True,expected=None):
        if review['preview']['action']!='CreateLogicalKey':return super().apply(review,writer,consented,expected)
        body=self.request(review,writer)
        if not consented:
            for field in ('reviewed','backupConfirmed','maintenanceConfirmed'):
                self._expect_key_blocked({**body,field:False})
            if body['replicaIdentityAcknowledged']:
                self._expect_key_blocked({**body,'replicaIdentityAcknowledged':False})
            self._expect_key_blocked({**body,'reviewSha256':'0'*64})
            self._expect_key_blocked({**body,'confirmation':'Wrong confirmation'})
            # The logical revision must not be accepted by the separate physical path,
            # even with a syntactically valid physical operation and confirmations.
            physical={k:v for k,v in body.items() if k!='replicaIdentityAcknowledged'}
            physical.update(action='MarkPreference',confirmation='MarkPreference dbcmp',spaceConfirmed=False,physicalRewriteConfirmed=False)
            super()._expect_blocked(physical)
            return 'not_dispatched'
        expected_codes={'wrong_writer':('rejected','cluster_missing_key_preflight'),
                        'stale':('rejected','cluster_missing_key_stale_review'),
                        'committed':('committed','cluster_missing_key_commit_verified')}
        assert expected in expected_codes
        code,error=self.api.req(self.prefix+'apply-key',body)
        assert code==202,'native logical Apply must be dispatched for this test'
        status=self.api.wait();result=status.get('applyOutcome') or {};state=result.get('state');code=result.get('code')
        print('Native logical terminal:',str(state),str(code) if isinstance(code,str) and re.fullmatch('[a-z_]+',code) else 'unexpected',flush=True)
        assert (state,code)==expected_codes[expected], 'unverified or unexpected native logical Apply result'
        assert result.get('changes')==(1 if state=='committed' else 0)
        return state

    def replay(self,review,writer):
        if review['preview']['action']!='CreateLogicalKey':return super().replay(review,writer)
        self._expect_key_blocked(self.request(review,writer))


if __name__=='__main__':run_normal(MissingClusterWeb,missing_only=True)
