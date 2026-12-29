"""Offline checks for the evidence classifier; not database integration tests."""
import unittest
from contextlib import redirect_stdout
from io import StringIO
from dml_relation_identity import sql_race_proven, visibility_apply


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


class VisibilityEvidence(unittest.TestCase):
    def run_case(self, state, permission="dbcmp_writer|false", target="old"):
        calls = []
        class Api:
            def req(self, path, request):
                calls.append("apply")
                return 202, {}
            def wait(self):
                return {"applyOutcome": {"state": state, "code": "fixture_code"}}
        def sql(side, statement, query=False):
            calls.append("permission" if query else "restore")
            return permission
        def rows(case, side):
            calls.append(side)
            return "source" if side == "src" else target
        def check(value, message):
            if not value:
                raise AssertionError(message)
        output = StringIO()
        with redirect_stdout(output):
            try:
                visibility_apply(Api(), {}, sql, rows, check, "PostgreSql", True,
                                 "src", "dst", "source", "old")
                error = None
            except AssertionError as exc:
                error = str(exc)
        return calls, output.getvalue(), error

    def test_committed_fails_after_both_independent_oracles(self):
        calls, output, error = self.run_case("committed", target="changed")
        self.assertIn("state=committed code=fixture_code", output)
        self.assertIn("target_unchanged=false", output)
        self.assertIsNotNone(error)
        self.assertEqual(calls, ["permission", "apply", "restore", "src", "dst"])

    def test_effective_permission_failure_still_checks_both_sides(self):
        calls, output, error = self.run_case("rejected", permission="dbcmp_writer|true")
        self.assertIn("effectively lacks", error)
        self.assertIn("target_unchanged=true", output)
        self.assertEqual(calls, ["permission", "restore", "src", "dst"])


if __name__ == "__main__":
    unittest.main()
