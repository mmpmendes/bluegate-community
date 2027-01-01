"""Offline evidence-oracle tests: ensure a plausible partial result is rejected."""
import copy
import unittest

from pg_cluster_normal_fixture import (CASES, SCHEMA, check_created, check_marked,check_rewritten,normalize_backup,index,relation)
from pg_cluster_normal_workflow import ACTIONS, ClusterReadWeb,assert_preview,expected_command


def bare_state():
    def rel(n,oid):return {'relname':n,'oid':oid,'relfilenode':oid+100,'reltype':oid+200,'relowner':9,'relacl':['dbcmp_reader=r/dbcmp_writer'],'relkind':'r'}
    return {'relations':[rel('marker',11),rel('selected_pk',12),rel('selected_unique',13),rel('sentinel',14)],
            'attrs':[{'relname':n,'attnum':1,'attname':'id','attnotnull':True} for n in ('selected_pk','selected_unique','sentinel')],
            'constraints':[],'indexes':[],'schema':{'nspname':SCHEMA,'oid':8,'nspowner':9,'nspacl':['dbcmp_reader=U/dbcmp_writer']},
            'roles':[{'oid':1,'rolname':'postgres','rolsuper':True},{'oid':9,'rolname':'dbcmp_writer','rolsuper':False},{'oid':10,'rolname':'dbcmp_reader','rolsuper':False}],
            'role_memberships':[], 'rows':{'marker':'target','selected_pk':[[8,'(0,1)'],[2,'(0,2)'],[6,'(0,3)']],
               'selected_unique':[[8,'(0,1)'],[2,'(0,2)'],[6,'(0,3)']],'sentinel':[[11,'(0,1)'],[None,'(0,2)'],[11,'(0,3)']]}}


def created(before,case,marked=False):
    out=copy.deepcopy(before);table,key,typ,kind=case
    out['relations'].append({'relname':key,'oid':21,'relfilenode':121,'reltype':0,'relowner':9,'relacl':None,'relkind':'i'})
    out['attrs'].append({'relname':key,'attnum':1,'attname':'id','attnotnull':False})
    out['constraints'].append({'oid':22,'conname':key,'conrelid':relation(out,table)['oid'],'conindid':21,'contype':kind,'convalidated':True,'condeferrable':False,'condeferred':False,'definition':typ+' (id)'})
    out['indexes'].append({'relname':key,'indexrelid':21,'indrelid':relation(out,table)['oid'],'indisprimary':kind=='p','indisunique':True,'indisclustered':marked,'indnullsnotdistinct':False})
    return out


def good_preview(case,action):
    table,key,_,kind=case
    return {'mode':'postgresql_cluster_logical_key' if action=='CreateLogicalKey' else 'postgresql_cluster','action':action,'keyKind':'PrimaryKey' if kind=='p' else 'UniqueConstraint',
            'constraint':{'kind':'Constraint','schema':SCHEMA,'parent':table,'name':key},'command':expected_command(case,action),
            'reviewSha256':'a'*64,'sourceRows':3,'targetRows':3,'canApply':True,'canExport':False,'warnings':['point-in-time, not maintained']}


