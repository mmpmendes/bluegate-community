using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using DbCompare.PostgreSql;
using Microsoft.Data.SqlClient;
using Npgsql;
using Endpoint=DbCompare.Core.Endpoint;

// A deliberately narrow DDL execution policy. The wider M1 catalogue remains exportable.
sealed record ExpectedDefinition(string Id,string Definition,bool IgnoreOrdinal=false,[property:System.Text.Json.Serialization.JsonIgnore] bool CompareJson=false);
sealed record ExistingRowsDefaultEffect(TableRef Table,string Column,int Literal);
sealed record DdlExecutionSpec(string Sql,ImmutableArray<TableRef> Tables,ImmutableArray<ExpectedDefinition> ExpectedDefinitions,[property:System.Text.Json.Serialization.JsonIgnore] bool RequireUnselectedCatalogUnchanged=false,[property:System.Text.Json.Serialization.JsonIgnore] ImmutableArray<string> ExpectedAddedCoverage=default,string? RequiredDatabasePrincipal=null,[property:System.Text.Json.Serialization.JsonIgnore] ImmutableArray<string> ExpectedRemovedCoverage=default,[property:System.Text.Json.Serialization.JsonIgnore] bool UniqueConstraint=false,[property:System.Text.Json.Serialization.JsonIgnore] bool RequireCoverageUnchanged=false,[property:System.Text.Json.Serialization.JsonIgnore] bool ForeignKeyConstraint=false,[property:System.Text.Json.Serialization.JsonIgnore] bool StandaloneUniqueIndex=false,[property:System.Text.Json.Serialization.JsonIgnore] bool NullabilityChange=false,[property:System.Text.Json.Serialization.JsonIgnore] bool PrimaryKeyConstraint=false,[property:System.Text.Json.Serialization.JsonIgnore] bool SqlServerNullabilityTightening=false,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SqlServerExistingDefaultExecution? ExistingDefault=null,[property:System.Text.Json.Serialization.JsonIgnore] SqlServerFiniteWideningExecution? Widening=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? WideningEvidenceSha256=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SqlServerAddNullableDefaultExecution? AddDefault=null,[property:System.Text.Json.Serialization.JsonIgnore] SqlServerClusteredPrimaryKeyExecution? ClusteredPrimaryKey=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ClusteredEvidenceSha256=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SqlServerRemoveDefaultExecution? RemoveDefault=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] PostgreSqlIdentityCreateExecution? IdentityCreate=null,[property:System.Text.Json.Serialization.JsonIgnore] SqlServerTableCreateExecution? TableCreate=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? TableCreateEvidenceSha256=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SqlServerDateDefaultExecution? DateDefault=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SqlServerAbsDefaultExecution? AbsDefault=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ExistingRowsDefaultEffect? ExistingRowsDefaultEffect=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] PostgreSqlAddDefaultHistoryProof? AddDefaultHistory=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] AddDefaultRelationProof? AddDefaultRelations=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] PostgreSqlExistingDefaultReplacementExecution? PgExistingDefaultReplacement=null,[property:System.Text.Json.Serialization.JsonIgnore] SqlServerNamedCheckTableExecution? NamedCheckTable=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? NamedCheckTableEvidenceSha256=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SqlServerModuloCheckExecution? ModuloCheck=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SqlServerAddRequiredDefaultExecution? RequiredDefault=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? RequiredDefaultEvidenceSha256=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? RequiredDefaultEffectSha256=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] PostgreSqlRemoveDefaultExecution? PgRemoveDefault=null,[property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlSingleTableSchemaExecution? PgSingleTableSchema=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgSingleTableSchemaEvidenceSha256=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] PostgreSqlLiteralTableExecution? PgLiteralTable=null,[property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.DateCreateExecution? PgDateCreate=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.NullFillReview? Fill=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerNullFillExecution? SqlFill=null,[property:System.Text.Json.Serialization.JsonIgnore] SqlServerExplicitAclNullability? ExplicitAcl=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerNativeFillExecution? SqlNativeFill=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlNativeFillEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlNativeFillEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? SqlNativeFillNullCount=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SqlNativeFillPhysicalEffectRequired=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerNativeNullabilityExecution? SqlNativeNullability=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlNativeNullabilityEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SqlNativeNullabilityPhysicalEffectRequired=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerNativeWideningExecution? SqlNativeWidening=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlNativeWideningEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SqlNativeWideningRewriteRequired=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerMixedMaxSuffixExecution? SqlMixedMaxSuffix=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMixedMaxSuffixEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMixedMaxSuffixEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? SqlMixedMaxSuffixHistoricalRows=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? SqlMixedMaxSuffixRequiredCells=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SqlMixedMaxSuffixHistoryRequired=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ImmutableArray<SqlServerMultiDefaultEffectItem>? SqlMixedMaxSuffixEffects=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SqlMixedMaxSuffixPhysicalEffectRequired=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMixedMaxSuffixPhysicalEffect=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMixedMaxSuffixPhysicalEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMixedMaxSuffixPhysicalReferenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMixedMaxSuffixPhysicalWarning=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerMixedAdditionalSuffixExecution? SqlMixedAdditionalSuffix=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMixedAdditionalSuffixEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMixedAdditionalSuffixEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? SqlMixedAdditionalSuffixHistoricalRows=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? SqlMixedAdditionalSuffixRequiredCells=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SqlMixedAdditionalSuffixHistoryRequired=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ImmutableArray<SqlServerMultiDefaultEffectItem>? SqlMixedAdditionalSuffixEffects=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerMultiDefaultAppendExecution? SqlMultiDefaultAppend=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMultiDefaultAppendEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlMultiDefaultAppendEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? SqlMultiDefaultAppendHistoricalRows=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? SqlMultiDefaultAppendRequiredCells=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SqlMultiDefaultAppendHistoryRequired=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ImmutableArray<SqlServerMultiDefaultEffectItem>? SqlMultiDefaultAppendEffects=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerAdditionalDefaultExecution? SqlAdditionalDefault=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlAdditionalDefaultEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlAdditionalDefaultOperation=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlAdditionalDefaultLiteral=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlAdditionalDefaultType=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlAdditionalDefaultEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? SqlAdditionalDefaultHistoricalRows=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerTypedDefaultExecution? SqlTypedDefault=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlTypedDefaultEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlTypedDefaultOperation=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlTypedDefaultLiteral=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlTypedDefaultEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? SqlTypedDefaultHistoricalRows=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerIntegerDefaultExecution? SqlIntegerDefault=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlIntegerDefaultEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlIntegerDefaultOperation=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlIntegerDefaultLiteral=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlIntegerDefaultEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? SqlIntegerDefaultHistoricalRows=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerAdditionalAppendExecution? SqlAdditionalAppend=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlAdditionalAppendEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerAppendNullableExecution? SqlAppendNullable=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlAppendNullableEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerVariableTableExecution? SqlVariableTable=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlVariableTableEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerCompoundTableExecution? CompoundTable=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? CompoundTableEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgDateProtectionSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.DefaultWriterProtection? PgDefaultWriterProtection=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgDefaultWriterProtectionSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.AddDefaultWriterProtection? PgAddDefaultJournalWriter=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgAddDefaultJournalWriterSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.CompoundWriterExecution? PgCompoundCreate=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgCompoundEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerSchemaCompositionClosedReview.Execution? SchemaComposition=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SchemaCompositionEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.NullableAppendWebExecution? PgNullableAppend=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgNullableAppendEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.ScalarWidenWebExecution? PgScalarWiden=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgScalarWidenEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? PgScalarWidenRewrite=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.RequiredDefaultProductWebExecution? PgRequiredDefaultProduct=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgRequiredDefaultProductEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.DirectNullProductWebExecution? PgDirectNullProduct=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgDirectNullProductEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? PgDirectNullProductTightens=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.AdditionalAppendWebExecution? PgAdditionalAppend=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgAdditionalAppendEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? PgAdditionalAppendOwnerRowsPending=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.EmptyRequiredAppendWebExecution? PgEmptyRequiredAppend=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgEmptyRequiredAppendEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? PgEmptyRequiredAppendOwnerRowsPending=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.BroadAppendWebExecution? PgBroadAppend=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgBroadAppendEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.FillProductWebExecution? PgFillProduct=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgFillProductEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? PgFillProductAffected=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.PgAdditionalDefaultWebExecution? PgAdditionalDefault=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgAdditionalDefaultEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgAdditionalDefaultOperation=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? PgMixedDefaultRequiresEmpty=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? PgMixedDefaultOwnerRowsPending=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgPreserveHistoryDefaultIntent=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? PgPreserveHistoryDefaultRows=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgPreserveHistoryDefaultEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore] PostgreSqlAdapter.BroadDefaultWebExecution? PgBroadDefault=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgBroadDefaultEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PgBroadDefaultOperation=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerRequiredEmptyAppendExecution? SqlRequiredEmptyAppend=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlRequiredEmptyAppendEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? SqlRequiredEmptyAppendHistoricalRows=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerAdditionalRequiredEmptyAppendExecution? SqlAdditionalRequiredEmptyAppend=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlAdditionalRequiredEmptyAppendEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? SqlAdditionalRequiredEmptyAppendHistoricalRows=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlAdditionalRequiredEmptyAppendPhysicalEffect=null,
    [property:System.Text.Json.Serialization.JsonIgnore] SqlServerNullableWithValuesExecution? SqlNullableWithValues=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlNullableWithValuesIntent=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlNullableWithValuesEvidenceSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SqlNullableWithValuesEffectSha256=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? SqlNullableWithValuesHistoricalRows=null);
static class DdlApply
{
    static DdlExecutionSpec AddDefaultJournalSpec(PostgreSqlAdapter.AddDefaultWriterProtection protection)
    {
        var a=protection.Execution;
        return new(a.Sql,[new TableRef(a.Table.Schema,a.Table.Name)],[new ExpectedDefinition(a.Expected.Id,a.Expected.Definition)],
            RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:a.ExpectedCoverage,RequiredDatabasePrincipal:a.RequiredOwner,
            ExistingRowsDefaultEffect:new(new TableRef(a.Table.Schema,a.Table.Name),a.Expected.Key.Name,a.Literal),
            PgAddDefaultJournalWriter:protection,PgAddDefaultJournalWriterSha256:protection.Digest);
    }

    internal static DdlExecutionSpec AdditionalAppendSpec(PostgreSqlAdapter.AdditionalAppendWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:value.AddedCoverage,RequiredDatabasePrincipal:value.Owner,ExpectedRemovedCoverage:value.RemovedCoverage,
            PgAdditionalAppend:value,PgAdditionalAppendEvidenceSha256:value.EvidenceSha256,PgAdditionalAppendOwnerRowsPending:value.EmptyRequired?true:null);

    internal static DdlExecutionSpec EmptyRequiredAppendSpec(PostgreSqlAdapter.EmptyRequiredAppendWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:value.AddedCoverage,RequiredDatabasePrincipal:value.Owner,ExpectedRemovedCoverage:value.RemovedCoverage,
            PgEmptyRequiredAppend:value,PgEmptyRequiredAppendEvidenceSha256:value.EvidenceSha256,PgEmptyRequiredAppendOwnerRowsPending:value.OwnerRowsPending);

    internal static DdlExecutionSpec BroadAppendSpec(PostgreSqlAdapter.BroadAppendWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:value.AddedCoverage,RequiredDatabasePrincipal:value.Owner,ExpectedRemovedCoverage:value.RemovedCoverage,
            PgBroadAppend:value,PgBroadAppendEvidenceSha256:value.EvidenceSha256);

    internal static DdlExecutionSpec NullableAppendSpec(PostgreSqlAdapter.NullableAppendWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:value.AddedCoverage,RequiredDatabasePrincipal:value.Owner,ExpectedRemovedCoverage:value.RemovedCoverage,
            PgNullableAppend:value,PgNullableAppendEvidenceSha256:value.EvidenceSha256);

