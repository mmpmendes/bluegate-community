"""Offline fixture controls: no Docker, no connections."""
import unittest
from unittest.mock import Mock
from pg_empty_required_append_typed_native import Lab, CASES, BROAD, INTS, NONEMPTY, LATE, PROOFS, fields, columns, SEND

class EmptyAppendFixtureTests(unittest.TestCase):
    def lab(self):
        lab=Lab(Mock(LAB='unit'), 'PostgreSql')
        lab.tx=Mock()
        return lab
    def test_exact_manifest(self):
        self.assertEqual(fields(BROAD),('id','tail_numeric','tail_char','tail_varchar','tail_bytes','tail_date','tail_time','tail_stamp','tail_tz','tail_uuid','tail_bool'))
        self.assertEqual(columns(BROAD)[7].typ,'timestamp(6) with time zone')
        for name in (INTS,NONEMPTY,LATE):
            self.assertEqual(fields(name),('id','tail_small','tail_big'))
        self.assertTrue(all(set(fields(name))<=set(SEND) for name in CASES))
        self.assertEqual([len(PROOFS[name]) for name in CASES],[10,10,3,4])
    def test_seed_sources_and_exact_empty_target(self):
        for name in CASES:
            lab=self.lab();lab.seed(name)
            src,dst=lab.names
            source=[c.args[1] for c in lab.tx.call_args_list if c.args[0]==src]
            target=[c.args[1] for c in lab.tx.call_args_list if c.args[0]==dst]
            self.assertEqual(source[0].count('NOT NULL'),len(fields(name)))
            self.assertNotIn('DEFAULT',source[0])
            self.assertIn('9191',source[1])
            self.assertEqual(target[0],f'CREATE TABLE bg_id_scope.{name}(id integer NOT NULL);')
            selected_inserts=[s for s in target if f'INSERT INTO bg_id_scope.{name} ' in s]
            self.assertEqual(len(selected_inserts),int(name==NONEMPTY))
            if selected_inserts:self.assertIn('(1),(1),(-5)',selected_inserts[0])
            self.assertIn('CREATE SEQUENCE',target[-1])
    def test_native_binary_projection_order_and_no_name_injection(self):
        lab=self.lab();query=lab.binary_query(BROAD,fields(BROAD))
        self.assertIn('pg_catalog.int4send(id)',query)
        self.assertIn('pg_catalog.numeric_send(tail_numeric)',query)
        self.assertIn('pg_catalog.timestamptz_send(tail_tz)',query)
        self.assertIn('FROM ONLY bg_id_scope.bg_empty_req_broad ORDER BY 1;',query)
        with self.assertRaises(AssertionError):lab.binary_query(BROAD,('arbitrary SQL',))
if __name__=='__main__':unittest.main()
