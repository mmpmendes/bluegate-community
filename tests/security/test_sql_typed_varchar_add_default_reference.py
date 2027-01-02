import unittest
from sql_typed_varchar_add_default_reference import CASES,LABELS,stage_query,parse_stages,expected_row_checks,metadata_checks
from sql_typed_default_native import TypedLab,safe_driver_log,PASS_POS

class H:LAB='offline'

class VarcharAddReferenceTests(unittest.TestCase):
    def stage(self,c,stage,trimmed=False):
        present=stage in ('A','C','S');tid=101 if stage=='S' else 202
        lines=[f'{stage}|T|{tid}|1|2027-01-01T00:00:00|{2 if present else 1}',
            f'{stage}|P|0|1|150|151|0',f'{stage}|L|199|1|151|1',
            f'{stage}|C|1|seed|127|127|8|19|0|0|0|0|N|N',f'{stage}|G|{1 if present else 0}',
            f'{stage}|X|0',f'{stage}|Y|0',f'{stage}|Z|0']
        if present:
            did=303 if stage=='S' else 304;cp=65001 if c.coll.endswith('UTF8') else 1252
            defn="('ASCII ')".encode('utf-16-le').hex().upper()
            lines.extend([f'{stage}|C|2|n|167|167|8|0|0|0|1|{did}|{c.coll}|{cp}',
                f'{stage}|F|{did}|{tid}|2|DF_{c.name}|{defn}|0|2027-01-01T00:00:00|2027-01-01T00:00:00'])
        if stage=='S':rows=['91|5|6F74686572','91|5|6F74686572','92|6|415343494920']
        elif present:rows=[f'{x}|5|4153434949' if trimmed else f'{x}|6|415343494920' for x in (-7,-7,9)]
        else:rows=[f'{x}|ABSENT|ABSENT' for x in (-7,-7,9)]
        lines.extend(f'{stage}|R|{row}' for row in rows)
        lines.extend(f'{stage}|H|{label}|'+('F'*64) for label in LABELS)
        return lines
    def test_exact_native_reference_detects_trailing_space_loss(self):
        for c in CASES:
            raw=self.stage(c,'S')+self.stage(c,'B')+self.stage(c,'A')+self.stage(c,'R')
            obs=parse_stages('\n'.join(raw),('S','B','A','R'))
            self.assertEqual(obs['B'],obs['R'])
            self.assertTrue(all(metadata_checks(c,obs['S'],obs['B'],obs['A']).values()))
            self.assertTrue(expected_row_checks(c,obs['S'],obs['B'],obs['A'])['historicalLiteralBytesExact'])
            trimmed=parse_stages('\n'.join(self.stage(c,'A',True)),('A',))['A']
            checks=expected_row_checks(c,obs['S'],obs['B'],trimmed)
            self.assertTrue(checks['oldSeedMultisetExact']);self.assertFalse(checks['historicalLiteralBytesExact'])
            self.assertEqual(trimmed['rows'][0][1: ],('5','4153434949'))
    def test_independent_native_query_and_safe_diagnostic_log(self):
        lab=TypedLab(H());c=CASES[0];q=stage_query(lab,c,'A')
        self.assertIn('DATALENGTH(n)',q);self.assertIn('CONVERT(varbinary(max),n)',q)
        self.assertIn('sys.allocation_units',q);self.assertIn('sys.default_constraints',q)
        self.assertNotIn('WHERE seed=',q)
        output=safe_driver_log('\n'.join(PASS_POS),'credential-secret')
        self.assertTrue(all(x in output for x in PASS_POS));self.assertNotIn('credential',output)
        self.assertIn('typed_default_native_blocked:typed_default_native_after_target_appended_native_value',
                      safe_driver_log('typed_default_native_blocked:typed_default_native_after_target_appended_native_value',''))
if __name__=='__main__':unittest.main()
