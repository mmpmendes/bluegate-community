"""Offline checks of fixture wiring only; no Docker, database or actual product Apply."""
import unittest
import os
import sys
from unittest.mock import Mock, call, patch
from sql_variable_table_normal_web import CASES, VariableLab, column_names, index_columns, logical_members, reviewed_sql, review, sha_text, main, SELECTOR, NATIVE_SELECTOR


class FixtureTests(unittest.TestCase):
    def test_exact_fixture_members_and_native_sql(self):
        lab = object.__new__(VariableLab)
        lab.cases, lab.schema = CASES, 'dbo'
        for c in CASES:
            with self.subTest(c=c.name):
                self.assertEqual(len(column_names(c)), c.columns)
                self.assertEqual(len(logical_members(c)), c.columns + 8)
                self.assertTrue(reviewed_sql(lab.create(c), c))
                self.assertIn(' '.join(('OUTPUT', 'inserted.id,inserted.n')), lab.insert(c))
                self.assertIn('code,extra' if c.columns == 5 else '(code)', lab.insert(c))
                # An index in reverse order and incorrectly declared seed are
                # both real semantic changes, unlike harmless whitespace.
                idx = ','.join(x + ' ASC' for x in index_columns(c))
                reversed_idx = ','.join(x + ' ASC' for x in reversed(index_columns(c)))
                self.assertFalse(reviewed_sql(lab.create(c).replace(idx, reversed_idx), c))
                self.assertFalse(reviewed_sql(lab.create(c).replace(f'IDENTITY({c.start},{c.step})', 'IDENTITY(1,1)'), c))

    def test_rollback_never_runs_before_empty_unused_proof(self):
        c = CASES[0]
        lab = object.__new__(VariableLab)
        lab.cases, lab.schema = CASES, 'dbo'
        lab.count, lab.allocator, lab.tx = Mock(return_value=1), Mock(return_value='NULL'), Mock()
        self.assertFalse(lab.first_value_rollback('dst', c))
        lab.tx.assert_not_called()
        lab.count.return_value = 0
        lab.allocator.return_value = str(c.start)
        self.assertFalse(lab.first_value_rollback('dst', c))
        lab.tx.assert_not_called()

    def test_rollback_first_value_and_postcondition(self):
        c = CASES[1]
        lab = object.__new__(VariableLab)
        lab.cases, lab.schema = CASES, 'dbo'
        lab.count, lab.allocator = Mock(side_effect=[0, 0]), Mock(side_effect=['NULL', str(c.start)])
        lab.tx = Mock(return_value=f'{c.start}|{c.default}')
        self.assertTrue(lab.first_value_rollback('dst', c))
        lab.tx.assert_called_once_with('dst', lab.insert(c), 'ROLLBACK')
        self.assertEqual(lab.count.call_args_list, [call('dst', c), call('dst', c)])

    def make_constraint_lab(self, c):
        lab = object.__new__(VariableLab)
        lab.cases, lab.schema, lab.names = CASES, 'dbo', ['src', 'dst']
        lab.h = self.mock_h()
        lab.h.assert_own = Mock()
        lab.count, lab.declaration = Mock(return_value=0), Mock(return_value='declaration')
        lab.allocator = Mock(side_effect=[str(c.start), str(c.start),
                                         str(c.start + 2*c.step), str(c.start + 3*c.step)])
        return lab

    def test_constraint_probes_are_independent_and_always_rollback(self):
        for c in CASES:
            lab = self.make_constraint_lab(c)
            lab.admin = Mock(side_effect=[RuntimeError(f'Msg 547, CHECK constraint "ck_{c.name}"'),
                                         RuntimeError(f'Msg 2627, UNIQUE constraint "uq_{c.name}"'),
                                         RuntimeError(f'Msg 2627, PRIMARY KEY constraint "pk_{c.name}"')])
            with self.subTest(c=c.name), patch('sql_variable_table_normal_web.physical', return_value='physical'):
                result = lab.constraint_rejections('dst', c)
                self.assertEqual(result, c.start + 3*c.step)
                self.assertEqual(lab.admin.call_count, 3)
                sqls = [x.args[1] for x in lab.admin.call_args_list]
                self.assertTrue(all(x.args[0] == 'dst' for x in lab.admin.call_args_list))
                self.assertTrue(all('BEGIN TRANSACTION' in x and x.endswith('ROLLBACK;\nGO\n') and 'COMMIT' not in x for x in sqls))
                self.assertIn(str(c.check - 1), sqls[0])
                self.assertEqual(sqls[1].count('INSERT INTO'), 2)
                self.assertIn('SET IDENTITY_INSERT dbo.' + c.name + ' ON', sqls[2])
                self.assertIn('SCOPE_IDENTITY()', sqls[2])
                self.assertNotIn('DBCC CHECKIDENT', ''.join(sqls))

    def test_constraint_probe_guards_against_non_new_table_or_wrong_error(self):
        c = CASES[0]
        lab = self.make_constraint_lab(c)
        lab.admin = Mock()
        with self.assertRaises(AssertionError):
            lab.constraint_rejections('src', c)
        lab.admin.assert_not_called()
        # Unknown allocator, despite no persisted rows, defeats virgin proof.
        lab.allocator = Mock(return_value='NULL')
        with self.assertRaises(AssertionError):
            lab.constraint_rejections('dst', c)
        lab.admin.assert_not_called()
        lab = self.make_constraint_lab(c)
        lab.admin = Mock(side_effect=RuntimeError(f'Msg 2627, constraint "ck_{c.name}"'))
        with patch('sql_variable_table_normal_web.physical', return_value='physical'), self.assertRaises(AssertionError):
            lab.constraint_rejections('dst', c)
        self.assertEqual(lab.admin.call_count, 1)
        lab = self.make_constraint_lab(c)
        lab.admin = Mock(side_effect=RuntimeError('Msg 547, constraint "ck_wrong"'))
        with patch('sql_variable_table_normal_web.physical', return_value='physical'), self.assertRaises(AssertionError):
            lab.constraint_rejections('dst', c)
        lab = self.make_constraint_lab(c)
        lab.admin = Mock(return_value='')  # Unexpected successful write rolled back by SQL.
        with patch('sql_variable_table_normal_web.physical', return_value='physical'), self.assertRaises(AssertionError):
            lab.constraint_rejections('dst', c)
        self.assertEqual(lab.admin.call_count, 1)
        self.assertIn('ROLLBACK;', lab.admin.call_args.args[1])

    def test_native_and_web_selectors_not_interchangeable(self):
        for mode, select in (('native-driver', SELECTOR), ('admitted', NATIVE_SELECTOR), ('closed', NATIVE_SELECTOR)):
            with self.subTest(mode=mode), patch.dict(os.environ, {select: '1', 'BLUEGATE_LAB_TERMS_ACCEPTED': '1'}, clear=True), patch.object(
                sys, 'argv', ['fixture', '--mode', mode, '--candidate', '/not-a-checkout', '--src', 'unused']
            ), patch('sql_variable_table_normal_web.exact_build') as web_build, patch('sql_variable_table_normal_web.exact_candidate') as native_build:
                with self.assertRaises(SystemExit):
                    main()
                web_build.assert_not_called()
                native_build.assert_not_called()

    @staticmethod
    def mock_h():
        h = Mock()
        def check(ok, msg):
            assert ok, msg
        h.check.side_effect = check
        return h

    def test_gate_false_does_not_prove_admitted_apply(self):
        c = CASES[0]
        api = Mock()
        lab = Mock(h=self.mock_h())
        with patch('sql_variable_table_normal_web.entries', return_value=({'state': 'SourceOnly', 'selectable': False}, [])):
            self.assertEqual(review(api, lab, c, 'closed'), (None, set()))
            api.review.assert_not_called()
            with self.assertRaises(AssertionError):
                review(api, lab, c, 'admitted')
            api.apply.assert_not_called()

    def test_selectable_export_only_never_qualifies(self):
        c = CASES[0]
        api = Mock()
        h = self.mock_h()
        lab = Mock(h=h)
        sql = 'preview only'
        api.review.return_value = {'eligible': False, 'planHash': 'expected'}
        api.req.return_value = (200, {'script': sql, 'scriptSha256': sha_text(sql), 'requested': ['id'],
            'included': ['id'], 'addedDependencies': [], 'changes': ['one'], 'planSha256': 'expected'})
        row = {'state': 'SourceOnly', 'selectable': True, 'differenceId': 'id', 'id': 'id'}
        with patch('sql_variable_table_normal_web.entries', return_value=(row, [row])):
            r, ids = review(api, lab, c, 'closed')
            self.assertIs(r['eligible'], False)
            self.assertEqual(ids, {'id'})
            with self.assertRaises(AssertionError):
                review(api, lab, c, 'admitted')
            api.apply.assert_not_called()


if __name__ == '__main__':
    unittest.main()
