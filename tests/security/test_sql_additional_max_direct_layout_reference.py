import unittest
from sql_additional_max_direct_layout_reference import (
    CASES,LABELS,GUARD,expected_values,positions,parse_stages,classify_direct,
    can_commit_direct,stage_query,verify_common)
from sql_additional_direct_null_typed_native import DirectLab
from sql_additional_literal_default_typed_native import certificate

class H:
    LAB='offline'
    def check(self,ok,label):
        if not ok:raise AssertionError(label)

class MaxDirectReferenceTests(unittest.TestCase):
    def stage(self,c,stage,overflow=False,stat=False):
        nullable=int(c.required) if stage in ('B','R') else int(not c.required)
        lines=[f'{stage}|T|100|1|2027-01-01T00:00:00',f'{stage}|P|0|1|150|151|0',
               f'{stage}|A|199|1|151|1',f'{stage}|A|200|2|150|1',f'{stage}|N|{nullable}',f'{stage}|F|0']
        if overflow:lines.append(f'{stage}|A|300|3|151|1')
        lines.append(f'{stage}|S|100|'+('2|4100|1|0|0|0|1|2|6E00|0' if stat else '|'.join(['N']*10)))
        for k in LABELS:lines.append(f'{stage}|H|{k}|'+('F'*64))
        for n in (GUARD,'bg_keep','marker'):lines.append(f'{stage}|O|{n}|1')
        for seed,(val,mult) in expected_values(c).items():
            lines.extend([f'{stage}|V|{seed}|'+certificate(val)]*mult)
            for offset in positions(c):lines.extend([f'{stage}|D|{seed}|{offset}|'+val[offset-1:offset+99].hex().upper()]*mult)
        return lines
    def test_six_direct_cases_exact_bytes_and_no_update(self):
        self.assertEqual(len(CASES),6)
        for typ in {c.typ for c in CASES}:self.assertEqual({c.required for c in CASES if c.typ==typ},{True,False})
        c=CASES[0];q=stage_query(DirectLab(H()),c,'A',(c.name,GUARD))
        self.assertIn('sys.allocation_units',q);self.assertIn('sys.default_constraints',q);self.assertIn('COLLATIONPROPERTY',q)
        self.assertIn('sys.stats_columns',q);self.assertIn('sys.database_permissions',q);self.assertIn('CROSS JOIN (VALUES ',q)
        self.assertNotIn('UPDATE ',q);self.assertNotIn('WHERE seed=',q)
        self.assertEqual(sum(m for _,m in expected_values(c).values()),4)
    def test_exact_native_directions_and_narrow_classifications(self):
        for c in CASES:
            names=(c.name,GUARD)
            lines=self.stage(c,'B')+self.stage(c,'A',overflow=True)+self.stage(c,'R')
            obs=parse_stages('\n'.join(lines),c,('B','A','R'),names)
            verify_common(DirectLab(H()),c,obs)
            effect=classify_direct(obs['B'],obs['A'],obs['R'])
            self.assertTrue(effect['directAlterOnly']);self.assertTrue(effect['exactOneRowOverflowUnitAddition']);self.assertTrue(can_commit_direct(effect))
            self.assertTrue(classify_direct(obs['A'],obs['B'],obs['A'])['exactOneRowOverflowUnitRemoval'])
            self.assertFalse(can_commit_direct(classify_direct(obs['B'],obs['A']|{'partition':(0,1,160,161,0)},obs['R'])))
            self.assertFalse(can_commit_direct(classify_direct(obs['B'],obs['A']|{'allocations':((199,1,151,1),(200,2,150,1),(300,3,151,2))},obs['R'])))
            broken=lines.copy();broken.remove(next(x for x in broken if x.startswith('A|D|-7|1|')))
            with self.assertRaises(AssertionError):parse_stages('\n'.join(broken),c,('B','A','R'),names)
    def test_statistic_observed_but_direct_never_normalizes_it(self):
        c=CASES[0];names=(c.name,GUARD)
        lines=self.stage(c,'B')+self.stage(c,'A',stat=True)+self.stage(c,'R')
        obs=parse_stages('\n'.join(lines),c,('B','A','R'),names)
        self.assertEqual(obs['A']['selectedStatistics'][0][1],'2')
        with self.assertRaises(AssertionError):verify_common(DirectLab(H()),c,obs)
if __name__=='__main__':unittest.main()
