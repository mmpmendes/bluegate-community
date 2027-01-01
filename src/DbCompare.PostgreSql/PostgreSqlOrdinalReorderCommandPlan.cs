using System.Collections.Immutable;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Typed reconstruction review; standalone SQL artifact deliberately stopped.
    // Only the distinct, explicitly approved final operation uses these commands.
    internal sealed record OrdinalReorderCommandPlan(string ReviewDigest,string PlanDigest,ObjectKey Table,string NewName,string OldName,
        ImmutableArray<string> Commands,string ExpectedCatalog,string ExpectedValues,string? ExistingReader)
    {
        internal string StoppedArtifact=>"-- Review only. This artifact cannot apply a reconstruction.\n"+
            "DO $bluegate_review$ BEGIN RAISE EXCEPTION 'Bluegate reconstruction requires dedicated approval'; END $bluegate_review$;\n"+
            string.Join('\n',Commands.Select(s=>"-- "+s));
        internal bool Confirmed(string review,string plan,bool backup,bool maintenance,bool replacement)=>
            backup&&maintenance&&replacement&&review==ReviewDigest&&plan==PlanDigest;
    }
    internal static OrdinalReorderCommandPlan? DescribeOrdinalCommands(OrdinalReorderDraft draft)
    {
        static bool Hash64(string s)=>s is {Length:64}&&s.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
        if(draft.Table.Kind!=ObjectKind.Table||draft.Table.Parent is not null||!PlainViewName(draft.Table.Schema)||!PlainViewName(draft.Table.Name)||
            !PlainViewName(draft.First.Name)||!PlainViewName(draft.Second.Name)||draft.First.Name==draft.Second.Name||
            draft.First.From!=2||draft.First.To!=1||draft.Second.From!=1||draft.Second.To!=2||draft.Count<0||draft.Count>10000||
            !Hash64(draft.ReviewDigest)||!Hash64(draft.ExpectedLogicalObjectsDigest)||!Hash64(draft.ExpectedRowsDigest)||
            draft.Source.Table!=draft.Table||draft.Target.Table!=draft.Table||draft.Source.ReaderAcl!=draft.Target.ReaderAcl)return null;
        var reader=draft.Target.ReaderAcl;
        if(reader is not null&&(!reader.ExactOrdinaryReadOnlyAssignment||!PlainViewName(reader.Reader)||reader.Reader==draft.Target.Owner||
            !Hash64(draft.Target.ObservedAclDigest)||!Hash64(draft.Source.ObservedAclDigest)))return null;
        var seed=draft.ReviewDigest[..20];var fresh="bg_new_"+seed;var prior="bg_old_"+seed;
        if(fresh==draft.Table.Name||prior==draft.Table.Name)return null;
        var table=Name(draft.Table);var a=Q(draft.First.Name);var b=Q(draft.Second.Name);
        var helper=Q(draft.Table.Schema)+"."+Q(fresh);var old=Q(draft.Table.Schema)+"."+Q(prior);
        var commands=ImmutableArray.CreateBuilder<string>();
        commands.Add("CREATE TABLE "+helper+" ("+a+" pg_catalog.int4 NOT NULL, "+b+" pg_catalog.int4 NOT NULL) USING heap TABLESPACE pg_default;");
        commands.Add("INSERT INTO "+helper+" ("+a+", "+b+") SELECT "+a+", "+b+" FROM ONLY "+table+";");
        // This is a fixed one-assignment replay on a NEW replacement only,
        // derived from an exact reviewed existing native ACL. No generic GRANT,
        // role transfer, owner changes, or permission escalation.
        if(reader is not null)commands.Add("GRANT SELECT ON TABLE "+helper+" TO "+Q(reader.Reader)+";");
        commands.Add("ALTER TABLE "+table+" RENAME TO "+Q(prior)+";");
        commands.Add("ALTER TABLE "+helper+" RENAME TO "+Q(draft.Table.Name)+";");
        commands.Add("DROP TABLE "+old+" RESTRICT;");
        var exact=commands.ToImmutable();var digest=ModelJson.Hash(ModelJson.Serialize(new{Operation="pg17-ordinal-closed-command-review-v1",draft.ReviewDigest,draft.Source,draft.Target,draft.Count,draft.ExpectedRowsDigest,draft.ExpectedLogicalObjectsDigest,Fresh=fresh,Prior=prior,Commands=exact}));
        return new(draft.ReviewDigest,digest,draft.Table,fresh,prior,exact,draft.ExpectedLogicalObjectsDigest,draft.ExpectedRowsDigest,reader?.Reader);
    }
}
