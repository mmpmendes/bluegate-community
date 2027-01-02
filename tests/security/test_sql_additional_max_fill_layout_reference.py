import unittest
from sql_additional_max_fill_layout_reference import (CASES,LABELS,GUARD,expected_values,literal_bytes,positions,parse_stages,classify,can_repeat_commit,stage_query,verify_statistics)
from sql_additional_literal_default_typed_native import certificate
from sql_additional_existing_default_fill_typed_native import FillLab
class H:LAB='offline'
class MaxLayoutReferenceTests(unittest.TestCase):
    def test_exact_pinned_literal_bytes_and_full_chunks(self):
        c=next(x for x in CASES if x.name=='bg_af_vmax')
        self.assertEqual(literal_bytes(c),b"ASCII ') ")
        self.assertEqual(len(CASES),3);self.assertEqual(sum(m for _,m in expected_values(c,True).values()),5)
        q=stage_query(FillLab(H()),c,'B',(c.name,GUARD))
        self.assertIn('sys.allocation_units',q);self.assertIn('u.container_id=p.partition_id',q);self.assertIn('sys.database_permissions',q)
        self.assertIn('sys.database_role_members',q);self.assertIn('FOR JSON PATH',q)
        self.assertIn('CROSS JOIN (VALUES ',q);self.assertNotIn('WHERE seed=',q)
    def test_full_stage_parser_and_exact_narrow_transition(self):
        c=next(x for x in CASES if x.name=='bg_af_nvmax');names=(c.name,GUARD)
        def stage(stage,allocation=200):
            lines=[f'{stage}|T|100|1|2027-01-01T00:00:00',f'{stage}|P|0|1|150|151|0',f'{stage}|A|199|1|151|1',f'{stage}|A|{allocation}|2|150|1',f'{stage}|N|'+('0' if stage in ('A','C') else '1')]
            lines.append(f'{stage}|S|100|'+('|'.join(['N']*10)))
            for k in LABELS:lines.append(f'{stage}|H|{k}|'+('F'*64))
            for n in (GUARD,'bg_keep','marker'):lines.append(f'{stage}|O|{n}|1')
            for seed,(val,mult) in expected_values(c,stage in ('U','A','C')).items():
                lines.extend([f'{stage}|V|{seed}|'+('N' if val is None else certificate(val))]*mult)
                for offset in positions(c):lines.extend([f'{stage}|D|{seed}|{offset}|'+('N' if val is None else val[offset-1:offset+99].hex().upper())]*mult)
            return lines
        lines=stage('B')+stage('U')+stage('A',300)+stage('R')
        result=parse_stages('\n'.join(lines),c,('B','U','A','R'),names)
        self.assertTrue(classify(*(result[x] for x in ('B','U','A','R')))['exactOneLobUnitReplacement'])
        self.assertFalse(classify(result['B'],result['U'],result['A']|{'partition':(0,1,160,161,0)},result['R'])['exactOneLobUnitReplacement'])
        self.assertFalse(classify(result['B'],result['U'],result['A']|{'allocations':((198,1,151,1),(300,2,150,1))},result['R'])['exactOneLobUnitReplacement'])
        self.assertTrue(can_repeat_commit(classify(*(result[x] for x in ('B','U','A','R')))))
        self.assertFalse(can_repeat_commit(classify(result['B'],result['U'],result['A']|{'allocations':result['B']['allocations'],'partition':(0,1,160,161,0)},result['R'])))
        overflow=result['A']|{'allocations':((199,1,151,1),(200,2,150,1),(300,3,151,1))}
        effect=classify(result['B'],result['U'],overflow,result['R'])
        self.assertTrue(effect['exactOneRowOverflowUnitAddition']);self.assertTrue(can_repeat_commit(effect))
        self.assertFalse(can_repeat_commit(classify(result['B'],result['U'],overflow|{'allocations':((199,1,151,1),(200,2,150,1),(300,3,151,2))},result['R'])))
        self.assertFalse(can_repeat_commit(classify(result['B'],result['U'],overflow|{'allocations':((199,1,151,1),(200,2,150,1),(300,3,150,1))},result['R'])))
        self.assertFalse(can_repeat_commit(classify(result['B'],result['U'],overflow|{'allocations':((199,1,151,1),(200,2,150,1),(300,3,151,1),(301,3,151,1))},result['R'])))
        broken=lines.copy();broken.remove(next(x for x in broken if x.startswith('U|D|9|1|')))
        with self.assertRaises(AssertionError):parse_stages('\n'.join(broken),c,('B','U','A','R'),names)
    def test_selected_statistics_exact_identity(self):
        empty=('100',)+('N',)*10
        auto=('100','2','4100','1','0','0','0','1','2','6E00','0')
        different=('100','3')+auto[2:]
        self.assertTrue(verify_statistics(empty,auto,empty,auto))
        self.assertTrue(verify_statistics(empty,auto,empty,empty))
        self.assertFalse(verify_statistics(empty,auto,empty,different))
        self.assertFalse(verify_statistics(auto,different,empty,auto))
        self.assertFalse(verify_statistics(empty,auto,different,empty))
        self.assertTrue(verify_statistics(auto,auto,empty))
if __name__=='__main__':unittest.main()
