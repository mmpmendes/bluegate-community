"""Offline separate mixed MAX normal Web fixture contract."""
import hashlib
import unittest
from unittest.mock import Mock,patch
from sql_mixed_max_suffix_normal_web import *

class MixedMaxWebTests(unittest.TestCase):
    def test_exact_profiles_and_consent(self):
        large,small=CASES
        self.assertEqual(large.required_cells,6)
        self.assertEqual(expected_result('closed',large),'closed')
        self.assertEqual(expected_result('admitted',large),'committed')
        self.assertEqual(expected_result('admitted',large,late=True),'late-rejected')
        self.assertEqual(expected_result('admitted',large,gap=True),'blocked')
        self.assertEqual(expected_result('admitted',small),'blocked')
        sql=expected_sql(large)
        for clause in ('varchar(max)','nvarchar(max)','varbinary(max)','DEFAULT (0x00AF00FF)'):
            self.assertIn(clause,sql)
        self.assertNotIn('WITH VALUES',sql)
        self.assertEqual([x['historicalNull'] for x in effects(large)],[False,True,True,False,True])
        self.assertTrue(expected_display(large).endswith(sql+'\n'))
        r={'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'c','ddl':{EFFECT:'a'*64,ROWS:3,CELLS:6,PHYSICAL:'b'*64}}
        b=bound_body(r,'writer')
        self.assertEqual((b[EFFECT],b[ROWS],b[CELLS],b[PHYSICAL]),('a'*64,3,6,'b'*64))
        self.assertTrue(b['existingRowsConfirmed'] and b['physicalRewriteConfirmed'])
        self.assertNotIn('sqlMixedAdditionalSuffixEffectSha256',b)

    def test_review_bound_physical_evidence(self):
        c=CASES[0];ids=list(c.selected);script=expected_display(c)
        h=Mock();h.check.side_effect=lambda ok,msg:self.assertTrue(ok,msg)
        p={'requested':ids,'included':ids,'changes':[{'selectionGranularity':LABEL} for _ in ids],'addedDependencies':[],
            'dependenciesAllowed':False,'destructiveAllowed':False,'planSha256':'plan','script':script,'scriptSha256':hashlib.sha256(script.encode()).hexdigest()}
        d={'sql':expected_sql(c),EVIDENCE:'a'*64,EFFECT:'b'*64,ROWS:3,CELLS:6,HISTORY:True,ITEMS:effects(c),PHYSICAL:'c'*64,
            REFERENCE:REFERENCE_SHA,PHYSICAL_ID:EFFECT_ID,PHYSICAL_REQUIRED:True,PHYSICAL_WARNING:'LOB and ROW_OVERFLOW'}
        e='6 '+'; '.join(x['column']+' = '+x['historicalValueSql'] for x in effects(c) if not x['historicalNull'])
        r={'eligible':True,'destructive':False,'ddl':d,'planHash':'plan','source':'source','target':'target','existingRowsEffect':e}
        with patch('sql_mixed_max_suffix_normal_web.preview',return_value=(202,{'state':'complete'},p,r)):
            self.assertIs(review(None,h,c,ids,True),r)
            for key,v in ((ROWS,True),(CELLS,5),(EFFECT,'bad'),(ITEMS,[]),(PHYSICAL,d[EFFECT]),(REFERENCE,'1'*64),
                          (PHYSICAL_ID,'generic'),(PHYSICAL_REQUIRED,False),(PHYSICAL_WARNING,'LOB')):
                previous=d[key];d[key]=v
                with self.assertRaises(AssertionError):review(None,h,c,ids,True)
                d[key]=previous
            r['eligible']=False;r['ddl']=None
            p['changes']=[{'selectionGranularity':DRAFT} for _ in ids]
            self.assertIs(review(None,h,c,ids,False),r)
            r['ddl']=d
            with self.assertRaises(AssertionError):review(None,h,c,ids,False)

if __name__=='__main__':unittest.main()
