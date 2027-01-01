"""Finite ordinary positive synthetic int CHECK cases."""
import os
CASES={"add":"n + 3 <= 11","add-signed":"n + (-3) >= -5","subtract":"n - 4 >= -6","multiply":"n * 2 <= 16","multiply-signed":"n * (-2) >= -16","modulo":"n % 2 = 0"}
CASE=os.environ.get("BLUEGATE_ARITHMETIC_CHECK_CASE")
assert CASE in CASES
EXPRESSION=CASES[CASE]
