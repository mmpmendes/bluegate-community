# Additional PostgreSQL nullable append: bounded Web qualification

The independent disposable native qualifier passed both representative cases
(no TOAST, newly created TOAST) at revision 54af4da4ee763c459a3e3b8e88b4b50b47aa73d1:
18 driver assertions and 34 independent fixture assertions; receipt SHA-256
8f81dbb3041d12c9931cd84dab5eaf6dff6c9068116e98378f276b2e111d9448.

The normal Web candidate admits the proved extra scalar declarations:
real, double precision, time with time zone (unbounded typmod), time(3)
with time zone, interval (unbounded typmod), interval day to second(3),
interval year to month. The independent already-qualified common scalar
descriptor may participate in the same ordinary native table.

This is not tied to the examples' table names, type placement or counts:
a retained ordinary prefix of 1–64 columns and complete contiguous nullable
suffix of 2–64 columns containing a qualified extra type is supported by the
existing independently bound native descriptor and complete tuple witness.
Retained metadata/nullability must agree exactly. Other interval/timetz
precision/field masks, required suffix, dependencies or ACL changes remain
closed. The destination must have had no TOAST: no-TOAST or creation of the
exact independently observed source-corresponding TOAST/index is allowed,
not an existing destination TOAST or a different physical transition.

Wider candidate recognition remains to block generic fallback. Native
OID/typmod/send, ownership, raw metadata, physical endpoints, row witnesses,
opaque review, consumption and rollback/commit readback are unchanged. The
explicit closed native lab remains separate. Normal Web end-to-end
qualification is still required against the new candidate.
