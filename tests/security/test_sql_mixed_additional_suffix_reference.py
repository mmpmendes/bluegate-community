import unittest
from sql_mixed_additional_suffix_reference import CASES,MixedLab,stage_query,assess,tokens_of,parse_stages,LABELS

class H:LAB='offline'

class MixedReferenceTests(unittest.TestCase):
    def fixture(self,c,stage):
        full=stage in ('A','C','S');tid='101' if stage=='S' else '202'
        cols=[('1','id','56','56','4','10','0','0','0','0','N','N'),('2','n','56','56','4','10','0','1','0','0','N','N')]
        defs=[]
        if full:
            for i,entry in enumerate(c.added,3):
                did=str(400+i+(stage=='S')*100) if entry.literal is not None else '0'
                cols.append((str(i),entry.name,'56','56','4','10','0',str(int(not entry.required)),'0',did,entry.collation or 'N','65001' if entry.collation and entry.collation.endswith('UTF8') else 'N'))
                if did!='0':defs.append((did,tid,str(i),f'DF_{c.name}_{entry.name}',f'({entry.literal})'.encode('utf-16-le').hex().upper(),'0','2027-01-01T00:00:00','2027-01-01T00:00:00'))
        lines=[f'{stage}|T|{tid}|1|2027-01-01T00:00:00|{len(cols)}|0',f'{stage}|P|0|1|10|11|0',f'{stage}|L|12|1|11|1',f'{stage}|G|{len(defs)}',f'{stage}|X|0',f'{stage}|Y|0',f'{stage}|Z|0']
        lines.extend(f'{stage}|C|'+'|'.join(col) for col in cols);lines.extend(f'{stage}|F|'+'|'.join(x) for x in defs)
        rows=[('4','00000001','N','N'),('4','00000001','N','N'),('4','00000002','N','N')]
        if stage=='S':rows=rows[:2]
        if full:rows=[row+tuple(v for x in c.added for v in (('1','AB') if x.required else ('N','N'))) for row in rows]
        lines.extend(f'{stage}|R|'+'|'.join(row) for row in rows)
        lines.extend(f'{stage}|H|{label}|'+('F'*64) for label in LABELS)
        return lines
    def test_strict_shapes_rows_associations_and_layout_not_normalized(self):
        for c in CASES:
            obs=parse_stages(c,'\n'.join(sum((self.fixture(c,s) for s in ('S','B','A','R')),[])),('S','B','A','R'))
            source,b,a=obs['S'],obs['B'],obs['A'];expected=tokens_of(a)
            self.assertEqual(b,obs['R']);checks=assess(c,source,b,a,expected)
            self.assertTrue(all(v is True for k,v in checks.items() if k!='layout'));self.assertTrue(checks['layout']['unchanged'])
            changed={**a,'rows':a['rows'][:-1]+( ('4','00000003',*a['rows'][-1][2:]),),'allocations':a['allocations']+((13,3,11,1),)}
            checks=assess(c,source,b,changed,expected)
            self.assertFalse(checks['oldCompleteTupleMultisetExact']);self.assertFalse(checks['historicalFullNativeBytesExact']);self.assertFalse(checks['layout']['unchanged']);self.assertEqual(checks['layout']['added'],[(13,3,11,1)])
            altered={**a,'columns':a['columns'][:2]+(a['columns'][2][:10]+('bad','999'),)+a['columns'][3:]}
            self.assertFalse(assess(c,source,b,altered,expected)['exactNativeAddedShapeCodepageAndOrdinal'])
            if a['defaults']:
                lost={**a,'defaults':a['defaults'][1:]};self.assertFalse(assess(c,source,b,lost,expected)['exactNativeNamedDefaults'])
    def test_complete_row_projection_and_atomic_mixed_reference(self):
        lab=MixedLab(H())
        for c in CASES:
            q=stage_query(lab,c,'A');sql=lab.append(c)
            self.assertEqual(sql.count('ALTER TABLE'),1);self.assertEqual(sql.count(' DEFAULT ('),sum(x.literal is not None for x in c.added))
            for name in (*c.prefix,*(x.name for x in c.added)):
                self.assertIn(f'DATALENGTH({name})',q);self.assertIn(f'CONVERT(varbinary(max),{name})',q)
            self.assertNotIn('WHERE id=',q);self.assertIn('sys.allocation_units',q);self.assertIn('sys.database_permissions',q)
if __name__=='__main__':unittest.main()
