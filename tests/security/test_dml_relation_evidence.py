"""Offline checks for the evidence classifier; not database integration tests."""
import unittest
from dml_relation_identity import sql_race_proven


class SqlRaceEvidence(unittest.TestCase):
    def test_same_writer_waits_before_and_after_new_object_commit(self):
        self.assertTrue(sql_race_proven("53|WAIT|X", "WRITER_WAIT_BEFORE_COMMIT=1", "101", "100", 53))

    def test_writer_id_must_match_exactly(self):
        self.assertFalse(sql_race_proven("153|WAIT|X", "WRITER_WAIT_BEFORE_COMMIT=1", "101", "100", 53))

    def test_writer_timeout_is_not_a_wait_after_commit(self):
        for observed in ("", "53|GRANT|X", "53|WAIT|Sch-S"):
            self.assertFalse(sql_race_proven(observed, "WRITER_WAIT_BEFORE_COMMIT=1", "101", "100", 53))

    def test_wait_before_commit_is_required(self):
        for report in ("WRITER_WAIT_BEFORE_COMMIT=0", "WRITER_WAIT_BEFORE_COMMIT=10"):
            self.assertFalse(sql_race_proven("53|WAIT|X", report, "101", "100", 53))

    def test_same_or_missing_object_identity_does_not_prove_replacement(self):
        for new_id in ("100", "", "NULL"):
            self.assertFalse(sql_race_proven("53|WAIT|X", "WRITER_WAIT_BEFORE_COMMIT=1", new_id, "100", 53))


if __name__ == "__main__":
    unittest.main()
