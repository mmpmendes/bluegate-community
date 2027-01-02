import unittest
from sql_mixed_additional_suffix_reference import CASES,MixedLab,stage_query,assess,tokens_of,parse_stages,LABELS,REFERENCE_CASES,MAX_LARGE,LARGE_VALUES,LargeMaxLab,POSITIONS,CHUNK,chunk_rows,chunk_query,layout_effect,row_tokens,full_row_chunks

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
            stats={**a,'selectedStatistics':(('202','1','4100','1','0','0','0','1','1'),)}
            self.assertFalse(assess(c,source,b,stats,expected)['sameUnrelatedAndSecurityStatistics'])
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
    @staticmethod
    def chunks(rows):
        output=[]
        for rid,row in enumerate(rows,1):
            for col,data in enumerate(row,1):
                for pos in POSITIONS:
                    length='N' if data is None else str(len(data));raw='N' if data is None else data[pos-1:pos-1+CHUNK].hex().upper()
                    output.append(f'{rid}|{col}|{length}|{length}|{pos}|{raw}')
        return output
    def test_large_reference_isolated_from_product_matrix_and_all_complete_chunks(self):
        self.assertNotIn(MAX_LARGE,CASES);self.assertEqual(REFERENCE_CASES[-1],MAX_LARGE)
        self.assertEqual(len(LARGE_VALUES),3)
        self.assertTrue(all(8000<len(x[1])<=10000 and 8000<len(x[3])<=10000 and x[1]!=x[3] for x in LARGE_VALUES.values()))
        row=(b'\x00\x00\x00[',None,b'\x00*',LARGE_VALUES['tail_vmax'][1],LARGE_VALUES['tail_nvmax'][1],LARGE_VALUES['tail_bmax'][1],b'\x01')
        different=(b'\x00\x00\x00\\',None,b'\x00*',LARGE_VALUES['tail_vmax'][3],LARGE_VALUES['tail_nvmax'][3],LARGE_VALUES['tail_bmax'][3],b'\x01')
        raw=self.chunks((row,row,different));parsed=chunk_rows(raw,7,3);tokens=row_tokens(parsed)
        expect=lambda x:'|'.join('N' if b is None else 'V'+b.hex().upper() for b in x)
        self.assertEqual(tokens,tuple(sorted((expect(row),expect(row),expect(different)))))
        self.assertEqual(chunk_rows(list(reversed(raw)),7,3),parsed)
        for corrupt in (raw[:-1],raw+[raw[-1]],raw[:1]+[raw[1].replace('|101|','|1|')]+raw[2:]):
            with self.assertRaises(AssertionError):chunk_rows(corrupt,7,3)
        wrong=list(raw);idx=next(i for i,x in enumerate(wrong) if x.startswith('1|4|9001|9001|9001|'));wrong[idx]=wrong[idx][:-2]
        with self.assertRaises(AssertionError):chunk_rows(wrong,7,3)
        wrong_length=list(raw);wrong_length[idx]=wrong_length[idx].replace('1|4|9001|9001|9001|','1|4|9001|9000|9001|')
        with self.assertRaises(AssertionError):chunk_rows(wrong_length,7,3)
        # Equal length but a changed final byte reconstructs different data;
        # the source/future independent Python oracle refuses it.
        changed=list(raw);changed[idx]=changed[idx][:-2]+'00';self.assertNotEqual(row_tokens(chunk_rows(changed,7,3)),tokens)
        q=chunk_query(LargeMaxLab(H()),MAX_LARGE,'S',MAX_LARGE.prefix+MAX_LARGE.selected)
        self.assertNotIn('WHERE ',q);self.assertIn('ROW_NUMBER() OVER(ORDER BY (SELECT NULL))',q);self.assertIn('varchar(200)',q)
        self.assertIn('CROSS JOIN (VALUES '+','.join(f'({x})' for x in POSITIONS)+') [chunk_pos]([byte_offset])',q)
        self.assertEqual(q.count('[chunk_pos].[byte_offset]'),len(MAX_LARGE.prefix+MAX_LARGE.selected)+2);self.assertNotRegex(q,r'(?i)\boff\b');self.assertNotIn('CROSS APPLY',q)
        for column in MAX_LARGE.prefix+MAX_LARGE.selected:self.assertIn(f'CONVERT(varbinary(max),{column})',q)
        stage=stage_query(LargeMaxLab(H()),MAX_LARGE,'A');self.assertIn('sys.allocation_units',stage);self.assertIn("'A|J|'",stage)
        grouped={}
        for item in raw:
            rid,col,length,converted,pos,value=item.split('|');grouped.setdefault((rid,pos),[]).extend((length,converted,value))
        wide=['|'.join((*key,*values)) for key,values in grouped.items()]
        self.assertEqual(chunk_rows(full_row_chunks(wide,7),7,3),parsed)
        with self.assertRaises(AssertionError):full_row_chunks(wide+[wide[0]+'|extra'],7)
        with self.assertRaises(AssertionError):chunk_rows(full_row_chunks(wide+[wide[0]],7),7,3)
    def test_exact_compound_lob_and_overflow_ids_classify_not_normalize(self):
        before={'table':('202','1','created','2','0'),'partition':(0,1,10,11,0),'allocations':((12,1,11,1),)}
        lob={'table':('202','1','created','7','1'),'partition':before['partition'],'allocations':((12,1,11,1),(13,2,10,1))}
        both={**lob,'allocations':lob['allocations']+((14,3,11,1),)}
        a=layout_effect(before,lob);b=layout_effect(before,both)
        self.assertTrue(a['oneLobAddition']);self.assertTrue(b['oneLobAndOneRowOverflowAddition']);self.assertEqual(b['added'],[(13,2,10,1),(14,3,11,1)])
        for bad in ({**both,'allocations':((999,1,11,1),(13,2,10,1),(14,3,11,1))},
                    {**both,'allocations':((12,1,11,1),(13,2,11,1),(14,3,11,1))},
                    {**both,'allocations':((12,1,11,1),(13,2,10,1),(14,3,11,2))},
                    {**both,'allocations':((12,1,11,1),(13,2,10,1),(13,3,11,1))},
                    {**both,'table':('202','1','created','7','2')},
                    {**both,'partition':(0,1,10,999,0)}):
            self.assertFalse(layout_effect(before,bad)['recognizedForReferenceCommit'])
if __name__=='__main__':unittest.main()