class Oracle(unittest.TestCase):
    def test_created_both(self):
        for case in CASES:
            with self.subTest(case=case):
                before=bare_state();check_created(created(before,case,True),before,created(before,case),case)

    def test_created_rejects_premature_mark(self):
        before=bare_state();case=CASES[0];source=created(before,case,True)
        with self.assertRaises(AssertionError):check_created(source,before,source,case)

    def test_created_rejects_promoted_unique(self):
        before=bare_state();case=CASES[1];source=created(before,case,True);after=created(before,case)
        index(after,case[1])['indisprimary']=True
        with self.assertRaises(AssertionError):check_created(source,before,after,case)

    def test_created_rejects_changed_null_policy(self):
        before=bare_state();case=CASES[1];source=created(before,case,True);after=created(before,case)
        index(after,case[1])['indnullsnotdistinct']=True
        with self.assertRaises(AssertionError):check_created(source,before,after,case)

    def test_created_rejects_unrelated_acl_change(self):
        before=bare_state();case=CASES[0];source=created(before,case,True);after=created(before,case)
        relation(after,'sentinel')['relacl']=[]
        with self.assertRaises(AssertionError):check_created(source,before,after,case)

    def test_marker_exact(self):
        case=CASES[0];before=created(bare_state(),case);after=copy.deepcopy(before);index(after,case[1])['indisclustered']=True
        check_marked(before,after,case)
        relation(after,case[0])['relfilenode']+=1
        with self.assertRaises(AssertionError):check_marked(before,after,case)

    def test_marker_rejects_ctid_drift(self):
        case=CASES[1];before=created(bare_state(),case);after=copy.deepcopy(before);index(after,case[1])['indisclustered']=True
        after['rows'][case[0]][0][1]='(0,4)'
        with self.assertRaises(AssertionError):check_marked(before,after,case)

    def rewrite(self,case):
        before=created(bare_state(),case,True);after=copy.deepcopy(before)
        for name in case[:2]:relation(after,name)['relfilenode']+=777
        after['rows'][case[0]]=[[2,'(0,1)'],[6,'(0,2)'],[8,'(0,3)']]
        return before,after

    def test_rewrite_exact(self):
        for case in CASES:
            with self.subTest(case=case):check_rewritten(*self.rewrite(case),case)

    def test_rewrite_requires_index_file_change(self):
        case=CASES[0];before,after=self.rewrite(case)
        relation(after,case[1])['relfilenode']=relation(before,case[1])['relfilenode']
        with self.assertRaises(AssertionError):check_rewritten(before,after,case)

    def test_rewrite_rejects_extra_object_changes(self):
        case=CASES[1];before,after=self.rewrite(case);relation(after,'sentinel')['relfilenode']+=9
        with self.assertRaises(AssertionError):check_rewritten(before,after,case)

    def test_rewrite_rejects_wrong_order(self):
        case=CASES[1];before,after=self.rewrite(case);after['rows'][case[0]]=copy.deepcopy(before['rows'][case[0]])
        with self.assertRaises(AssertionError):check_rewritten(before,after,case)

    def test_backup_ignores_only_cross_database_physical_identity(self):
        case=CASES[0];before=created(bare_state(),case,True);backup=copy.deepcopy(before)
        keys={r['oid']:r['oid']+1000 for r in backup['relations']}
        for r in backup['relations']:r['oid']=keys[r['oid']];r['relfilenode']+=1000;r['reltype']+=1000
        for r in backup['constraints']:r['oid']+=500;r['conrelid']=keys[r['conrelid']];r['conindid']=keys[r['conindid']]
        for r in backup['indexes']:r['indexrelid']=keys[r['indexrelid']];r['indrelid']=keys[r['indrelid']]
        backup['rows'][case[0]][0][1]='(1,1)';backup['schema']['oid']+=1000
        self.assertEqual(normalize_backup(before),normalize_backup(backup))
        backup['rows']['sentinel'].pop()
        self.assertNotEqual(normalize_backup(before),normalize_backup(backup))

    def test_preview_exact_all_actions_and_kinds(self):
        for case in CASES:
            for action in ACTIONS:
                with self.subTest(case=case,action=action):assert_preview(good_preview(case,action),case,action,3,3)

    def test_preview_rejects_closed_wrong_effect_or_hash(self):
        case=CASES[1];action='MarkPreference'
        for changed in ({'canApply':False},{'canExport':True},{'command':expected_command(case,'RewriteHeapOnce')},{'reviewSha256':'a'*63},{'sourceRows':True},{'targetRows':4}):
            p=good_preview(case,action);p.update(changed)
            with self.subTest(changed=changed),self.assertRaises(AssertionError):assert_preview(p,case,action,3,3)

    def test_distinct_preview_paths_no_generic_apply(self):
        class Fake:
            def __init__(self):self.calls=[]
            def req(self,path,body=None):
                self.calls.append((path,body));return (202,{}) if body is not None else (200,{'preview':{'action':'fixture'}})
            def wait(self):return {'state':'complete'}
        api=Fake();cl=ClusterReadWeb(api);row={'id':'Constraint:fixture'}
        for action,expected_path,expected_body in (
            ('CreateLogicalKey','ddl/postgresql-cluster/preview-key',{'catalogId':row['id']}),
            ('MarkPreference','ddl/postgresql-cluster/preview',{'catalogId':row['id'],'action':'MarkPreference'}),
            ('RewriteHeapOnce','ddl/postgresql-cluster/preview',{'catalogId':row['id'],'action':'RewriteHeapOnce'})):
            cl.read_preview(row,action)
            self.assertEqual(api.calls[-2:],[(expected_path,expected_body),('ddl/postgresql-cluster/preview',None)])

    def test_capability_closed_prevents_dispatch(self):
        class Fake:
            def __init__(self):self.calls=[]
            def req(self,path):self.calls.append(path);return 200,{'mode':'postgresql_cluster','canPreview':True,'canApply':False,'actions':list(ACTIONS[1:]),'canExport':False,'canPreviewLogicalKey':True,'logicalKeyAction':'CreateLogicalKey'}
        api=Fake()
        with self.assertRaises(RuntimeError):ClusterReadWeb(api).require_admitted()
        self.assertEqual(api.calls,['ddl/postgresql-cluster/capability'])

if __name__=='__main__':unittest.main()
