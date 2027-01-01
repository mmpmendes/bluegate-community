#!/usr/bin/env python3
"""Normal Web typed native PostgreSQL MARK and one-time REWRITE acceptance.

Uses only the dedicated admitted physical execution route. Logical missing-key
Apply is deliberately excluded until separately admitted and qualified.
"""
from datetime import datetime, timezone
import re

from pg_cluster_normal_workflow import ClusterReadWeb, ACTIONS
from pg_cluster_normal_runner import run_normal


class PhysicalClusterWeb(ClusterReadWeb):
    def require_admitted(self):
        code,cap=self.api.req(self.prefix+'capability')
        assert code==200 and cap['mode']=='postgresql_cluster'
        if (cap.get('canPreview') is not True or cap.get('canPreviewExecution') is not True
                or cap.get('canApply') is not True or set(cap['actions'])!=set(ACTIONS[1:])):
            raise RuntimeError('Native physical cluster product writer not admitted; no disposable lab mutation')
        assert cap['canExport'] is False

    def review(self,row,action,backup):
        assert action in ACTIONS[1:] and row['state']=='Equal'
        body={'catalogId':row['id'],'action':action,'restoredBackup':backup}
        assert self.api.req(self.prefix+'review-execution',body)[0]==202
        status=self.api.wait()
        if status['state']!='complete':
            print('Physical execution review refused:',status['state'],flush=True)
            raise AssertionError('typed physical execution review must complete')
        code,envelope=self.api.req(self.prefix+'preview');assert code==200
        p=envelope['preview'];rewrite=action=='RewriteHeapOnce'
        assert re.fullmatch('[0-9a-f]{32}',envelope['revisionId'])
        expires=datetime.fromisoformat(envelope['expiresUtc'].replace('Z','+00:00'))
        assert expires>datetime.now(timezone.utc),'fresh exact execution review'
        assert p['catalogId']==row['id'] and p['action']==action and p['targetDatabase']==p['restoredDatabase']=='dbcmp'
        assert p['spaceRequired'] is rewrite and p['physicalRewriteRequired'] is rewrite
        assert envelope['confirmation']==action+' dbcmp'
        return envelope

    @staticmethod
    def request(review,writer):
        p=review['preview'];action=p['action'];assert action in ACTIONS[1:]
        rewrite=action=='RewriteHeapOnce'
        return {'revisionId':review['revisionId'],'reviewSha256':p['reviewSha256'],'action':action,
            'confirmation':review['confirmation'],'reviewed':True,'backupConfirmed':True,'maintenanceConfirmed':True,
            'spaceConfirmed':rewrite,'physicalRewriteConfirmed':rewrite,'writer':writer}

    def _expect_blocked(self,body):
        code,error=self.api.req(self.prefix+'apply',body)
        assert code==409 and error.get('code')=='cluster_execution_confirmation','specific exact server review/consent rejection'

    def apply(self,review,writer,consented=True,expected=None):
        body=self.request(review,writer)
        if not consented:
            # Deliberately test each relevant confirmation independently, always
            # against the same exact held review. No case submits a complete approval.
            for field in ('reviewed','backupConfirmed','maintenanceConfirmed'):
                self._expect_blocked({**body,field:False})
            if body['action']=='RewriteHeapOnce':
                for field in ('spaceConfirmed','physicalRewriteConfirmed'):
                    self._expect_blocked({**body,field:False})
            self._expect_blocked({**body,'reviewSha256':'0'*64})
            self._expect_blocked({**body,'confirmation':'Wrong confirmation'})
            return 'not_dispatched'
        expected_codes={'wrong_writer':('rejected','cluster_writer_endpoint'), 'stale':('rejected','cluster_stale_review'), 'committed':('committed','cluster_commit_verified')}
        assert expected in expected_codes,'explicit expected confirmed terminal required'
        code,error=self.api.req(self.prefix+'apply',body)
        assert code==202,'native physical Apply must be dispatched for this test'
        status=self.api.wait();result=status.get('applyOutcome') or {};state=result.get('state');code=result.get('code')
        # Only exact confirmed result categories accepted; never infer process or
        # transport failures. The workflow checks expected result per case.
        print('Native physical terminal:',str(state),str(code) if isinstance(code,str) and re.fullmatch('[a-z_]+',code) else 'unexpected',flush=True)
        assert (state,code)==expected_codes[expected], 'unverified or unexpected native physical Apply result'
        assert result.get('changes')==(1 if state=='committed' else 0)
        return state

    def replay(self,review,writer):
        self._expect_blocked(self.request(review,writer))


if __name__=='__main__':run_normal(PhysicalClusterWeb,existing_only=True)
