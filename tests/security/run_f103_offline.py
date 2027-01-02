"""One fast, explicit offline F1-03 CI step; no live database or Docker."""
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
# Run only named, reviewed offline entry points. Never infer native-lab
# selectors from source or invoke the disposable integration harness here.
SELECTORS = {
    'SqlServer': (
        'append-nullable-offline', 'additional-scalar-offline',
        'additional-nullable-append-offline', 'mixed-additional-suffix-offline', 'closed-widening-offline',
        'integer-default-contract-offline', 'typed-literal-default-offline',
        'typed-default-native-offline', 'additional-default-native-offline',
        'direct-nullability-contract-offline', 'typed-null-fill-offline',
        'additional-existing-fill-offline', 'additional-direct-null-offline',
    ),
    'PostgreSql': (
        'native-scalar-link-offline', 'additional-scalar-offline',
        'nullable-append-offline', 'additional-append-offline', 'empty-required-append-offline', 'empty-required-append-web-offline',
        'additional-append-web-offline', 'broad-append-offline',
        'broad-append-web-offline', 'native-widening-offline',
        'scalar-widen-offline', 'required-default-effect-offline',
        'broad-default-offline', 'broad-default-web-offline', 'additional-default-offline', 'additional-default-web-offline', 'preserve-history-default-web-offline',
        'native-nullability-offline', 'broad-direct-null-offline', 'additional-direct-null-offline',
        'direct-null-product-web-offline', 'additional-null-product-web-offline', 'native-null-fill-effect-offline',
        'broad-null-fill-effect-offline', 'additional-null-fill-effect-offline', 'fill-product-web-offline',
    ),
}
PYTHON = (
    'test_column_append_normal_web', 'test_column_default_native_reference',
    'test_column_direct_null_normal_web', 'test_column_existing_default_fill_normal_web',
    'test_column_family_native_reference', 'test_column_nullability_native_reference',
    'test_column_signed_default_normal_web', 'test_column_widen_native_reference',
    'test_column_widen_normal_web', 'test_pg_scalar_widen_extra_typed_native', 'test_native_snapshot_batch',
    'test_pg_additional_nullable_append_normal_web', 'test_pg_broad_append_normal_web',
    'test_pg_broad_default_normal_web', 'test_pg_broad_default_extension_normal_web', 'test_sql_additional_literal_default_typed_native',
    'test_pg_empty_required_append_typed_native', 'test_pg_fill_native_attribute_revision',
    'test_pg_empty_required_append_normal_web', 'test_sql_required_empty_append_normal_web',
    'test_pg_broad_future_default_normal_web', 'test_pg_additional_default_normal_web', 'test_pg_mixed_additional_default_normal_web',
    'test_sql_additional_literal_default_normal_web',
    'test_sql_additional_existing_default_fill_typed_native', 'test_sql_additional_max_fill_layout_reference', 'test_sql_additional_direct_null_typed_native', 'test_sql_additional_direct_null_normal_web',
    'test_sql_additional_nullable_append_normal_web', 'test_sql_additional_required_empty_native', 'test_sql_additional_required_empty_max_layout_reference', 'test_sql_additional_required_empty_normal_web', 'test_sql_broad_existing_default_fill_native',
    'test_sql_integer_default_typed_native', 'test_sql_multi_default_append_normal_web',
    'test_sql_multi_default_append_typed_native', 'test_sql_mixed_additional_suffix_reference', 'test_sql_mixed_additional_suffix_native', 'test_sql_mixed_additional_suffix_normal_web', 'test_sql_mixed_max_suffix_normal_web',
    'test_sql_typed_default_native', 'test_sql_typed_default_normal_web', 'test_sql_typed_varchar_add_default_reference', 'test_sql_nullable_with_values_native',
    'test_sql_nullable_with_values_normal_web', 'test_pg_preserve_history_default_normal_web', 'test_sql_additional_max_direct_layout_reference',
)


def main():
    for engine, selectors in SELECTORS.items():
        assembly = ROOT / 'tests' / f'DbCompare.{engine}.Tests' / 'bin' / 'Release' / 'net10.0' / f'DbCompare.{engine}.Tests.dll'
        if not assembly.is_file():
            raise SystemExit(f'Build Release solution first: {assembly.name}')
        for selector in selectors:
            print(f'\n{engine}: --{selector}', flush=True)
            subprocess.run(['dotnet', str(assembly), '--' + selector], cwd=ROOT, check=True)
    subprocess.run([sys.executable, '-B', '-m', 'unittest', *PYTHON], cwd=ROOT / 'tests' / 'security', check=True)


if __name__ == '__main__':
    main()
