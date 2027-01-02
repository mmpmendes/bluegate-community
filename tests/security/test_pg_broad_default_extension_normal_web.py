import unittest
import pg_broad_default_typed_native as P
import pg_broad_default_extension_native as N
import pg_broad_default_extension_normal_web as W
import pg_broad_null_fill_typed_native as F
from column_existing_default_fill_normal_web import PG_LITERALS

class H:LAB='offline'
class PgBroadDefaultExtension(unittest.TestCase):
    def test_existing_cohorts_preserved_and_extension_is_explicit(self):
        self.assertEqual(len(P.CASES),3);self.assertEqual(len(P.FIELDS),9)
        self.assertEqual(len(N.CASES),2);self.assertEqual(len(N.FIELDS),5)
        self.assertFalse(set(P.CASES)&set(N.CASES))
        self.assertEqual(len(F.STANDARD_CASES),9);self.assertEqual(len(F.EXTENSION_CASES),5)
        self.assertFalse(set(F.STANDARD_CASES)&set(F.EXTENSION_CASES))
    def test_exact_native_bounds_and_utf8_padding_oracle(self):
        self.assertEqual(N.CURRENT_WIRE,('V7fff','V7fffffffffffffff','V'+('é   '.encode('utf-8')).hex(),'V'+("Å'漢  ".encode('utf-8')).hex(),'V'+('Ω尾 '.encode('utf-8')).hex()))
        self.assertEqual(N.OLD_WIRE[:2],('V8000','V8000000000000000'))
        self.assertEqual(tuple('V'+v[0] for v in F.EXTENSION_WIRE.values()),N.OLD_WIRE)
        self.assertEqual(tuple('V'+v[1] for v in F.EXTENSION_WIRE.values()),N.CURRENT_WIRE)
    def test_whole_suffix_sql_and_effect_for_required_nullable(self):
        lab=N.Lab(H(),'PostgreSql')
        for name in N.CASES:
            commands=W.expected_commands(lab,name);effect=W.expected_effect(name)
            self.assertEqual(len(commands),5)
            self.assertIn("DEFAULT '32767'::pg_catalog.int2",commands[0])
            self.assertIn("DEFAULT '9223372036854775807'::pg_catalog.int8",commands[1])
            self.assertIn("E'é   '::pg_catalog.bpchar(4)",commands[2])
            self.assertIn("E'Å''漢  '::pg_catalog.varchar(12)",commands[3])
            self.assertIn("E'Ω尾 '::pg_catalog.varchar",commands[4])
            self.assertTrue(all(c.endswith(' NOT NULL;' if W.required(name) else ' NULL;') for c in commands))
            self.assertIn('small_value = 32767::pg_catalog.int2',effect)
            self.assertNotIn('-32768',effect)
        self.assertEqual(tuple(PG_LITERALS[k] for k in F.EXTENSION_CASES),tuple(v[1] for v in W.CANONICAL))

    def test_isolated_integer_and_unbounded_varchar_cohorts(self):
        lab=N.Lab(H(),'PostgreSql')
        for name in N.INTEGER_CASES:
            self.assertEqual(N.pick(N.FIELDS,name),N.FIELDS[:2]);self.assertFalse(N.expects_toast(name))
            self.assertEqual(len(W.expected_commands(lab,name)),2);self.assertNotIn('character',W.expected_effect(name))
        for name in N.VARCHAR_CASES:
            self.assertEqual(N.pick(N.FIELDS,name),N.FIELDS[-1:]);self.assertTrue(N.expects_toast(name))
            self.assertEqual(len(W.expected_commands(lab,name)),1);self.assertNotIn('small_value',W.expected_effect(name))
    def test_raw_tree_diagnostic_does_not_accept_coercion(self):
        common={'name':'x','type':'character(4)','ordinal':3,'nullable':True,'raw':{'atttypid':1042,'atttypmod':8,'attcollation':100},'default':'fixture','defaultOid':123,'missingBytes':'00'}
        asts=N.ast_diagnostic([{**common,'ast':'{CONST :consttype 1042}'},{**common,'ast':'{FUNCEXPR :args ({CONST :consttype 1042})}'}])
        self.assertEqual([x['nativeTreeTop'] for x in asts],['CONST','FUNCEXPR']);self.assertEqual([x['singleton'] for x in asts],[True,False])
        self.assertEqual(asts[1]['ast'],'{FUNCEXPR :args ({CONST :consttype 1042})}');self.assertEqual(asts[1]['typmod'],8)

    def test_exact_observed_bounded_character_envelope_only(self):
        raw='{FUNCEXPR :funcid 668 :funcresulttype 1042 :funcretset false :funcvariadic false :funcformat 1 :funccollid 100 :inputcollid 100 :args ({CONST :consttype 1042 :consttypmod -1 :constcollid 100 :constlen -1 :constbyval false :constisnull false :location -1 :constvalue 9 [ 36 0 0 0 -61 -87 32 32 32 ]} {CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location -1 :constvalue 4 [ 8 0 0 0 0 0 0 0 ]} {CONST :consttype 16 :consttypmod -1 :constcollid 0 :constlen 1 :constbyval true :constisnull false :location -1 :constvalue 1 [ 1 0 0 0 0 0 0 0 ]}) :location -1}'
        self.assertTrue(N.exact_bounded_character_tree(raw,1042,8,'c3a9202020'))
        self.assertFalse(N.exact_bounded_character_tree(raw,1042,8,'c3a9'))
        self.assertFalse(N.exact_bounded_character_tree(raw,1042,9,'c3a9202020'))
        self.assertFalse(N.exact_bounded_character_tree(raw.replace('funcid 668','funcid 669'),1042,8,'c3a9202020'))
        column={'raw':{'atttypid':1042,'atttypmod':8},'ast':raw}
        self.assertFalse(N.exact_current_tree(column,'Vc3a9202020'))
        self.assertTrue(N.exact_current_tree(column,'Vc3a9202020',True))

    def test_exact_native_pg17_oidvector_json_array_and_cast_identity(self):
        from copy import deepcopy
        values=[]
        for oid,(func,name) in N.BOUNDED_TREE_TYPES.items():
            p={'oid':str(func),'proname':name,'prosrc':name,'proowner':'10','pronamespace':'11','prolang':'12','prokind':'f','provolatile':'i',
               'proparallel':'s','proisstrict':True,'proretset':False,'prosecdef':False,'proleakproof':False,'procost':1,'prorows':0,
               'prosupport':'-' if oid==1042 else 'varchar_support','provariadic':'0','pronargs':3,'pronargdefaults':0,'proargtypes':[str(oid),'23','16'],'prorettype':str(oid),
               **dict.fromkeys(('probin','proconfig','proacl','proallargtypes','proargmodes','proargdefaults','proargnames','prosqlbody','protrftypes'))}
            c={'oid':'10204' if oid==1042 else '10205','castsource':str(oid),'casttarget':str(oid),'castfunc':str(func),'castcontext':'i','castmethod':'f'}
            values.append({'version':'170012','schema':'pg_catalog','language':'internal','function':p,'cast':c})
        self.assertTrue(N.exact_coercion_catalog(values))
        for member,key,val in [('function','proargtypes','1042 23 16'),('function','proargtypes',['1042','23','23']),('function','prosupport','unexpected'),('cast','oid','10205'),('cast','castmethod','b'),('function','proleakproof',True)]:
            changed=deepcopy(values);changed[0][member][key]=val;self.assertFalse(N.exact_coercion_catalog(changed))

if __name__=='__main__':unittest.main()
