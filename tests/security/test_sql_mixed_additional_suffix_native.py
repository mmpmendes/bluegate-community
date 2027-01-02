"""Offline-only checks of closed native mixed fixture selection."""
import unittest
from sql_mixed_additional_suffix_native import CASES,MAX_LARGE,selection
class NativeMixedFixtureTests(unittest.TestCase):
    def test_only_complete_nonmax_groups_positive(self):
        scalar,max_case,plain=CASES
        self.assertEqual(selection(scalar),(scalar.selected,False))
        self.assertEqual(selection(plain),(plain.selected,False))
        self.assertEqual(selection(max_case),(max_case.selected,True))
        self.assertEqual(selection(MAX_LARGE),(MAX_LARGE.selected,False))
        self.assertEqual(MAX_LARGE.required_cells,6)
        with self.assertRaises(AssertionError):selection(MAX_LARGE,True)
        self.assertEqual(selection(scalar,True),(scalar.selected[1:],True))
        with self.assertRaises(AssertionError):selection(max_case,True)
        with self.assertRaises(AssertionError):selection(plain,True)
        self.assertEqual(scalar.required_cells,15)
        self.assertEqual(plain.required_cells,0)
    def test_mixed_reference_covers_all_requested_nonmax_native_types(self):
        scalar=CASES[0]
        self.assertEqual({c.typ for c in scalar.added},{'int','real','money','datetime','varchar(8)','float(53)','smallmoney','smalldatetime'})
        for c in scalar.added:
            if c.required:self.assertIsNotNone(c.literal)
        self.assertTrue(any(c.literal is None and not c.required for c in scalar.added))
        self.assertTrue(any(c.literal is not None and not c.required for c in scalar.added))
if __name__=='__main__':unittest.main()
