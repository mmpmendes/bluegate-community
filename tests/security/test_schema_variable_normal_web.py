"""Offline false-positive controls for the normal Web schema preview oracle."""
import copy
import unittest
from schema_variable_normal_web import validate_preview
from schema_composition_variable_native import CASES, graph


class PreviewOracle(unittest.TestCase):
    def setUp(self):
        self.case=CASES[1];s=self.case[0]; h='a'*64
        def node(id,k,name,deps=(),parent=None):
            return {'id':id,'kind':k,'key':{'kind':k,'schema':s,'name':name,'parent':parent},'state':'Absent','definitionSha256':h,'dependencies':list(deps)}
        nodes=[node('s','Schema',s),node('p','Table','parent',('s',)),node('pi','Column','id',('p',),'parent'),node('c','Table','child',('s',)),node('ci','Column','id',('c',),'child')]
        self.rows=[{'id':n['id'],'state':'SourceOnly'} for n in nodes]
        self.result={'preview':{'mode':'ordinary_schema_group','engine':'PostgreSql','catalogId':'s','schema':{'kind':'Schema','name':s},'canApply':False,'canExport':False,'requiresTargetOwnerRead':False,
            **{k:h for k in ('sourceFingerprint','targetFingerprint','graphSha256','nativeEvidenceSha256','reviewSha256')},'ordered':nodes,'requested':['s'],'addedDependencies':['p','pi','c','ci'],
            'commands':[{'order':1,'nodeIds':['s'],'sql':f'CREATE SCHEMA {s};'},{'order':2,'nodeIds':['p','pi'],'sql':f'CREATE TABLE {s}.parent (id int NOT NULL);'},{'order':3,'nodeIds':['c','ci'],'sql':f'CREATE TABLE {s}.child (id int);'}]},'expiresUtc':'2027-01-01T12:00:00Z'}
    def test_exact_graph(self):self.assertIs(validate_preview(self.result,'PostgreSql',self.case,'s',self.rows),self.result['preview'])
    def assert_bad(self,update):
        r=copy.deepcopy(self.result);update(r['preview']);self.assertRaises(AssertionError,validate_preview,r,'PostgreSql',self.case,'s',self.rows)
    def test_equivalent_existing_nodes_no_commands(self):
        self.rows[0]['state']='Equal';p=self.result['preview'];p['ordered'][0]['state']='Equivalent';p['commands'].pop(0)
        for i,c in enumerate(p['commands'],1):c['order']=i
        self.assertIs(validate_preview(self.result,'PostgreSql',self.case,'s',self.rows),p)
    def test_existing_node_not_recreated(self):
        self.rows[0]['state']='Equal';self.assert_bad(lambda p:p['ordered'][0].update(state='Equivalent'))
    def test_missing_node(self):self.assert_bad(lambda p:p['ordered'].pop())
    def test_dependency_order(self):self.assert_bad(lambda p:p['ordered'].reverse())
    def test_missing_dependency(self):self.assert_bad(lambda p:p['ordered'][1]['dependencies'].append('unknown'))
    def test_missing_added_dependency(self):self.assert_bad(lambda p:p['addedDependencies'].pop())
    def test_state_collision(self):self.assert_bad(lambda p:p['ordered'][1].update(state='Collision'))
    def test_digest(self):self.assert_bad(lambda p:p.update(reviewSha256='invalid'))
    def test_missing_command(self):self.assert_bad(lambda p:p['commands'].pop())
    def test_duplicate_command_id(self):self.assert_bad(lambda p:p['commands'][1]['nodeIds'].append('s'))
    def test_command_dependency_order(self):self.assert_bad(lambda p:p['commands'][0]['nodeIds'].append('pi'))
    def test_nonordinary_sql(self):self.assert_bad(lambda p:p['commands'][1].update(sql=f'DROP TABLE {self.case[0]}.parent;'))
    def test_scope(self):self.assert_bad(lambda p:p['commands'][1].update(sql='CREATE TABLE different_schema.parent (id int);'))
    def test_readonly(self):self.assert_bad(lambda p:p.update(canApply=True))
    def test_no_export(self):self.assert_bad(lambda p:p.update(canExport=True))
    def test_owner_scope_cannot_be_forged(self):self.assert_bad(lambda p:p.update(requiresTargetOwnerRead=True))
    def test_owner_scope_missing_flag(self):self.assert_bad(lambda p:p.pop('requiresTargetOwnerRead'))
    def test_fixture_rejects_arbitrary_names(self):self.assertRaises(AssertionError,graph,'PostgreSql',('public',2,False))
    def test_invalid_fk_uses_exact_late_missing_reference(self):
        self.assertIn('REFERENCES bg_compose_c4.absent_table',graph('SqlServer',CASES[-1],True))
        self.assertNotIn('absent_table',graph('PostgreSql',CASES[-1]))