    internal static DdlExecutionSpec FillProductSpec(PostgreSqlAdapter.FillProductWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],[new ExpectedDefinition(value.Expected.Id,value.Expected.Definition)],
            RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,RequiredDatabasePrincipal:value.Owner,NullabilityChange:true,
            PgFillProduct:value,PgFillProductEvidenceSha256:value.EvidenceSha256,PgFillProductAffected:value.Affected);

    internal static DdlExecutionSpec DirectNullProductSpec(PostgreSqlAdapter.DirectNullProductWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],[new ExpectedDefinition(value.Expected.Id,value.Expected.Definition)],
            RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,RequiredDatabasePrincipal:value.Owner,NullabilityChange:true,
            PgDirectNullProduct:value,PgDirectNullProductEvidenceSha256:value.EvidenceSha256,PgDirectNullProductTightens:value.Tightens);

    internal static DdlExecutionSpec PgAdditionalDefaultSpec(PostgreSqlAdapter.PgAdditionalDefaultWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:value.AddedCoverage,RequiredDatabasePrincipal:value.Owner,ExpectedRemovedCoverage:value.RemovedCoverage,
            PgAdditionalDefault:value,PgAdditionalDefaultEvidenceSha256:value.EvidenceSha256,PgAdditionalDefaultOperation:value.Operation,PgMixedDefaultRequiresEmpty:value.RequiresEmpty,PgMixedDefaultOwnerRowsPending:value.OwnerRowsPending,PgPreserveHistoryDefaultIntent:value.HistoricalIntent,PgPreserveHistoryDefaultRows:value.HistoricalRows,PgPreserveHistoryDefaultEffectSha256:value.HistoricalEffectSha256);

    internal static DdlExecutionSpec BroadDefaultSpec(PostgreSqlAdapter.BroadDefaultWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:value.AddedCoverage,RequiredDatabasePrincipal:value.Owner,ExpectedRemovedCoverage:value.RemovedCoverage,
            PgBroadDefault:value,PgBroadDefaultEvidenceSha256:value.EvidenceSha256,PgBroadDefaultOperation:value.Operation);

    internal static DdlExecutionSpec RequiredDefaultProductSpec(PostgreSqlAdapter.RequiredDefaultProductWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:value.AddedCoverage,RequiredDatabasePrincipal:value.Owner,ExpectedRemovedCoverage:value.RemovedCoverage,
            PgRequiredDefaultProduct:value,PgRequiredDefaultProductEvidenceSha256:value.EvidenceSha256);

    internal static DdlExecutionSpec ScalarWidenSpec(PostgreSqlAdapter.ScalarWidenWebExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],[new ExpectedDefinition(value.Expected.Id,value.Expected.Definition)],
            RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,RequiredDatabasePrincipal:value.Owner,
            PgScalarWiden:value,PgScalarWidenEvidenceSha256:value.EvidenceSha256,PgScalarWidenRewrite:value.ExpectedRewrite);

    static DdlExecutionSpec VarcharSpec(PostgreSqlAdapter.VarcharExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],
            [new ExpectedDefinition(value.Expected.Id,value.Expected.Definition)],
            RequireUnselectedCatalogUnchanged:true,RequiredDatabasePrincipal:value.Owner,RequireCoverageUnchanged:true);

    static DdlExecutionSpec DateCreateSpec(PostgreSqlAdapter.DateCreateExecution value)=>
        new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],
            [new ExpectedDefinition(value.Expected.Id,value.Expected.Definition)],RequireUnselectedCatalogUnchanged:true,
            ExpectedAddedCoverage:value.ExpectedCoverage,RequiredDatabasePrincipal:value.Owner,PgDateCreate:value,PgDateProtectionSha256:value.ProtectionSha256);

    static DdlExecutionSpec CompoundCreateSpec(PostgreSqlAdapter.CompoundWriterExecution value)=>
        new(value.Sql,[],value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:value.ExpectedAddedCoverage,
            RequiredDatabasePrincipal:value.RequiredOwner,ExpectedRemovedCoverage:value.ExpectedRemovedCoverage,
            PgCompoundCreate:value,PgCompoundEvidenceSha256:value.EvidenceSha256);

    internal static PostgreSqlAdapter.DateProtectionIdentity DatePhysical(PhysicalDatabase id)
    {
        if(id.Engine!=Engine.PostgreSql||id.Server!=id.Database)
            throw new PlanBlockedException("pg_date_create_catalog_journal","PostgreSQL physical identity unavailable for the date DEFAULT review.");
        return new(id.Database,id.DatabaseId,id.ClusterId,id.Address,id.Port);
    }

    private static DdlExecutionSpec CompositionSpec(SqlServerSchemaCompositionClosedReview.Execution value)=>
        new(value.Sql,[],value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,RequiredDatabasePrincipal:"dbo",RequireCoverageUnchanged:true,
            SchemaComposition:value,SchemaCompositionEvidenceSha256:value.EvidenceSha256);

    private static ObservedSqlDatabase CompositionPhysical(PhysicalDatabase value)
    {
        if(value.Engine!=Engine.SqlServer||!int.TryParse(value.DatabaseId,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var databaseId)||
            !int.TryParse(value.Port,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var port)||databaseId<=0||port<=0)
            throw new PlanBlockedException("composition_physical","Observed SQL Server database identity unavailable.");
        return new(value.Server,value.Database,databaseId,value.Address,port);
    }
    internal static bool MatchesCompositionPhysical(ExportPlan plan,SqlServerSchemaCompositionClosedReview.Execution value,PhysicalDatabase source,PhysicalDatabase target,string? digest)=>
        value.MatchesOriginalPlan(plan)&&digest==value.EvidenceSha256&&value.MatchesPhysical(CompositionPhysical(source),CompositionPhysical(target));

    internal static DdlExecutionSpec RequiredEmptyAppendSpec(SqlServerRequiredEmptyAppendExecution append)=>
        new(append.Sql,[new TableRef(append.Table.Schema,append.Table.Name)],
            append.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlRequiredEmptyAppend:append,
            SqlRequiredEmptyAppendEvidenceSha256:append.EvidenceSha256,SqlRequiredEmptyAppendHistoricalRows:append.HistoricalRows);
    internal static bool MatchesRequiredEmptyAppendSpec(DdlExecutionSpec spec,SqlServerRequiredEmptyAppendExecution append)
    {
        var expected=RequiredEmptyAppendSpec(append);
        return spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions}==expected&&
            spec.Tables.SequenceEqual(expected.Tables)&&spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions);
    }
    internal static bool MatchesRequiredEmptyAppendPhysical(ExportPlan plan,SqlServerRequiredEmptyAppendExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence,long? rows)=>
        execution.Admitted&&execution.MatchesFreshPlan(plan)&&evidence==execution.EvidenceSha256&&rows==0&&rows==execution.HistoricalRows&&
        execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static DdlExecutionSpec AdditionalRequiredEmptyAppendSpec(SqlServerAdditionalRequiredEmptyAppendExecution append)=>
        new(append.Sql,[new TableRef(append.Table.Schema,append.Table.Name)],
            append.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlAdditionalRequiredEmptyAppend:append,
            SqlAdditionalRequiredEmptyAppendEvidenceSha256:append.EvidenceSha256,SqlAdditionalRequiredEmptyAppendHistoricalRows:append.HistoricalRows,SqlAdditionalRequiredEmptyAppendPhysicalEffect:append.PhysicalEffect);
    internal static bool MatchesAdditionalRequiredEmptyAppendSpec(DdlExecutionSpec spec,SqlServerAdditionalRequiredEmptyAppendExecution append)
    {
        var expected=AdditionalRequiredEmptyAppendSpec(append);
        return spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions}==expected&&
            spec.Tables.SequenceEqual(expected.Tables)&&spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions);
    }
    internal static bool MatchesAdditionalRequiredEmptyAppendPhysical(ExportPlan plan,SqlServerAdditionalRequiredEmptyAppendExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence,long? rows,string? physicalEffect)=>
        execution.Admitted&&execution.MatchesFreshPlan(plan)&&evidence==execution.EvidenceSha256&&rows==0&&rows==execution.HistoricalRows&&physicalEffect==execution.PhysicalEffect&&
        execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static DdlExecutionSpec NullableWithValuesSpec(SqlServerNullableWithValuesExecution e)=>
        new(e.Sql,[new TableRef(e.Table.Schema,e.Table.Name)],e.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlNullableWithValues:e,
            SqlNullableWithValuesIntent:SqlServerNullableWithValuesReview.Intent,SqlNullableWithValuesEvidenceSha256:e.EvidenceSha256,
            SqlNullableWithValuesEffectSha256:e.EffectSha256,SqlNullableWithValuesHistoricalRows:e.HistoricalRows);
    internal static bool MatchesNullableWithValuesSpec(DdlExecutionSpec spec,SqlServerNullableWithValuesExecution e)
    {
        var expected=NullableWithValuesSpec(e);
        return spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions}==expected&&
            spec.Tables.SequenceEqual(expected.Tables)&&spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions);
    }
    internal static bool MatchesNullableWithValuesPhysical(ExportPlan plan,SqlServerNullableWithValuesExecution e,PhysicalDatabase a,PhysicalDatabase b,DdlExecutionSpec spec)=>
        e.Admitted&&e.MatchesFreshPlan(plan)&&plan.HistoricalDefaultIntent==SqlServerNullableWithValuesReview.Intent&&
        spec.SqlNullableWithValuesIntent==plan.HistoricalDefaultIntent&&spec.SqlNullableWithValuesEvidenceSha256==e.EvidenceSha256&&
        plan.HistoricalDefaultEffectSha256==e.EffectSha256&&spec.SqlNullableWithValuesEffectSha256==e.EffectSha256&&
        plan.HistoricalDefaultRows==e.HistoricalRows&&spec.SqlNullableWithValuesHistoricalRows==e.HistoricalRows&&e.HistoricalRows>0&&
        e.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));
    internal static bool PreserveHistoryDefaultConsentAccepted(DdlExecutionSpec? spec,string? intent,string? effectSha256,int? rows,bool confirmed)
    {
        if(spec?.PgPreserveHistoryDefaultIntent is null)return intent is null&&effectSha256 is null&&rows is null&&spec?.PgPreserveHistoryDefaultRows is null&&spec?.PgPreserveHistoryDefaultEffectSha256 is null;
        return confirmed&&spec.PgAdditionalDefault is {Qualified:true,Operation:"preserveHistoricalNull"} actual&&spec.PgPreserveHistoryDefaultIntent==HistoricalDefaultIntents.PreserveNewNullableRowsAsNull&&
            intent==spec.PgPreserveHistoryDefaultIntent&&actual.HistoricalIntent==intent&&spec.PgPreserveHistoryDefaultRows is >=0&&rows==spec.PgPreserveHistoryDefaultRows&&actual.HistoricalRows==rows&&
            spec.PgPreserveHistoryDefaultEffectSha256 is {Length:64} hash&&effectSha256==hash&&actual.HistoricalEffectSha256==hash;
    }

    internal static bool NullableWithValuesConsentAccepted(DdlExecutionSpec? spec,string? intent,string? effectSha256,int? rows,bool confirmed)
    {
        if(spec?.SqlNullableWithValuesIntent is null)return intent is null&&effectSha256 is null&&rows is null;
        return confirmed&&spec.SqlNullableWithValuesIntent==SqlServerNullableWithValuesReview.Intent&&intent==spec.SqlNullableWithValuesIntent&&
            spec.SqlNullableWithValuesHistoricalRows is >0&&rows==spec.SqlNullableWithValuesHistoricalRows&&
            spec.SqlNullableWithValuesEffectSha256 is {Length:64} hash&&effectSha256==hash;
    }

    internal static bool MatchesAdditionalAppendPhysical(ExportPlan plan,SqlServerAdditionalAppendExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence)=>
        execution.MatchesFreshPlan(plan)&&evidence==execution.EvidenceSha256&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static bool MatchesNativeFillPhysical(ExportPlan plan,SqlServerNativeFillExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence)=>
        execution.MatchesPlan(plan)&&evidence==execution.EvidenceSha256&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));
    internal static bool NativeFillConsentAccepted(DdlExecutionSpec? spec,string? effectSha256,int? nullCount,bool confirmed)
    {
        if(spec?.SqlNativeFill is not {} fill)return effectSha256 is null&&nullCount is null&&spec?.SqlNativeFillEffectSha256 is null&&spec?.SqlNativeFillNullCount is null;
        return confirmed&&spec.SqlNativeFillEffectSha256==fill.EffectSha256&&spec.SqlNativeFillNullCount==fill.NullCount&&
            effectSha256==fill.EffectSha256&&nullCount==fill.NullCount&&fill.NullCount>0;
    }

    internal static bool MatchesNativeNullabilityPhysical(ExportPlan plan,SqlServerNativeNullabilityExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence)=>
        execution.MatchesPlan(plan)&&evidence==execution.EvidenceSha256&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static bool MatchesNativeWideningPhysical(ExportPlan plan,SqlServerNativeWideningExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence)=>
        execution.MatchesPlan(plan)&&evidence==execution.EvidenceSha256&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static bool RewriteConsentAccepted(DdlExecutionSpec? spec,bool confirmed)=>confirmed==(spec?.SqlNativeWideningRewriteRequired==true||spec?.SqlNativeFillPhysicalEffectRequired==true||spec?.SqlNativeNullabilityPhysicalEffectRequired==true||spec?.SqlMixedMaxSuffixPhysicalEffectRequired==true);
    internal static bool MatchesMixedMaxPhysical(ExportPlan plan,SqlServerMixedMaxSuffixExecution execution,PhysicalDatabase a,PhysicalDatabase b,DdlExecutionSpec spec)=>
        execution.MatchesPlan(plan)&&spec.SqlMixedMaxSuffixEvidenceSha256==execution.EvidenceSha256&&
        spec.SqlMixedMaxSuffixPhysicalEffectRequired==true&&spec.SqlMixedMaxSuffixPhysicalEffect==execution.PhysicalEffect&&
        spec.SqlMixedMaxSuffixPhysicalEffectSha256==execution.PhysicalEffectSha256&&spec.SqlMixedMaxSuffixPhysicalReferenceSha256==execution.PhysicalReferenceSha256&&
        spec.SqlMixedMaxSuffixPhysicalWarning==execution.PhysicalWarning&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static bool MixedMaxConsentAccepted(DdlExecutionSpec? spec,string? historicalHash,int? rows,long? cells,string? physicalHash,bool historicalConfirmed,bool physicalConfirmed)
    {
        if(spec?.SqlMixedMaxSuffixHistoryRequired is null)return historicalHash is null&&rows is null&&cells is null&&physicalHash is null;
        return spec.SqlMixedMaxSuffixHistoryRequired==true&&spec.SqlMixedMaxSuffixEffectSha256 is {Length:64} effect&&
            spec.SqlMixedMaxSuffixHistoricalRows is int count&&count>=0&&spec.SqlMixedMaxSuffixRequiredCells is long affected&&affected>=0&&
            spec.SqlMixedMaxSuffixEffects is {} items&&!items.IsDefaultOrEmpty&&items.Length==5&&items.Count(x=>!x.HistoricalNull)==2&&affected==(long)count*2&&
            spec.SqlMixedMaxSuffixPhysicalEffectRequired==true&&spec.SqlMixedMaxSuffixPhysicalEffect==SqlServerMixedMaxSuffixReview.PhysicalEffectId&&
            spec.SqlMixedMaxSuffixPhysicalEffectSha256 is {Length:64} physical&&spec.SqlMixedMaxSuffixPhysicalReferenceSha256 is {Length:64}&&
            historicalHash==effect&&rows==count&&cells==affected&&physicalHash==physical&&historicalConfirmed&&physicalConfirmed;
    }
    internal static DdlExecutionSpec MixedMaxSpec(SqlServerMixedMaxSuffixExecution mixed)=>
        new(mixed.Sql,[new TableRef(mixed.Table.Schema,mixed.Table.Name)],
            mixed.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlMixedMaxSuffix:mixed,
            SqlMixedMaxSuffixEvidenceSha256:mixed.EvidenceSha256,SqlMixedMaxSuffixEffectSha256:mixed.EffectSha256,
            SqlMixedMaxSuffixHistoricalRows:mixed.HistoricalRows,SqlMixedMaxSuffixRequiredCells:mixed.RequiredHistoricalCells,
            SqlMixedMaxSuffixHistoryRequired:mixed.RequiresHistoricalConfirmation,SqlMixedMaxSuffixEffects:mixed.Effects,
            SqlMixedMaxSuffixPhysicalEffectRequired:true,SqlMixedMaxSuffixPhysicalEffect:mixed.PhysicalEffect,
            SqlMixedMaxSuffixPhysicalEffectSha256:mixed.PhysicalEffectSha256,SqlMixedMaxSuffixPhysicalReferenceSha256:mixed.PhysicalReferenceSha256,
            SqlMixedMaxSuffixPhysicalWarning:mixed.PhysicalWarning);
    internal static bool MatchesMixedMaxSpec(DdlExecutionSpec spec,SqlServerMixedMaxSuffixExecution mixed)
    {
        var expected=MixedMaxSpec(mixed);
        return spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,SqlMixedMaxSuffixEffects=expected.SqlMixedMaxSuffixEffects}==expected&&
            spec.Tables.SequenceEqual(expected.Tables)&&spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)&&
            spec.SqlMixedMaxSuffixEffects is {} items&&items.SequenceEqual(mixed.Effects);
    }

    internal static bool MatchesMixedExtraPhysical(ExportPlan plan,SqlServerMixedAdditionalSuffixExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence)=>
        execution.MatchesPlan(plan)&&evidence==execution.EvidenceSha256&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static bool MixedExtraConsentAccepted(DdlExecutionSpec? spec,string? hash,int? rows,long? cells,bool confirmed)
    {
        if(spec?.SqlMixedAdditionalSuffixHistoryRequired is null)return hash is null&&rows is null&&cells is null;
        return spec.SqlMixedAdditionalSuffixEffectSha256 is {Length:64} effect&&spec.SqlMixedAdditionalSuffixHistoricalRows is int count&&count>=0&&
            spec.SqlMixedAdditionalSuffixRequiredCells is long affected&&affected>=0&&spec.SqlMixedAdditionalSuffixEffects is { } effects&&!effects.IsDefaultOrEmpty&&
            affected==(long)count*effects.Count(x=>!x.HistoricalNull)&&spec.SqlMixedAdditionalSuffixHistoryRequired==effects.Any(x=>!x.HistoricalNull)&&
            hash==effect&&rows==count&&cells==affected&&confirmed==spec.SqlMixedAdditionalSuffixHistoryRequired.Value;
    }

    internal static DdlExecutionSpec MixedExtraSpec(SqlServerMixedAdditionalSuffixExecution mixed)=>
        new(mixed.Sql,[new TableRef(mixed.Table.Schema,mixed.Table.Name)],
            mixed.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlMixedAdditionalSuffix:mixed,
            SqlMixedAdditionalSuffixEvidenceSha256:mixed.EvidenceSha256,SqlMixedAdditionalSuffixEffectSha256:mixed.EffectSha256,
            SqlMixedAdditionalSuffixHistoricalRows:mixed.HistoricalRows,SqlMixedAdditionalSuffixRequiredCells:mixed.RequiredHistoricalCells,
            SqlMixedAdditionalSuffixHistoryRequired:mixed.RequiresHistoricalConfirmation,SqlMixedAdditionalSuffixEffects:mixed.Effects);
    internal static bool MatchesMixedExtraSpec(DdlExecutionSpec spec,SqlServerMixedAdditionalSuffixExecution mixed)
    {
        var expected=MixedExtraSpec(mixed);
        return spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,SqlMixedAdditionalSuffixEffects=expected.SqlMixedAdditionalSuffixEffects}==expected&&
            spec.Tables.SequenceEqual(expected.Tables)&&spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)&&
            spec.SqlMixedAdditionalSuffixEffects is {} items&&items.SequenceEqual(mixed.Effects);
    }

    internal static bool MatchesMultiDefaultPhysical(ExportPlan plan,SqlServerMultiDefaultAppendExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence)=>
        execution.MatchesPlan(plan)&&evidence==execution.EvidenceSha256&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static bool MultiDefaultConsentAccepted(DdlExecutionSpec? spec,string? hash,int? rows,long? cells,bool confirmed)
    {
        if(spec?.SqlMultiDefaultAppendHistoryRequired is null)return hash is null&&rows is null&&cells is null;
        return spec.SqlMultiDefaultAppendEffectSha256 is {Length:64} effect&&spec.SqlMultiDefaultAppendHistoricalRows is int count&&count>=0&&
            spec.SqlMultiDefaultAppendRequiredCells is long affected&&affected>=0&&spec.SqlMultiDefaultAppendEffects is { } effects&&!effects.IsDefaultOrEmpty&&
            affected==(long)count*effects.Count(x=>!x.HistoricalNull)&&spec.SqlMultiDefaultAppendHistoryRequired==effects.Any(x=>!x.HistoricalNull)&&
            hash==effect&&rows==count&&cells==affected&&confirmed==spec.SqlMultiDefaultAppendHistoryRequired.Value;
    }

    internal static bool MatchesAdditionalDefaultPhysical(ExportPlan plan,SqlServerAdditionalDefaultExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence)=>
        execution.MatchesPlan(plan)&&evidence==execution.EvidenceSha256&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static bool AdditionalDefaultConsentAccepted(DdlExecutionSpec? spec,string? effectSha256,int? historicalRows,bool confirmed)
    {
        if(spec?.SqlAdditionalDefaultOperation is null)return effectSha256 is null&&historicalRows is null;
        if(spec.SqlAdditionalDefaultOperation=="AppendRequired")
            return confirmed&&spec.SqlAdditionalDefaultHistoricalRows is int rows&&rows>=0&&spec.SqlAdditionalDefaultEffectSha256 is {Length:64} hash&&
                historicalRows==rows&&effectSha256==hash;
        return spec.SqlAdditionalDefaultOperation is "AppendNullable"&&
            spec.SqlAdditionalDefaultHistoricalRows is null&&spec.SqlAdditionalDefaultEffectSha256 is null&&effectSha256 is null&&historicalRows is null&&!confirmed;
    }

    internal static bool MatchesTypedDefaultPhysical(ExportPlan plan,SqlServerTypedDefaultExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence)=>
        execution.MatchesPlan(plan)&&evidence==execution.EvidenceSha256&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static bool TypedDefaultConsentAccepted(DdlExecutionSpec? spec,string? effectSha256,int? historicalRows,bool confirmed)
    {
        if(spec?.SqlTypedDefaultOperation is null)return effectSha256 is null&&historicalRows is null;
        if(spec.SqlTypedDefaultOperation=="AppendRequired")
            return confirmed&&spec.SqlTypedDefaultHistoricalRows is int rows&&rows>=0&&spec.SqlTypedDefaultEffectSha256 is {Length:64} hash&&
                historicalRows==rows&&effectSha256==hash;
        return spec.SqlTypedDefaultOperation is "AppendNullable"&&
            spec.SqlTypedDefaultHistoricalRows is null&&spec.SqlTypedDefaultEffectSha256 is null&&effectSha256 is null&&historicalRows is null&&!confirmed;
    }

    internal static bool MatchesIntegerDefaultPhysical(ExportPlan plan,SqlServerIntegerDefaultExecution execution,PhysicalDatabase a,PhysicalDatabase b,string? evidence)=>
        execution.MatchesPlan(plan)&&evidence==execution.EvidenceSha256&&execution.MatchesPhysical(CompositionPhysical(a),CompositionPhysical(b));

    internal static bool IntegerDefaultConsentAccepted(DdlExecutionSpec? spec,string? effectSha256,int? historicalRows,bool confirmed)
    {
        if(spec?.SqlIntegerDefaultOperation is null)return effectSha256 is null&&historicalRows is null;
        if(spec.SqlIntegerDefaultOperation=="AppendRequired")
            return confirmed&&spec.SqlIntegerDefaultHistoricalRows is int rows&&rows>=0&&spec.SqlIntegerDefaultEffectSha256 is {Length:64} hash&&
                historicalRows==rows&&effectSha256==hash;
        return spec.SqlIntegerDefaultOperation is "AppendNullable" or "ExistingAdd" or "ExistingReplace"&&
            spec.SqlIntegerDefaultHistoricalRows is null&&spec.SqlIntegerDefaultEffectSha256 is null&&effectSha256 is null&&historicalRows is null&&!confirmed;
    }

    public static DdlExecutionSpec? Prepare(ExportPlan plan,ComparisonReport report,bool allowNullableGuidApply=true,
        PostgreSqlAdapter.NullFillReview? fill=null,SqlServerNullFillExecution? sqlFill=null,SqlServerExplicitAclNullability? explicitAcl=null)
    {
        if(plan.Engine==Engine.SqlServer&&SqlServerMixedMaxSuffixReview.OwnsSelection(plan,report))
            return fill is null&&sqlFill is null&&explicitAcl is null&&SqlServerMixedMaxSuffixReview.Prepare(plan,report) is {} mixedMax?MixedMaxSpec(mixedMax):null;
        if(plan.Engine==Engine.SqlServer&&SqlServerMixedAdditionalSuffixReview.OwnsSelection(plan,report))
            return fill is null&&sqlFill is null&&explicitAcl is null&&SqlServerMixedAdditionalSuffixReview.Prepare(plan,report) is {} mixedExtra?MixedExtraSpec(mixedExtra):null;
        if(PostgreSqlAdapter.IsPreserveHistoryDefaultWebScope(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PreparePgAdditionalDefaultWebExecution(plan,report) is {} preserve?PgAdditionalDefaultSpec(preserve):null;
        if(SqlServerNullableWithValuesReview.IsScope(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&SqlServerNullableWithValuesReview.Prepare(plan,report) is {} values?NullableWithValuesSpec(values):null;
        if(PostgreSqlAdapter.IsFillProductReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PrepareFillProductWebExecution(plan,report) is {} pgFill?FillProductSpec(pgFill):null;
        if(PostgreSqlAdapter.RecognizedFillProductSelection(plan,report))return null;
        if(PostgreSqlAdapter.IsDirectNullProductReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PrepareDirectNullProductWebExecution(plan,report) is {} pgDirectNull?DirectNullProductSpec(pgDirectNull):null;
        if(PostgreSqlAdapter.RecognizedDirectNullProductSelection(plan,report))return null;
        if(PostgreSqlAdapter.IsPgAdditionalDefaultWebReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PreparePgAdditionalDefaultWebExecution(plan,report) is {} pgAdditionalDefault?PgAdditionalDefaultSpec(pgAdditionalDefault):null;
        if(PostgreSqlAdapter.RecognizedPgAdditionalDefaultWebSelection(plan,report))return null;
        if(PostgreSqlAdapter.IsBroadDefaultWebReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PrepareBroadDefaultWebExecution(plan,report) is {} pgBroadDefault?BroadDefaultSpec(pgBroadDefault):null;
        if(PostgreSqlAdapter.RecognizedBroadDefaultWebSelection(plan,report))return null;
        if(PostgreSqlAdapter.IsRequiredDefaultProductReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PrepareRequiredDefaultProductWebExecution(plan,report) is {} pgRequired?RequiredDefaultProductSpec(pgRequired):null;
        if(PostgreSqlAdapter.RecognizedRequiredDefaultProductSelection(plan,report))return null;
        if(PostgreSqlAdapter.IsScalarWidenWebReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PrepareScalarWidenWebExecution(plan,report) is {} pgWiden?ScalarWidenSpec(pgWiden):null;
        if(PostgreSqlAdapter.RecognizedScalarWidenSelection(plan,report))return null;
        if(PostgreSqlAdapter.IsAdditionalAppendWebReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PrepareAdditionalAppendWebExecution(plan,report) is {} pgAdditionalAppend?AdditionalAppendSpec(pgAdditionalAppend):null;
        if(PostgreSqlAdapter.RecognizedAdditionalAppendSelection(plan,report))return null;
        if(PostgreSqlAdapter.IsEmptyRequiredAppendWebReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PrepareEmptyRequiredAppendWebExecution(plan,report) is {} pgEmptyRequiredAppend?EmptyRequiredAppendSpec(pgEmptyRequiredAppend):null;
        if(PostgreSqlAdapter.RecognizedEmptyRequiredAppendSelection(plan,report))return null;
        if(PostgreSqlAdapter.IsBroadAppendWebReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PrepareBroadAppendWebExecution(plan,report) is {} pgBroadAppend?BroadAppendSpec(pgBroadAppend):null;
        if(PostgreSqlAdapter.RecognizedBroadAppendSelection(plan,report))return null;
        if(PostgreSqlAdapter.IsNullableAppendWebReview(plan))
            return fill is null&&sqlFill is null&&explicitAcl is null&&PostgreSqlAdapter.PrepareNullableAppendWebExecution(plan,report) is {} pgAppend?NullableAppendSpec(pgAppend):null;
        if(!PostgreSqlAdapter.LegacyNullableAppendOrderAllowed(plan,report))return null;
        // Dedicated typed path only. Historical gate stays closed; no generic fallback.
        if(PostgreSqlAdapter.IsCompoundManualReview(plan))
            return PostgreSqlAdapter.PrepareCompoundWriterApply(plan,report) is { } compoundPg?CompoundCreateSpec(compoundPg):null;
        if(SqlServerAdapter.IsSchemaCompositionManualReview(plan))
            // Dedicated independently qualified branch; never fall through to generic schema creation.
            return SqlServerSchemaCompositionClosedReview.NativeGatePassed&&fill is null&&sqlFill is null&&explicitAcl is null&&
                SqlServerSchemaCompositionClosedReview.PrepareClosedExecution(plan,report) is { } composition?CompositionSpec(composition):null;
        if(SqlServerAdapter.IsReorderPreview(plan)||PostgreSqlAdapter.IsOrdinalReorderPreview(plan))return null; // Non-executable review, never generic DDL.
        if(plan.Engine==Engine.SqlServer&&SqlServerNativeFillReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var native=SqlServerNativeFillReview.Prepare(plan,report);
            return native is null?null:new(native.Sql,[new TableRef(native.Table.Schema,native.Table.Name)],
                native.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,NullabilityChange:true,SqlServerNullabilityTightening:true,
                SqlNativeFill:native,SqlNativeFillEvidenceSha256:native.EvidenceSha256,SqlNativeFillEffectSha256:native.EffectSha256,SqlNativeFillNullCount:native.NullCount,SqlNativeFillPhysicalEffectRequired:native.PhysicalEffectRequired?true:null);
        }
        if(plan.Engine==Engine.SqlServer&&SqlServerNativeNullabilityReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var native=SqlServerNativeNullabilityReview.Prepare(plan,report);
            return native is null?null:new(native.Sql,[new TableRef(native.Table.Schema,native.Table.Name)],
                native.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,NullabilityChange:true,SqlServerNullabilityTightening:native.Tightening,
                SqlNativeNullability:native,SqlNativeNullabilityEvidenceSha256:native.EvidenceSha256,SqlNativeNullabilityPhysicalEffectRequired:native.PhysicalEffectRequired?true:null);
        }
        if(plan.Engine==Engine.SqlServer&&SqlServerNativeWideningReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var native=SqlServerNativeWideningReview.Prepare(plan,report);
            return native is null?null:new(native.Sql,[new TableRef(native.Table.Schema,native.Table.Name)],
                native.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlNativeWidening:native,
                SqlNativeWideningEvidenceSha256:native.EvidenceSha256,SqlNativeWideningRewriteRequired:native.RewriteRequired?true:null);
        }
        if(plan.Engine==Engine.SqlServer&&SqlServerMultiDefaultAppendReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var mixed=SqlServerMultiDefaultAppendReview.Prepare(plan,report);
            return mixed is null?null:new(mixed.Sql,[new TableRef(mixed.Table.Schema,mixed.Table.Name)],
                mixed.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlMultiDefaultAppend:mixed,
                SqlMultiDefaultAppendEvidenceSha256:mixed.EvidenceSha256,SqlMultiDefaultAppendEffectSha256:mixed.EffectSha256,
                SqlMultiDefaultAppendHistoricalRows:mixed.HistoricalRows,SqlMultiDefaultAppendRequiredCells:mixed.RequiredHistoricalCells,
                SqlMultiDefaultAppendHistoryRequired:mixed.RequiresHistoricalConfirmation,SqlMultiDefaultAppendEffects:mixed.Effects);
        }
        if(plan.Engine==Engine.SqlServer&&SqlServerAdditionalDefaultReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var value=SqlServerAdditionalDefaultReview.Prepare(plan,report);
            return value is null?null:new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],
                value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlAdditionalDefault:value,
                SqlAdditionalDefaultEvidenceSha256:value.EvidenceSha256,SqlAdditionalDefaultOperation:value.Operation,SqlAdditionalDefaultLiteral:value.Literal,SqlAdditionalDefaultType:value.Type,
                SqlAdditionalDefaultEffectSha256:value.EffectSha256,SqlAdditionalDefaultHistoricalRows:value.HistoricalRows);
        }


        if(plan.Engine==Engine.SqlServer&&SqlServerTypedDefaultReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var value=SqlServerTypedDefaultReview.Prepare(plan,report);
            return value is null?null:new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],
                value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlTypedDefault:value,
                SqlTypedDefaultEvidenceSha256:value.EvidenceSha256,SqlTypedDefaultOperation:value.Operation,SqlTypedDefaultLiteral:value.Literal,
                SqlTypedDefaultEffectSha256:value.EffectSha256,SqlTypedDefaultHistoricalRows:value.HistoricalRows);
        }

        if(plan.Engine==Engine.SqlServer&&SqlServerIntegerDefaultReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var value=SqlServerIntegerDefaultReview.Prepare(plan,report);
            return value is null?null:new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],
                value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlIntegerDefault:value,
                SqlIntegerDefaultEvidenceSha256:value.EvidenceSha256,SqlIntegerDefaultOperation:value.Operation,SqlIntegerDefaultLiteral:value.Literal,
                SqlIntegerDefaultEffectSha256:value.EffectSha256,SqlIntegerDefaultHistoricalRows:value.HistoricalRows);
        }
        if(plan.Engine==Engine.SqlServer&&SqlServerRequiredEmptyAppendReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var append=SqlServerRequiredEmptyAppendReview.Prepare(plan,report);
            return append is null?null:RequiredEmptyAppendSpec(append);
        }
        if(plan.Engine==Engine.SqlServer&&SqlServerAdditionalRequiredEmptyAppendReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var append=SqlServerAdditionalRequiredEmptyAppendReview.Prepare(plan,report);
            return append is null?null:AdditionalRequiredEmptyAppendSpec(append);
        }
        if(plan.Engine==Engine.SqlServer&&SqlServerAdditionalAppendReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var append=SqlServerAdditionalAppendReview.Prepare(plan,report);
            return append is null?null:new(append.Sql,[new TableRef(append.Table.Schema,append.Table.Name)],
                append.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlAdditionalAppend:append,SqlAdditionalAppendEvidenceSha256:append.EvidenceSha256);
        }
        if(plan.Engine==Engine.SqlServer&&SqlServerAppendNullableReview.OwnsSelection(plan,report))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is not null)return null;
            var append=SqlServerAppendNullableReview.Prepare(plan,report);
            if(append is null)return null;
            return new(append.Sql,[new TableRef(append.Table.Schema,append.Table.Name)],
                append.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,SqlAppendNullable:append,SqlAppendNullableEvidenceSha256:append.EvidenceSha256);
        }
        if(explicitAcl is not null||plan.Changes.Any(c=>SqlServerExplicitAclNullability.Marked(c.SelectionGranularity)))
            return fill is null&&sqlFill is null&&explicitAcl is not null&&explicitAcl.Plan().PlanSha256==plan.PlanSha256&&report.SourceFingerprint==plan.SourceFingerprint&&report.TargetFingerprint==plan.TargetFingerprint&&report.SourceEndpoint==plan.SourceEndpoint&&report.TargetEndpoint==plan.TargetEndpoint?DdlExplicitAcl.Spec(explicitAcl):null;
        if(sqlFill is not null||plan.Changes.Any(c=>SqlServerNullFillExecution.Marked(c.SelectionGranularity)))
            return fill is null&&sqlFill is not null&&sqlFill.Plan().PlanSha256==plan.PlanSha256&&report.SourceFingerprint==plan.SourceFingerprint&&report.TargetFingerprint==plan.TargetFingerprint&&report.SourceEndpoint==plan.SourceEndpoint&&report.TargetEndpoint==plan.TargetEndpoint?DdlSqlFill.Spec(sqlFill):null;
        if(fill is not null || plan.Changes.Any(c=>PostgreSqlAdapter.NullFillReview.Marked(c.SelectionGranularity)))
            return fill is not null && fill.Plan().PlanSha256 == plan.PlanSha256 &&
                report.SourceFingerprint == plan.SourceFingerprint && report.TargetFingerprint == plan.TargetFingerprint &&
                report.SourceEndpoint == plan.SourceEndpoint && report.TargetEndpoint == plan.TargetEndpoint
                ? DdlFill.Spec(fill) : null;
        if(PostgreSqlAdapter.IsVarcharReview(plan))return VarcharSpec(PostgreSqlAdapter.VarcharExecution.Bind(plan,report));
        if(PostgreSqlAdapter.IsDateCreateScope(plan))return PostgreSqlAdapter.PrepareDateCreateExecution(plan,report) is { } dateCreate?DateCreateSpec(dateCreate):null;
        // Required ADD DEFAULT only enters its own exact typed path, never generic execution.
        if(plan.Changes.Any(c=>SqlServerAddRequiredDefaultApply.IsGranularity(c.SelectionGranularity)))
            return plan.Engine==Engine.SqlServer&&SqlServerAddRequiredDefaultApply.ExecutionQualifiedForPlan(plan)?PrepareRequiredDefaultExecution(plan,report):null;
        if(plan.Engine==Engine.SqlServer&&plan.Changes.Any(c=>c.SelectionGranularity==SqlServerAddNullableDefaultApply.Granularity))
        {
            var spec=SqlServerAddNullableDefaultApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,AddDefault:spec);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Constraint&&plan.Changes[0].Action==ChangeAction.Remove)
        {
            var removal=SqlServerRemoveDefaultApply.Prepare(plan,report);
            if(removal is null)return null;
            return new(removal.Sql,[new TableRef(removal.Table.Schema,removal.Table.Name)],removal.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,RemoveDefault:removal);
        }
        if(SqlServerDateDefaultApply.IsScope(plan))
        {
            var dateDefault=SqlServerDateDefaultApply.Prepare(plan,report);
            if(dateDefault is null)return null;
            return new(dateDefault.Sql,[new TableRef(dateDefault.Table.Schema,dateDefault.Table.Name)],dateDefault.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,DateDefault:dateDefault);
        }
        if(SqlServerAbsDefaultApply.IsScope(plan))
        {
            var absDefault=SqlServerAbsDefaultApply.Prepare(plan,report);
            if(absDefault is null)return null;
            return new(absDefault.Sql,[new TableRef(absDefault.Table.Schema,absDefault.Table.Name)],absDefault.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,AbsDefault:absDefault);
        }
        if(SqlServerModuloCheckApply.IsScope(plan))
        {
            var moduloCheck=SqlServerModuloCheckApply.Prepare(plan,report);
            if(moduloCheck is null)return null;
            return new(moduloCheck.Sql,[new TableRef(moduloCheck.Table.Schema,moduloCheck.Table.Name)],moduloCheck.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,ModuloCheck:moduloCheck);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Constraint&&plan.Changes[0].Action==ChangeAction.Change)
        {
            var spec=SqlServerExistingDefaultApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,ExistingDefault:spec);
        }
        // A schema-plus-table group cannot fall through to a generic writer.
        // Its native metadata and concurrency gate are not yet established.
        if(SqlServerSchemaTableApply.IsGroupScope(plan))return null;
        if(SqlServerVariableTableCreate.IsScope(plan))
        {
            var variable=SqlServerVariableTableCreate.Prepare(plan,report);
            if(variable is null)return null;
            return new(variable.Sql,[],variable.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:variable.ExpectedCoverage,SqlVariableTable:variable,SqlVariableTableEvidenceSha256:variable.EvidenceSha256);
        }
        if(SqlServerCompoundTableCreate.IsScope(plan))
        {
            var compound=SqlServerCompoundTableCreate.Prepare(plan,report);
            if(compound is null)return null;
            return new(compound.Sql,[],compound.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:compound.ExpectedCoverage,CompoundTable:compound,CompoundTableEvidenceSha256:compound.EvidenceSha256);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Table&&plan.Changes[0].Action==ChangeAction.Add)
        {
            var create=SqlServerTableCreateApply.Prepare(plan,report);
            if(create is not null)
            {
                if(!SqlServerTableCreateApply.ExecutionQualified)return null;
                return new(create.Sql,[],create.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                    RequireUnselectedCatalogUnchanged:true,TableCreate:create,TableCreateEvidenceSha256:create.EvidenceSha256);
            }
        }
        // A column change is eligible only through its independently verified policy.
        if(plan.Engine==Engine.SqlServer&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Column&&plan.Changes[0].Action==ChangeAction.Change)
        {
            var spec=SqlServerNullabilityApply.Prepare(plan,report);
            if(spec is not null)
                return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                    RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,NullabilityChange:true,SqlServerNullabilityTightening:spec.Tightening);
            var widening=SqlServerFiniteWideningApply.Prepare(plan,report);
            if(widening is null||!SqlServerFiniteWideningApply.NativeGatePassed)return null;
            return new(widening.Sql,[new TableRef(widening.Table.Schema,widening.Table.Name)],widening.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,Widening:widening,WideningEvidenceSha256:widening.EvidenceSha256);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Column&&plan.Changes[0].Action==ChangeAction.Change)
        {
            var spec=PostgreSqlAdapter.PrepareDefaultApply(plan,report);
            if(spec is not null)
                return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner);
            if(PostgreSqlAdapter.IsBoundRemoveDefaultPlan(plan))
            {
                var removal=PostgreSqlAdapter.PrepareRemoveDefaultApply(plan,report);
                var protection=PostgreSqlAdapter.PrepareDefaultWriterProtectionApply(plan,report);
                return removal is null||protection is null?null:new(removal.Sql,[new TableRef(removal.Table.Schema,removal.Table.Name)],
                    removal.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
                    RequireUnselectedCatalogUnchanged:true,RequiredDatabasePrincipal:removal.RequiredOwner,
                    ExpectedRemovedCoverage:removal.ExpectedRemovedCoverage,PgRemoveDefault:removal,PgDefaultWriterProtection:protection,PgDefaultWriterProtectionSha256:protection.Digest);
            }
            var replacement=PostgreSqlAdapter.PrepareExistingDefaultReplacementApply(plan,report);
            if(replacement is not null)
            {
                var protection=PostgreSqlAdapter.PrepareDefaultWriterProtectionApply(plan,report);
                if(protection is null)return null;
                return new(replacement.Sql,[new TableRef(replacement.Table.Schema,replacement.Table.Name)],replacement.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
                    RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:replacement.ExpectedAddedCoverage,RequiredDatabasePrincipal:replacement.RequiredOwner,
                    ExpectedRemovedCoverage:replacement.ExpectedRemovedCoverage,PgExistingDefaultReplacement:replacement,PgDefaultWriterProtection:protection,PgDefaultWriterProtectionSha256:protection.Digest);
            }
            var change=PostgreSqlAdapter.PrepareNullabilityApply(plan,report);
            return change is null?null:new(change.Sql,[new TableRef(change.Table.Schema,change.Table.Name)],
                [new ExpectedDefinition(change.Expected.Id,change.Expected.Definition)],RequireUnselectedCatalogUnchanged:true,
                RequiredDatabasePrincipal:change.RequiredOwner,RequireCoverageUnchanged:true,NullabilityChange:true);
        }
        if(PostgreSqlAdapter.IsIdentityCreateScope(plan,report))
        {
            var identity=PostgreSqlAdapter.PrepareIdentityCreateApply(plan,report);
            return identity is null?null:new(identity.Sql,[],[],RequiredDatabasePrincipal:identity.RequiredOwner,IdentityCreate:identity);
        }
        if(PostgreSqlAdapter.IsLiteralTableScope(plan,report))
        {
            var literal=PostgreSqlAdapter.PrepareLiteralTableApply(plan,report);
            return literal is null?null:new(literal.Sql,[],literal.ExpectedChanges.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequiredDatabasePrincipal:literal.RequiredOwner,PgLiteralTable:literal);
        }
        if(plan.Changes.Any(c=>PostgreSqlAdapter.IsNewIntegerDefaultPreviewMarker(c.SelectionGranularity)))
        {
            if(PostgreSqlAdapter.PrepareAddDefaultJournalWriterApply(plan,report) is { } journal)return AddDefaultJournalSpec(journal);
            // Legacy admission is independent, unchanged, and currently closed.
            var added=PostgreSqlAdapter.PrepareNewIntegerDefaultApply(plan,report);
            if(added is not null)return new(added.Sql,[new TableRef(added.Table.Schema,added.Table.Name)],[new ExpectedDefinition(added.Expected.Id,added.Expected.Definition)],
                RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:added.ExpectedCoverage,RequiredDatabasePrincipal:added.RequiredOwner,
                ExistingRowsDefaultEffect:new(new TableRef(added.Table.Schema,added.Table.Name),added.Expected.Key.Name,added.Literal));
            return null;
        }
        if(plan.Changes.Length==0||plan.Changes.Any(c=>c.Action!=ChangeAction.Add||c.Risks.Contains(Risk.PossibleDataLoss)))return null;
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.Key.Kind==ObjectKind.View))
        {
            var spec=PostgreSqlAdapter.PrepareViewApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,ExpectedRemovedCoverage:spec.RemovedCoverage);
        }
        if(PostgreSqlAdapter.IsSingleTableSchemaScope(plan))
        {
            var spec=PostgreSqlAdapter.PrepareSingleTableSchemaApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,
                ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,PgSingleTableSchema:spec,PgSingleTableSchemaEvidenceSha256:spec.EvidenceSha256);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Schema))
        {
            var spec=PostgreSqlAdapter.PrepareSchemaApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner);
        }
        if(PostgreSqlAdapter.IsUniqueScope(plan,report))
        {
            var spec=PostgreSqlAdapter.PrepareUniqueApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,ExpectedRemovedCoverage:spec.RemovedCoverage,UniqueConstraint:true);
        }
        if(PostgreSqlAdapter.IsPrimaryKeyScope(plan,report))
        {
            var spec=PostgreSqlAdapter.PreparePrimaryKeyApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,ExpectedRemovedCoverage:spec.RemovedCoverage,PrimaryKeyConstraint:true);
        }
        if(PostgreSqlAdapter.IsForeignKeyScope(plan,report))
        {
            var spec=PostgreSqlAdapter.PrepareForeignKeyApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,ExpectedRemovedCoverage:spec.RemovedCoverage,ForeignKeyConstraint:true);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint))
        {
            var spec=PostgreSqlAdapter.PrepareCheckApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner);
        }
        if(PostgreSqlAdapter.IsStandaloneUniqueIndexScope(plan,report))
        {
            var spec=PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,ExpectedRemovedCoverage:spec.RemovedCoverage,StandaloneUniqueIndex:true);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Index))
        {
            var spec=PostgreSqlAdapter.PrepareIndexApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,RequiredDatabasePrincipal:spec.RequiredOwner);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Type))
        {
            var spec=PostgreSqlAdapter.PrepareEnumApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,RequiredDatabasePrincipal:spec.RequiredOwner);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Schema))
        {
            var spec=SqlServerEmptySchemaApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.Owner);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Index))
        {
            var spec=SqlServerSimpleIndexApply.Prepare(plan,report,allowNullableGuidApply);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),
                spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:spec.RequireCoverageUnchanged);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.View))
        {
            var spec=SqlServerSimpleViewApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),
                spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray());
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint))
        {
            var clustered=SqlServerClusteredPrimaryKeyApply.Prepare(plan,report);
            if(clustered is not null)return new(clustered.Sql,[new TableRef(clustered.Table.Schema,clustered.Table.Name)],clustered.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,ClusteredPrimaryKey:clustered,ClusteredEvidenceSha256:clustered.EvidenceSha256);
            var spec=SqlServerSimpleConstraintApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),
                spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Table)
        {
            var checkTable=SqlServerNamedCheckTableApply.Prepare(plan,report);
            if(checkTable is not null)return new(checkTable.Sql,[],checkTable.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:checkTable.ExpectedCoverage,NamedCheckTable:checkTable,NamedCheckTableEvidenceSha256:checkTable.EvidenceSha256);
        }
        var newTables=plan.Changes.Where(c=>c.Key.Kind==ObjectKind.Table).Select(c=>new TableRef(c.Key.Schema,c.Key.Name)).ToHashSet();
        var tables=plan.Changes.Where(c=>c.Key.Kind is ObjectKind.Column or ObjectKind.Constraint).Select(c=>new TableRef(c.Key.Schema,c.Key.Parent!)).Where(t=>!newTables.Contains(t)).Distinct().OrderBy(t=>t.Schema,StringComparer.Ordinal).ThenBy(t=>t.Table,StringComparer.Ordinal).ToImmutableArray();
        if(tables.Any(t=>!report.Target.Objects.Any(o=>o.Key.Kind==ObjectKind.Table&&o.Key.Schema==t.Schema&&o.Key.Name==t.Table&&o.Supported)))return null;
        var expected=ImmutableArray.CreateBuilder<ExpectedDefinition>();
        foreach(var c in plan.Changes.Where(c=>c.Key.Kind is ObjectKind.Table or ObjectKind.Schema or ObjectKind.Constraint or ObjectKind.Column))
        {var o=report.Source.Objects.SingleOrDefault(x=>x.Id==c.Id);if(o is null||!o.Supported)return null;expected.Add(new(o.Id,o.Definition));}
        string prefix;
        if(plan.Engine==Engine.SqlServer)
        {
            if(!SqlServerAppendNullableReview.LegacyOrdinalProjection(report,plan))return null;
            if(plan.Changes.Any(c=>c.Key.Kind==ObjectKind.Column?c.SelectionGranularity?.StartsWith("Independent typed nullable-column addition",StringComparison.Ordinal)!=true:c.Key.Kind==ObjectKind.Table?c.SelectionGranularity?.StartsWith("Independent typed simple table creation",StringComparison.Ordinal)!=true:true))return null;
            var db="N'"+plan.TargetEndpoint!.Database.Replace("'","''")+"'";
            prefix=(newTables.Count!=0?"-- SQL Server reviewed typed table/column export\n":"-- SQL Server reviewed independent nullable-column export\n")+"SET XACT_ABORT ON;\nIF DB_NAME() <> "+db+" THROW 50000, 'Review target database', 1;\nBEGIN TRANSACTION;\n";
        }
        else
        {
            foreach(var c in plan.Changes)
            {
                var item=report.Source.Objects.SingleOrDefault(o=>o.Id==c.Id);if(item is null||!item.Supported)return null;
                using var j=JsonDocument.Parse(item.Definition);var d=j.RootElement;
                switch(c.Key.Kind)
                {
                    case ObjectKind.Schema: return null;
                    case ObjectKind.Table:
                        if(d.GetProperty("kind").GetString()!="r"||d.GetProperty("persistence").GetString()!="p"||d.GetProperty("partition").GetBoolean()||d.GetProperty("inheritance").GetBoolean()||d.GetProperty("rls").GetBoolean()||d.GetProperty("forceRls").GetBoolean()||d.GetProperty("options").ValueKind!=JsonValueKind.Null||d.GetProperty("tablespace").ValueKind!=JsonValueKind.Null||d.GetProperty("accessMethod").GetString()!="heap")return null;break;
                    case ObjectKind.Column:
                        if(c.Key.Parent is null||d.GetProperty("typeSchema").GetString()!="pg_catalog"||d.GetProperty("notNull").GetBoolean()&&!newTables.Contains(new(c.Key.Schema,c.Key.Parent))||d.GetProperty("default").ValueKind!=JsonValueKind.Null||!string.IsNullOrEmpty(d.GetProperty("identity").GetString())||!string.IsNullOrEmpty(d.GetProperty("generated").GetString())||d.GetProperty("ownedSequence").GetBoolean())return null;break;
                    case ObjectKind.Constraint:
                        if(c.Key.Parent is null||!newTables.Contains(new(c.Key.Schema,c.Key.Parent))||d.GetProperty("type").GetString() is not ("p" or "u")||!d.GetProperty("valid").GetBoolean())return null;break;
                    default:return null;
                }
            }
            prefix=PostgreSqlAdapter.DdlExportHeader;
        }
        const string suffix="COMMIT;\n";
        if(!plan.Script.StartsWith(prefix,StringComparison.Ordinal)||!plan.Script.EndsWith(suffix,StringComparison.Ordinal))return null;
        var sql=plan.Script[prefix.Length..^suffix.Length];if(string.IsNullOrWhiteSpace(sql))return null;
        return new(sql,tables,expected.ToImmutable());
    }
    // Dedicated builder: both fixed native prerequisites and exact reviewed typed evidence are mandatory.
    internal static DdlExecutionSpec? PrepareRequiredDefaultExecution(ExportPlan plan,ComparisonReport report)
    {
        var typed=SqlServerAddRequiredDefaultApply.Prepare(plan,report);
        if(typed is null)return null;
        var spec=RequiredDefaultSpec(typed);
        return MatchesRequiredDefaultExecution(plan,spec,typed.ExistingRowsEffect)?spec:null;
    }
    static DdlExecutionSpec RequiredDefaultSpec(SqlServerAddRequiredDefaultExecution typed)=>
        new(typed.Sql,[new TableRef(typed.Table.Schema,typed.Table.Name)],typed.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
            RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,RequiredDefault:typed,
            RequiredDefaultEvidenceSha256:typed.EvidenceSha256,RequiredDefaultEffectSha256:typed.EffectSha256);
    // All stages use the same deliberately narrow execution shape. Comparing
    // the complete record to the typed constructor's shape also keeps newly
    // introduced mutually exclusive execution families out of this operation.
    internal static bool MatchesRequiredDefaultExecution(ExportPlan plan,DdlExecutionSpec? spec,string? effect)
    {
        if(spec?.RequiredDefault is not { } typed||
            !typed.MatchesReviewedExecution(plan,spec.Sql,spec.RequiredDefaultEvidenceSha256,spec.RequiredDefaultEffectSha256,effect))
            return false;
        var expected=RequiredDefaultSpec(typed);
        if(spec.Tables.IsDefault||spec.ExpectedDefinitions.IsDefault||
            !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
            !spec.ExpectedAddedCoverage.IsDefaultOrEmpty||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty)return false;
        // ImmutableArray record equality is reference-based; normalize only
        // arrays whose contents have already been compared above.
        return (spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,
            ExpectedAddedCoverage=expected.ExpectedAddedCoverage,ExpectedRemovedCoverage=expected.ExpectedRemovedCoverage})==expected;
    }
    static bool DefinitionMatches(ExpectedDefinition expected,CatalogObject actual)
    {
        if(expected.Id!=actual.Id)return false;
        if(!expected.IgnoreOrdinal&&!expected.CompareJson)return expected.Definition==actual.Definition;
        var a=JsonNode.Parse(expected.Definition)?.AsObject();var b=JsonNode.Parse(actual.Definition)?.AsObject();if(a is null||b is null)return false;
        if(expected.IgnoreOrdinal){a.Remove("ordinal");a.Remove("position");b.Remove("ordinal");b.Remove("position");}return JsonNode.DeepEquals(a,b);
    }
    static async Task<CatalogSnapshot> Catalog(DataSession s,CancellationToken token)=>s.Engine==Engine.SqlServer?await SqlServerAdapter.CatalogInTransaction((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,token):await PostgreSqlAdapter.CatalogInTransaction((NpgsqlConnection)s.Connection,(NpgsqlTransaction)s.Transaction,token);
    private static Task<PostgreSqlAddDefaultHistory?> AddHistory(DataSession session,ExistingRowsDefaultEffect effect,CancellationToken token,bool freshRaw=false)
    {
        if(session.Engine!=Engine.PostgreSql)throw new PlanBlockedException("default_history_unavailable","ADD DEFAULT history requires PostgreSQL");
        var table=new ObjectKey(ObjectKind.Table,effect.Table.Schema,effect.Table.Table);
        var db=(NpgsqlConnection)session.Connection;var tx=(NpgsqlTransaction)session.Transaction;
        return freshRaw?PostgreSqlAdapter.ObserveAddDefaultHistoryWithoutDefaults(db,tx,table,token):PostgreSqlAdapter.ObserveAddDefaultHistory(db,tx,table,token);
    }
    public static async Task<DdlExecutionSpec> BindAddDefaultHistory(DdlExecutionSpec spec,ExportPlan plan,Endpoint source,DataSession target,PhysicalDatabase reviewedSource,PhysicalDatabase reviewedTarget,CancellationToken token)
    {
        var journal=spec.PgAddDefaultJournalWriter;
        if(!(journal is null?PostgreSqlAdapter.NewIntegerDefaultApplyValidated&&PostgreSqlAdapter.AddDefaultCatalogWitnessNativeGatePassed:
                journal.MatchesAdmittedPlan(plan)&&journal.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgAddDefaultJournalWriterSha256!))||spec.ExistingRowsDefaultEffect is not { } effect||spec.RequiredDatabasePrincipal is not { } owner||await target.ActualIdentity(token)!=reviewedTarget)
            throw new PlanBlockedException("default_history_unavailable","Cannot establish the reviewed ADD DEFAULT history");
        await using var read=await DataSession.Open(source,true,token);
        if(await read.ActualIdentity(token)!=reviewedSource||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint||(await Catalog(target,token)).Fingerprint!=plan.TargetFingerprint)
            throw new PlanBlockedException("stale_catalog","Source or target changed during ADD DEFAULT review");
        var proof=PostgreSqlAdapter.PrepareAddDefaultHistoryProof(await AddHistory(read,effect,token),await AddHistory(target,effect,token),effect.Column,effect.Literal,owner);
        var ar=await DdlAddDefaultPreview.ObserveRelation(read,effect.Table,token);var br=await DdlAddDefaultPreview.ObserveRelation(target,effect.Table,token);
        if(proof is null||ar is null||br is null||ar.Relation.ObjectId!=proof.Source.TableOid.ToString(System.Globalization.CultureInfo.InvariantCulture)||br.Relation.ObjectId!=proof.Target.TableOid.ToString(System.Globalization.CultureInfo.InvariantCulture))
            throw new PlanBlockedException("default_history_unavailable","Cannot establish complete selected table history and relation identity");
        var relations=new AddDefaultRelationProof(ar,br);
        var marker=PostgreSqlAdapter.NewIntegerDefaultPreviewMarker(plan.SourceFingerprint,plan.TargetFingerprint,new(ObjectKind.Column,effect.Table.Schema,effect.Column,effect.Table.Table),proof,DdlAddDefaultPreview.PhysicalIdentityHash(reviewedSource,reviewedTarget,relations));
        if(marker is null||plan.Changes.Length!=1||plan.Changes[0].SelectionGranularity!=marker)
            throw new PlanBlockedException("stale_default_history","Reviewed scoped history or physical identity changed before ADD DEFAULT approval");
        // Establish the narrow no-current-default global admissibility before
        // presenting an eligible review. The distinct writer independently
        // captures its own complete baseline at dispatch; reader hashes are
        // not reused across different authenticated principals.
        if(journal is null)
        {
            var admissible=await PostgreSqlAdapter.CaptureAddDefaultCatalogWitness((NpgsqlConnection)target.Connection,(NpgsqlTransaction)target.Transaction,token);
            if(admissible.Catalog.Fingerprint!=plan.TargetFingerprint)throw new PlanBlockedException("stale_catalog","ADD DEFAULT catalog admissibility changed during review");
        }
        else if(!await PostgreSqlAdapter.MatchesCommittedAddDefaultReview(plan,journal.Digest,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),
            (NpgsqlConnection)read.Connection,(NpgsqlTransaction)read.Transaction,(NpgsqlConnection)target.Connection,(NpgsqlTransaction)target.Transaction,token))
            throw new PlanBlockedException("stale_catalog","ADD DEFAULT independent committed review differs.");
        return spec with{AddDefaultHistory=proof,AddDefaultRelations=relations};
    }
    private sealed record AddDefaultRows(long Count,string Digest);
    // The writer owns the exclusive lock. A streaming, typed multiset digest
    // checks old destination values without putting any row values in a review,
    // file or log. The review deliberately assumes no pre-lock row count.
    private static async Task<AddDefaultRows> ReadAddDefaultRows(DataSession session,ExistingRowsDefaultEffect effect,PostgreSqlAddDefaultHistoryProof proof,bool after,CancellationToken token)
    {
        if(session.Engine!=Engine.PostgreSql||proof.Target.Columns.IsDefaultOrEmpty||proof.Target.Columns.Length>64||
            proof.Target.Columns.Select(c=>c.Name).Distinct(StringComparer.Ordinal).Count()!=proof.Target.Columns.Length||proof.Target.Columns.Any(c=>c.Name==effect.Column))
            throw new PlanBlockedException("pg_add_default_rows_scope","Exact bounded int4 destination row scope required");
        var old=proof.Target.Columns.Select(c=>session.Q(c.Name)).ToArray();var select=string.Join(",",old)+(after?","+session.Q(effect.Column):"");
        var qualified=session.Q(effect.Table.Schema)+"."+session.Q(effect.Table.Table);
        var sql="SELECT "+select+" FROM "+qualified+" ORDER BY "+string.Join(",",old.Select(x=>x+" NULLS FIRST"));
        await using var q=new NpgsqlCommand(sql,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction){CommandTimeout=30};
        await using var reader=await q.ExecuteReaderAsync(token);using var digest=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var buffer=new byte[5];long count=0;
        if(reader.FieldCount!=old.Length+(after?1:0)||Enumerable.Range(0,reader.FieldCount).Any(i=>reader.GetFieldType(i)!=typeof(int)||reader.GetDataTypeName(i) is not("integer" or "int4")))
            throw new PlanBlockedException("pg_add_default_rows_scope","Native int4 row shape differs from reviewed table");
        while(await reader.ReadAsync(token))
        {
            if(++count>2000000)throw new PlanBlockedException("pg_add_default_rows_bound","Bounded destination row preservation proof exceeded");
            for(int i=0;i<old.Length;i++)
            {
                var absent=reader.IsDBNull(i);buffer[0]=(byte)(absent?0:1);System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1),absent?0:reader.GetInt32(i));digest.AppendData(buffer);
            }
            if(after&&(reader.IsDBNull(old.Length)||reader.GetInt32(old.Length)!=effect.Literal))throw new PlanBlockedException("pg_add_default_rows_effect","An existing destination row lacks the reviewed literal");
        }
        return new(count,Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant());
    }
    private static async Task RequireFreshAddDefaultWitness(Endpoint writer,PhysicalDatabase reviewedSource,PhysicalDatabase reviewedTarget,string principal,string owner,PostgreSqlAddDefaultCatalogWitness witness,ExistingRowsDefaultEffect effect,PostgreSqlAddDefaultHistoryProof proof,AddDefaultRelationProof relations,CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            await using var observation=await DataSession.Open(writer,true,deadline.Token);
            DatabaseGuard.Check(reviewedSource,reviewedTarget,await observation.ActualIdentity(deadline.Token));
            if(await observation.ActualPrincipal(deadline.Token)!=principal||await observation.ActualDatabasePrincipal(deadline.Token)!=owner||
                await DdlAddDefaultPreview.ObserveRelation(observation,effect.Table,deadline.Token)!=relations.Target||
                !PostgreSqlAdapter.SameAddDefaultHistory(await AddHistory(observation,effect,deadline.Token,true),proof.Target)||
                !await witness.MatchesFresh((NpgsqlConnection)observation.Connection,(NpgsqlTransaction)observation.Transaction,deadline.Token))
                throw new PlanBlockedException("stale_default_history","Current global catalog or scoped ADD DEFAULT history changed behind writer lock");
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){throw new PlanBlockedException("default_history_timeout","Current global ADD DEFAULT catalog witness timed out");}
    }
    private static async Task RequireFreshAddDefaultJournalOwner(Endpoint writer,PhysicalDatabase reviewedSource,PhysicalDatabase reviewedTarget,string principal,string owner,PostgreSqlAdapter.AddDefaultWriterProtection proof,CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            await using var read=await DataSession.Open(writer,true,deadline.Token);
            DatabaseGuard.Check(reviewedSource,reviewedTarget,await read.ActualIdentity(deadline.Token));
            if(await read.ActualPrincipal(deadline.Token)!=principal||await read.ActualDatabasePrincipal(deadline.Token)!=owner)
                throw new PlanBlockedException("stale_default_history","Actual writer reader identity changed.");
            await proof.VerifyOwnerBaseline((NpgsqlConnection)read.Connection,(NpgsqlTransaction)read.Transaction,deadline.Token);
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){throw new PlanBlockedException("default_history_timeout","Current ADD DEFAULT owner catalog journal timed out");}
    }
    // Boundary checks supplement the earlier checks, not the exclusive-maintenance
    // requirement. PostgreSQL's writer keeps a SERIALIZABLE snapshot, so catalog
    // reads within it are not current. A new read-only authenticated session is
    // necessary at EACH boundary, bound to the reviewed physical destination
    // and both writer principals. Never lock system catalogs or elevate roles.
    // The SQL Server writer can observe current trigger metadata in its own
    // transaction; avoid another connection which could contend with its DDL.
    static async Task CheckCurrentDdlTriggerSafety(DataSession writerSession,Endpoint writer,PhysicalDatabase source,PhysicalDatabase target,string principal,string effectivePrincipal,CancellationToken token,bool primaryKeyConstraint=false)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var checkToken=deadline.Token;
        async Task Check(DataSession observation)
        {
            if(observation.Identity!=writerSession.Identity)throw new PlanBlockedException("destination_identity","Trigger observation did not identify the reviewed destination connection");
            DatabaseGuard.Check(source,target,await observation.ActualIdentity(checkToken));
            if(await observation.ActualPrincipal(checkToken)!=principal||await observation.ActualDatabasePrincipal(checkToken)!=effectivePrincipal)
                throw new PlanBlockedException("principal_changed","Trigger observation did not identify the reviewed writer login and effective user");
            await observation.CheckDdlTriggerSafety(checkToken);
            if(primaryKeyConstraint)
            {
                // The PK activates DEFAULT replica identity. In addition to
                // reviewed snapshot evidence, recheck current destination
                // replication context through the same independent read-only
                // writer-bound observation already used at both boundaries.
                await using var repl=new NpgsqlCommand("SELECT current_setting('wal_level') IN ('minimal','replica') AND current_setting('session_replication_role')='origin' AND has_table_privilege('pg_catalog.pg_publication','SELECT') AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_publication)",
                    (NpgsqlConnection)observation.Connection,(NpgsqlTransaction)observation.Transaction);
                if(await repl.ExecuteScalarAsync(checkToken) is not true)
                    throw new PlanBlockedException("primary_key_replication_context","Current destination replication context no longer matches approved PRIMARY KEY policy");
            }
            checkToken.ThrowIfCancellationRequested();
        }
        try
        {
            if(writerSession.Engine==Engine.PostgreSql)
            {
                // Pooling is disabled by Open; this read-only session neither
                // shares the writer's old snapshot nor sees its uncommitted DDL.
                await using var observation=await DataSession.Open(writer,true,checkToken);
                await Check(observation);
            }
            else await Check(writerSession);
            checkToken.ThrowIfCancellationRequested();
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested)
        {
            // A wait, timeout, or inability to establish fresh metadata is
            // never successful observation. Execute's sent/commit flags
            // retain the established rejection/rollback/unknown semantics.
            throw new PlanBlockedException("ddl_trigger_observation_timeout","Current DDL trigger safety could not be established within the observation deadline");
        }
    }
    // A distinct existing database owner is not an arbitrary writer authorized to impersonate dbo.
    // Never execute AS or grant privileges. Observe the bound session and native owner identity
    // before sending a reviewed schema command and again before commit; uncertainty blocks.
    static async Task CheckSqlServerDboSchemaWriter(DataSession session,ExportPlan plan,DdlExecutionSpec spec,CancellationToken token)
    {
        if(session.Engine!=Engine.SqlServer||spec.RequiredDatabasePrincipal!="dbo"||!plan.Changes.All(c=>c.Key.Kind==ObjectKind.Schema))return;
        if(plan.Changes.Length!=1||plan.Requested.Length!=1||plan.Included.Length!=1||
            plan.Requested[0]!=plan.Included[0]||plan.Changes[0].Id!=plan.Included[0]||!plan.AddedDependencies.IsEmpty)
            throw new PlanBlockedException("dbo_schema_selection","Automatic dbo-owned schema creation requires one explicitly selected schema");
        await using var q=((SqlConnection)session.Connection).CreateCommand();
        q.Transaction=(SqlTransaction)session.Transaction;q.CommandTimeout=10;
        q.CommandText="""
SELECT CASE WHEN CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16
 AND USER_NAME()=N'dbo' AND USER_ID()=1
 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND SUSER_SNAME()=ORIGINAL_LOGIN()
 AND IS_SRVROLEMEMBER('sysadmin')=0 AND HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER')=0
 AND EXISTS(SELECT 1 FROM sys.server_principals loginp WHERE loginp.sid=SUSER_SID() AND loginp.type='S' AND loginp.is_disabled=0)
 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA')=1
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1
 AND EXISTS(SELECT 1 FROM sys.database_principals p JOIN sys.databases d ON d.database_id=DB_ID() AND d.owner_sid=p.sid
   WHERE p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0 AND d.owner_sid=SUSER_SID())
 THEN 1 ELSE 0 END;
""";
        if(await q.ExecuteScalarAsync(token) is not int authorized||authorized!=1)
            throw new PlanBlockedException("dbo_schema_authorization","The distinct writer must already be the authenticated SQL login of the database owner, without sysadmin or CONTROL SERVER, effective dbo, with CREATE SCHEMA; no elevation is permitted.");
        // Deferred, explicitly named dependencies can exist even before a namespace is created.
        // Observe them under the same writer transaction; use only typed parameterized names.
        q.CommandText="SELECT CASE WHEN EXISTS(SELECT 1 FROM sys.sql_expression_dependencies WHERE referenced_schema_name=@schema) THEN 0 ELSE 1 END;";
        var name=q.Parameters.Add("@schema",System.Data.SqlDbType.NVarChar,128);
        foreach(var c in plan.Changes)
        {
            name.Value=c.Key.Name;
            if(await q.ExecuteScalarAsync(token) is not int independent||independent!=1)
                throw new PlanBlockedException("dbo_schema_dependency","The reviewed namespace has a dependency or cannot be established as independently empty.");
        }
    }
    // SQL Server 2022 can require UPDATE privilege for this exact native ALTER
    // even with no NULL values. Check the actual writer, in the locked reviewed
    // transaction; never impersonate, grant rights or emit a data UPDATE.
    static async Task CheckSqlServerTighteningPermission(DataSession session,DdlExecutionSpec spec,CancellationToken token)
    {
        if(!spec.SqlServerNullabilityTightening)return;
        if(session.Engine!=Engine.SqlServer||!spec.NullabilityChange||spec.Tables.Length!=1)
            throw new PlanBlockedException("nullability_scope","SQL Server tightening must target one reviewed table");
        var table=spec.Tables[0];
        await using var q=((SqlConnection)session.Connection).CreateCommand();
        q.Transaction=(SqlTransaction)session.Transaction;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN HAS_PERMS_BY_NAME(@qualified_table,N'OBJECT',N'UPDATE')=1 THEN 1 ELSE 0 END;";
        q.Parameters.Add("@qualified_table",System.Data.SqlDbType.NVarChar,517).Value=session.Q(table.Schema)+"."+session.Q(table.Table);
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)
            throw new PlanBlockedException("nullability_update_permission","Native NOT NULL tightening requires an already authorized writer with effective UPDATE permission on the reviewed table; no rights are granted.");
    }
    // Read-only independent destination observation, using the same already
    // authenticated writer identity. At either boundary it must see the exact
    // pre-transaction catalog (uncommitted new objects are private to writer).
    // Failure to obtain current metadata never counts as a successful proof.
    static async Task RequireCurrentSingleTableSchemaTarget(PostgreSqlSingleTableSchemaExecution execution,
        Endpoint writer,PhysicalDatabase source,PhysicalDatabase target,string principal,string effectivePrincipal,CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            await using var observation=await DataSession.Open(writer,true,deadline.Token);
            DatabaseGuard.Check(source,target,await observation.ActualIdentity(deadline.Token));
            if(await observation.ActualPrincipal(deadline.Token)!=principal||await observation.ActualDatabasePrincipal(deadline.Token)!=effectivePrincipal)
                throw new PlanBlockedException("pg_schema_table_current_target","Current destination observation principal differs from reviewed writer.");
            await execution.VerifyCurrentTarget((NpgsqlConnection)observation.Connection,(NpgsqlTransaction)observation.Transaction,deadline.Token);
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested)
        {throw new PlanBlockedException("pg_schema_table_current_timeout","Current destination catalog observation could not be established.");}
    }
    // Distinct preparation review, never the committing Apply path. No HTTP
    // caller must supply separately approved recovery and preparation evidence.
    internal static async Task<ApplyOutcome> ExecuteReorderPreparation(Endpoint source,Endpoint target,Endpoint writer,
        ExportPlan plan,SqlServerReorderPreparation trial,PhysicalDatabase reviewedSource,PhysicalDatabase reviewedTarget,
        string trialHash,string consent,bool reviewed,bool backup,bool maintenance,bool preparationConfirmed,CancellationToken token)
    {
        if(!SqlServerAdapter.IsReorderPreview(plan)||
            !trial.Accepts(plan,trialHash,consent,reviewed,backup,maintenance,preparationConfirmed))
            throw new PlanBlockedException("reorder_trial_not_qualified","Preparation requires a separate exact qualified rollback-only approval.");
        if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||writer.Engine!=Engine.SqlServer)
            throw new PlanBlockedException("reorder_trial_engine","SQL Server preparation only.");
        await using var sourceRead=await DataSession.Open(source,true,token);
        await using var targetRead=await DataSession.Open(target,true,token);
        var a=await sourceRead.ActualIdentity(token);var b=await targetRead.ActualIdentity(token);
        if(a!=reviewedSource||b!=reviewedTarget)throw new PlanBlockedException("reorder_trial_identity","Reviewed physical endpoints changed.");
        var readLogin=await sourceRead.ActualPrincipal(token);var targetLogin=await targetRead.ActualPrincipal(token);
        // Independent reader baseline before opening the writer; actual writer
        // must match the same reviewed physical/logical original in transaction.
        await trial.VerifyCleanup((SqlConnection)sourceRead.Connection,(SqlTransaction)sourceRead.Transaction,
            (SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
        // Do not retain target read transaction while obtaining the exclusive lock.
        await targetRead.Rollback(CancellationToken.None);
        await using var session=await DataSession.Open(writer,true,token,write:true);
        var login=await session.ActualPrincipal(token);var effective=await session.ActualDatabasePrincipal(token);
        if(string.IsNullOrWhiteSpace(login)||string.Equals(login,readLogin,StringComparison.OrdinalIgnoreCase)||string.Equals(login,targetLogin,StringComparison.OrdinalIgnoreCase))
            throw new PlanBlockedException("reorder_trial_writer","Separate named destination writer required.");
        var stage=RollbackTrialStage.Preflight;
        void Mark(RollbackTrialStage value)=>stage=value;
        return await RollbackOnlyTrial.Run(async ct=>{
            Mark(RollbackTrialStage.Preflight);await session.PrepareWrite(ct);
            Mark(RollbackTrialStage.Identity);DatabaseGuard.Check(a,b,await session.ActualIdentity(ct));
            Mark(RollbackTrialStage.Trigger);await session.CheckDdlTriggerSafety(ct);
            Mark(RollbackTrialStage.Lock);await session.LockTable(new TableRef(trial.Table.Schema,trial.Table.Name),ct);
            Mark(RollbackTrialStage.Identity);DatabaseGuard.Check(a,b,await session.ActualIdentity(ct));
            if(await session.ActualPrincipal(ct)!=login||await session.ActualDatabasePrincipal(ct)!=effective)
                throw new PlanBlockedException("reorder_trial_principal","Writer principal changed.");
            Mark(RollbackTrialStage.Trigger);await session.CheckDdlTriggerSafety(ct);
            await trial.PrepareInsideRollbackOnly((SqlConnection)sourceRead.Connection,(SqlTransaction)sourceRead.Transaction,
                (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,ct,Mark);
            Mark(RollbackTrialStage.Trigger);await session.CheckDdlTriggerSafety(ct);
        },session.Rollback,async ct=>{
            await using var independentSource=await DataSession.Open(source,true,ct);
            await using var independentTarget=await DataSession.Open(writer,true,ct);
            DatabaseGuard.Check(a,b,await independentTarget.ActualIdentity(ct));
            if(await independentSource.ActualIdentity(ct)!=a||await independentTarget.ActualPrincipal(ct)!=login||await independentTarget.ActualDatabasePrincipal(ct)!=effective)
                throw new PlanBlockedException("reorder_trial_cleanup_identity","Cleanup observation identity changed.");
            await independentTarget.CheckDdlTriggerSafety(ct);
            await trial.VerifyCleanup((SqlConnection)independentSource.Connection,(SqlTransaction)independentSource.Transaction,
                (SqlConnection)independentTarget.Connection,(SqlTransaction)independentTarget.Transaction,ct);
            // Confirm cleanup from the original independent reader as well;
            // disagreement cannot be reported as a verified rollback.
            await using var independentReader=await DataSession.Open(target,true,ct);
            if(await independentReader.ActualIdentity(ct)!=b||await independentReader.ActualPrincipal(ct)!=targetLogin)
                throw new PlanBlockedException("reorder_trial_cleanup_reader","Independent reader identity changed.");
            await trial.VerifyCleanup((SqlConnection)independentSource.Connection,(SqlTransaction)independentSource.Transaction,
                (SqlConnection)independentReader.Connection,(SqlTransaction)independentReader.Transaction,ct);
        },token,()=>stage);
    }

    // Separate typed final reconstruction. The generic DDL executor and its
    // explicit reorder refusal remain unchanged. Only this exact reviewed
    // ordinary operation may replace the selected table, inside one transaction.
    internal static async Task<ApplyOutcome> ExecuteReorderFinal(Endpoint source,Endpoint target,Endpoint writer,
        ExportPlan plan,SqlServerReorderPreparation trial,PhysicalDatabase reviewedSource,PhysicalDatabase reviewedTarget,
        string finalHash,string consent,bool reviewed,bool backup,bool maintenance,bool replaceConfirmed,CancellationToken token)
    {
        if(!SqlServerAdapter.IsReorderPreview(plan)||!trial.AcceptsFinal(plan,finalHash,consent,reviewed,backup,maintenance,replaceConfirmed)||
            source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||writer.Engine!=Engine.SqlServer)
            throw new PlanBlockedException("reorder_final_approval","Separate exact final reconstruction approval required.");
        await using var sourceRead=await DataSession.Open(source,true,token);
        await using var initialOwner=await DataSession.Open(target,true,token);
        var a=await sourceRead.ActualIdentity(token);var b=await initialOwner.ActualIdentity(token);
        DatabaseGuard.Check(a,b,b);
        if(a!=reviewedSource||b!=reviewedTarget||!await SqlServerReorderPreparation.IsActualDatabaseOwner((SqlConnection)initialOwner.Connection,(SqlTransaction)initialOwner.Transaction,token))
            throw new PlanBlockedException("reorder_final_owner_reader","Actual reviewed destination database owner reader required.");
        var sourceLogin=await sourceRead.ActualPrincipal(token);var ownerLogin=await initialOwner.ActualPrincipal(token);
        await trial.VerifyCleanup((SqlConnection)sourceRead.Connection,(SqlTransaction)sourceRead.Transaction,(SqlConnection)initialOwner.Connection,(SqlTransaction)initialOwner.Transaction,token);
        await initialOwner.Rollback(CancellationToken.None);
        await using var session=await DataSession.Open(writer,true,token,write:true);
        var login=await session.ActualPrincipal(token);var effective=await session.ActualDatabasePrincipal(token);
        if(string.IsNullOrWhiteSpace(login)||string.Equals(login,sourceLogin,StringComparison.OrdinalIgnoreCase)||string.Equals(login,ownerLogin,StringComparison.OrdinalIgnoreCase))
            throw new PlanBlockedException("reorder_final_writer","Separate named destination writer required.");
        string stage="preflight";bool sent=false;var completion=new TransactionCompletion();
        SqlServerReorderPreparation.OwnerReference? owner=null;
        try
        {
            await session.PrepareWrite(token);DatabaseGuard.Check(a,b,await session.ActualIdentity(token));
            stage="trigger";await session.CheckDdlTriggerSafety(token);
            stage="lock";await session.LockTable(new TableRef(trial.Table.Schema,trial.Table.Name),token);
            DatabaseGuard.Check(a,b,await session.ActualIdentity(token));
            if(await session.ActualPrincipal(token)!=login||await session.ActualDatabasePrincipal(token)!=effective)
                throw new PlanBlockedException("reorder_final_principal","Writer principal changed.");
            await session.CheckDdlTriggerSafety(token);
            // Existing actual owner credentials are used for SELECTs only, after
            // original is locked, before first DDL, and then released. No
            // impersonation, grant, or authority substitution for the writer.
            stage="owner_reference";
            await using(var exactOwner=await DataSession.Open(target,false,token))
            {
                if(await exactOwner.ActualIdentity(token)!=b||await exactOwner.ActualPrincipal(token)!=ownerLogin)
                    throw new PlanBlockedException("reorder_final_owner_identity","Owner reference changed.");
                await exactOwner.CheckDdlTriggerSafety(token);
                owner=await trial.CaptureFinalOwner((SqlConnection)sourceRead.Connection,(SqlTransaction)sourceRead.Transaction,(SqlConnection)exactOwner.Connection,(SqlTransaction)exactOwner.Transaction,token);
                await exactOwner.Rollback(CancellationToken.None);
            }
            // Typed shadow/copy and final replacement run under one writer tx.
            sent=true;var replacement=await trial.ReplaceInsideTransaction((SqlConnection)sourceRead.Connection,(SqlTransaction)sourceRead.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,owner,token,x=>stage=x.ToString().ToLowerInvariant());
            stage="trigger";await session.CheckDdlTriggerSafety(token);DatabaseGuard.Check(a,b,await session.ActualIdentity(token));
            if(await session.ActualPrincipal(token)!=login||await session.ActualDatabasePrincipal(token)!=effective)
                throw new PlanBlockedException("reorder_final_principal","Writer principal changed.");
            token.ThrowIfCancellationRequested();stage="commit";await completion.Commit(session.Commit);
            // Acknowledged commit is independently observed. If verification
            // cannot be confirmed, never auto-retry; it cannot undo the commit.
            stage="postcommit";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=deadline.Token;
            await using var independentSource=await DataSession.Open(source,true,ct);
            await using var independentOwner=await DataSession.Open(target,true,ct);
            if(await independentSource.ActualIdentity(ct)!=a||await independentOwner.ActualIdentity(ct)!=b||await independentOwner.ActualPrincipal(ct)!=ownerLogin)
                throw new PlanBlockedException("reorder_final_post_identity","Independent observation identity changed.");
            await independentOwner.CheckDdlTriggerSafety(ct);
            await trial.VerifyFinal((SqlConnection)independentSource.Connection,(SqlTransaction)independentSource.Transaction,(SqlConnection)independentOwner.Connection,(SqlTransaction)independentOwner.Transaction,replacement.ObjectId,owner,true,ct,false);
            await using var independentWriter=await DataSession.Open(writer,true,ct);
            if(await independentWriter.ActualIdentity(ct)!=b||await independentWriter.ActualPrincipal(ct)!=login||await independentWriter.ActualDatabasePrincipal(ct)!=effective)
                throw new PlanBlockedException("reorder_final_post_identity","Independent writer observation identity changed.");
            await trial.VerifyFinal((SqlConnection)independentSource.Connection,(SqlTransaction)independentSource.Transaction,(SqlConnection)independentWriter.Connection,(SqlTransaction)independentWriter.Transaction,replacement.ObjectId,owner,false,ct,false);
            return new("committed",1,"reorder_final_verified","Reviewed ordinary reconstruction committed and independently re-observed. Recompare before other work.");
        }
        catch(Exception ex)
        {
            var code=stage+":"+RollbackOnlyTrial.FailureKind(ex);
            var disposition=await completion.OnFailure(session.Rollback);
            if(disposition==FailedTransactionDisposition.CommitUnconfirmed)return new("unknown",0,"reorder_final_commit_unconfirmed:"+code,"Commit or independent confirmation unavailable. Inspect destination; do not retry.");
            if(disposition==FailedTransactionDisposition.RollbackUnconfirmed)return new("unknown",0,"reorder_final_rollback_unconfirmed:"+code,"Rollback acknowledgement unavailable. Inspect destination; do not retry.");
            if(!sent)return new("rejected",0,code,"Final reconstruction rejected before creating the shadow.");
            try
            {
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=deadline.Token;
                await using var independentSource=await DataSession.Open(source,true,ct);await using var independentOwner=await DataSession.Open(target,true,ct);
                if(await independentSource.ActualIdentity(ct)!=a||await independentOwner.ActualIdentity(ct)!=b||await independentOwner.ActualPrincipal(ct)!=ownerLogin)
                    throw new PlanBlockedException("reorder_final_cleanup_identity","Rollback observation identity changed.");
                var after=await trial.CaptureFinalOwner((SqlConnection)independentSource.Connection,(SqlTransaction)independentSource.Transaction,(SqlConnection)independentOwner.Connection,(SqlTransaction)independentOwner.Transaction,ct);
                if(owner is null||!owner.Permissions.PreservedBy(after.Permissions))throw new PlanBlockedException("reorder_final_cleanup_acl","Rollback permission reference unavailable.");
                await using var independentWriter=await DataSession.Open(writer,true,ct);
                if(await independentWriter.ActualIdentity(ct)!=b||await independentWriter.ActualPrincipal(ct)!=login||await independentWriter.ActualDatabasePrincipal(ct)!=effective)
                    throw new PlanBlockedException("reorder_final_cleanup_identity","Rollback writer observation identity changed.");
                await trial.VerifyCleanup((SqlConnection)independentSource.Connection,(SqlTransaction)independentSource.Transaction,(SqlConnection)independentWriter.Connection,(SqlTransaction)independentWriter.Transaction,ct);
            }
            catch{return new("unknown",0,"reorder_final_cleanup_unconfirmed:"+code,"Independent rollback verification unavailable. Inspect destination; do not retry.");}
            return new("rolled_back",0,code,"Final reconstruction rolled back and original independently verified. Recompare before another review.");
        }
    }
    public static async Task<ApplyOutcome> Execute(Endpoint source,Endpoint target,Endpoint writer,IDdlAdapter adapter,ExportPlan plan,DdlExecutionSpec spec,PhysicalDatabase reviewedSource,PhysicalDatabase reviewedTarget,CancellationToken token,string? approvedRequiredEffect=null,bool requiredEffectConfirmed=false,bool requiredReviewed=false,bool requiredBackupConfirmed=false,bool requiredMaintenanceConfirmed=false,bool physicalRewriteConfirmed=false)
    {
        if(PostgreSqlAdapter.IsPreserveHistoryDefaultWebScope(plan)!=(spec.PgPreserveHistoryDefaultIntent is not null)||
            PostgreSqlAdapter.IsPreserveHistoryDefaultWebScope(plan)&&
            (spec.PgAdditionalDefault is not {Qualified:true,Operation:"preserveHistoricalNull"} preserve||plan.HistoricalDefaultIntent!=spec.PgPreserveHistoryDefaultIntent||
             plan.HistoricalDefaultRows!=spec.PgPreserveHistoryDefaultRows||plan.HistoricalDefaultEffectSha256!=spec.PgPreserveHistoryDefaultEffectSha256||
             !PreserveHistoryDefaultConsentAccepted(spec,plan.HistoricalDefaultIntent,plan.HistoricalDefaultEffectSha256,plan.HistoricalDefaultRows,requiredEffectConfirmed)||!preserve.MatchesPlan(plan)))
            throw new PlanBlockedException("pg_preserve_history_default_scope","Explicit PostgreSQL preserve-historical-NULL intent requires exact qualified native execution and consent.");
        // An explicit historical mode must never enter a different provider
        // or a generic execution branch, even for an internally forged spec.
        if(SqlServerNullableWithValuesReview.IsScope(plan)!=(spec.SqlNullableWithValues is not null)||
            SqlServerNullableWithValuesReview.IsScope(plan)&&
            (plan.Engine!=Engine.SqlServer||spec.SqlNullableWithValues is not {} explicitValues||
             !MatchesNullableWithValuesSpec(spec,explicitValues)||!MatchesNullableWithValuesPhysical(plan,explicitValues,reviewedSource,reviewedTarget,spec)))
            throw new PlanBlockedException("nullable_with_values_scope","Explicit historical intent requires its exact independently qualified SQL Server execution.");

        // Every DDL execution requires reviewed consent and an exclusive maintenance
        // window. The HTTP check remains mandatory; do not rely on it alone.
        DdlMaintenanceConsent.Require(requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed);
        // This scope reuses the independently qualified native widening writer instead
        // of sending reviewed text through the generic DDL transaction.
        if(PostgreSqlAdapter.IsScalarWidenWebReview(plan)!=(spec.PgScalarWiden is not null)||
            (spec.PgScalarWiden is null)!=(spec.PgScalarWidenEvidenceSha256 is null)||(spec.PgScalarWiden is null)!=(spec.PgScalarWidenRewrite is null))
            throw new PlanBlockedException("pg_scalar_widen_review","Native scalar widening requires its exact independent native review.");
        if(spec.PgScalarWiden is {} pgWiden)
        {
            var expected=ScalarWidenSpec(pgWiden);
            if(!PostgreSqlAdapter.ScalarWidenWebQualified||!pgWiden.MatchesPlan(plan)||spec.PgScalarWidenRewrite!=pgWiden.ExpectedRewrite||
                approvedRequiredEffect!=pgWiden.RewriteEffect||pgWiden.ExpectedRewrite&&!requiredEffectConfirmed||
                !pgWiden.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgScalarWidenEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions))
                throw new PlanBlockedException("pg_scalar_widen_review","Exact approved widening specification or physical evidence unavailable.");
            var widenRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var widenFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,widenRequest,token));
            if(!pgWiden.MatchesFreshPlan(widenFresh))throw new PlanBlockedException("pg_scalar_widen_stale_review","Fresh native widening plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var widenPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(widenPrincipal!=pgWiden.Owner)throw new PlanBlockedException("pg_scalar_widen_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=widenPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgWiden.Owner)
                    throw new PlanBlockedException("pg_scalar_widen_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgWiden.ExecuteApproved(plan,widenFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgScalarWidenEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,approvedRequiredEffect,requiredEffectConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        // This scope reuses the independently qualified native writer instead
        // of sending reviewed text through the generic DDL transaction.
        if(PostgreSqlAdapter.IsDirectNullProductReview(plan)!=(spec.PgDirectNullProduct is not null)||
            (spec.PgDirectNullProduct is null)!=(spec.PgDirectNullProductEvidenceSha256 is null)||(spec.PgDirectNullProduct is null)!=(spec.PgDirectNullProductTightens is null))
            throw new PlanBlockedException("pg_direct_null_product_review","Typed direct nullability requires its exact independent native review.");
        if(spec.PgDirectNullProduct is {} pgDirectNull)
        {
            var expected=DirectNullProductSpec(pgDirectNull);
            if(!(PostgreSqlAdapter.DirectNullProductWebQualified||PostgreSqlAdapter.BroadDirectNullProductWebQualified)||!pgDirectNull.MatchesPlan(plan)||
                !pgDirectNull.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgDirectNullProductEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions))
                throw new PlanBlockedException("pg_direct_null_product_review","Exact approved direct nullability specification or physical evidence unavailable.");
            var directRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var directFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,directRequest,token));
            if(!pgDirectNull.MatchesFreshPlan(directFresh))throw new PlanBlockedException("pg_direct_null_product_stale_review","Fresh native direct nullability plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var directPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(directPrincipal!=pgDirectNull.Owner)throw new PlanBlockedException("pg_direct_null_product_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=directPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgDirectNull.Owner)
                    throw new PlanBlockedException("pg_direct_null_product_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgDirectNull.ExecuteApproved(plan,directFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgDirectNullProductEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        if(PostgreSqlAdapter.IsFillProductReview(plan)!=(spec.PgFillProduct is not null)||
            (spec.PgFillProduct is null)!=(spec.PgFillProductEvidenceSha256 is null)||(spec.PgFillProduct is null)!=(spec.PgFillProductAffected is null))
            throw new PlanBlockedException("pg_fill_product_review","Typed existing DEFAULT NULL fill requires its exact independent native review.");
        if(spec.PgFillProduct is {} pgFill)
        {
            var expected=FillProductSpec(pgFill);
            if(!(PostgreSqlAdapter.NativeFillProductWebQualified||PostgreSqlAdapter.BroadFillProductWebQualified)||!pgFill.MatchesPlan(plan)||approvedRequiredEffect!=pgFill.ExistingRowsEffect||!requiredEffectConfirmed||
                !pgFill.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgFillProductEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions))
                throw new PlanBlockedException("pg_fill_product_review","Exact approved NULL fill specification or physical evidence unavailable.");
            var fillRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var fillFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,fillRequest,token));
            if(!pgFill.MatchesFreshPlan(fillFresh))throw new PlanBlockedException("pg_fill_product_stale_review","Fresh native NULL fill plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var fillPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(fillPrincipal!=pgFill.Owner)throw new PlanBlockedException("pg_fill_product_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=fillPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgFill.Owner)
                    throw new PlanBlockedException("pg_fill_product_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgFill.ExecuteApproved(plan,fillFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgFillProductEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,approvedRequiredEffect,requiredEffectConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        if(PostgreSqlAdapter.IsPgAdditionalDefaultWebReview(plan)!=(spec.PgAdditionalDefault is not null)||
            (spec.PgAdditionalDefault is null)!=(spec.PgAdditionalDefaultEvidenceSha256 is null)||(spec.PgAdditionalDefault is null)!=(spec.PgAdditionalDefaultOperation is null))
            throw new PlanBlockedException("pg_additional_default_web_review","Typed additional literal DEFAULT requires its exact independent native review.");
        if(spec.PgAdditionalDefault is {} pgAdditionalDefault)
        {
            var expected=PgAdditionalDefaultSpec(pgAdditionalDefault);
            if(!pgAdditionalDefault.Qualified||!pgAdditionalDefault.MatchesPlan(plan)||approvedRequiredEffect!=pgAdditionalDefault.ExistingRowsEffect||!requiredEffectConfirmed||
                !pgAdditionalDefault.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgAdditionalDefaultEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage,ExpectedRemovedCoverage=expected.ExpectedRemovedCoverage}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
                !spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage)||!spec.ExpectedRemovedCoverage.SequenceEqual(expected.ExpectedRemovedCoverage))
                throw new PlanBlockedException("pg_additional_default_web_review","Exact approved additional DEFAULT specification or physical evidence unavailable.");
            var additionalPgRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint){HistoricalDefaultIntent=plan.HistoricalDefaultIntent};
            var additionalPgFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,additionalPgRequest,token));
            if(!pgAdditionalDefault.MatchesFreshPlan(additionalPgFresh))throw new PlanBlockedException("pg_additional_default_web_stale_plan","Fresh native additional DEFAULT plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var additionalPgPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(additionalPgPrincipal!=pgAdditionalDefault.Owner)throw new PlanBlockedException("pg_additional_default_web_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=additionalPgPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgAdditionalDefault.Owner)
                    throw new PlanBlockedException("pg_additional_default_web_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgAdditionalDefault.ExecuteApproved(plan,additionalPgFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgAdditionalDefaultEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,approvedRequiredEffect,requiredEffectConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        if(PostgreSqlAdapter.IsBroadDefaultWebReview(plan)!=(spec.PgBroadDefault is not null)||
            (spec.PgBroadDefault is null)!=(spec.PgBroadDefaultEvidenceSha256 is null)||(spec.PgBroadDefault is null)!=(spec.PgBroadDefaultOperation is null))
            throw new PlanBlockedException("pg_broad_default_web_review","Typed broad literal DEFAULT requires its exact independent native review.");
        if(spec.PgBroadDefault is {} pgBroadDefault)
        {
            var expected=BroadDefaultSpec(pgBroadDefault);
            if(!(PostgreSqlAdapter.BroadRequiredDefaultWebQualified||PostgreSqlAdapter.BroadNullableDefaultWebQualified||PostgreSqlAdapter.BroadFutureDefaultWebQualified)||!pgBroadDefault.MatchesPlan(plan)||approvedRequiredEffect!=pgBroadDefault.ExistingRowsEffect||requiredEffectConfirmed!=pgBroadDefault.HistoricalEffect||
                !pgBroadDefault.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgBroadDefaultEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage,ExpectedRemovedCoverage=expected.ExpectedRemovedCoverage}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
                !spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage)||!spec.ExpectedRemovedCoverage.SequenceEqual(expected.ExpectedRemovedCoverage))
                throw new PlanBlockedException("pg_broad_default_web_review","Exact approved broad DEFAULT specification or physical evidence unavailable.");
            var broadRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var broadFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,broadRequest,token));
            if(!pgBroadDefault.MatchesFreshPlan(broadFresh))throw new PlanBlockedException("pg_broad_default_web_stale_plan","Fresh native broad DEFAULT plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var broadPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(broadPrincipal!=pgBroadDefault.Owner)throw new PlanBlockedException("pg_broad_default_web_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=broadPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgBroadDefault.Owner)
                    throw new PlanBlockedException("pg_broad_default_web_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgBroadDefault.ExecuteApproved(plan,broadFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgBroadDefaultEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,approvedRequiredEffect,requiredEffectConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        if(PostgreSqlAdapter.IsRequiredDefaultProductReview(plan)!=(spec.PgRequiredDefaultProduct is not null)||
            (spec.PgRequiredDefaultProduct is null)!=(spec.PgRequiredDefaultProductEvidenceSha256 is null))
            throw new PlanBlockedException("pg_required_default_product_review","Ordered signed required DEFAULT requires its exact independent native review.");
        if(spec.PgRequiredDefaultProduct is {} pgRequired)
        {
            var expected=RequiredDefaultProductSpec(pgRequired);
            if(!PostgreSqlAdapter.RequiredDefaultProductWebQualified||!pgRequired.MatchesPlan(plan)||approvedRequiredEffect!=pgRequired.ExistingRowsEffect||!requiredEffectConfirmed||
                !pgRequired.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgRequiredDefaultProductEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage,ExpectedRemovedCoverage=expected.ExpectedRemovedCoverage}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
                !spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage)||!spec.ExpectedRemovedCoverage.SequenceEqual(expected.ExpectedRemovedCoverage))
                throw new PlanBlockedException("pg_required_default_product_review","Exact approved required DEFAULT specification or physical evidence unavailable.");
            var requiredRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var requiredFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,requiredRequest,token));
            if(!pgRequired.MatchesFreshPlan(requiredFresh))throw new PlanBlockedException("pg_required_default_product_stale_review","Fresh native required DEFAULT plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var requiredPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(requiredPrincipal!=pgRequired.Owner)throw new PlanBlockedException("pg_required_default_product_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=requiredPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgRequired.Owner)
                    throw new PlanBlockedException("pg_required_default_product_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgRequired.ExecuteApproved(plan,requiredFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgRequiredDefaultProductEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,approvedRequiredEffect,requiredEffectConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        if(PostgreSqlAdapter.IsAdditionalAppendWebReview(plan)!=(spec.PgAdditionalAppend is not null)||
            (spec.PgAdditionalAppend is null)!=(spec.PgAdditionalAppendEvidenceSha256 is null))
            throw new PlanBlockedException("pg_additional_nullable_append_review","Additional ordered nullable append requires its exact independent native review.");
        if(spec.PgAdditionalAppend is {} pgAdditionalAppend)
        {
            var expected=AdditionalAppendSpec(pgAdditionalAppend);
            if(!pgAdditionalAppend.Qualified||!pgAdditionalAppend.MatchesPlan(plan)||
                !pgAdditionalAppend.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgAdditionalAppendEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage,ExpectedRemovedCoverage=expected.ExpectedRemovedCoverage}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
                !spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage)||!spec.ExpectedRemovedCoverage.SequenceEqual(expected.ExpectedRemovedCoverage))
                throw new PlanBlockedException("pg_additional_nullable_append_review","Exact approved append specification or physical evidence unavailable.");
            var appendRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var appendFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,appendRequest,token));
            if(!pgAdditionalAppend.MatchesFreshPlan(appendFresh))throw new PlanBlockedException("pg_additional_nullable_append_stale_review","Fresh native append plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var appendPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(appendPrincipal!=pgAdditionalAppend.Owner)throw new PlanBlockedException("pg_additional_nullable_append_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=appendPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgAdditionalAppend.Owner)
                    throw new PlanBlockedException("pg_additional_nullable_append_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgAdditionalAppend.ExecuteApproved(plan,appendFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgAdditionalAppendEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        if(PostgreSqlAdapter.IsEmptyRequiredAppendWebReview(plan)!=(spec.PgEmptyRequiredAppend is not null)||
            (spec.PgEmptyRequiredAppend is null)!=(spec.PgEmptyRequiredAppendEvidenceSha256 is null)||
            (spec.PgEmptyRequiredAppend is null)!=(spec.PgEmptyRequiredAppendOwnerRowsPending is null))
            throw new PlanBlockedException("pg_empty_required_append_review","Empty-table required append requires its exact independent native review.");
        if(spec.PgEmptyRequiredAppend is {} pgEmptyRequiredAppend)
        {
            var expected=EmptyRequiredAppendSpec(pgEmptyRequiredAppend);
            if(!PostgreSqlAdapter.EmptyRequiredAppendWebQualified||!pgEmptyRequiredAppend.OwnerRowsPending||spec.PgEmptyRequiredAppendOwnerRowsPending!=true||!pgEmptyRequiredAppend.MatchesPlan(plan)||
                !pgEmptyRequiredAppend.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgEmptyRequiredAppendEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage,ExpectedRemovedCoverage=expected.ExpectedRemovedCoverage}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
                !spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage)||!spec.ExpectedRemovedCoverage.SequenceEqual(expected.ExpectedRemovedCoverage))
                throw new PlanBlockedException("pg_empty_required_append_review","Exact approved append specification or physical evidence unavailable.");
            var appendRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var appendFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,appendRequest,token));
            if(!pgEmptyRequiredAppend.MatchesFreshPlan(appendFresh))throw new PlanBlockedException("pg_empty_required_append_stale_review","Fresh native append plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var appendPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(appendPrincipal!=pgEmptyRequiredAppend.Owner)throw new PlanBlockedException("pg_empty_required_append_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=appendPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgEmptyRequiredAppend.Owner)
                    throw new PlanBlockedException("pg_empty_required_append_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgEmptyRequiredAppend.ExecuteApproved(plan,appendFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgEmptyRequiredAppendEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        if(PostgreSqlAdapter.IsBroadAppendWebReview(plan)!=(spec.PgBroadAppend is not null)||
            (spec.PgBroadAppend is null)!=(spec.PgBroadAppendEvidenceSha256 is null))
            throw new PlanBlockedException("pg_broad_nullable_append_review","Broad ordered nullable append requires its exact independent native review.");
        if(spec.PgBroadAppend is {} pgBroadAppend)
        {
            var expected=BroadAppendSpec(pgBroadAppend);
            if(!PostgreSqlAdapter.BroadAppendWebQualified||!pgBroadAppend.MatchesPlan(plan)||
                !pgBroadAppend.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgBroadAppendEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage,ExpectedRemovedCoverage=expected.ExpectedRemovedCoverage}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
                !spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage)||!spec.ExpectedRemovedCoverage.SequenceEqual(expected.ExpectedRemovedCoverage))
                throw new PlanBlockedException("pg_broad_nullable_append_review","Exact approved append specification or physical evidence unavailable.");
            var appendRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var appendFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,appendRequest,token));
            if(!pgBroadAppend.MatchesFreshPlan(appendFresh))throw new PlanBlockedException("pg_broad_nullable_append_stale_review","Fresh native append plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var appendPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(appendPrincipal!=pgBroadAppend.Owner)throw new PlanBlockedException("pg_broad_nullable_append_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=appendPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgBroadAppend.Owner)
                    throw new PlanBlockedException("pg_broad_nullable_append_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgBroadAppend.ExecuteApproved(plan,appendFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgBroadAppendEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        if(PostgreSqlAdapter.IsNullableAppendWebReview(plan)!=(spec.PgNullableAppend is not null)||
            (spec.PgNullableAppend is null)!=(spec.PgNullableAppendEvidenceSha256 is null))
            throw new PlanBlockedException("pg_nullable_append_review","Ordered nullable append requires its exact independent native review.");
        if(spec.PgNullableAppend is {} pgAppend)
        {
            var expected=NullableAppendSpec(pgAppend);
            if(!PostgreSqlAdapter.NullableAppendWebQualified||!pgAppend.MatchesPlan(plan)||
                !pgAppend.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgNullableAppendEvidenceSha256)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage,ExpectedRemovedCoverage=expected.ExpectedRemovedCoverage}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
                !spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage)||!spec.ExpectedRemovedCoverage.SequenceEqual(expected.ExpectedRemovedCoverage))
                throw new PlanBlockedException("pg_nullable_append_review","Exact approved append specification or physical evidence unavailable.");
            var appendRequest=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var appendFresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,appendRequest,token));
            if(!pgAppend.MatchesFreshPlan(appendFresh))throw new PlanBlockedException("pg_nullable_append_stale_review","Fresh native append plan differs. Recompare.");
            var actualSource=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));
            var actualTarget=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
            if(actualSource!=reviewedSource||actualTarget!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review.");
            DatabaseGuard.Check(actualSource,actualTarget,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
            var appendPrincipal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
            if(appendPrincipal!=pgAppend.Owner)throw new PlanBlockedException("pg_nullable_append_owner","The distinct writer must be the reviewed table owner.");
            await using(var readable=await ApplyPreflight.Read(()=>DataSession.Open(target,true,token)))
            {
                if(await readable.ActualIdentity(token)!=actualTarget)throw new PlanBlockedException("endpoint_changed","Actual destination changed since review.");
                await readable.CheckDdlTriggerSafety(token);
            }
            await using(var ownerRead=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token)))
            {
                if(await ownerRead.ActualIdentity(token)!=actualTarget||await ownerRead.ActualPrincipal(token)!=appendPrincipal||await ownerRead.ActualDatabasePrincipal(token)!=pgAppend.Owner)
                    throw new PlanBlockedException("pg_nullable_append_owner","Actual destination writer changed since review.");
                await ownerRead.CheckDdlTriggerSafety(token);
            }
            // Native executor obtains a new owner-read witness, then acquires
            // ACCESS EXCLUSIVE before the writer snapshot; it consumes its own
            // revision and verifies the same raw catalog/data before and after.
            var result=await pgAppend.ExecuteApproved(plan,appendFresh,source,target,writer,DatePhysical(actualSource),DatePhysical(actualTarget),
                spec.PgNullableAppendEvidenceSha256!,requiredReviewed,requiredBackupConfirmed,requiredMaintenanceConfirmed,token);
            return new(result.State,result.State=="committed"?plan.Included.Length:0,result.Code,
                result.State=="committed"?"Committed and independently verified.":result.State=="unknown"?"Completion unavailable. Inspect destination; do not retry.":"Not committed. Recompare before any new review.");
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.Action==ChangeAction.Add&&c.Key.Kind==ObjectKind.Column)&&spec.ExpectedDefinitions.Any(c=>c.IgnoreOrdinal))
            throw new PlanBlockedException("pg_nullable_append_ordinal","PostgreSQL column addition requires exact reviewed ordinal.");
        // Independent fail-closed admission at the executor boundary, not just UI or preparation.
        if(SqlServerAdapter.IsReorderPreview(plan))
            throw new PlanBlockedException("reorder_not_validated","Rebuild review is non-executable.");
        if(PostgreSqlAdapter.IsCompoundManualReview(plan)!=(spec.PgCompoundCreate is not null)||
            (spec.PgCompoundCreate is null)!=(spec.PgCompoundEvidenceSha256 is null))
            throw new PlanBlockedException("pg_compound_create_gate","Compound CREATE requires a separate exact typed execution review.");
        if(spec.PgCompoundCreate is { } compoundPg)
        {
            var expected=CompoundCreateSpec(compoundPg);
            if(!PostgreSqlAdapter.CompoundWriterWebGatePassed||!compoundPg.MatchesPlan(plan)||
                !compoundPg.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgCompoundEvidenceSha256)||
                spec.Sql!=compoundPg.Sql||compoundPg.SqlSha256!=ModelJson.Hash(spec.Sql)||
                spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage,ExpectedRemovedCoverage=expected.ExpectedRemovedCoverage}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
                !spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage)||!spec.ExpectedRemovedCoverage.SequenceEqual(expected.ExpectedRemovedCoverage))
                throw new PlanBlockedException("pg_compound_create_gate","Compound CREATE exact approved specification or physical evidence unavailable.");
        }
        if(SqlServerAdapter.IsSchemaCompositionManualReview(plan)!=(spec.SchemaComposition is not null)||
            (spec.SchemaComposition is null)!=(spec.SchemaCompositionEvidenceSha256 is null))
            throw new PlanBlockedException("composition_scope","Composed schema requires its own exact typed review.");
        if(spec.SchemaComposition is { } composition)
        {
            var expected=CompositionSpec(composition);
            if(!SqlServerSchemaCompositionClosedReview.NativeGatePassed||
                !MatchesCompositionPhysical(plan,composition,reviewedSource,reviewedTarget,spec.SchemaCompositionEvidenceSha256)||
                spec with{ExpectedDefinitions=expected.ExpectedDefinitions,Tables=expected.Tables}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions))
                throw new PlanBlockedException("composition_not_validated","Composed schema application requires native admission and the exact original reviewed execution.");
        }
        var fill = spec.Fill;
        var sqlFill=spec.SqlFill;
        var explicitAcl=spec.ExplicitAcl;
        if(explicitAcl is not null||plan.Changes.Any(c=>SqlServerExplicitAclNullability.Marked(c.SelectionGranularity)))
        {
            if(fill is not null||sqlFill is not null||explicitAcl is null||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||explicitAcl.Plan().PlanSha256!=plan.PlanSha256)
                throw new PlanBlockedException("explicit_acl_review","Complete approved explicit ACL review required.");
            var expectedAcl=DdlExplicitAcl.Spec(explicitAcl);
            if(spec with {Tables=expectedAcl.Tables,ExpectedDefinitions=expectedAcl.ExpectedDefinitions}!=expectedAcl||!spec.Tables.SequenceEqual(expectedAcl.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expectedAcl.ExpectedDefinitions))
                throw new PlanBlockedException("explicit_acl_spec","Approved explicit ACL specification differs.");
        }
        if(sqlFill is not null||plan.Changes.Any(c=>SqlServerNullFillExecution.Marked(c.SelectionGranularity)))
        {
            if(fill is not null||sqlFill is null||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||!sqlFill.Accepts(plan,approvedRequiredEffect,requiredEffectConfirmed))
                throw new PlanBlockedException("sql_fill_review","Exact SQL Server data replacement review required.");
            var expectedSqlFill=DdlSqlFill.Spec(sqlFill);
            if(spec with {Tables=expectedSqlFill.Tables,ExpectedDefinitions=expectedSqlFill.ExpectedDefinitions}!=expectedSqlFill||!spec.Tables.SequenceEqual(expectedSqlFill.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expectedSqlFill.ExpectedDefinitions))
                throw new PlanBlockedException("sql_fill_spec","The reviewed fill and execution differ.");
        }
        if (plan.Changes.Any(c=>PostgreSqlAdapter.NullFillReview.Marked(c.SelectionGranularity)) || fill is not null)
        {
            if (fill is null || !requiredReviewed || !requiredBackupConfirmed || !requiredMaintenanceConfirmed ||
                !fill.Accepts(plan, approvedRequiredEffect, requiredEffectConfirmed))
                throw new PlanBlockedException("pg_fill_review","Exact data change review required.");
            var expected = DdlFill.Spec(fill);
            if (spec with { Tables=expected.Tables, ExpectedDefinitions=expected.ExpectedDefinitions } != expected ||
                !spec.Tables.SequenceEqual(expected.Tables) || !spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions))
                throw new PlanBlockedException("pg_fill_spec","The reviewed fill and execution differ.");
        }
        bool requiredSelection=plan.Changes.Any(c=>SqlServerAddRequiredDefaultApply.IsGranularity(c.SelectionGranularity));
        bool requiredExecution=spec.RequiredDefault is not null||spec.RequiredDefaultEvidenceSha256 is not null||spec.RequiredDefaultEffectSha256 is not null;
        if(requiredSelection||requiredExecution)
        {
            if(!requiredSelection||!requiredExecution||plan.Engine!=Engine.SqlServer||!SqlServerAddRequiredDefaultApply.ExecutionQualifiedForPlan(plan)||
                !requiredEffectConfirmed||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||
                !MatchesRequiredDefaultExecution(plan,spec,approvedRequiredEffect))
                throw new PlanBlockedException("required_default_not_validated","Required DEFAULT requires exact independent native qualification, reviewed execution and explicit effect, backup and maintenance approval.");
        }
        if(plan.Changes.Any(c=>c.SelectionGranularity==SqlServerAddNullableDefaultApply.Granularity)!=(spec.AddDefault is not null)||spec.AddDefault is not null&&(!SqlServerAddNullableDefaultApply.NativeGatePassed||plan.Engine!=Engine.SqlServer||spec.Sql!=spec.AddDefault.Sql||spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(spec.AddDefault.Table.Schema,spec.AddDefault.Table.Name)))
            throw new PlanBlockedException("add_default_not_validated","ADD DEFAULT requires an exact independently validated execution review.");
        if(plan.Engine==Engine.SqlServer&&plan.Changes.Any(c=>c.Action==ChangeAction.Remove)&&spec.RemoveDefault is null)
            throw new PlanBlockedException("remove_default_not_validated","DDL removal requires the exact dedicated typed execution policy.");
        if(spec.RemoveDefault is { } removal&&(!SqlServerRemoveDefaultApply.NativeGatePassed||!removal.ExecutionQualified||plan.Engine!=Engine.SqlServer||
            plan.Changes.Length!=1||plan.Changes[0].Key!=removal.Removed||plan.Changes[0].Action!=ChangeAction.Remove||!plan.DestructiveAllowed||
            plan.Included.Length!=1||plan.Included[0]!=removal.Removed.Id||spec.Sql!=removal.Sql||spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(removal.Table.Schema,removal.Table.Name)||
            !spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged))
            throw new PlanBlockedException("remove_default_not_validated","DEFAULT removal requires its exact reviewed scope and native validation.");
        if(PostgreSqlAdapter.IsSingleTableSchemaScope(plan)!=(spec.PgSingleTableSchema is not null)||
            (spec.PgSingleTableSchema is null)!=(spec.PgSingleTableSchemaEvidenceSha256 is null))
            throw new PlanBlockedException("pg_schema_table_review","A populated schema selection requires the dedicated typed review.");
        if(spec.PgSingleTableSchema is { } schemaTable&&(!PostgreSqlAdapter.SingleTableSchemaValidated||!schemaTable.MatchesFreshPlan(plan)||
            spec.Sql!=schemaTable.Sql||schemaTable.SqlSha256!=ModelJson.Hash(spec.Sql)||spec.PgSingleTableSchemaEvidenceSha256!=schemaTable.EvidenceSha256||
            spec.RequiredDatabasePrincipal!=schemaTable.RequiredOwner||!spec.Tables.IsEmpty||!spec.RequireUnselectedCatalogUnchanged||
            !spec.ExpectedAddedCoverage.SequenceEqual(schemaTable.ExpectedCoverage)||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty||
            !spec.ExpectedDefinitions.SequenceEqual(schemaTable.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)))))
            throw new PlanBlockedException("pg_schema_table_gate","Populated schema creation requires the exact reviewed scope and normal route qualification.");
        if(spec.PgLiteralTable is { } literal&&(!literal.AdmissionValidated||!literal.MatchesPlan(plan)||
            plan.Engine!=Engine.PostgreSql||spec.Sql!=literal.Sql||literal.SqlSha256!=ModelJson.Hash(spec.Sql)||
            spec.RequiredDatabasePrincipal!=literal.RequiredOwner||!spec.Tables.IsEmpty||!spec.RequireUnselectedCatalogUnchanged||
            !spec.ExpectedDefinitions.SequenceEqual(literal.ExpectedChanges.Select(o=>new ExpectedDefinition(o.Id,o.Definition)))))
            throw new PlanBlockedException("pg_literal_table_gate","Ordinary literal CREATE requires the exact reviewed execution and complete product qualification.");
        if(spec.IdentityCreate is { } identity&&(!PostgreSqlAdapter.IdentityCreateNativeGatePassed||plan.Engine!=Engine.PostgreSql||
            spec.Sql!=identity.Sql||identity.SqlSha256!=ModelJson.Hash(spec.Sql)||spec.RequiredDatabasePrincipal!=identity.RequiredOwner||
            plan.Changes.Length!=1||plan.Changes[0].Key!=identity.Table||spec.Tables.Length!=0))
            throw new PlanBlockedException("pg_identity_create_gate","PostgreSQL identity CREATE requires the exact reviewed native validation gate.");
        // A forged spec cannot bypass the fixed native CREATE gate.
        if(spec.TableCreate is not null&&!SqlServerTableCreateApply.ExecutionQualified)throw new PlanBlockedException("table_create_not_validated","SQL Server table CREATE requires the native concurrency gate");
        if((spec.TableCreate is null)!=(spec.TableCreateEvidenceSha256 is null)||spec.TableCreate is not null&&
            (plan.Engine!=Engine.SqlServer||spec.Sql!=spec.TableCreate.Sql||spec.TableCreateEvidenceSha256!=spec.TableCreate.EvidenceSha256||!spec.Tables.IsEmpty))
            throw new PlanBlockedException("table_create_review","The CREATE execution and scoped evidence do not match review");
        if(SqlServerDateDefaultApply.IsScope(plan)!=(spec.DateDefault is not null)||spec.DateDefault is { } dateDefault&&
            (!SqlServerDateDefaultApply.NativeGatePassed||plan.Engine!=Engine.SqlServer||plan.Changes.Length!=1||
             plan.Changes[0].Key!=dateDefault.Constraint||plan.Changes[0].Action!=ChangeAction.Add||plan.DestructiveAllowed||
             plan.Included.Length!=1||plan.Included[0]!=dateDefault.Constraint.Id||spec.Sql!=dateDefault.Sql||spec.Tables.Length!=1||
             spec.Tables[0]!=new TableRef(dateDefault.Table.Schema,dateDefault.Table.Name)||!spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged))
            throw new PlanBlockedException("date_default_not_validated","DATEFROMPARTS DEFAULT requires the exact typed execution policy and native validation.");

        if(SqlServerAbsDefaultApply.IsScope(plan)!=(spec.AbsDefault is not null)||spec.AbsDefault is { } absDefault&&
            (!SqlServerAbsDefaultApply.NativeGatePassed||plan.Engine!=Engine.SqlServer||plan.Changes.Length!=1||
             plan.Changes[0].Key!=absDefault.Constraint||plan.Changes[0].Action!=ChangeAction.Add||plan.DestructiveAllowed||
             plan.Included.Length!=1||plan.Included[0]!=absDefault.Constraint.Id||spec.Sql!=absDefault.Sql||spec.Tables.Length!=1||
             spec.Tables[0]!=new TableRef(absDefault.Table.Schema,absDefault.Table.Name)||!spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged))
            throw new PlanBlockedException("abs_default_not_validated","ABS(-7) DEFAULT requires the exact typed execution policy and native validation.");
        var addJournal=spec.PgAddDefaultJournalWriter;
        if(plan.Changes.Any(c=>PostgreSqlAdapter.IsNewIntegerDefaultPreviewMarker(c.SelectionGranularity))!= (spec.ExistingRowsDefaultEffect is not null)||
           (addJournal is null)!=(spec.PgAddDefaultJournalWriterSha256 is null)||addJournal is not null&&spec.ExistingRowsDefaultEffect is null||
           spec.ExistingRowsDefaultEffect is not null&&(!(addJournal is null?PostgreSqlAdapter.NewIntegerDefaultApplyValidated&&PostgreSqlAdapter.AddDefaultCatalogWitnessNativeGatePassed:
                addJournal.MatchesAdmittedPlan(plan)&&addJournal.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgAddDefaultJournalWriterSha256!))||
                plan.Engine!=Engine.PostgreSql||spec.AddDefaultHistory is null||spec.AddDefaultRelations is null||spec.Tables.Length!=1||spec.Tables[0]!=spec.ExistingRowsDefaultEffect.Table))
            throw new PlanBlockedException("pg_add_default_gate","ADD DEFAULT requires its exact reviewed history and independently validated writer protection");
        if(addJournal is not null)
        {
            var expected=AddDefaultJournalSpec(addJournal);
            if(spec with{Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage,AddDefaultHistory=null,AddDefaultRelations=null}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||!spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage))
                throw new PlanBlockedException("pg_add_default_spec","ADD DEFAULT writer execution differs from exact reviewed scope.");
        }
        // Existing PostgreSQL DEFAULT requires both native scope and a complete
        // fresh global catalog witness under the original writer lock. Fail
        // before a database connection even if an execution spec were forged.
        if(PostgreSqlAdapter.IsBoundRemoveDefaultPlan(plan)!=(spec.PgRemoveDefault is not null))
            throw new PlanBlockedException("pg_remove_default_review","A bound DEFAULT removal must not use a generic execution specification.");
        if(spec.PgRemoveDefault is { } pgRemoval)
        {
            if(!pgRemoval.MatchesPlan(plan)||spec.Sql!=pgRemoval.Sql||pgRemoval.SqlSha256!=ModelJson.Hash(spec.Sql)||
                spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(pgRemoval.Table.Schema,pgRemoval.Table.Name)||spec.RequiredDatabasePrincipal!=pgRemoval.RequiredOwner||
                !spec.RequireUnselectedCatalogUnchanged||!spec.ExpectedAddedCoverage.IsDefaultOrEmpty||
                !spec.ExpectedRemovedCoverage.SequenceEqual(pgRemoval.ExpectedRemovedCoverage)||
                !spec.ExpectedDefinitions.SequenceEqual(pgRemoval.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)))||
                !pgRemoval.RequiresExplicitDestructiveConfirmation)
                throw new PlanBlockedException("pg_remove_default_review","DEFAULT removal execution does not bind the exact reviewed scope.");
            if(!PostgreSqlAdapter.RemoveDefaultNativeGatePassed||!PostgreSqlAdapter.RemoveDefaultFreshGlobalCatalogValidated)
                throw new PlanBlockedException("pg_remove_default_transaction","DEFAULT removal native and fresh writer proof not admitted.");
        }
        if(PostgreSqlAdapter.IsBoundExistingDefaultReplacementPlan(plan)&&spec.PgExistingDefaultReplacement is null)
            throw new PlanBlockedException("pg_existing_default_review","A scoped existing DEFAULT replacement cannot use a generic execution specification.");
        if(spec.PgExistingDefaultReplacement is { } pgReplacement)
        {
            if(!pgReplacement.MatchesPlan(plan)||spec.Sql!=pgReplacement.Sql||pgReplacement.SqlSha256!=ModelJson.Hash(spec.Sql)||
                spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(pgReplacement.Table.Schema,pgReplacement.Table.Name)||spec.RequiredDatabasePrincipal!=pgReplacement.RequiredOwner||
                !spec.RequireUnselectedCatalogUnchanged||!spec.ExpectedAddedCoverage.SequenceEqual(pgReplacement.ExpectedAddedCoverage)||
                !spec.ExpectedRemovedCoverage.SequenceEqual(pgReplacement.ExpectedRemovedCoverage)||
                !spec.ExpectedDefinitions.SequenceEqual(pgReplacement.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition))))
                throw new PlanBlockedException("pg_existing_default_review","Existing PostgreSQL DEFAULT execution does not bind the exact approved scope.");
            if(!PostgreSqlAdapter.ExistingDefaultReplacementNativeGatePassed||!PostgreSqlAdapter.ExistingDefaultReplacementFreshGlobalCatalogValidated)
                throw new PlanBlockedException("pg_existing_default_transaction","DEFAULT replacement native and fresh writer proof not admitted.");
        }
        if((spec.PgExistingDefaultReplacement is not null||spec.PgRemoveDefault is not null)!=(spec.PgDefaultWriterProtection is not null)||
            (spec.PgDefaultWriterProtection is null)!=(spec.PgDefaultWriterProtectionSha256 is null)||
            spec.PgDefaultWriterProtection is { } dp&&!dp.Bind(plan,DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgDefaultWriterProtectionSha256!))
            throw new PlanBlockedException("pg_default_writer_protection","Exact captured DEFAULT writer protection not bound to approved physical endpoints.");
        if(SqlServerModuloCheckApply.IsScope(plan)!=(spec.ModuloCheck is not null)||spec.ModuloCheck is { } moduloCheck&&
            (!SqlServerModuloCheckApply.NativeGatePassed||plan.Engine!=Engine.SqlServer||plan.Changes.Length!=1||
             plan.Changes[0].Key!=moduloCheck.Constraint||plan.Changes[0].Action!=ChangeAction.Add||plan.DestructiveAllowed||
             plan.Included.Length!=1||plan.Included[0]!=moduloCheck.Constraint.Id||spec.Sql!=moduloCheck.Sql||spec.Tables.Length!=1||
             spec.Tables[0]!=new TableRef(moduloCheck.Table.Schema,moduloCheck.Table.Name)||!spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged))
            throw new PlanBlockedException("modulo_check_not_validated","modulo CHECK requires the exact typed execution policy and native validation.");
        // New native widening owns only its exact typed scope; a forged
        // label/spec or changed physical identity cannot use the older writer.
        if(SqlServerNativeFillReview.IsScope(plan)!=(spec.SqlNativeFill is not null)||
            (spec.SqlNativeFill is null)!=(spec.SqlNativeFillEvidenceSha256 is null)||
            spec.SqlNativeFillEffectSha256!=spec.SqlNativeFill?.EffectSha256||spec.SqlNativeFillNullCount!=spec.SqlNativeFill?.NullCount||
            spec.SqlNativeFillPhysicalEffectRequired!=(spec.SqlNativeFill?.PhysicalEffectRequired==true?true:(bool?)null)||spec.SqlNativeFill is { } nativeFill&&
            (plan.Engine!=Engine.SqlServer||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||
             !nativeFill.Accepts(approvedRequiredEffect,requiredEffectConfirmed)||!spec.NullabilityChange||!spec.SqlServerNullabilityTightening||spec.Sql!=nativeFill.Sql||
             spec.SqlFill is not null||spec.ExplicitAcl is not null||spec.SqlNativeNullability is not null||spec.Tables is not [var nativeFillTable]||
             nativeFillTable!=new TableRef(nativeFill.Table.Schema,nativeFill.Table.Name)||plan.Changes is not [var nativeFillChange]||nativeFillChange.Key!=nativeFill.Column||
             !spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged||!spec.ExpectedAddedCoverage.IsDefaultOrEmpty||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty||
             !spec.ExpectedDefinitions.SequenceEqual(nativeFill.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))||
             !MatchesNativeFillPhysical(plan,nativeFill,reviewedSource,reviewedTarget,spec.SqlNativeFillEvidenceSha256)))
            throw new PlanBlockedException("native_existing_fill_review","Exact native existing DEFAULT fill effect and review required.");
        if(SqlServerNativeNullabilityReview.IsScope(plan)!=(spec.SqlNativeNullability is not null)||
            (spec.SqlNativeNullability is null)!=(spec.SqlNativeNullabilityEvidenceSha256 is null)||
            spec.SqlNativeNullabilityPhysicalEffectRequired!=(spec.SqlNativeNullability?.PhysicalEffectRequired==true?true:(bool?)null)||spec.SqlNativeNullability is { } nativeNull&&
            (!nativeNull.Admitted||plan.Engine!=Engine.SqlServer||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||
             !spec.NullabilityChange||spec.SqlServerNullabilityTightening!=nativeNull.Tightening||spec.Sql!=nativeNull.Sql||
             spec.SqlFill is not null||spec.ExplicitAcl is not null||spec.Tables is not [var nullTable]||nullTable!=new TableRef(nativeNull.Table.Schema,nativeNull.Table.Name)||
             plan.Changes is not [var nullChange]||nullChange.Key!=nativeNull.Column||!spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged||
             !spec.ExpectedAddedCoverage.IsDefaultOrEmpty||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty||
             !spec.ExpectedDefinitions.SequenceEqual(nativeNull.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))||
             !MatchesNativeNullabilityPhysical(plan,nativeNull,reviewedSource,reviewedTarget,spec.SqlNativeNullabilityEvidenceSha256)))
            throw new PlanBlockedException("native_direct_nullability_review","Exact independently reviewed direct nullability evidence required.");
        if(SqlServerNativeWideningReview.IsScope(plan)!=(spec.SqlNativeWidening is not null)||
            (spec.SqlNativeWidening is null)!=(spec.SqlNativeWideningEvidenceSha256 is null)||
            !RewriteConsentAccepted(spec,physicalRewriteConfirmed)||spec.SqlNativeWideningRewriteRequired!=(spec.SqlNativeWidening?.RewriteRequired==true?true:(bool?)null)||
            spec.SqlNativeWidening is { } nativeWidening&&
            (plan.Engine!=Engine.SqlServer||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||
             spec.Sql!=nativeWidening.Sql||!MatchesNativeWideningPhysical(plan,nativeWidening,reviewedSource,reviewedTarget,spec.SqlNativeWideningEvidenceSha256)||
             spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(nativeWidening.Table.Schema,nativeWidening.Table.Name)||
             !spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged||spec.Widening is not null||
             !spec.ExpectedDefinitions.SequenceEqual(nativeWidening.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))))
            throw new PlanBlockedException("native_widen_review_evidence","Exact native widening evidence, approvals and physical rewrite confirmation required.");
        // The native widening gate is closed even for a forged execution spec.
        if(spec.Widening is not null&&!SqlServerFiniteWideningApply.NativeGatePassed)throw new PlanBlockedException("widening_not_validated","SQL Server widening requires the disposable native validation gate");
        if((spec.Widening is null)!=(spec.WideningEvidenceSha256 is null)||spec.Widening is not null&&
            (plan.Engine!=Engine.SqlServer||spec.Sql!=spec.Widening.Sql||spec.WideningEvidenceSha256!=spec.Widening.EvidenceSha256||
             spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(spec.Widening.Table.Schema,spec.Widening.Table.Name)))
            throw new PlanBlockedException("widening_review_evidence","Widening review does not bind the exact scoped execution and evidence");
        if(spec.ClusteredPrimaryKey is not null&&!spec.ClusteredPrimaryKey.NativeValidationPassed)throw new PlanBlockedException("clustered_not_validated","This clustered constraint kind requires its own disposable native validation gate");
        if((spec.ClusteredPrimaryKey is null)!=(spec.ClusteredEvidenceSha256 is null)||spec.ClusteredPrimaryKey is not null&&
            (plan.Engine!=Engine.SqlServer||spec.Sql!=spec.ClusteredPrimaryKey.Sql||spec.ClusteredEvidenceSha256!=spec.ClusteredPrimaryKey.EvidenceSha256||
             spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(spec.ClusteredPrimaryKey.Table.Schema,spec.ClusteredPrimaryKey.Table.Name)))
            throw new PlanBlockedException("clustered_review_evidence","Clustered PK review does not bind exact execution and evidence");
        if(spec.NamedCheckTable is not null&&!SqlServerNamedCheckTableApply.NativeGatePassed)throw new PlanBlockedException("create_check_not_validated","Named CHECK table creation requires the disposable native validation gate");
        if((spec.NamedCheckTable is null)!=(spec.NamedCheckTableEvidenceSha256 is null)||spec.NamedCheckTable is not null&&
            (plan.Engine!=Engine.SqlServer||spec.Sql!=spec.NamedCheckTable.Sql||spec.NamedCheckTableEvidenceSha256!=spec.NamedCheckTable.EvidenceSha256||
             spec.Tables.Length!=0||plan.Changes.Length!=1||plan.Changes[0].Key!=spec.NamedCheckTable.Table||!spec.NamedCheckTable.MatchesFreshPlan(plan)||
             !spec.RequireUnselectedCatalogUnchanged||spec.RequireCoverageUnchanged||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty||
             !spec.ExpectedDefinitions.SequenceEqual(spec.NamedCheckTable.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))||
             !spec.ExpectedAddedCoverage.SequenceEqual(spec.NamedCheckTable.ExpectedCoverage)))
            throw new PlanBlockedException("create_check_review_evidence","Named CHECK table review does not bind exact execution and namespace evidence");
        if(SqlServerMixedMaxSuffixReview.IsScope(plan)!=(spec.SqlMixedMaxSuffix is not null)||
            (spec.SqlMixedMaxSuffix is null)!=(spec.SqlMixedMaxSuffixEvidenceSha256 is null)||
            spec.SqlMixedMaxSuffixEffectSha256!=spec.SqlMixedMaxSuffix?.EffectSha256||
            spec.SqlMixedMaxSuffixHistoricalRows!=spec.SqlMixedMaxSuffix?.HistoricalRows||
            spec.SqlMixedMaxSuffixRequiredCells!=spec.SqlMixedMaxSuffix?.RequiredHistoricalCells||
            spec.SqlMixedMaxSuffixHistoryRequired!=spec.SqlMixedMaxSuffix?.RequiresHistoricalConfirmation||
            (spec.SqlMixedMaxSuffixEffects is null)!=(spec.SqlMixedMaxSuffix is null)||
            spec.SqlMixedMaxSuffixPhysicalEffectRequired!=(spec.SqlMixedMaxSuffix is null?(bool?)null:true)||
            spec.SqlMixedMaxSuffixPhysicalEffect!=spec.SqlMixedMaxSuffix?.PhysicalEffect||
            spec.SqlMixedMaxSuffixPhysicalEffectSha256!=spec.SqlMixedMaxSuffix?.PhysicalEffectSha256||
            spec.SqlMixedMaxSuffixPhysicalReferenceSha256!=spec.SqlMixedMaxSuffix?.PhysicalReferenceSha256||
            spec.SqlMixedMaxSuffixPhysicalWarning!=spec.SqlMixedMaxSuffix?.PhysicalWarning||
            spec.SqlMixedMaxSuffix is {} mixedMax&&
            (!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||!mixedMax.Accepts(approvedRequiredEffect,requiredEffectConfirmed,physicalRewriteConfirmed)||
             plan.Engine!=Engine.SqlServer||!MatchesMixedMaxPhysical(plan,mixedMax,reviewedSource,reviewedTarget,spec)||
             !MatchesMixedMaxSpec(spec,mixedMax)))
            throw new PlanBlockedException("mixed_max_review_evidence","Exact native mixed MAX suffix, historical and physical effects and approvals required.");
        if(SqlServerMixedAdditionalSuffixReview.IsScope(plan)!=(spec.SqlMixedAdditionalSuffix is not null)||
            (spec.SqlMixedAdditionalSuffix is null)!=(spec.SqlMixedAdditionalSuffixEvidenceSha256 is null)||
            spec.SqlMixedAdditionalSuffixEffectSha256!=spec.SqlMixedAdditionalSuffix?.EffectSha256||
            spec.SqlMixedAdditionalSuffixHistoricalRows!=spec.SqlMixedAdditionalSuffix?.HistoricalRows||
            spec.SqlMixedAdditionalSuffixRequiredCells!=spec.SqlMixedAdditionalSuffix?.RequiredHistoricalCells||
            spec.SqlMixedAdditionalSuffixHistoryRequired!=spec.SqlMixedAdditionalSuffix?.RequiresHistoricalConfirmation||
            (spec.SqlMixedAdditionalSuffixEffects is null)!=(spec.SqlMixedAdditionalSuffix is null)||
            spec.SqlMixedAdditionalSuffix is {} mixedExtra&&
            (!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||!mixedExtra.Accepts(approvedRequiredEffect,requiredEffectConfirmed)||
             plan.Engine!=Engine.SqlServer||!MatchesMixedExtraPhysical(plan,mixedExtra,reviewedSource,reviewedTarget,spec.SqlMixedAdditionalSuffixEvidenceSha256)||
             !MatchesMixedExtraSpec(spec,mixedExtra)))
            throw new PlanBlockedException("mixed_extra_review_evidence","Exact native mixed suffix, complete historical effect and approvals required.");
        if(SqlServerMultiDefaultAppendReview.IsScope(plan)!=(spec.SqlMultiDefaultAppend is not null)||
            (spec.SqlMultiDefaultAppend is null)!=(spec.SqlMultiDefaultAppendEvidenceSha256 is null)||
            spec.SqlMultiDefaultAppendEffectSha256!=spec.SqlMultiDefaultAppend?.EffectSha256||
            spec.SqlMultiDefaultAppendHistoricalRows!=spec.SqlMultiDefaultAppend?.HistoricalRows||
            spec.SqlMultiDefaultAppendRequiredCells!=spec.SqlMultiDefaultAppend?.RequiredHistoricalCells||
            spec.SqlMultiDefaultAppendHistoryRequired!=spec.SqlMultiDefaultAppend?.RequiresHistoricalConfirmation||
            (spec.SqlMultiDefaultAppendEffects is null)!=(spec.SqlMultiDefaultAppend is null)||
            spec.SqlMultiDefaultAppend is { } mixedDefault&&
            (!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||!mixedDefault.Accepts(approvedRequiredEffect,requiredEffectConfirmed)||
             plan.Engine!=Engine.SqlServer||spec.Sql!=mixedDefault.Sql||
             !MatchesMultiDefaultPhysical(plan,mixedDefault,reviewedSource,reviewedTarget,spec.SqlMultiDefaultAppendEvidenceSha256)||
             spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(mixedDefault.Table.Schema,mixedDefault.Table.Name)||
             !spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged||spec.SqlIntegerDefault is not null||spec.SqlAppendNullable is not null||
             !spec.ExpectedDefinitions.SequenceEqual(mixedDefault.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))||
             spec.SqlMultiDefaultAppendEffects is not { } effectItems||!effectItems.SequenceEqual(mixedDefault.Effects)))
            throw new PlanBlockedException("multi_default_review_evidence","Exact mixed DEFAULT append, complete historical effect review and approvals required.");
        if(SqlServerAdditionalDefaultReview.IsScope(plan)!=(spec.SqlAdditionalDefault is not null)||
            (spec.SqlAdditionalDefault is null)!=(spec.SqlAdditionalDefaultEvidenceSha256 is null)||
            spec.SqlAdditionalDefaultOperation!=spec.SqlAdditionalDefault?.Operation||spec.SqlAdditionalDefaultLiteral!=spec.SqlAdditionalDefault?.Literal||spec.SqlAdditionalDefaultType!=spec.SqlAdditionalDefault?.Type||
            spec.SqlAdditionalDefaultEffectSha256!=spec.SqlAdditionalDefault?.EffectSha256||spec.SqlAdditionalDefaultHistoricalRows!=spec.SqlAdditionalDefault?.HistoricalRows||
            spec.SqlAdditionalDefault is { } additionalDefault&&
            (!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||plan.Engine!=Engine.SqlServer||
             !additionalDefault.Accepts(approvedRequiredEffect,requiredEffectConfirmed)||spec.Sql!=additionalDefault.Sql||
             !MatchesAdditionalDefaultPhysical(plan,additionalDefault,reviewedSource,reviewedTarget,spec.SqlAdditionalDefaultEvidenceSha256)||
             spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(additionalDefault.Table.Schema,additionalDefault.Table.Name)||
             !spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged||spec.ExistingDefault is not null||spec.AddDefault is not null||spec.RequiredDefault is not null||spec.SqlTypedDefault is not null||spec.SqlIntegerDefault is not null||spec.SqlMultiDefaultAppend is not null||
             !spec.ExpectedDefinitions.SequenceEqual(additionalDefault.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))))
            throw new PlanBlockedException("additional_default_review_evidence","Exact native additional native DEFAULT and historical effect approval required.");


        if(SqlServerTypedDefaultReview.IsScope(plan)!=(spec.SqlTypedDefault is not null)||
            (spec.SqlTypedDefault is null)!=(spec.SqlTypedDefaultEvidenceSha256 is null)||
            spec.SqlTypedDefaultOperation!=spec.SqlTypedDefault?.Operation||spec.SqlTypedDefaultLiteral!=spec.SqlTypedDefault?.Literal||
            spec.SqlTypedDefaultEffectSha256!=spec.SqlTypedDefault?.EffectSha256||spec.SqlTypedDefaultHistoricalRows!=spec.SqlTypedDefault?.HistoricalRows||
            spec.SqlTypedDefault is { } typedDefault&&
            (!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||plan.Engine!=Engine.SqlServer||
             !typedDefault.Accepts(approvedRequiredEffect,requiredEffectConfirmed)||spec.Sql!=typedDefault.Sql||
             !MatchesTypedDefaultPhysical(plan,typedDefault,reviewedSource,reviewedTarget,spec.SqlTypedDefaultEvidenceSha256)||
             spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(typedDefault.Table.Schema,typedDefault.Table.Name)||
             !spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged||spec.ExistingDefault is not null||spec.AddDefault is not null||spec.RequiredDefault is not null||
             !spec.ExpectedDefinitions.SequenceEqual(typedDefault.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))))
            throw new PlanBlockedException("typed_default_review_evidence","Exact native typed DEFAULT and historical effect approval required.");

        if(SqlServerIntegerDefaultReview.IsScope(plan)!=(spec.SqlIntegerDefault is not null)||
            (spec.SqlIntegerDefault is null)!=(spec.SqlIntegerDefaultEvidenceSha256 is null)||
            spec.SqlIntegerDefaultOperation!=spec.SqlIntegerDefault?.Operation||spec.SqlIntegerDefaultLiteral!=spec.SqlIntegerDefault?.Literal||
            spec.SqlIntegerDefaultEffectSha256!=spec.SqlIntegerDefault?.EffectSha256||spec.SqlIntegerDefaultHistoricalRows!=spec.SqlIntegerDefault?.HistoricalRows||
            spec.SqlIntegerDefault is { } integerDefault&&
            (!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||plan.Engine!=Engine.SqlServer||
             !integerDefault.Accepts(approvedRequiredEffect,requiredEffectConfirmed)||spec.Sql!=integerDefault.Sql||
             !MatchesIntegerDefaultPhysical(plan,integerDefault,reviewedSource,reviewedTarget,spec.SqlIntegerDefaultEvidenceSha256)||
             spec.Tables.Length!=1||spec.Tables[0]!=new TableRef(integerDefault.Table.Schema,integerDefault.Table.Name)||
             !spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged||spec.ExistingDefault is not null||spec.AddDefault is not null||spec.RequiredDefault is not null||
             !spec.ExpectedDefinitions.SequenceEqual(integerDefault.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))))
            throw new PlanBlockedException("integer_default_review_evidence","Exact native integer DEFAULT and historical effect approval required.");
        if(SqlServerRequiredEmptyAppendReview.IsScope(plan)!=(spec.SqlRequiredEmptyAppend is not null)||
            (spec.SqlRequiredEmptyAppend is null)!=(spec.SqlRequiredEmptyAppendEvidenceSha256 is null)||
            (spec.SqlRequiredEmptyAppend is null)!=(spec.SqlRequiredEmptyAppendHistoricalRows is null)||
            spec.SqlRequiredEmptyAppend is { } emptyAppend&&
            (!emptyAppend.Admitted||plan.Engine!=Engine.SqlServer||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||
             plan.DestructiveAllowed||spec.Sql!=emptyAppend.Sql||
             !MatchesRequiredEmptyAppendPhysical(plan,emptyAppend,reviewedSource,reviewedTarget,spec.SqlRequiredEmptyAppendEvidenceSha256,spec.SqlRequiredEmptyAppendHistoricalRows)||
             !MatchesRequiredEmptyAppendSpec(spec,emptyAppend)))
            throw new PlanBlockedException("required_empty_review","Exact independently reviewed empty required suffix required.");
        if(SqlServerNullableWithValuesReview.IsScope(plan)!=(spec.SqlNullableWithValues is not null)||
            (spec.SqlNullableWithValues is null)!=(spec.SqlNullableWithValuesIntent is null)||
            (spec.SqlNullableWithValues is null)!=(spec.SqlNullableWithValuesEvidenceSha256 is null)||
            (spec.SqlNullableWithValues is null)!=(spec.SqlNullableWithValuesEffectSha256 is null)||
            (spec.SqlNullableWithValues is null)!=(spec.SqlNullableWithValuesHistoricalRows is null)||
            spec.SqlNullableWithValues is { } withValues&&
            (!withValues.Admitted||plan.Engine!=Engine.SqlServer||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||
             !withValues.Accepts(approvedRequiredEffect,requiredEffectConfirmed)||!MatchesNullableWithValuesPhysical(plan,withValues,reviewedSource,reviewedTarget,spec)||
             !MatchesNullableWithValuesSpec(spec,withValues)))
            throw new PlanBlockedException("nullable_with_values_review","Exact explicit historical default intent, count, effect and approval required.");
        if(SqlServerAdditionalRequiredEmptyAppendReview.IsScope(plan)!=(spec.SqlAdditionalRequiredEmptyAppend is not null)||
            (spec.SqlAdditionalRequiredEmptyAppend is null)!=(spec.SqlAdditionalRequiredEmptyAppendEvidenceSha256 is null)||
            (spec.SqlAdditionalRequiredEmptyAppend is null)!=(spec.SqlAdditionalRequiredEmptyAppendHistoricalRows is null)||
            (spec.SqlAdditionalRequiredEmptyAppend is null)!=(spec.SqlAdditionalRequiredEmptyAppendPhysicalEffect is null)||
            spec.SqlAdditionalRequiredEmptyAppend is { } additionalEmptyAppend&&
            (!additionalEmptyAppend.Admitted||plan.Engine!=Engine.SqlServer||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||
             plan.DestructiveAllowed||spec.Sql!=additionalEmptyAppend.Sql||
             !MatchesAdditionalRequiredEmptyAppendPhysical(plan,additionalEmptyAppend,reviewedSource,reviewedTarget,spec.SqlAdditionalRequiredEmptyAppendEvidenceSha256,spec.SqlAdditionalRequiredEmptyAppendHistoricalRows,spec.SqlAdditionalRequiredEmptyAppendPhysicalEffect)||
             !MatchesAdditionalRequiredEmptyAppendSpec(spec,additionalEmptyAppend)))
            throw new PlanBlockedException("additional_required_empty_review","Exact independently reviewed empty required suffix required.");
        if(SqlServerAdditionalAppendReview.IsScope(plan)!=(spec.SqlAdditionalAppend is not null)||
            (spec.SqlAdditionalAppend is null)!=(spec.SqlAdditionalAppendEvidenceSha256 is null)||spec.SqlAdditionalAppend is { } extraAppend&&
            (!extraAppend.Admitted||plan.Engine!=Engine.SqlServer||!requiredReviewed||!requiredBackupConfirmed||!requiredMaintenanceConfirmed||
             spec.Sql!=extraAppend.Sql||!MatchesAdditionalAppendPhysical(plan,extraAppend,reviewedSource,reviewedTarget,spec.SqlAdditionalAppendEvidenceSha256)||
             spec.Tables is not [var extraTable]||extraTable!=new TableRef(extraAppend.Table.Schema,extraAppend.Table.Name)||
             spec.SqlAppendNullable is not null||spec.NullabilityChange||spec.AddDefault is not null||spec.RequiredDefault is not null||
             !spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged||!spec.ExpectedAddedCoverage.IsDefaultOrEmpty||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty||
             !spec.ExpectedDefinitions.SequenceEqual(extraAppend.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))))
            throw new PlanBlockedException("additional_append_review","Exact independently reviewed additional native nullable suffix required.");
        if(SqlServerAppendNullableReview.IsScope(plan)!=(spec.SqlAppendNullable is not null)||
            (spec.SqlAppendNullable is null)!=(spec.SqlAppendNullableEvidenceSha256 is null)||spec.SqlAppendNullable is { } append&&
            (!SqlServerAppendNullableColumns.NativeGatePassed||plan.Engine!=Engine.SqlServer||spec.Sql!=append.Sql||spec.SqlAppendNullableEvidenceSha256!=append.EvidenceSha256||
             spec.Tables is not [var appendTable]||appendTable!=new TableRef(append.Table.Schema,append.Table.Name)||!append.MatchesFreshPlan(plan)||
             !spec.RequireUnselectedCatalogUnchanged||!spec.RequireCoverageUnchanged||!spec.ExpectedAddedCoverage.IsDefaultOrEmpty||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty||
             !spec.ExpectedDefinitions.SequenceEqual(append.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))))
            throw new PlanBlockedException("append_nullable_review_evidence","Ordered append requires exact independently reviewed execution.");
        if(SqlServerVariableTableCreate.IsScope(plan)!=(spec.SqlVariableTable is not null)||
            (spec.SqlVariableTable is null)!=(spec.SqlVariableTableEvidenceSha256 is null)||spec.SqlVariableTable is { } variable&&
            (!SqlServerVariableTableCreate.NativeGatePassed||plan.Engine!=Engine.SqlServer||spec.Sql!=variable.Sql||spec.SqlVariableTableEvidenceSha256!=variable.EvidenceSha256||
             spec.Tables.Length!=0||plan.Changes.Length!=1||plan.Changes[0].Key!=variable.Table||!variable.MatchesFreshPlan(plan)||
             !spec.RequireUnselectedCatalogUnchanged||spec.RequireCoverageUnchanged||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty||
             !spec.ExpectedDefinitions.SequenceEqual(variable.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))||
             !spec.ExpectedAddedCoverage.SequenceEqual(variable.ExpectedCoverage)))
            throw new PlanBlockedException("variable_table_review_evidence","Variable CREATE requires exact scoped native evidence.");
        if(SqlServerCompoundTableCreate.IsScope(plan)!=(spec.CompoundTable is not null)||
            (spec.CompoundTable is null)!=(spec.CompoundTableEvidenceSha256 is null)||spec.CompoundTable is { } compound&&
            (!SqlServerCompoundTableCreate.NativeGatePassed||plan.Engine!=Engine.SqlServer||spec.Sql!=compound.Sql||spec.CompoundTableEvidenceSha256!=compound.EvidenceSha256||
             spec.Tables.Length!=0||plan.Changes.Length!=1||plan.Changes[0].Key!=compound.Table||!compound.MatchesFreshPlan(plan)||
             !spec.RequireUnselectedCatalogUnchanged||spec.RequireCoverageUnchanged||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty||
             !spec.ExpectedDefinitions.SequenceEqual(compound.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)))||
             !spec.ExpectedAddedCoverage.SequenceEqual(compound.ExpectedCoverage)))
            throw new PlanBlockedException("compound_create_review_evidence","Compound CREATE requires its exact typed native review and namespace/catalog evidence");
        var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint){HistoricalDefaultIntent=plan.HistoricalDefaultIntent};
        var fresh=await ApplyPreflight.Read(()=>explicitAcl is not null?DdlExplicitAcl.Rebuild(adapter,source,target,request,token):sqlFill is not null?DdlSqlFill.Rebuild(adapter,source,target,request,token):spec.SqlNativeFill is not null?DdlNativeFill.Rebuild(adapter,source,target,request,token):fill is not null?DdlFill.Rebuild(adapter,source,target,request,token):spec.ExistingRowsDefaultEffect is not null?DdlAddDefaultPreview.RebuildApproved(plan,adapter,source,target,request,token):adapter.ExportAsync(source,target,request,token));if(fresh.PlanSha256!=plan.PlanSha256)throw new PlanBlockedException("stale_plan","Revalidated DDL plan differs from reviewed plan");
        if(addJournal is not null&&!addJournal.MatchesFreshPlan(fresh))throw new PlanBlockedException("pg_add_default_review","Fresh ADD DEFAULT plan differs from reviewed writer protection.");
        if(SqlServerAdapter.IsSchemaCompositionManualReview(fresh)!=(spec.SchemaComposition is not null)||
            spec.SchemaComposition is { } freshComposition&&!freshComposition.MatchesFreshPlan(fresh))
            throw new PlanBlockedException("composition_stale_review","Fresh composed schema evidence differs from the original review.");
        if(PostgreSqlAdapter.IsDateCreateScope(plan)!=(spec.PgDateCreate is not null)||PostgreSqlAdapter.IsDateCreateScope(fresh)!=(spec.PgDateCreate is not null)||
            (spec.PgDateCreate is null)!=(spec.PgDateProtectionSha256 is null))
            throw new PlanBlockedException("pg_date_create_scope","Date DEFAULT creation requires its dedicated reviewed execution.");
        if(spec.PgDateCreate is { } pgDate)
        {
            var expected=DateCreateSpec(pgDate);
            if(!pgDate.MatchesPlan(plan)||!pgDate.MatchesPlan(fresh)||!pgDate.MatchesProtection(DatePhysical(reviewedSource),DatePhysical(reviewedTarget),spec.PgDateProtectionSha256)||
                spec with {Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions,ExpectedAddedCoverage=expected.ExpectedAddedCoverage}!=expected||
                !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions)||
                !spec.ExpectedAddedCoverage.SequenceEqual(expected.ExpectedAddedCoverage))
                throw new PlanBlockedException("pg_date_create_spec","Reviewed date DEFAULT creation execution differs.");
        }
        PostgreSqlAdapter.VarcharExecution? varchar=null;
        if(PostgreSqlAdapter.IsVarcharReview(plan)||PostgreSqlAdapter.IsVarcharReview(fresh))
        {
            varchar=PostgreSqlAdapter.VarcharExecution.Bind(plan);
            var expected=VarcharSpec(PostgreSqlAdapter.VarcharExecution.Bind(fresh));
            if(spec with {Tables=expected.Tables,ExpectedDefinitions=expected.ExpectedDefinitions}!=expected||
               !spec.Tables.SequenceEqual(expected.Tables)||!spec.ExpectedDefinitions.SequenceEqual(expected.ExpectedDefinitions))
                throw new PlanBlockedException("pg_varchar_spec","Reviewed VARCHAR execution differs.");
        }
        if(PostgreSqlAdapter.IsCompoundManualReview(fresh)!=(spec.PgCompoundCreate is not null)||
            spec.PgCompoundCreate is { } freshPgCompound&&!freshPgCompound.MatchesFreshPlan(fresh))
            throw new PlanBlockedException("pg_compound_create_review","Fresh compound review differs from approved native evidence.");
        if(spec.PgSingleTableSchema is not null&&!spec.PgSingleTableSchema.MatchesFreshPlan(fresh))throw new PlanBlockedException("pg_schema_table_review","Fresh populated schema review differs from approved native evidence.");
        if(spec.PgLiteralTable is not null&&!spec.PgLiteralTable.MatchesPlan(fresh))throw new PlanBlockedException("pg_literal_table_review","Fresh ordinary table plan differs from review.");
        if(spec.TableCreate is not null&&!spec.TableCreate.MatchesFreshPlan(fresh))throw new PlanBlockedException("table_create_review","Fresh CREATE plan differs from review");
        if(SqlServerNativeFillReview.IsScope(fresh)!=(spec.SqlNativeFill is not null)||
            spec.SqlNativeFill is { } freshFill&&!freshFill.MatchesPlan(fresh))
            throw new PlanBlockedException("native_existing_fill_stale","Fresh native fill effect, identities or historical rows differ from approval.");
        if(SqlServerNativeNullabilityReview.IsScope(fresh)!=(spec.SqlNativeNullability is not null)||
            spec.SqlNativeNullability is { } freshNull&&!freshNull.MatchesPlan(fresh))
            throw new PlanBlockedException("native_direct_nullability_stale","Fresh direct nullability evidence differs from review.");
        if(SqlServerNativeWideningReview.IsScope(fresh)!=(spec.SqlNativeWidening is not null)||
            spec.SqlNativeWidening is { } freshNativeWidening&&!freshNativeWidening.MatchesPlan(fresh))
            throw new PlanBlockedException("native_widen_stale_review","Fresh typed native widening evidence differs from the exact reviewed plan.");
        if(spec.Widening is not null&&!spec.Widening.MatchesFreshPlan(fresh))throw new PlanBlockedException("widening_review_evidence","Fresh widening evidence differs from the reviewed scope");
        if(spec.ClusteredPrimaryKey is not null&&!spec.ClusteredPrimaryKey.MatchesFreshPlan(fresh))throw new PlanBlockedException("clustered_review_evidence","Fresh clustered key evidence differs from review");
        if(spec.NamedCheckTable is not null&&!spec.NamedCheckTable.MatchesFreshPlan(fresh))throw new PlanBlockedException("create_check_review_evidence","Fresh CHECK table evidence differs from review");
        if(SqlServerMixedMaxSuffixReview.IsScope(fresh)!=(spec.SqlMixedMaxSuffix is not null)||
            spec.SqlMixedMaxSuffix is {} freshMixedMax&&!freshMixedMax.MatchesPlan(fresh))
            throw new PlanBlockedException("mixed_max_stale_review","Fresh complete mixed native suffix or row effect changed; recompare.");
        if(SqlServerMixedAdditionalSuffixReview.IsScope(fresh)!=(spec.SqlMixedAdditionalSuffix is not null)||
            spec.SqlMixedAdditionalSuffix is {} freshMixedExtra&&!freshMixedExtra.MatchesPlan(fresh))
            throw new PlanBlockedException("mixed_extra_stale_review","Fresh complete mixed native suffix or row effect changed; recompare.");
        if(SqlServerMultiDefaultAppendReview.IsScope(fresh)!=(spec.SqlMultiDefaultAppend is not null)||
            spec.SqlMultiDefaultAppend is { } freshMixed&&!freshMixed.MatchesPlan(fresh))
            throw new PlanBlockedException("multi_default_stale_review","Fresh mixed DEFAULT append metadata, historical rows or physical evidence differs from review.");
        if(SqlServerAdditionalDefaultReview.IsScope(fresh)!=(spec.SqlAdditionalDefault is not null)||
            spec.SqlAdditionalDefault is { } freshAdditional&&!freshAdditional.MatchesPlan(fresh))
            throw new PlanBlockedException("additional_default_stale_review","Fresh native additional native DEFAULT, historical rows or physical evidence differs from review.");


        if(SqlServerTypedDefaultReview.IsScope(fresh)!=(spec.SqlTypedDefault is not null)||
            spec.SqlTypedDefault is { } freshTyped&&!freshTyped.MatchesPlan(fresh))
            throw new PlanBlockedException("typed_default_stale_review","Fresh native typed DEFAULT, historical rows or physical evidence differs from review.");

        if(SqlServerIntegerDefaultReview.IsScope(fresh)!=(spec.SqlIntegerDefault is not null)||
            spec.SqlIntegerDefault is { } freshInteger&&!freshInteger.MatchesPlan(fresh))
            throw new PlanBlockedException("integer_default_stale_review","Fresh native integer DEFAULT, historical rows or physical evidence differs from review.");
        if(SqlServerRequiredEmptyAppendReview.IsScope(fresh)!=(spec.SqlRequiredEmptyAppend is not null)||spec.SqlRequiredEmptyAppend is { } freshEmpty&&!freshEmpty.MatchesFreshPlan(fresh))
            throw new PlanBlockedException("required_empty_stale","Fresh exact empty target evidence differs; recompare.");
        if(SqlServerNullableWithValuesReview.IsScope(fresh)!=(spec.SqlNullableWithValues is not null)||
            spec.SqlNullableWithValues is { } freshWithValues&&!freshWithValues.MatchesFreshPlan(fresh))
            throw new PlanBlockedException("nullable_with_values_stale","Fresh explicit historical fill review differs; recompare.");
        if(SqlServerAdditionalRequiredEmptyAppendReview.IsScope(fresh)!=(spec.SqlAdditionalRequiredEmptyAppend is not null)||spec.SqlAdditionalRequiredEmptyAppend is { } freshAdditionalEmpty&&!freshAdditionalEmpty.MatchesFreshPlan(fresh))
            throw new PlanBlockedException("additional_required_empty_stale","Fresh exact empty target evidence differs; recompare.");
        if(SqlServerAdditionalAppendReview.IsScope(fresh)!=(spec.SqlAdditionalAppend is not null)||spec.SqlAdditionalAppend is { } freshExtra&&!freshExtra.MatchesFreshPlan(fresh))
            throw new PlanBlockedException("additional_append_stale","Fresh additional native nullable append rows, metadata or identity differ from review.");
        if(SqlServerAppendNullableReview.IsScope(fresh)!=(spec.SqlAppendNullable is not null)||spec.SqlAppendNullable is { } freshAppend&&!freshAppend.MatchesFreshPlan(fresh))
            throw new PlanBlockedException("append_nullable_stale_review","Fresh ordered append evidence differs from the reviewed plan.");
        if(SqlServerVariableTableCreate.IsScope(fresh)!=(spec.SqlVariableTable is not null)||spec.SqlVariableTable is { } freshVariable&&!freshVariable.MatchesFreshPlan(fresh))
            throw new PlanBlockedException("variable_table_stale_review","Fresh variable table evidence differs from reviewed scope.");
        if(SqlServerCompoundTableCreate.IsScope(fresh)!=(spec.CompoundTable is not null)||spec.CompoundTable is { } freshCompound&&!freshCompound.MatchesFreshPlan(fresh))
            throw new PlanBlockedException("compound_create_review_evidence","Fresh compound table evidence differs from review");
        var sa=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));var tb=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));if(sa!=reviewedSource||tb!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review");
        DatabaseGuard.Check(sa,tb,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));var principal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));await using var session=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token,write:true));
        if(session.Identity!=plan.TargetEndpoint)throw new PlanBlockedException("destination_identity","Writer endpoint must match reviewed destination");
        SqlServerTableCreateExecution.Witness? tableCreateWitness=null;
        SqlServerNamedCheckTableExecution.Witness? namedCheckWitness=null;
        SqlServerNativeFillExecution.Witness? nativeFillWitness=null;
        SqlServerNativeNullabilityExecution.Witness? nativeNullabilityWitness=null;
        SqlServerNativeWideningWriter.Witness? nativeWidenWitness=null;
        SqlServerMixedAdditionalSuffixNative.Witness? mixedMaxWitness=null;
        SqlServerMixedAdditionalSuffixNative.Witness? mixedExtraWitness=null;
        SqlServerMultiDefaultAppend.Witness? mixedDefaultWitness=null;
        SqlServerAdditionalDefaultExecution.Witness? additionalDefaultWitness=null;
        SqlServerTypedDefaultExecution.Witness? typedDefaultWitness=null;
        SqlServerIntegerDefaultExecution.Witness? integerDefaultWitness=null;
        SqlServerAdditionalNullableAppendNative.Witness? additionalAppendWitness=null;
        SqlServerRequiredEmptyAppend.Witness? requiredEmptyWitness=null;
        SqlServerAdditionalRequiredEmptyAppend.Witness? additionalRequiredEmptyWitness=null;
        SqlServerNullableWithValuesClosed.Witness? withValuesWitness=null;
        SqlServerAppendNullableColumns.Witness? appendWitness=null;
        SqlServerVariableTableCreate.Witness? variableWitness=null;
        SqlServerCompoundTableCreate.Witness? compoundWitness=null;
        SqlServerSchemaCompositionClosedReview.Witness? compositionWitness=null;
        SqlServerSchemaCompositionClosedReview.Ledger? compositionLedger=null;
        SqlServerAddRequiredDefaultExecution.Witness? requiredDefaultWitness=null;
        bool sent=false;var completion=new TransactionCompletion();string stage="locks";long? addDefaultRows=null;string? removalRows=null;string? dateDefaultRows=null;string? absDefaultRows=null;string? moduloCheckRows=null;
        try {
            // Establish the actual physical destination and principal before
            // taking exclusive table locks, not only before executing DDL.
            await session.PrepareWrite(token);
            DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
            if(await session.ActualPrincipal(token)!=principal)throw new PlanBlockedException("principal_changed","Writer login changed before execution");
            // Verify the actual writer sees all database and server trigger
            // metadata, then reject enabled triggers before executing DDL.
            await session.CheckDdlTriggerSafety(token);
            var effectivePrincipal=await session.ActualDatabasePrincipal(token);
            if(string.IsNullOrWhiteSpace(effectivePrincipal))throw new PlanBlockedException("principal_unavailable","Cannot establish effective database user");
            // Preserve SQL Server database-user ownership, and additionally
            // require the PostgreSQL session login to equal its effective
            // owner. Neither path switches roles or grants privileges.
            if(spec.RequiredDatabasePrincipal is { } owner&&(effectivePrincipal!=owner||session.Engine==Engine.PostgreSql&&principal!=owner))
                throw new PlanBlockedException(session.Engine==Engine.PostgreSql?(plan.Changes.All(c=>c.Key.Kind==ObjectKind.Index)?"index_owner":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Schema)?"schema_owner":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint)?(spec.PrimaryKeyConstraint?"primary_key_owner":spec.UniqueConstraint?"unique_owner":spec.ForeignKeyConstraint?"fk_owner":"check_owner"):plan.Changes.All(c=>c.Key.Kind==ObjectKind.Column)?(spec.NullabilityChange?"nullability_owner":"default_owner"):plan.Changes.Any(c=>c.Key.Kind==ObjectKind.View)?"view_owner":"enum_owner"):"schema_owner",session.Engine==Engine.PostgreSql?"The distinct destination writer and effective principal must be the reviewed object owner":"Existing writer must already be the observed schema owner");
            if(spec.RequiredDefault is { } requiredWriter)await requiredWriter.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            if(spec.AddDefault is { } addWriter)await addWriter.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            if(spec.ExistingDefault is { } defaultWriter)await defaultWriter.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            if(spec.ModuloCheck is { } moduloCheckWriter)await moduloCheckWriter.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            if(spec.RemoveDefault is { } removalWriter)await removalWriter.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            if(spec.DateDefault is { } dateDefaultWriter)await dateDefaultWriter.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);

            if(spec.AbsDefault is { } absDefaultWriter)await absDefaultWriter.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            PostgreSqlAddDefaultCatalogWitness? addDefaultWitness=null;
            AddDefaultRows? pgAddDefaultRows=null;
            if(spec.ExistingRowsDefaultEffect is { } reviewedEffect)
            {
                stage="default_history_baseline";
                if(spec.RequiredDatabasePrincipal is not { } addOwner||spec.AddDefaultHistory is not { } addProof||spec.AddDefaultRelations is not { } addRelations||
                    PostgreSqlAdapter.PrepareAddDefaultHistoryProof(addProof.Source,addProof.Target,reviewedEffect.Column,reviewedEffect.Literal,addOwner) is null)
                    throw new PlanBlockedException("default_history_unavailable","Approved ADD DEFAULT history and owner unavailable");
                await using var baseline=await DataSession.Open(writer,true,token);
                DatabaseGuard.Check(sa,tb,await baseline.ActualIdentity(token));
                if(await baseline.ActualPrincipal(token)!=principal||await baseline.ActualDatabasePrincipal(token)!=effectivePrincipal||
                    await DdlAddDefaultPreview.ObserveRelation(baseline,reviewedEffect.Table,token)!=addRelations.Target||
                    !PostgreSqlAdapter.SameAddDefaultHistory(await AddHistory(baseline,reviewedEffect,token),addProof.Target))
                    throw new PlanBlockedException("stale_default_history","Writer baseline differs from reviewed history");
                if(addJournal is null)
                {
                    addDefaultWitness=await PostgreSqlAdapter.CaptureAddDefaultCatalogWitness((NpgsqlConnection)baseline.Connection,(NpgsqlTransaction)baseline.Transaction,token);
                    if(addDefaultWitness.Catalog.Fingerprint!=plan.TargetFingerprint)throw new PlanBlockedException("stale_catalog","Writer baseline full catalog differs from reviewed destination");
                }
                else await addJournal.CaptureOwnerBaseline((NpgsqlConnection)baseline.Connection,(NpgsqlTransaction)baseline.Transaction,token);
            }
            stage="locks";
            foreach(var t in spec.Tables)await session.LockTable(t,token);
            if(spec.Tables.Length!=0)
            {
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||spec.RequiredDatabasePrincipal is { } lockedOwner&&await session.ActualDatabasePrincipal(token)!=lockedOwner)
                    throw new PlanBlockedException("principal_changed","Writer identity changed while acquiring locks");
                await session.CheckDdlTriggerSafety(token);
            }
            stage="catalog_pre";var current=await Catalog(session,token);if(current.Fingerprint!=plan.TargetFingerprint)throw new PlanBlockedException("stale_catalog","Destination catalog changed inside write transaction");
            SqlServerAdapter.NullabilityPermissionEvidence? permissionTargets = null;
            if (plan.Engine == Engine.SqlServer && spec.NullabilityChange)
                permissionTargets = await SqlServerAdapter.ObserveNullabilityPermissions(
                    (SqlConnection)session.Connection, (SqlTransaction)session.Transaction, current, token);
            if(spec.ExistingRowsDefaultEffect is { } effect)
            {
                stage="default_history_pre";
                if(await DdlAddDefaultPreview.ObserveRelation(session,effect.Table,token)!=spec.AddDefaultRelations!.Target||!PostgreSqlAdapter.SameAddDefaultHistory(await AddHistory(session,effect,token),spec.AddDefaultHistory!.Target))
                    throw new PlanBlockedException("stale_default_history","Reviewed destination history changed inside write transaction");
                stage="default_rows_pre";pgAddDefaultRows=await ReadAddDefaultRows(session,effect,spec.AddDefaultHistory!,false,token);
            }
            stage="source_pre";await using(var read=await DataSession.Open(source,true,token))
            {
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before apply");
                var sourceCurrent=await Catalog(read,token);
                if(sourceCurrent.Fingerprint!=plan.SourceFingerprint)throw new PlanBlockedException("stale_source","Source catalog changed before apply");
                if(spec.RequiredDefault is { } required)
                {
                    stage="required_default_pre";
                    if(!MatchesRequiredDefaultExecution(plan,spec,required.ExistingRowsEffect)||
                       !MatchesRequiredDefaultExecution(fresh,spec,required.ExistingRowsEffect))
                        throw new PlanBlockedException("required_default_review","The required DEFAULT execution, effect or evidence differs from review.");
                    await required.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    requiredDefaultWitness=await required.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.AddDefault is { } addition)
                {
                    stage="add_default_pre";await addition.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    addDefaultRows=await addition.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    if(addition.SqlSha256!=ModelJson.Hash(spec.Sql))throw new PlanBlockedException("add_default_review","Approved ADD DEFAULT command differs from reviewed SQL");
                }
                if(spec.ExistingRowsDefaultEffect is { } sourceEffect&&
                    (await DdlAddDefaultPreview.ObserveRelation(read,sourceEffect.Table,token)!=spec.AddDefaultRelations!.Source||!PostgreSqlAdapter.SameAddDefaultHistory(await AddHistory(read,sourceEffect,token),spec.AddDefaultHistory!.Source)))
                    throw new PlanBlockedException("stale_default_history","Reviewed source history changed before ADD DEFAULT");
                if(spec.ExistingDefault is { } replacement)
                {
                    stage="default_pre";
                    await replacement.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    await replacement.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    if(spec.Sql!=replacement.Sql||replacement.SqlSha256!=ModelJson.Hash(spec.Sql))throw new PlanBlockedException("default_review","Approved DEFAULT command pair differs from the review");
                }
                if(spec.RemoveDefault is { } remove)
                {
                    stage="remove_default_pre";
                    await remove.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    if(spec.Sql!=remove.Sql||remove.SqlSha256!=ModelJson.Hash(spec.Sql))throw new PlanBlockedException("remove_default_review","Approved SQL differs from reviewed removal.");
                    removalRows=await remove.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.PgSingleTableSchema is { } pgSchemaTable)
                {
                    stage="pg_schema_table_pre";
                    await pgSchemaTable.VerifyBefore((NpgsqlConnection)read.Connection,(NpgsqlTransaction)read.Transaction,
                        (NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);
                }
                if(spec.PgLiteralTable is { } literalCreate)
                {
                    stage="pg_literal_table_pre";
                    await literalCreate.VerifyBefore((NpgsqlConnection)read.Connection,(NpgsqlTransaction)read.Transaction,
                        (NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,sourceCurrent,current,token);
                }
                if(spec.IdentityCreate is { } idCreate)
                {
                    stage="pg_identity_create_pre";
                    await idCreate.VerifyBefore((NpgsqlConnection)read.Connection,(NpgsqlTransaction)read.Transaction,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);
                }
                if(spec.SqlNativeNullability is { } nativeNullability)
                {
                    stage="native_direct_nullability_pre";
                    nativeNullabilityWitness=await nativeNullability.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token,physicalRewriteConfirmed);
                }
                if(spec.SqlNativeWidening is { } nativeWiden)
                {
                    stage="native_widen_pre";
                    nativeWidenWitness=await nativeWiden.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,physicalRewriteConfirmed,token);
                }
                if(spec.SqlMixedMaxSuffix is { } nativeMixedMax)
                {
                    stage="mixed_max_native_pre";
                    mixedMaxWitness=await nativeMixedMax.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,approvedRequiredEffect,requiredEffectConfirmed,physicalRewriteConfirmed,token);
                }
                if(spec.SqlMixedAdditionalSuffix is { } nativeMixedExtra)
                {
                    stage="mixed_extra_native_pre";
                    mixedExtraWitness=await nativeMixedExtra.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,approvedRequiredEffect,requiredEffectConfirmed,token);
                }
                if(spec.SqlMultiDefaultAppend is { } nativeMixed)
                {
                    stage="multi_default_native_pre";
                    mixedDefaultWitness=await nativeMixed.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,approvedRequiredEffect,requiredEffectConfirmed,token);
                }
                if(spec.SqlAdditionalDefault is { } nativeAdditional)
                {
                    stage="additional_default_native_pre";
                    additionalDefaultWitness=await nativeAdditional.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,approvedRequiredEffect,requiredEffectConfirmed,token);
                }


                if(spec.SqlTypedDefault is { } nativeTyped)
                {
                    stage="typed_default_native_pre";
                    typedDefaultWitness=await nativeTyped.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,approvedRequiredEffect,requiredEffectConfirmed,token);
                }

                if(spec.SqlIntegerDefault is { } nativeInteger)
                {
                    stage="integer_default_native_pre";
                    integerDefaultWitness=await nativeInteger.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,approvedRequiredEffect,requiredEffectConfirmed,token);
                }
                if(spec.SqlRequiredEmptyAppend is { } requiredEmpty)
                {
                    stage="required_empty_native_pre";
                    requiredEmptyWitness=await requiredEmpty.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.SqlNullableWithValues is { } withValuesPre)
                {
                    stage="nullable_with_values_native_pre";
                    withValuesWitness=await withValuesPre.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,approvedRequiredEffect,requiredEffectConfirmed,token);
                }
                if(spec.SqlAdditionalRequiredEmptyAppend is { } additionalRequiredEmpty)
                {
                    stage="additional_required_empty_native_pre";
                    additionalRequiredEmptyWitness=await additionalRequiredEmpty.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.SqlAdditionalAppend is { } additionalAppend)
                {
                    stage="additional_append_native_pre";
                    additionalAppendWitness=await additionalAppend.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.SqlAppendNullable is { } appendCreate)
                {
                    stage="append_nullable_pre";
                    appendWitness=await appendCreate.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.SqlVariableTable is { } variableCreate)
                {
                    stage="variable_table_pre";
                    variableWitness=await variableCreate.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.CompoundTable is { } compoundCreate)
                {
                    stage="compound_create_pre";
                    compoundWitness=await compoundCreate.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.TableCreate is { } create)
                {
                    stage="table_create_pre";
                    await create.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    tableCreateWitness=await create.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.DateDefault is { } addDateDefault)
                {
                    stage="date_default_pre";
                    await addDateDefault.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    if(spec.Sql!=addDateDefault.Sql||addDateDefault.SqlSha256!=ModelJson.Hash(spec.Sql))throw new PlanBlockedException("date_default_review","Approved SQL differs from the reviewed DEFAULT.");
                    dateDefaultRows=await addDateDefault.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.AbsDefault is { } addAbsDefault)
                {
                    stage="abs_default_pre";
                    await addAbsDefault.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    if(spec.Sql!=addAbsDefault.Sql||addAbsDefault.SqlSha256!=ModelJson.Hash(spec.Sql))throw new PlanBlockedException("abs_default_review","Approved SQL differs from the reviewed DEFAULT.");
                    absDefaultRows=await addAbsDefault.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.ModuloCheck is { } addModuloCheck)
                {
                    stage="modulo_check_pre";
                    await addModuloCheck.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    if(spec.Sql!=addModuloCheck.Sql||addModuloCheck.SqlSha256!=ModelJson.Hash(spec.Sql))throw new PlanBlockedException("modulo_check_review","Approved SQL differs from the reviewed CHECK.");
                    moduloCheckRows=await addModuloCheck.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                if(spec.Widening is not null)await spec.Widening.CheckSource((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,token);
                if(spec.ClusteredPrimaryKey is not null)await spec.ClusteredPrimaryKey.CheckSource((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,token);
                if(spec.NamedCheckTable is { } namedCheck)
                {
                    stage="create_check_pre";
                    namedCheckWitness=await namedCheck.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
            }
            if(spec.Widening is not null){stage="widening_statistics_pre";await spec.Widening.CheckWriterBefore((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);}
            if(spec.ClusteredPrimaryKey is not null){stage="clustered_heap_pre";await spec.ClusteredPrimaryKey.CheckWriterBefore((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);}
            if(spec.SqlServerNullabilityTightening){stage="nullability_permission_pre";await CheckSqlServerTighteningPermission(session,spec,token);}
            stage="dbo_schema_pre";await CheckSqlServerDboSchemaWriter(session,plan,spec,token);
            stage="ddl_trigger_pre";await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,spec.PrimaryKeyConstraint);
            if(spec.ExistingRowsDefaultEffect is { } currentEffect)
            {
                stage="default_history_current";
                if(addJournal is null)
                {
                    if(addDefaultWitness is null)throw new PlanBlockedException("default_history_unavailable","Global catalog witness unavailable");
                    await RequireFreshAddDefaultWitness(writer,sa,tb,principal,effectivePrincipal,addDefaultWitness,currentEffect,spec.AddDefaultHistory!,spec.AddDefaultRelations!,token);
                }
                else
                {
                    await RequireFreshAddDefaultJournalOwner(writer,sa,tb,principal,effectivePrincipal,addJournal,token);
                    await addJournal.Verify(false,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);
                }
            }
            if(spec.PgSingleTableSchema is { } currentSchemaTable)
            {
                stage="pg_schema_table_current_before";await RequireCurrentSingleTableSchemaTarget(currentSchemaTable,writer,sa,tb,principal,effectivePrincipal,token);
            }
            if(spec.PgCompoundCreate is { } pgCompoundBefore){stage="pg_compound_create_pre";await pgCompoundBefore.Verify(false,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);}
            if(spec.PgDefaultWriterProtection is { } defaultBefore){stage="pg_default_writer_pre";await defaultBefore.Verify(false,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);}
            if(spec.PgDateCreate is { } dateBefore){stage="pg_date_create_pre";await dateBefore.Verify(false,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);}
            if(varchar is not null){stage="pg_varchar_pre";await varchar.Verify(false,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);}
            int? filled = null;
            if (fill is not null)
            {
                stage="pg_fill_pre";
                await DdlFill.Boundary(fill,source,target,session,sa,tb,null,token);
                stage="pg_fill_update";token.ThrowIfCancellationRequested();sent=true;
                filled=await session.ExecuteApproved(fill.Update,[],token);
                if (filled != fill.Affected) throw new PlanBlockedException("pg_fill_count","Updated row count differs from review.");
            }
            if(sqlFill is not null)
            {
                stage="sql_fill_pre";
                await DdlSqlFill.Boundary(sqlFill,source,session,sa,tb,null,token);
                stage="sql_fill_update";token.ThrowIfCancellationRequested();sent=true;
                filled=await session.ExecuteApproved(sqlFill.Update,[],token);
                if(filled!=sqlFill.Affected)throw new PlanBlockedException("sql_fill_count","Updated row count differs from review.");
            }
            if(explicitAcl is not null){stage="explicit_acl_pre";await DdlExplicitAcl.Boundary(explicitAcl,source,target,session,sa,tb,false,token);}
            if(spec.SchemaComposition is { } typedComposition)
            {
                stage="composition_pre";
                compositionWitness=await typedComposition.VerifyBefore(source,target,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                compositionLedger=typedComposition.BeginLedger(compositionWitness);
                foreach(var _ in typedComposition.Batches)
                {
                    stage="composition_boundary";
                    DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                    if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                        throw new PlanBlockedException("principal_changed","Writer principal changed between composed schema batches.");
                    await typedComposition.CheckBoundary(compositionWitness,compositionLedger,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                    var command=compositionLedger.Next();
                    stage="composition_batch";token.ThrowIfCancellationRequested();sent=true;
                    // CREATE SCHEMA is necessarily its own batch. Every other
                    // typed statement is dispatched separately in dependency
                    // order; never run the preview or a concatenated script.
                    await session.ExecuteApproved(command.Sql,[],token);
                    compositionLedger.Confirm(command);
                }
                compositionLedger.RequireComplete(typedComposition,compositionWitness);
            }
            else if(spec.SqlIntegerDefault is { } integerCommands)
            {
                if(integerDefaultWitness is null||integerCommands.Commands.IsDefaultOrEmpty||string.Join("\n",integerCommands.Commands)!=spec.Sql)
                    throw new PlanBlockedException("integer_default_native_commands","Exact approved integer DEFAULT commands missing.");
                foreach(var command in integerCommands.Commands)
                {
                    stage="integer_default_native_boundary";
                    DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                    if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                        throw new PlanBlockedException("principal_changed","Writer changed between native DEFAULT commands.");
                    await using var read=await DataSession.Open(source,true,token);
                    if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before native DEFAULT command.");
                    await read.CheckDdlTriggerSafety(token);
                    await integerCommands.CheckBoundary(integerDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                    stage="integer_default_native_command";token.ThrowIfCancellationRequested();sent=true;
                    await session.ExecuteApproved(command,[],token);
                }
            }
            else if(spec.SqlNativeFill is { } nativeFillCommand)
            {
                stage="native_existing_fill_pre";
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer changed before historical fill.");
                await using(var read=await DataSession.Open(source,true,token))
                {
                    if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source changed before historical fill.");
                    await read.CheckDdlTriggerSafety(token);
                    nativeFillWitness=await nativeFillCommand.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,approvedRequiredEffect,requiredEffectConfirmed,token,physicalRewriteConfirmed);
                }
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                stage="native_existing_fill_update";token.ThrowIfCancellationRequested();sent=true;
                filled=await session.ExecuteApproved(nativeFillCommand.Update,[],token);
                if(filled!=nativeFillCommand.NullCount)throw new PlanBlockedException("native_existing_fill_count","Historical fill count differs from approval.");
                await using(var read=await DataSession.Open(source,true,token))
                {
                    if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source changed between fill and tightening.");
                    await read.CheckDdlTriggerSafety(token);
                    await nativeFillCommand.VerifyUpdated(nativeFillWitness,filled.Value,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                        (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                }
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer changed between fill and tightening.");
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                stage="native_existing_fill_tighten";token.ThrowIfCancellationRequested();
                await session.ExecuteApproved(nativeFillCommand.Tighten,[],token);
            }
            else if(spec.SqlNativeNullability is { } nullabilityCommand)
            {
                stage="native_direct_nullability_boundary";
                if(nativeNullabilityWitness is null)throw new PlanBlockedException("native_direct_nullability_witness","Exact native nullability witness unavailable.");
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer changed before direct nullability command.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before direct nullability command.");
                await read.CheckDdlTriggerSafety(token);
                await nullabilityCommand.CheckBoundary(nativeNullabilityWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                stage="native_direct_nullability_command";token.ThrowIfCancellationRequested();sent=true;
                await session.ExecuteApproved(nullabilityCommand.Sql,[],token);
            }
            else if(spec.SqlRequiredEmptyAppend is { } requiredEmptyCommand)
            {
                stage="required_empty_native_boundary";
                if(requiredEmptyWitness is null)throw new PlanBlockedException("required_empty_witness","Exact locked zero-row witness required.");
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer changed before required empty append.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before required empty append.");
                await read.CheckDdlTriggerSafety(token);
                var sql=await requiredEmptyCommand.BeginDispatch(requiredEmptyWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                if(sql!=spec.Sql)throw new PlanBlockedException("required_empty_command","Exact reviewed required ADD differs.");
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                stage="required_empty_native_command";token.ThrowIfCancellationRequested();
                sent=true;await session.ExecuteApproved(sql,[],token);
            }
            else if(spec.SqlNullableWithValues is { } withValuesCommand)
            {
                stage="nullable_with_values_native_boundary";
                if(withValuesWitness is null)throw new PlanBlockedException("nullable_with_values_witness","Exact locked historical fill witness required.");
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer changed before explicit nullable WITH VALUES.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before explicit nullable WITH VALUES.");
                await read.CheckDdlTriggerSafety(token);
                var sql=await withValuesCommand.BeginDispatch(withValuesWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                if(sql!=spec.Sql)throw new PlanBlockedException("nullable_with_values_command","Exact reviewed WITH VALUES command differs.");
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                stage="nullable_with_values_native_command";token.ThrowIfCancellationRequested();sent=true;
                await session.ExecuteApproved(sql,[],token);
            }
            else if(spec.SqlMixedMaxSuffix is { } mixedMaxCommand)
            {
                stage="mixed_max_native_boundary";
                if(mixedMaxWitness is null)throw new PlanBlockedException("mixed_max_witness","Exact locked mixed row witness required.");
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer changed before mixed MAX native suffix.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before mixed MAX native suffix.");
                await read.CheckDdlTriggerSafety(token);
                var sql=await mixedMaxCommand.BeginDispatch(mixedMaxWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                if(sql!=spec.Sql)throw new PlanBlockedException("mixed_max_command","Exact reviewed mixed native ADD differs.");
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                stage="mixed_max_native_command";token.ThrowIfCancellationRequested();
                sent=true;await session.ExecuteApproved(sql,[],token);
            }
            else if(spec.SqlMixedAdditionalSuffix is { } mixedExtraCommand)
            {
                stage="mixed_extra_native_boundary";
                if(mixedExtraWitness is null)throw new PlanBlockedException("mixed_extra_witness","Exact locked mixed row witness required.");
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer changed before mixed native suffix.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before mixed native suffix.");
                await read.CheckDdlTriggerSafety(token);
                var sql=await mixedExtraCommand.BeginDispatch(mixedExtraWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                if(sql!=spec.Sql)throw new PlanBlockedException("mixed_extra_command","Exact reviewed mixed native ADD differs.");
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                stage="mixed_extra_native_command";token.ThrowIfCancellationRequested();
                sent=true;await session.ExecuteApproved(sql,[],token);
            }
            else if(spec.SqlAdditionalRequiredEmptyAppend is { } additionalRequiredEmptyCommand)
            {
                stage="additional_required_empty_native_boundary";
                if(additionalRequiredEmptyWitness is null)throw new PlanBlockedException("additional_required_empty_witness","Exact locked zero-row witness required.");
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer changed before required empty append.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before required empty append.");
                await read.CheckDdlTriggerSafety(token);
                var sql=await additionalRequiredEmptyCommand.BeginDispatch(additionalRequiredEmptyWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                if(sql!=spec.Sql)throw new PlanBlockedException("additional_required_empty_command","Exact reviewed required ADD differs.");
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                stage="additional_required_empty_native_command";token.ThrowIfCancellationRequested();
                sent=true;await session.ExecuteApproved(sql,[],token);
            }
            else if(spec.SqlAdditionalAppend is { } additionalCommand)
            {
                stage="additional_append_native_boundary";
                if(additionalAppendWitness is null)throw new PlanBlockedException("additional_append_witness","Exact native additional append witness unavailable.");
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer changed before additional native append.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before additional native append.");
                await read.CheckDdlTriggerSafety(token);
                await additionalCommand.CheckBoundary(additionalAppendWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,token);
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                stage="additional_append_native_command";token.ThrowIfCancellationRequested();
                var sql=additionalCommand.BeginDispatch(additionalAppendWitness);
                if(sql!=spec.Sql)throw new PlanBlockedException("additional_append_command","Exact reviewed native ADD command differs.");
                sent=true;await session.ExecuteApproved(sql,[],token);
            }
            else if(spec.SqlVariableTable is { } variableCommands)
            {
                if(variableWitness is null||variableCommands.Commands.IsDefaultOrEmpty||
                    string.Join("\n",variableCommands.Commands.Select(c=>c.Sql))!=spec.Sql)
                    throw new PlanBlockedException("variable_table_commands","Exact ordered variable-table commands missing.");
                foreach(var command in variableCommands.Commands)
                {
                    stage="variable_table_boundary";
                    await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
                    DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                    if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                        throw new PlanBlockedException("principal_changed","Writer principal changed between variable table commands.");
                    stage="variable_table_command";token.ThrowIfCancellationRequested();sent=true;
                    await session.ExecuteApproved(command.Sql,[],token);
                }
            }
            else
            {
                stage="ddl_body";token.ThrowIfCancellationRequested();sent=true;
                await session.ExecuteApproved(sqlFill?.Tighten ?? fill?.Tighten ?? spec.Sql,[],token);
            }
            stage="catalog_post";var after=await Catalog(session,token);if(plan.Included.Any(id=>spec.RemoveDefault?.Removed.Id==id?after.Objects.Any(o=>o.Id==id):!after.Objects.Any(o=>o.Id==id))||spec.ExpectedDefinitions.Any(e=>!after.Objects.Any(o=>DefinitionMatches(e,o))))throw new PlanBlockedException("postcondition","Selected object missing or reviewed definition differs after DDL");
            if (permissionTargets is not null)
            {
                var observedTargets = await SqlServerAdapter.ObserveNullabilityPermissions(
                    (SqlConnection)session.Connection, (SqlTransaction)session.Transaction, after, token);
                if (!permissionTargets.PreservedBy(observedTargets))
                    throw new PlanBlockedException("nullability_postcondition", "Destination permission assignments changed");
            }
            if(spec.RequireUnselectedCatalogUnchanged)
            {
                var allowed=spec.ExpectedDefinitions.Select(e=>e.Id).ToHashSet(StringComparer.Ordinal);
                if(spec.RemoveDefault is { } removedDefault)allowed.Add(removedDefault.Removed.Id);
                var beforeById=current.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var afterById=after.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
                if(plan.Engine==Engine.SqlServer && spec.NullabilityChange &&
                    !SqlServerNullabilityApply.PreservesSelectedMetadata(plan.Changes.Single().Key,beforeById,afterById))
                    throw new PlanBlockedException("nullability_postcondition","Selected table or column metadata changed");
                if(beforeById.Values.Where(o=>!allowed.Contains(o.Id)).Any(o=>!afterById.TryGetValue(o.Id,out var actual)||
                    o.Definition!=actual.Definition||o.Supported!=actual.Supported||o.UnsupportedReason!=actual.UnsupportedReason||!o.Dependencies.SequenceEqual(actual.Dependencies))||
                    afterById.Keys.Any(id=>!beforeById.ContainsKey(id)&&!allowed.Contains(id)))
                    throw new PlanBlockedException("unselected_postcondition","Unselected catalog object changed during reviewed DDL");
            }
            if(spec.RequireCoverageUnchanged&&!current.CoverageLimits.ToHashSet(StringComparer.Ordinal).SetEquals(after.CoverageLimits))
                throw new PlanBlockedException(spec.Widening is not null?"widening_postcondition":spec.ExistingDefault is not null?"default_postcondition":spec.NullabilityChange?"nullability_postcondition":"index_postcondition",
                    spec.Widening is not null?"Reviewed widening dependencies or unselected catalog coverage changed":spec.ExistingDefault is not null?"Reviewed DEFAULT or unselected catalog coverage changed":spec.NullabilityChange?"Reviewed column dependencies or unselected catalog coverage changed":"Reviewed independent index dependency evidence or unselected catalog coverage changed");
            if(!spec.ExpectedAddedCoverage.IsDefaultOrEmpty||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty)
            {
                var removed=spec.ExpectedRemovedCoverage.IsDefaultOrEmpty?ImmutableArray<string>.Empty:spec.ExpectedRemovedCoverage;
                var added=spec.ExpectedAddedCoverage.IsDefaultOrEmpty?ImmutableArray<string>.Empty:spec.ExpectedAddedCoverage;
                var beforeCoverage=current.CoverageLimits.ToHashSet(StringComparer.Ordinal);
                var directView=plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.Key.Kind==ObjectKind.View);
                var independentUnique=spec.UniqueConstraint&&plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Constraint&&plan.Changes[0].Action==ChangeAction.Add;
                var independentPrimary=spec.PrimaryKeyConstraint&&plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Constraint&&plan.Changes[0].Action==ChangeAction.Add;
                var independentFk=spec.ForeignKeyConstraint&&plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Constraint&&plan.Changes[0].Action==ChangeAction.Add;
                var independentUniqueIndex=spec.StandaloneUniqueIndex&&plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Index&&plan.Changes[0].Action==ChangeAction.Add;
                var independentPgExistingDefault=(spec.PgExistingDefaultReplacement is { } reviewedDefault&&reviewedDefault.MatchesPlan(plan)||
                    spec.PgRemoveDefault is { } reviewedRemoval&&reviewedRemoval.MatchesPlan(plan))&&spec.PgDefaultWriterProtection is not null&&
                    plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Column&&plan.Changes[0].Action==ChangeAction.Change;
                // A compound table removes only its reviewed empty-schema
                // marker. Every existing generic coverage guard remains.
                var independentPgCompound=spec.PgCompoundCreate is { } pgCompound&&pgCompound.MatchesPlan(plan)&&
                    PostgreSqlAdapter.CompoundWriterWebGatePassed&&removed.SequenceEqual(pgCompound.ExpectedRemovedCoverage)&&
                    added.SequenceEqual(pgCompound.ExpectedAddedCoverage)&&spec.PgCompoundEvidenceSha256==pgCompound.EvidenceSha256;
                if((removed.Length!=0&&!directView&&!independentUnique&&!independentPrimary&&!independentFk&&!independentUniqueIndex&&!independentPgExistingDefault&&!independentPgCompound)||removed.Any(e=>!beforeCoverage.Contains(e))||
                    !beforeCoverage.Except(removed,StringComparer.Ordinal).Concat(added).ToHashSet(StringComparer.Ordinal).SetEquals(after.CoverageLimits))
                    throw new PlanBlockedException(directView?"view_postcondition":independentUnique?"unique_postcondition":independentPrimary?"primary_key_postcondition":independentFk?"fk_postcondition":independentUniqueIndex?"unique_index_postcondition":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint)?"check_postcondition":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Column)?"default_postcondition":"schema_postcondition",
                        directView?"Reviewed view, implicit type/array or dependency evidence changed":independentUnique?"Reviewed UNIQUE, backing index or dependency evidence changed":independentPrimary?"Reviewed PRIMARY KEY, backing index or replication-context evidence changed":independentFk?"Reviewed NO ACTION FK, referenced key or internal RI dependency evidence changed":independentUniqueIndex?"Reviewed standalone UNIQUE index or dependency evidence changed":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint)?"Reviewed CHECK metadata or unselected catalog evidence changed":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Column)?"Reviewed DEFAULT metadata or unselected catalog evidence changed":"Reviewed namespace is not empty or unselected catalog evidence changed");
            }
            if(spec.RequiredDefault is { } appliedRequired)
            {
                stage="required_default_post";
                if(requiredDefaultWitness is null||!MatchesRequiredDefaultExecution(fresh,spec,appliedRequired.ExistingRowsEffect))
                    throw new PlanBlockedException("required_default_witness","Required DEFAULT row witness or exact reviewed execution unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)throw new PlanBlockedException("stale_source","Source changed before commit.");
                await appliedRequired.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                await appliedRequired.VerifyAfter(requiredDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.AddDefault is { } appliedAdd)
            {
                stage="add_default_post";await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||addDefaultRows is null)throw new PlanBlockedException("stale_source","Source identity or row observation unavailable before commit");
                await appliedAdd.VerifyAfter((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,addDefaultRows.Value,token);
            }
            if(spec.RemoveDefault is { } appliedRemoval)
            {
                stage="remove_default_post";
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||removalRows is null)throw new PlanBlockedException("remove_default_postcondition","Source identity or reviewed rows unavailable.");
                await appliedRemoval.VerifyAfter((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,removalRows,token);
            }
            if(spec.DateDefault is { } appliedDateDefault)
            {
                stage="date_default_post";
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||dateDefaultRows is null)throw new PlanBlockedException("date_default_postcondition","Source identity or reviewed rows unavailable.");
                await appliedDateDefault.VerifyAfter((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,dateDefaultRows,token);
            }
            if(spec.AbsDefault is { } appliedAbsDefault)
            {
                stage="abs_default_post";
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||absDefaultRows is null)throw new PlanBlockedException("abs_default_postcondition","Source identity or reviewed rows unavailable.");
                await appliedAbsDefault.VerifyAfter((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,absDefaultRows,token);
            }
            if(spec.ModuloCheck is { } appliedModuloCheck)
            {
                stage="modulo_check_post";
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||moduloCheckRows is null)throw new PlanBlockedException("modulo_check_postcondition","Source identity or reviewed rows unavailable.");
                await appliedModuloCheck.VerifyAfter((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,moduloCheckRows,token);
            }
            if(spec.ExistingDefault is { } appliedDefault)
            {
                stage="default_post";
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before commit");
                await appliedDefault.VerifyAfter((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.Widening is not null)
            {
                stage="widening_statistics_post";await spec.Widening.CheckWriterAfter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                stage="widening_source_post";await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)throw new PlanBlockedException("stale_source","Source catalog changed before widening commit");
                await spec.Widening.CheckSource((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,token);
            }
            if(spec.ClusteredPrimaryKey is not null)
            {
                stage="clustered_heap_post";await spec.ClusteredPrimaryKey.CheckWriterAfter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                stage="clustered_source_post";await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)throw new PlanBlockedException("stale_source","Source catalog changed before clustered key commit");
                await spec.ClusteredPrimaryKey.CheckSource((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,token);
            }
            if(spec.PgSingleTableSchema is { } appliedSchemaTable)
            {
                stage="pg_schema_table_post";await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before populated schema commit");
                await appliedSchemaTable.VerifyAfter((NpgsqlConnection)read.Connection,(NpgsqlTransaction)read.Transaction,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);
            }
            if(spec.PgLiteralTable is { } appliedLiteral)
            {
                stage="pg_literal_table_post";
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before literal table CREATE commit");
                var sourceAfter=await Catalog(read,token);
                await appliedLiteral.VerifyAfter((NpgsqlConnection)read.Connection,(NpgsqlTransaction)read.Transaction,
                    (NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,sourceAfter,after,token);
            }
            if(spec.IdentityCreate is { } appliedIdentity)
            {
                stage="pg_identity_create_post";
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before identity CREATE commit");
                await appliedIdentity.VerifyAfter((NpgsqlConnection)read.Connection,(NpgsqlTransaction)read.Transaction,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,after,token);
            }
            if(spec.SqlNativeFill is { } nativeFillPost)
            {
                stage="native_existing_fill_post";
                if(nativeFillWitness is null)throw new PlanBlockedException("native_existing_fill_witness","Exact native historical fill witness unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before historical fill commit.");
                await read.CheckDdlTriggerSafety(token);
                await nativeFillPost.VerifyAfter(nativeFillWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlNativeNullability is { } nativeNullabilityPost)
            {
                stage="native_direct_nullability_post";
                if(nativeNullabilityWitness is null)throw new PlanBlockedException("native_direct_nullability_witness","Exact native nullability precondition unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before direct nullability commit.");
                await read.CheckDdlTriggerSafety(token);
                await nativeNullabilityPost.VerifyAfter(nativeNullabilityWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlNativeWidening is { } nativeWidenPost)
            {
                stage="native_widen_post";
                if(nativeWidenWitness is null)throw new PlanBlockedException("native_widen_precondition","Exact native widening witness unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source catalog changed before native widening commit.");
                await read.CheckDdlTriggerSafety(token);
                await nativeWidenPost.VerifyAfter(nativeWidenWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlMixedMaxSuffix is { } mixedMaxPost)
            {
                stage="mixed_max_native_post";
                if(mixedMaxWitness is null)throw new PlanBlockedException("mixed_max_witness","Exact complete native mixed MAX native suffix precondition unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before native mixed MAX native suffix commit.");
                await read.CheckDdlTriggerSafety(token);
                await mixedMaxPost.VerifyAfter(mixedMaxWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlMixedAdditionalSuffix is { } mixedExtraPost)
            {
                stage="mixed_extra_native_post";
                if(mixedExtraWitness is null)throw new PlanBlockedException("mixed_extra_witness","Exact complete native mixed native suffix precondition unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before native mixed native suffix commit.");
                await read.CheckDdlTriggerSafety(token);
                await mixedExtraPost.VerifyAfter(mixedExtraWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlMultiDefaultAppend is { } nativeMixedPost)
            {
                stage="multi_default_native_post";
                if(mixedDefaultWitness is null)throw new PlanBlockedException("multi_default_witness","Exact complete native mixed DEFAULT precondition unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before native mixed DEFAULT commit.");
                await read.CheckDdlTriggerSafety(token);
                await nativeMixedPost.VerifyAfter(mixedDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlAdditionalDefault is { } nativeAdditionalPost)
            {
                stage="additional_default_native_post";
                if(additionalDefaultWitness is null)throw new PlanBlockedException("additional_default_witness","Exact native DEFAULT precondition unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before native DEFAULT commit.");
                await read.CheckDdlTriggerSafety(token);
                await nativeAdditionalPost.VerifyAfter(additionalDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }


            if(spec.SqlTypedDefault is { } nativeTypedPost)
            {
                stage="typed_default_native_post";
                if(typedDefaultWitness is null)throw new PlanBlockedException("typed_default_witness","Exact native DEFAULT precondition unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before native DEFAULT commit.");
                await read.CheckDdlTriggerSafety(token);
                await nativeTypedPost.VerifyAfter(typedDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }

            if(spec.SqlIntegerDefault is { } nativeIntegerPost)
            {
                stage="integer_default_native_post";
                if(integerDefaultWitness is null)throw new PlanBlockedException("integer_default_witness","Exact native DEFAULT precondition unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before native DEFAULT commit.");
                await read.CheckDdlTriggerSafety(token);
                await nativeIntegerPost.VerifyAfter(integerDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlRequiredEmptyAppend is { } requiredEmptyPost)
            {
                stage="required_empty_native_post";
                if(requiredEmptyWitness is null)throw new PlanBlockedException("required_empty_witness","Exact locked zero-row witness unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before required append commit.");
                await read.CheckDdlTriggerSafety(token);
                await requiredEmptyPost.VerifyAfter(requiredEmptyWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlNullableWithValues is { } withValuesPost)
            {
                stage="nullable_with_values_native_post";
                if(withValuesWitness is null)throw new PlanBlockedException("nullable_with_values_witness","Exact locked historical fill witness unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before explicit nullable WITH VALUES commit.");
                await read.CheckDdlTriggerSafety(token);
                await withValuesPost.VerifyAfter(withValuesWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlAdditionalRequiredEmptyAppend is { } additionalRequiredEmptyPost)
            {
                stage="additional_required_empty_native_post";
                if(additionalRequiredEmptyWitness is null)throw new PlanBlockedException("additional_required_empty_witness","Exact locked zero-row witness unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before required append commit.");
                await read.CheckDdlTriggerSafety(token);
                await additionalRequiredEmptyPost.VerifyAfter(additionalRequiredEmptyWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlAdditionalAppend is { } additionalPost)
            {
                stage="additional_append_native_post";
                if(additionalAppendWitness is null)throw new PlanBlockedException("additional_append_witness","Exact native additional append witness unavailable.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source changed before additional append commit.");
                await read.CheckDdlTriggerSafety(token);
                await additionalPost.VerifyAfter(additionalAppendWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,token);
            }
            if(spec.SqlAppendNullable is { } appended)
            {
                stage="append_nullable_post";
                if(appendWitness is null)throw new PlanBlockedException("append_nullable_precondition","Exact ordered append witness missing.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)
                    throw new PlanBlockedException("stale_source","Source catalog changed before append commit");
                await appended.VerifyAfter(appendWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.SqlVariableTable is { } variableCreated)
            {
                stage="variable_table_post";
                if(variableWitness is null)throw new PlanBlockedException("variable_table_precondition","Variable table witness missing.");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)throw new PlanBlockedException("stale_source","Source catalog changed before variable CREATE commit");
                await variableCreated.VerifyAfter(variableWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.CompoundTable is { } compoundCreated)
            {
                stage="compound_create_post";
                if(compoundWitness is null)throw new PlanBlockedException("compound_create_precondition","Compound CREATE precondition witness missing");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)throw new PlanBlockedException("stale_source","Source catalog changed before compound CREATE commit");
                await compoundCreated.VerifyAfter(compoundWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.TableCreate is { } created)
            {
                stage="table_create_post";
                if(tableCreateWitness is null)throw new PlanBlockedException("table_create_precondition","CREATE precondition witness is missing");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)throw new PlanBlockedException("stale_source","Source catalog changed before CREATE commit");
                await created.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                await created.VerifyAfter(tableCreateWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            if(spec.ExistingRowsDefaultEffect is { } afterEffect)
            {
                stage="default_history_post";
                if(!DdlAddDefaultPreview.SameTableFile(spec.AddDefaultRelations!.Target,await DdlAddDefaultPreview.ObserveRelation(session,afterEffect.Table,token))||
                   !PostgreSqlAdapter.MatchesAddDefaultHistoryAfter(spec.AddDefaultHistory!,await AddHistory(session,afterEffect,token),afterEffect.Column,afterEffect.Literal,spec.RequiredDatabasePrincipal!))
                    throw new PlanBlockedException("default_history_postcondition","Reviewed ADD DEFAULT missing metadata, file identity or unselected column history differs");
                stage="default_rows_post";if(pgAddDefaultRows is null||await ReadAddDefaultRows(session,afterEffect,spec.AddDefaultHistory!,true,token)!=pgAddDefaultRows)
                    throw new PlanBlockedException("pg_add_default_rows_postcondition","Existing destination rows or old values changed during reviewed ADD DEFAULT");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint||
                    await DdlAddDefaultPreview.ObserveRelation(read,afterEffect.Table,token)!=spec.AddDefaultRelations.Source||!PostgreSqlAdapter.SameAddDefaultHistory(await AddHistory(read,afterEffect,token),spec.AddDefaultHistory!.Source))
                    throw new PlanBlockedException("stale_default_history","Source changed before ADD DEFAULT commit");
                stage="default_history_current_post";
                if(addJournal is null)
                    await RequireFreshAddDefaultWitness(writer,sa,tb,principal,effectivePrincipal,addDefaultWitness!,afterEffect,spec.AddDefaultHistory,spec.AddDefaultRelations,token);
                else
                    await RequireFreshAddDefaultJournalOwner(writer,sa,tb,principal,effectivePrincipal,addJournal,token);
            }
            if(spec.NamedCheckTable is { } createdCheck)
            {
                stage="create_check_post";
                if(namedCheckWitness is null)throw new PlanBlockedException("create_check_precondition","CREATE CHECK precondition witness unavailable");
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)throw new PlanBlockedException("stale_source","Source catalog changed before CHECK table commit");
                await createdCheck.VerifyAfter(namedCheckWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            stage="dbo_schema_post";await CheckSqlServerDboSchemaWriter(session,plan,spec,token);
            stage="ddl_trigger_post";await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,spec.PrimaryKeyConstraint);
            if(spec.PgSingleTableSchema is { } finalSchemaTable)
            {
                stage="pg_schema_table_current_after";await RequireCurrentSingleTableSchemaTarget(finalSchemaTable,writer,sa,tb,principal,effectivePrincipal,token);
            }
            if(addJournal is not null){stage="pg_add_default_journal_post";await addJournal.Verify(true,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);}
            if(spec.PgCompoundCreate is { } pgCompoundAfter){stage="pg_compound_create_post";await pgCompoundAfter.Verify(true,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);}
            if(spec.PgDefaultWriterProtection is { } defaultAfter){stage="pg_default_writer_post";await defaultAfter.Verify(true,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);}
            if(spec.PgDateCreate is { } dateAfter){stage="pg_date_create_post";await dateAfter.Verify(true,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);}
            if(varchar is not null){stage="pg_varchar_post";await varchar.Verify(true,source,target,(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction,token);}
            if (fill is not null)
            {
                stage="pg_fill_post";
                if (filled is null) throw new PlanBlockedException("pg_fill_count","Missing UPDATE result.");
                await DdlFill.Boundary(fill,source,target,session,sa,tb,filled,token);
            }
            if(sqlFill is not null)
            {
                stage="sql_fill_post";
                if(filled is null)throw new PlanBlockedException("sql_fill_count","Missing UPDATE count.");
                await DdlSqlFill.Boundary(sqlFill,source,session,sa,tb,filled,token);
                if(permissionTargets is null||!permissionTargets.PreservedBy(await SqlServerAdapter.ObserveNullabilityPermissions(
                    (SqlConnection)session.Connection,(SqlTransaction)session.Transaction,after,token)))
                    throw new PlanBlockedException("sql_fill_permissions","Observed destination permission assignments differ before commit.");
            }
            if(explicitAcl is not null){stage="explicit_acl_post";await DdlExplicitAcl.Boundary(explicitAcl,source,target,session,sa,tb,true,token);}
            if(spec.SchemaComposition is { } finalComposition)
            {
                stage="composition_post";
                if(compositionWitness is null||compositionLedger is null||!finalComposition.MatchesFreshPlan(fresh))
                    throw new PlanBlockedException("composition_witness","Complete composed schema witness required before commit.");
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||await session.ActualDatabasePrincipal(token)!=effectivePrincipal)
                    throw new PlanBlockedException("principal_changed","Writer principal changed before composed schema commit.");
                await finalComposition.VerifyAfter(compositionWitness,compositionLedger,source,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token,false);
            }
            token.ThrowIfCancellationRequested();await completion.Commit(session.Commit);
            if(explicitAcl is not null){stage="explicit_acl_committed";await DdlExplicitAcl.Committed(explicitAcl,target,tb,CancellationToken.None);}
            if(spec.PgCompoundCreate is { } committedPgCompound)
            {
                stage="pg_compound_create_committed";
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
                await committedPgCompound.VerifyCommitted(source,target,writer,verifyTimeout.Token);
            }
            if(spec.SqlNativeFill is { } nativeFillCommitted)
            {
                stage="native_existing_fill_committed";
                if(nativeFillWitness is null)throw new PlanBlockedException("native_existing_fill_witness","Exact native historical fill witness unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent historical fill verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await nativeFillCommitted.VerifyCommitted(nativeFillWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlNativeNullability is { } nativeNullabilityCommitted)
            {
                stage="native_direct_nullability_committed";
                if(nativeNullabilityWitness is null)throw new PlanBlockedException("native_direct_nullability_witness","Exact native nullability precondition unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent direct nullability verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await nativeNullabilityCommitted.VerifyCommitted(nativeNullabilityWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlNativeWidening is { } nativeWidenCommitted)
            {
                stage="native_widen_committed";
                if(nativeWidenWitness is null)throw new PlanBlockedException("native_widen_precondition","Exact native widening witness unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent native widening verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await nativeWidenCommitted.VerifyCommitted(nativeWidenWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlMixedMaxSuffix is { } mixedMaxCommitted)
            {
                stage="mixed_max_native_committed";
                if(mixedMaxWitness is null)throw new PlanBlockedException("mixed_max_witness","Exact native mixed MAX native suffix precondition unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent mixed MAX native suffix verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await mixedMaxCommitted.VerifyCommitted(mixedMaxWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlMixedAdditionalSuffix is { } mixedExtraCommitted)
            {
                stage="mixed_extra_native_committed";
                if(mixedExtraWitness is null)throw new PlanBlockedException("mixed_extra_witness","Exact native mixed native suffix precondition unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent mixed native suffix verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await mixedExtraCommitted.VerifyCommitted(mixedExtraWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlMultiDefaultAppend is { } nativeMixedCommitted)
            {
                stage="multi_default_native_committed";
                if(mixedDefaultWitness is null)throw new PlanBlockedException("multi_default_witness","Exact native mixed DEFAULT precondition unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent mixed DEFAULT verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await nativeMixedCommitted.VerifyCommitted(mixedDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlAdditionalDefault is { } nativeAdditionalCommitted)
            {
                stage="additional_default_native_committed";
                if(additionalDefaultWitness is null)throw new PlanBlockedException("additional_default_witness","Exact native DEFAULT precondition unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent native DEFAULT verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await nativeAdditionalCommitted.VerifyCommitted(additionalDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }


            if(spec.SqlTypedDefault is { } nativeTypedCommitted)
            {
                stage="typed_default_native_committed";
                if(typedDefaultWitness is null)throw new PlanBlockedException("typed_default_witness","Exact native DEFAULT precondition unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent native DEFAULT verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await nativeTypedCommitted.VerifyCommitted(typedDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }

            if(spec.SqlIntegerDefault is { } nativeIntegerCommitted)
            {
                stage="integer_default_native_committed";
                if(integerDefaultWitness is null)throw new PlanBlockedException("integer_default_witness","Exact native DEFAULT precondition unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent native DEFAULT verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await nativeIntegerCommitted.VerifyCommitted(integerDefaultWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlRequiredEmptyAppend is { } requiredEmptyCommitted)
            {
                stage="required_empty_native_committed";
                if(requiredEmptyWitness is null)throw new PlanBlockedException("required_empty_witness","Exact locked zero-row witness unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent required-empty verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await requiredEmptyCommitted.VerifyCommitted(requiredEmptyWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlNullableWithValues is { } withValuesCommitted)
            {
                stage="nullable_with_values_native_committed";
                if(withValuesWitness is null)throw new PlanBlockedException("nullable_with_values_witness","Exact locked historical fill witness unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent WITH VALUES verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await withValuesCommitted.VerifyCommitted(withValuesWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlAdditionalRequiredEmptyAppend is { } additionalRequiredEmptyCommitted)
            {
                stage="additional_required_empty_native_committed";
                if(additionalRequiredEmptyWitness is null)throw new PlanBlockedException("additional_required_empty_witness","Exact locked zero-row witness unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent required-empty verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await additionalRequiredEmptyCommitted.VerifyCommitted(additionalRequiredEmptyWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlAdditionalAppend is { } additionalCommitted)
            {
                stage="additional_append_native_committed";
                if(additionalAppendWitness is null)throw new PlanBlockedException("additional_append_witness","Exact native additional append witness unavailable.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent additional append verification.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await additionalCommitted.VerifyCommitted(additionalAppendWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlAppendNullable is { } committedAppend)
            {
                stage="append_nullable_committed";
                if(appendWitness is null)throw new PlanBlockedException("append_nullable_precondition","Exact ordered append witness missing.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination identity changed during independent append verification");
                await read.CheckDdlTriggerSafety(verifyToken);
                await committedAppend.VerifyCommitted(appendWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SqlVariableTable is { } committedVariable)
            {
                stage="variable_table_committed";
                if(variableWitness is null)throw new PlanBlockedException("variable_table_precondition","Variable table witness missing.");
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination identity changed during independent variable-table verification");
                await read.CheckDdlTriggerSafety(verifyToken);
                await committedVariable.VerifyCommitted(variableWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.CompoundTable is { } committedCompound)
            {
                stage="compound_create_committed";
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination identity changed during independent compound verification");
                await read.CheckDdlTriggerSafety(verifyToken);
                await committedCompound.VerifyCommitted((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            if(spec.SchemaComposition is { } committedComposition)
            {
                stage="composition_committed";
                using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                await using var read=await DataSession.Open(target,true,verifyToken);
                if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination identity changed after composed schema commit.");
                await read.CheckDdlTriggerSafety(verifyToken);
                await committedComposition.VerifyCommitted((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
            }
            return new("committed",plan.Included.Length,"ok","Committed. Recompare the destination to verify the result.");
        }catch(Exception ex){var code=ex is SqlException se?"sql_"+se.Number:ex is PostgresException pg?"pg_"+pg.SqlState:ex is PlanBlockedException pbx?pbx.Code:ex is OperationCanceledException?"cancelled":ex.GetType().Name;code=stage+":"+code;var disposition=await completion.OnFailure(session.Rollback);if(disposition==FailedTransactionDisposition.CommitUnconfirmed)return new("unknown",0,"commit_unknown","Commit acknowledgement unavailable. Do not retry; inspect destination and recompare.");if(disposition==FailedTransactionDisposition.RollbackUnconfirmed)return new(sent?"unknown":"rejected",0,"rollback_unconfirmed:"+code,"Rollback acknowledgement unavailable; inspect destination before retrying.");if(sent&&spec.SqlRequiredEmptyAppend is { } failedEmpty)
            {
                try
                {
                    if(requiredEmptyWitness is null)throw new PlanBlockedException("required_empty_witness","Exact rollback witness unavailable.");
                    using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                    await using var read=await DataSession.Open(target,true,verifyToken);
                    if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent required-empty rollback verification.");
                    await read.CheckDdlTriggerSafety(verifyToken);
                    await failedEmpty.VerifyRollbackAfterFailure(requiredEmptyWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
                }
                catch{return new("unknown",0,"required_empty_rollback_unconfirmed:"+code,"Independent rollback observation unavailable; inspect destination and recompare. Do not retry.");}
            }
            if(sent&&spec.SqlMixedMaxSuffix is { } failedMixedMax)
            {
                try
                {
                    if(mixedMaxWitness is null)throw new PlanBlockedException("mixed_max_witness","Exact rollback witness unavailable.");
                    using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                    await using var read=await DataSession.Open(target,true,verifyToken);
                    if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent mixed MAX native suffix rollback verification.");
                    await read.CheckDdlTriggerSafety(verifyToken);
                    await failedMixedMax.VerifyRollback(mixedMaxWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
                }
                catch{return new("unknown",0,"mixed_max_rollback_unconfirmed:"+code,"Independent rollback observation unavailable; inspect destination and recompare. Do not retry.");}
            }
            if(sent&&spec.SqlMixedAdditionalSuffix is { } failedMixedExtra)
            {
                try
                {
                    if(mixedExtraWitness is null)throw new PlanBlockedException("mixed_extra_witness","Exact rollback witness unavailable.");
                    using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                    await using var read=await DataSession.Open(target,true,verifyToken);
                    if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent mixed native suffix rollback verification.");
                    await read.CheckDdlTriggerSafety(verifyToken);
                    await failedMixedExtra.VerifyRollback(mixedExtraWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
                }
                catch{return new("unknown",0,"mixed_extra_rollback_unconfirmed:"+code,"Independent rollback observation unavailable; inspect destination and recompare. Do not retry.");}
            }
            if(sent&&spec.SqlNullableWithValues is { } failedWithValues)
            {
                try
                {
                    if(withValuesWitness is null)throw new PlanBlockedException("nullable_with_values_witness","Exact rollback witness unavailable.");
                    using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                    await using var read=await DataSession.Open(target,true,verifyToken);
                    if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent WITH VALUES rollback verification.");
                    await read.CheckDdlTriggerSafety(verifyToken);
                    await failedWithValues.VerifyRollback(withValuesWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
                }
                catch{return new("unknown",0,"nullable_with_values_rollback_unconfirmed:"+code,"Independent rollback observation unavailable; inspect destination and recompare. Do not retry.");}
            }
            if(sent&&spec.SqlAdditionalRequiredEmptyAppend is { } failedAdditionalEmpty)
            {
                try
                {
                    if(additionalRequiredEmptyWitness is null)throw new PlanBlockedException("additional_required_empty_witness","Exact rollback witness unavailable.");
                    using var verifyTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var verifyToken=verifyTimeout.Token;
                    await using var read=await DataSession.Open(target,true,verifyToken);
                    if(await read.ActualIdentity(verifyToken)!=tb)throw new PlanBlockedException("destination_identity","Destination changed during independent required-empty rollback verification.");
                    await read.CheckDdlTriggerSafety(verifyToken);
                    await failedAdditionalEmpty.VerifyRollbackAfterFailure(additionalRequiredEmptyWitness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,verifyToken);
                }
                catch{return new("unknown",0,"additional_required_empty_rollback_unconfirmed:"+code,"Independent rollback observation unavailable; inspect destination and recompare. Do not retry.");}
            }
            return new(sent?"rolled_back":"rejected",0,code,"Transaction rolled back. Recompare before another attempt.");}
    }
}
