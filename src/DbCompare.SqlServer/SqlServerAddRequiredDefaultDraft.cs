using DbCompare.Core;

namespace DbCompare.SqlServer;

// Comparison and review only: the execution gate remains independently closed.
// Bind actual evidence and typed effect into the non-executable artifact so a
// new native identity cannot silently preserve the same plan hash.
internal static class SqlServerAddRequiredDefaultDraft
{
    internal static bool NativeGatePassed=>true;
    internal sealed record Effect(ObjectKey Table,ObjectKey Column,long Literal,string Description);
    internal sealed record Review(Effect ExistingRows,string Script,string ScriptSha256,string ReviewSha256);
    internal static Review? SyntheticReview(SqlServerAddRequiredDefaultEvidence.Review? evidence,ComparisonReport report,SelectionRequest request)
    {
        if(evidence is null||report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||
            report.SourceEndpoint==report.TargetEndpoint||report.SourceEndpoint!=request.SourceEndpoint||report.TargetEndpoint!=request.TargetEndpoint||
            report.SourceFingerprint!=request.SourceFingerprint||report.TargetFingerprint!=request.TargetFingerprint||
            report.SourceFingerprint!=evidence.Source.Catalog.Fingerprint||report.TargetFingerprint!=evidence.Target.Catalog.Fingerprint||
            request.ObjectIds.Length!=1||request.ObjectIds[0]!=evidence.Proposal.Column.Id||request.AllowDestructive)return null;
        var proposal=evidence.Proposal;
        var effect=new Effect(proposal.Table,proposal.Column,proposal.Literal,
            "All rows present when applied will expose the literal in the new NOT NULL column; omitted or DEFAULT values on future inserts use it.");
        var effectHash=proposal.ValueType==RequiredDefaultValueType.Int32?ModelJson.Hash(ModelJson.Serialize(effect)):
            ModelJson.Hash(ModelJson.Serialize(new{effect,proposal.ValueType}));
        var script="-- Synthetic application-only ADD NOT NULL DEFAULT review.\n"+
            "-- Native evidence SHA-256: "+evidence.Digest+"\n-- Actual command SHA-256: "+ModelJson.Hash(proposal.Sql)+"\n-- Existing-row effect SHA-256: "+effectHash+"\n"+
            "-- Existing rows will expose the reviewed literal; specific confirmation is required.\n"+
            (SqlServerAddRequiredDefaultApply.ExecutionQualifiedFor(proposal.ValueType)?"THROW 50000, 'Application-only ADD NOT NULL DEFAULT; use reviewed approval', 1;\n":"THROW 50000, 'Unvalidated ADD NOT NULL DEFAULT; do not execute', 1;\n")+proposal.Sql+"\n";
        var scriptHash=ModelJson.Hash(script);
        var hash=ModelJson.Hash(ModelJson.Serialize(new{report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,effect,scriptHash,EvidenceSha256=evidence.Digest}));
        return new(effect,script,scriptHash,hash);
    }
}
