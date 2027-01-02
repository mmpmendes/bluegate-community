"""Exact mixed native normal Web fixture contract, no live database."""
import hashlib
import unittest
from unittest.mock import Mock,patch
from sql_mixed_additional_suffix_normal_web import (CASES,expected_sql,expected_display,effects,bound_body,expected_result,review,diagnostic,
    EVIDENCE,EFFECT,ROWS,CELLS,HISTORY,ITEMS,LABEL,DRAFT,LATE_BEFORE,LATE_AFTER,late_update_sql,late_change_diagnostic)

class MixedExtraWebTests(unittest.TestCase):
    def test_exact_native_order_and_effect(self):
        scalar,maxcase,plain=CASES
        sql=expected_sql(scalar)
        self.assertIn('[tail_i] int NOT NULL CONSTRAINT [DF_bg_mixed_extra_scalar_tail_i] DEFAULT (-7), [tail_real] real NOT NULL',sql)
        self.assertIn("DEFAULT ('A SCI')",sql)
        self.assertIn('DEFAULT (-1.1250)',sql)
        self.assertIn("DEFAULT ('2024-02-29T12:30:00')",sql)
        self.assertNotIn('MAX',sql.upper())
        self.assertNotIn('WITH VALUES',sql)
        self.assertTrue(expected_display(scalar).endswith(sql+'\n'))
        self.assertIn('Application-only review',expected_display(scalar))
        self.assertEqual([x['historicalNull'] for x in effects(scalar)],[False,False,True,True,False,True,False,False])
        self.assertEqual(effects(scalar)[2]['futureDefaultSql'],'(12.3456)')
        self.assertEqual(effects(scalar)[2]['historicalValueSql'],'NULL')
        self.assertEqual(scalar.required_cells,15)
        self.assertEqual(plain.required_cells,0)
        self.assertTrue(all(x['historicalNull'] and x['futureDefaultSql'] is None for x in effects(plain)))

    def test_exact_matrix(self):
        self.assertEqual([expected_result('closed',c) for c in CASES],['closed','blocked','closed'])
        self.assertEqual([expected_result('admitted',c) for c in CASES],['committed','blocked','committed'])
        self.assertEqual(expected_result('admitted',CASES[0],True),'blocked')
        self.assertEqual(expected_result('admitted',CASES[0],late=True),'late-rejected')

    def test_consent_exact_dedicated_fields(self):
        for history in (True,False):
            r={'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'c','ddl':{EFFECT:'f'*64,ROWS:3,CELLS:15 if history else 0,HISTORY:history}}
            b=bound_body(r,'writer')
            self.assertEqual(b[EFFECT],'f'*64)
            self.assertEqual(b[ROWS],3)
            self.assertEqual(b[CELLS],15 if history else 0)
            self.assertEqual(b['existingRowsConfirmed'],history)
            self.assertIsNone(bound_body(r,'writer',**{EFFECT:None})[EFFECT])
            self.assertNotIn('sqlMultiDefaultAppendEffectSha256',b)

    def test_review_distinct_physical_effect_and_legacy_refusal(self):
        for c in (CASES[0],CASES[2]):
            with self.subTest(case=c.name):
                ids=list(c.selected);script=expected_display(c);h=Mock();h.check.side_effect=lambda ok,msg:self.assertTrue(ok,msg)
                p={'requested':ids,'included':ids,'changes':[{'selectionGranularity':LABEL} for _ in ids],'addedDependencies':[],
                    'dependenciesAllowed':False,'destructiveAllowed':False,'planSha256':'plan','script':script,'scriptSha256':hashlib.sha256(script.encode()).hexdigest()}
                d={'sql':expected_sql(c),EVIDENCE:'a'*64,EFFECT:'b'*64,ROWS:3,CELLS:c.required_cells,HISTORY:c.required_cells>0,ITEMS:effects(c)}
                e=str(c.required_cells)+' '+ '; '.join(x['column']+' = '+x['historicalValueSql'] for x in effects(c) if not x['historicalNull']) if c.required_cells else None
                r={'eligible':True,'destructive':False,'ddl':d,'planHash':'plan','source':'source','target':'target','existingRowsEffect':e}
                with patch('sql_mixed_additional_suffix_normal_web.preview',return_value=(202,{'state':'complete'},p,r)):
                    self.assertIs(review(None,h,c,ids,True),r)
                    for key,v in ((ROWS,True),(CELLS,999),(EFFECT,'bad'),(ITEMS,[]),(HISTORY,not d[HISTORY])):
                        previous=d[key];d[key]=v
                        with self.assertRaises(AssertionError):review(None,h,c,ids,True)
                        d[key]=previous
                    r['target']='source'
                    with self.assertRaises(AssertionError):review(None,h,c,ids,True)
                    r['eligible']=False;r['ddl']=None
                    p['changes']=[{'selectionGranularity':DRAFT} for _ in ids]
                    self.assertIs(review(None,h,c,ids,False),r)
                    r['ddl']=d
                    with self.assertRaises(AssertionError):review(None,h,c,ids,False)

    def test_late_exact_tuple_multiset_and_every_other_native_fact(self):
        before={'rows':LATE_BEFORE,'allocations':((1,2,3,4),),'hashes':{'selected_statistics':'a','other_statistics':'b'},'componentCounts':(0,0,0)}
        after=before|{'rows':LATE_AFTER}
        d=late_change_diagnostic(before,after)
        self.assertTrue(d['exactOriginalRowMultiset'] and d['exactCompetingRowMultiset'] and d['allOtherNativeFactsExact'])
        self.assertEqual(d['changedFields'],['rows'])
        # No accepting a changed arbitrary tuple, lost duplicate, new NULL
        # association, physical ID or automatically created statistic.
        for rows in (LATE_BEFORE,LATE_AFTER[:2],(LATE_AFTER[0],LATE_AFTER[2],LATE_AFTER[2]),LATE_AFTER[:2]+(('4','00000002','4','0000000C'),)):
            self.assertFalse(late_change_diagnostic(before,after|{'rows':rows})['exactCompetingRowMultiset'])
        for bad in (after|{'allocations':()},after|{'componentCounts':(0,1,0)},after|{'hashes':{'selected_statistics':'changed','other_statistics':'b'}}):
            self.assertFalse(late_change_diagnostic(before,bad)['allOtherNativeFactsExact'])
        self.assertEqual(late_change_diagnostic(before,after|{'hashes':{'selected_statistics':'changed','other_statistics':'b'}})['changedHashLabels'],['selected_statistics'])
        lab=Mock();lab.qname.return_value='dbo.bg_mixed_extra_scalar';lab.batch.side_effect=lambda x:x
        sql=late_update_sql(lab,CASES[0])
        self.assertEqual(sql,'UPDATE dbo.bg_mixed_extra_scalar SET n=n+2;')
        self.assertNotIn('WHERE',sql)
        with self.assertRaises(AssertionError):late_update_sql(lab,CASES[1])
    def test_terminal_sanitizes(self):
        self.assertEqual(diagnostic({'state':'committed','code':'ok','changes':8}),{'state':'committed','code':'ok','changes':8})
        self.assertEqual(diagnostic({'state':'private','code':'secret=private','changes':True}),{'state':None,'code':None,'changes':None})

if __name__=='__main__':unittest.main()
