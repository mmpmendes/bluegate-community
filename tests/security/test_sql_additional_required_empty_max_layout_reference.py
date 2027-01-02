"""Offline-only checks for the MAX required-empty independent reference."""
import unittest
from unittest.mock import Mock
from sql_additional_required_empty_max_layout_reference import CASE,MAX,stage_query,classify,common_ok,can_repeat_commit,compare_future_snapshot,parse_future_certificate,future_certificate

class RequiredMaxReferenceTests(unittest.TestCase):
    def states(self):
        old=(('1','id','56','56','4','10','0','0','0','0','0','0','0','N','N'),
             ('2','keep','56','56','4','10','0','1','0','0','0','0','0','N','N'))
        extra=tuple((str(i),c,'167','167','-1','0','0','0','1','0','0','0','0','Latin1_General_100_CI_AS_SC','1252') for i,(c,typ,val) in enumerate(MAX,3))
        heap=(0,1,13,14,0);base=((100,1,14,1),);hashes={'unchanged':'a'*64}
        b={'table':('12','1','2026-01-01T00:00:00','2','0','1'),'partition':heap,'allocations':base,
           'pageCounters':((100,1,14,1,0,0,0),),'columns':old,'count':0,'componentCounts':(0,0,0,0),'hashes':hashes}
        a=b|{'table':('12','1','2026-01-01T00:00:00','5','1','1'),'columns':old+extra,'allocations':base+((101,2,13,1),)}
        source=a|{'table':('34','1','2026-01-01T00:00:00','5','1','1'),'count':1}
        return b,a,source
    def test_exact_lob_and_overflow_separate(self):
        b,a,s=self.states();x=classify(b,a,b,s)
        self.assertTrue(x['exactOneNewLobUnit'])
        self.assertFalse(x['exactNewLobAndRowOverflowUnits'])
        self.assertTrue(can_repeat_commit(x))
        overflow=a|{'allocations':a['allocations']+((102,3,14,1),)}
        x=classify(b,overflow,b,s)
        self.assertFalse(x['exactOneNewLobUnit'])
        self.assertTrue(x['exactNewLobAndRowOverflowUnits'])
        self.assertTrue(can_repeat_commit(x))
    def test_nothing_normalized(self):
        b,a,s=self.states()
        for bad in (a|{'allocations':((99,1,14,1),(101,2,13,1))},
                    a|{'allocations':((100,1,14,1),(101,2,14,1))},
                    a|{'allocations':((100,1,14,1),(101,2,13,2))},
                    a|{'partition':(0,1,98,14,0)},a|{'count':1},
                    a|{'hashes':{'changed':'b'*64}},a|{'componentCounts':(0,0,0,1)}):
            self.assertFalse(can_repeat_commit(classify(b,bad,b,s)))
        self.assertFalse(can_repeat_commit(classify(b,a,b|{'count':1},s)))
        self.assertFalse(can_repeat_commit(classify(b,a|{'allocations':b['allocations']},b,s)))
    def test_future_counters_not_identity(self):
        b,a,source=self.states()
        changed=a|{'pageCounters':((100,1,14,1,9,2,1),(101,2,13,1,9,5,0))}
        d=compare_future_snapshot(a,changed)
        self.assertTrue(d['nativeIdentityAndCatalogExact'])
        self.assertFalse(d['pageCountersUnchanged'])
        self.assertEqual(d['changedFields'],['pageCounters'])
        for bad in (changed|{'count':1},changed|{'allocations':((99,1,14,1),(101,2,13,1))},changed|{'columns':()},changed|{'hashes':{}}):
            self.assertFalse(compare_future_snapshot(a,bad)['nativeIdentityAndCatalogExact'])
    def test_future_certificate_complete_payload_and_rollback(self):
        raw=''.join(f'{n}:{i*64};' for n,i in zip((4,4,9001,9006,9001),'ABCDE'))+'|'+'F'*64
        cert=parse_future_certificate(raw)
        self.assertEqual([x[0] for x in cert['cells']],[4,4,9001,9006,9001])
        self.assertEqual(cert['tupleHash'],'F'*64)
        for bad in (raw.replace('9006','9004'),raw[:-1],raw.replace('9001','8000',1)):
            with self.assertRaises(AssertionError):parse_future_certificate(bad)
        lab=Mock();lab.qname.return_value='dbo.bg_extra_req_max';lab.batch.side_effect=lambda x:x
        lab.tx.return_value=raw;lab.admin.return_value=raw
        self.assertEqual(future_certificate(lab,'src'),raw)
        self.assertEqual(future_certificate(lab,'dst',True),raw)
        node,sql,outcome=lab.tx.call_args.args
        self.assertEqual((node,outcome),('dst','ROLLBACK'))
        for name,_,value in MAX:
            self.assertIn('DATALENGTH(['+name+'])',sql)
            self.assertIn('CONVERT(varbinary(max),['+name+'])',sql)
            self.assertIn(value,sql)
    def test_query_exact_native_scope(self):
        lab=Mock();lab.qname.return_value='dbo.bg_extra_req_max';lab.batch.side_effect=lambda x:x
        q=stage_query(lab,'A')
        for field in ('lob_data_space_id','allocation_unit_id','container_id','data_space_id','total_pages','hobt_id','max_column_id_used','rule_object_id','COLLATIONPROPERTY','COUNT_BIG(*)','sys.database_permissions','sys.stats','sys.identity_columns'):
            self.assertIn(field,q)
        self.assertIn('OBJECT_ID(N\'dbo.bg_extra_req_max\')',q)
        self.assertNotIn('ALTER TABLE',q)
        self.assertNotIn('UPDATE ',q)
        self.assertEqual(len(MAX),3)
        self.assertEqual(CASE.name,'bg_extra_req_max')

if __name__=='__main__':unittest.main()
