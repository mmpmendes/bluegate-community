"""Offline-only checks for exact additional required empty Web proof modes."""
import hashlib
import unittest
from unittest.mock import Mock,patch
from sql_additional_required_empty_normal_web import (
    CASES,MODES,EVIDENCE,ROWS,PHYSICAL,LABEL,DRAFT,MAX_EFFECT,FINITE_EFFECT,
    expected_sql,expected_artifact,exact_command,exact_artifact,expected_eligible,
    expected_effect,expected_result,review,independent_insert,outcome_diagnostic,LATE_CODE,
)

class FixtureTests(unittest.TestCase):
    def test_exact_mode_matrix(self):
        self.assertEqual(MODES,('closed','finite-admitted','admitted'))
        self.assertEqual([expected_eligible('closed',c) for c in CASES],[False]*5)
        self.assertEqual([expected_result('finite-admitted',c) for c in CASES],
                         ['committed','committed','closed','nonempty-rejected','late-review-rejected'])
        self.assertEqual([expected_result('admitted',c) for c in CASES],
                         ['committed','committed','committed','nonempty-rejected','late-review-rejected'])
        self.assertEqual([expected_effect(c) for c in CASES],[FINITE_EFFECT,FINITE_EFFECT,MAX_EFFECT,FINITE_EFFECT,FINITE_EFFECT])

    def test_exact_native_order_and_guard(self):
        one,finite,maxcase,*_=CASES
        self.assertEqual(expected_sql(one),'ALTER TABLE [dbo].[bg_extra_req_one] ADD [tail_real] real NOT NULL;')
        self.assertIn('[tail_float] float(53) NOT NULL, [tail_money] money NOT NULL',expected_sql(finite))
        sql=expected_sql(maxcase)
        self.assertIn('[tail_vmax] varchar(max) COLLATE Latin1_General_100_CI_AS_SC NOT NULL',sql)
        self.assertTrue(sql.endswith('[tail_bmax] varbinary(max) NOT NULL;'))
        self.assertTrue(exact_command(sql,maxcase))
        self.assertTrue(exact_artifact(expected_artifact(maxcase),maxcase))
        for bad in (sql.replace('NOT NULL','NULL',1),sql.replace('max','9000',1),sql+' DELETE FROM dbo.bg_extra_req_max;',sql.replace('[tail_vmax]','[wrong]',1)):
            self.assertFalse(exact_command(bad,maxcase))
        self.assertFalse(exact_artifact(sql,maxcase))
        self.assertFalse(exact_artifact(expected_artifact(maxcase).replace("N'dbcmp'","N'other'"),maxcase))

    def test_native_future_oracle_matches_and_rejects_bad_hash(self):
        c=CASES[2]
        lab=Mock(names=['source','target'])
        lab.future_witness.side_effect=['A'*64,'A'*64]
        self.assertTrue(independent_insert(lab,c))
        self.assertEqual(lab.future_witness.call_args_list[0].args,('source',c))
        self.assertEqual(lab.future_witness.call_args_list[1].args,('target',c,True))
        lab.future_witness.side_effect=['A'*64,'B'*64]
        self.assertFalse(independent_insert(lab,c))
        lab.future_witness.side_effect=['','']
        self.assertFalse(independent_insert(lab,c))

    def test_review_binds_zero_and_distinct_physical_effect(self):
        for c in CASES[:3]:
            with self.subTest(case=c.name):
                ids=[n for n,_,_ in c.columns]
                script=expected_artifact(c)
                p={'requested':ids,'included':ids,'changes':[{'selectionGranularity':LABEL} for _ in ids],
                   'addedDependencies':[],'dependenciesAllowed':False,'destructiveAllowed':False,
                   'planSha256':'plan','script':script,'scriptSha256':hashlib.sha256(script.encode()).hexdigest(),
                   'warnings':['The actual complete native target count was zero at review']}
                ddl={'sql':expected_sql(c),EVIDENCE:'a'*64,ROWS:0,PHYSICAL:expected_effect(c)}
                r={'eligible':True,'destructive':False,'source':'source','target':'target','planHash':'plan','ddl':ddl}
                lab=Mock()
                lab.h.check.side_effect=lambda ok,msg:self.assertTrue(ok,msg)
                with patch('sql_additional_required_empty_normal_web.preview',return_value=(202,{'state':'complete'},p,r)):
                    self.assertIs(review(None,lab,c,ids,True),r)
                    for k,v in ((ROWS,1),(ROWS,False),(EVIDENCE,'bad'),(PHYSICAL,MAX_EFFECT if expected_effect(c)==FINITE_EFFECT else FINITE_EFFECT)):
                        previous=ddl[k];ddl[k]=v
                        with self.assertRaises(AssertionError):review(None,lab,c,ids,True)
                        ddl[k]=previous
                    r['eligible']=False;r['ddl']=None
                    p['changes']=[{'selectionGranularity':DRAFT} for _ in ids]
                    self.assertIs(review(None,lab,c,ids,False),r)
                    r['ddl']=ddl
                    with self.assertRaises(AssertionError):review(None,lab,c,ids,False)

    def test_terminal_diagnostic(self):
        self.assertEqual(LATE_CODE,'stale_plan')
        self.assertEqual(outcome_diagnostic({'state':'rejected','code':LATE_CODE,'changes':0}),{'state':'rejected','code':LATE_CODE,'changes':0})
        self.assertEqual(outcome_diagnostic({'state':'secret','code':'private=secret','changes':'1'}),{'state':None,'code':None,'changes':None})

if __name__=='__main__':unittest.main()
