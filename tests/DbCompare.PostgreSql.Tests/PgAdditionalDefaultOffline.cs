using System.Buffers.Binary;
using System.Collections.Immutable;
using DbCompare.Core;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using X=DbCompare.PostgreSql.PostgreSqlAdditionalDefaultLiteral;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgAdditionalDefaultOffline
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static string H(string x)=>ModelJson.Hash(x);
    static T.Observation Type(uint oid,string name,int mod,string format,short len,bool by,string send)=>
        new(new(oid,"pg_catalog",name,mod,format,len,by,"p",0,0,null),100,"pg_catalog",send,oid,17,true,true,true,0,0);
    static string Raw(T.Observation t,byte[] datum)
    {
        var n=t.Native;var bytes=n.ByValue?datum.Concat(Enumerable.Repeat((byte)0,8-datum.Length)).ToArray():datum;
        return "{CONST :consttype "+n.Oid+" :consttypmod -1 :constcollid 0 :constlen "+n.Length+" :constbyval "+(n.ByValue?"true":"false")+
            " :constisnull false :location 17 :constvalue "+datum.Length+" [ "+string.Join(" ",bytes.Select(b=>unchecked((sbyte)b)))+" ]}";
    }
    static L.NativeMissing Missing(T.Observation t,string hex)
    {
        var v=Convert.FromHexString(hex);var a=new byte[24+v.Length];
        BinaryPrimitives.WriteInt32BigEndian(a,1);BinaryPrimitives.WriteUInt32BigEndian(a.AsSpan(8),t.Native.Oid);
        BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(12),1);BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(16),1);
        BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(20),v.Length);v.CopyTo(a,24);return new(true,a.ToImmutableArray(),H("observed missing"));
    }
    // Synthetic descriptor only. Native execution and the normal Web path
    // must independently prove these same invariants before admission.
    private static void DraftChecks((T.Observation Type,byte[] Datum,string Wire,string Sql)[] cohort)
    {
        var table=new ObjectKey(ObjectKind.Table,"bg_id_scope","bg_col_default_extra");
        var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
        var se=new EndpointIdentity("127.0.0.1:5432","dbcmp");var te=new EndpointIdentity("127.0.0.1:5433","dbcmp");
        A.AdditionalAppendColumn Col(string name,int ordinal,T.Observation type,bool nullable,string side)=>new(
            new(ObjectKind.Column,table.Schema,name,table.Name),ordinal,nullable,type,T.Describe(type),S.Describe(type),10,H(name+side));
        var integer=Type(23,"int4",-1,"integer",4,true,"int4send");var real=cohort[0].Type;
        var missing=new L.NativeMissing(false,ImmutableArray<byte>.Empty,H("absent historical bytes"));
        var absent=new L.Missing(false,null,H("absent"));
        A.DefaultColumn Old(A.AdditionalAppendColumn c)=>new(c,null,null,null,missing,absent,H("old "+c.Key.Name));
        A.DefaultColumn Default(A.AdditionalAppendColumn c,T.Observation type,byte[] datum,string wire,string sql,string history)
        {
            var m=Missing(type,history);var native=new L.NativeDefault(12+c.Ordinal,Raw(type,datum),"typed "+sql,wire,H("default "+c.Key.Name));
            return new(c,native,sql,wire,m,X.DecodeMissing(type,m)!,H("observed "+c.Key.Name+history));
        }
        CatalogObject CatalogCol(A.DefaultColumn c)=>new(c.Column.Key,ModelJson.Serialize(new{Position=c.Column.Ordinal,Type=c.Column.Canonical,TypeSchema="pg_catalog",NotNull=!c.Column.Nullable,
            Default=c.Current?.DeparsedExpression,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var common=new[]{new CatalogObject(table,"{}",true,null,[schema.Id]),new CatalogObject(schema,"{}",true,null,[])};
        A.AdditionalAppendScope Scope(bool source,ImmutableArray<A.DefaultColumn> defs)=>new(
            new(new("dbcmp",1,source?"1234":"5678","127.0.0.1",source?5432:5433),source?10U:20U,"dbcmp_writer"),source?se:te,table,
            source?100:200,source?101:201,source?102:202,source?103:203,null,defs.Select(c=>c.Column).ToImmutableArray());
        A.AdditionalDefaultTable Table(A.AdditionalAppendScope scope,ImmutableArray<A.DefaultColumn> defs,string side)=>new(scope,defs,H("logical"),H("permissions"),H("raw "+side),H("table "+side));
        NativeScalarValue Bytes(string hex)=>NativeScalarValue.NativeBytes(Convert.FromHexString(hex).ToImmutableArray());
        foreach(var required in new[]{true,false})
        {
            ImmutableArray<A.DefaultColumn> targetDefs=[Old(Col("id",1,integer,false,"dst")),Old(Col("old_real",2,real,true,"dst"))];
            var types=cohort.Select((x,i)=>Default(Col("c"+i,i+3,x.Type,!required,"src"),x.Type,x.Datum,x.Wire,x.Sql,i==0?"3fa00000":x.Wire)).ToImmutableArray();
            ImmutableArray<A.DefaultColumn> sourceDefs=[Old(Col("id",1,integer,false,"src")),Old(Col("old_real",2,real,true,"src")),..types];
            var a=Table(Scope(true,sourceDefs),sourceDefs,"src");var b=Table(Scope(false,targetDefs),targetDefs,"dst");
            var left=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(sourceDefs.Select(CatalogCol)),[]);
            var right=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(targetDefs.Select(CatalogCol)),[]);
            var journal=H("read-only journal");var raw=H("exact raw");var locked=A.AdditionalDefaultJournalDigest(journal,b.Scope,raw);
            Check(NativeScalarContract.IsDigest(locked)&&locked==A.AdditionalDefaultJournalDigest(journal,b.Scope,raw)&&
                locked!=A.AdditionalDefaultJournalDigest(H("changed journal"),b.Scope,raw)&&
                locked!=A.AdditionalDefaultJournalDigest(journal,b.Scope with{FileNode=999},raw)&&
                locked!=A.AdditionalDefaultJournalDigest(journal,b.Scope,H("changed raw")),"locked journal digest binds actual scope and all digests with unambiguous JSON member names");
            var diffs=types.Select(c=>{var o=CatalogCol(c);return new Difference(o.Id,o.Key,ChangeAction.Add,o.Definition,null,true,null,[table.Id],[Risk.Locking]);}).ToImmutableArray();
            var report=new ComparisonReport(Engine.PostgreSql,left,right,diffs,[],SourceEndpoint:se,TargetEndpoint:te);
            var request=new SelectionRequest(left.Fingerprint,right.Fingerprint,diffs.Select(d=>d.Id).Reverse().ToImmutableArray(),false,false,se,te);
            ImmutableArray<ImmutableArray<NativeScalarValue>> oldValues=[[Bytes("00000001"),Bytes("80000000")],[Bytes("00000001"),Bytes("80000000")],[Bytes("00000002"),NativeScalarValue.Null]];
            A.AdditionalDefaultRows Rows(A.AdditionalDefaultTable t,ImmutableArray<ImmutableArray<NativeScalarValue>> values)
            {var witness=S.Capture(A.AdditionalAppendProjection(t.Scope),values);return new(witness,values,ModelJson.Hash(ModelJson.Serialize(new{t.Digest,witness})));}
            var old=Rows(b,oldValues);var draft=A.BindAdditionalDefaultDraft(report,request,a,b,old,required);
            Check(draft is not null&&!draft.CanApply&&draft.Commands.SequenceEqual(types.Select(c=>"ALTER TABLE \"bg_id_scope\".\"bg_col_default_extra\" ADD COLUMN \""+c.Column.Key.Name+"\" "+c.Column.Sql+" DEFAULT "+c.Sql+(required?" NOT NULL;":" NULL;")))&&draft.ExpectedTarget.Fingerprint==left.Fingerprint,
                "additional DEFAULT complete typed ordinal draft required="+required);
            Check(A.BindAdditionalDefaultDraft(report,request with{ObjectIds=request.ObjectIds.RemoveAt(0)},a,b,old,required) is null&&
                A.BindAdditionalDefaultDraft(report,request,a,b,old with{Digest=H("wrong")},required) is null,"partial suffix and detached old row proof rejected");
            var newDefs=types.Select((c,i)=>Default(Col(c.Column.Key.Name,c.Column.Ordinal,cohort[i].Type,c.Column.Nullable,"dst"),cohort[i].Type,cohort[i].Datum,cohort[i].Wire,cohort[i].Sql,cohort[i].Wire)).ToImmutableArray();
            ImmutableArray<A.DefaultColumn> afterDefs=[..targetDefs,..newDefs];
            var after=Table(Scope(false,afterDefs),afterDefs,"dst");
            var finalValues=oldValues.Select(r=>r.AddRange(cohort.Select(x=>Bytes(x.Wire)))).ToImmutableArray();
            var final=Rows(after,finalValues);
            Check(draft!.After(left,after,final)&&draft.AfterFailure(left,after,final) is null,"actual existing rows extended by current typed literals, not source history");
            Check(draft.AfterFailure(right,after,final)=="catalog"&&draft.AfterFailure(left,after with{Scope=after.Scope with{FileNode=999}},final)=="physical"&&
                draft.AfterFailure(left,after with{Raw=H("changed raw")},final)=="raw"&&draft.AfterFailure(left,after with{Permissions=H("other ACL")},final)=="logical_permissions",
                "unrelated catalog, physical heap, raw and permission drift independently rejected");
            Check(draft.AfterFailure(left,after with{Columns=after.Columns.SetItem(0,after.Columns[0] with{Digest=H("changed prefix")})},final)=="prefix"&&
                draft.AfterFailure(left,after with{Columns=after.Columns.SetItem(2,after.Columns[2] with{BinaryHex="3fa00000"})},final)=="default_declaration"&&
                draft.AfterFailure(left,after with{Columns=after.Columns.SetItem(2,after.Columns[2] with{Missing=a.Columns[2].Missing})},final)=="historical_missing",
                "changed prefix, current default and copied historical missing literal independently rejected");
            var lost=Rows(after,finalValues.RemoveAt(0));var changed=Rows(after,finalValues.SetItem(0,finalValues[0].SetItem(1,Bytes("00000000"))));
            Check(draft.AfterFailure(left,after,lost)=="rows"&&draft.AfterFailure(left,after,changed)=="rows","complete duplicate and signed zero witnesses retained");
        }
        // Mixed family/effect planning fixture, deliberately no execution.
        A.DefaultColumn NoDefault(A.AdditionalAppendColumn c)=>new(c,null,null,null,missing,
            (c.Extra is not null?X.DecodeMissing(c.Native,missing):L.DecodeMissing(c.Native,missing))!,H("mixed absent "+c.Key.Name));
        A.DefaultColumn CommonDefault(A.AdditionalAppendColumn c,byte[] datum,string history)
        {
            var raw=Raw(c.Native,datum);var literal=L.Normalize(c.Native,raw)!;var historical=Missing(c.Native,history);
            var observed=new L.NativeDefault(30+c.Ordinal,raw,c.Common?.Type.Kind==NativeScalarKind.Int?"7":"typed "+literal.Sql,literal.BinaryHex,H("mixed current "+c.Key.Name));
            return new(c,observed,literal.Sql,literal.BinaryHex,historical,L.DecodeMissing(c.Native,historical)!,H("mixed default "+c.Key.Name+history));
        }
        var boolean=Type(16,"bool",-1,"boolean",1,true,"boolsend");
        var bigint=Type(20,"int8",-1,"bigint",8,true,"int8send");
        ImmutableArray<A.DefaultColumn> mixedOld=[NoDefault(Col("id",1,integer,false,"dst")),NoDefault(Col("old_real",2,real,true,"dst"))];
        ImmutableArray<A.DefaultColumn> prefix=[NoDefault(Col("id",1,integer,false,"src")),NoDefault(Col("old_real",2,real,true,"src"))];
        ImmutableArray<A.DefaultColumn> MixedTail(string side,bool requiredNoDefault=false)=>[
            CommonDefault(Col("new_int",3,integer,true,side),Convert.FromHexString("07000000"),side=="src"?"00000003":"00000007"),
            Default(Col("new_real",4,real,false,side),real,cohort[0].Datum,cohort[0].Wire,cohort[0].Sql,side=="src"?"3fa00000":cohort[0].Wire),
            CommonDefault(Col("new_bigint",5,bigint,false,side),Convert.FromHexString("0800000000000000"),"0000000000000008"),
            NoDefault(Col("new_flag",6,boolean,!requiredNoDefault,side))];
        var mixedTarget=Table(Scope(false,mixedOld),mixedOld,"dst");
        var mixedRight=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(mixedOld.Select(CatalogCol)),[]);
        A.AdditionalDefaultRows MixedRows(A.AdditionalDefaultTable t,ImmutableArray<ImmutableArray<NativeScalarValue>> vs)
        {var witness=S.Capture(A.AdditionalAppendProjection(t.Scope),vs);return new(witness,vs,ModelJson.Hash(ModelJson.Serialize(new{t.Digest,witness})));}
        ImmutableArray<ImmutableArray<NativeScalarValue>> mixedValues=[[Bytes("00000001"),Bytes("80000000")],[Bytes("00000001"),Bytes("80000000")],[Bytes("00000002"),NativeScalarValue.Null]];
        foreach(var needsEmpty in new[]{false,true})
        {
            var tail=MixedTail("src",needsEmpty);ImmutableArray<A.DefaultColumn> defs=[..prefix,..tail];var mixedSource=Table(Scope(true,defs),defs,"src");
            var mixedLeft=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(defs.Select(CatalogCol)),[]);
            var differences=tail.Select(c=>{var o=CatalogCol(c);return new Difference(o.Id,o.Key,ChangeAction.Add,o.Definition,null,true,null,[table.Id],[Risk.Locking]);}).ToImmutableArray();
            var mixedReport=new ComparisonReport(Engine.PostgreSql,mixedLeft,mixedRight,differences,[],SourceEndpoint:se,TargetEndpoint:te);
            var mixedRequest=new SelectionRequest(mixedLeft.Fingerprint,mixedRight.Fingerprint,differences.Select(d=>d.Id).Reverse().ToImmutableArray(),false,false,se,te);
            var populated=MixedRows(mixedTarget,mixedValues);var empty=MixedRows(mixedTarget,[]);var boundRows=needsEmpty?empty:populated;
            var mixed=A.BindMixedAdditionalDefaultDraft(mixedReport,mixedRequest,mixedSource,mixedTarget,boundRows);
            Check(mixed is {CanApply:false}&&!A.MixedAdditionalDefaultNativeQualified&&mixed.NeedsEmpty==needsEmpty&&mixed.HasHistoricalEffect==!needsEmpty&&
                mixed.Cells.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(3,4))&&mixed.Cells[0].HasDefault&&mixed.Cells[0].Nullable&&mixed.Cells[1].HasDefault&&!mixed.Cells[1].Nullable&&
                mixed.Cells[2].BinaryHex=="0000000000000008"&&mixed.Cells[2].Command.Contains("DEFAULT '8'::pg_catalog.int8",StringComparison.Ordinal)&&!mixed.Cells[3].HasDefault,"closed mixed int4/common/additional nullable and required literal/no-default suffix plan");
            var globals=new[]{A.CheckEnvironmentEvidence,A.DefaultEnvironmentEvidence,A.ViewEnvironmentEvidence,A.UniqueEnvironmentEvidence};
            string Marker(ObjectKey k)=>"PostgreSQL independent DEFAULT column: "+k.Id;
            string Proof(ObjectKey k)=>"PostgreSQL independent integer DEFAULT proof: "+ModelJson.Serialize(new{Id=k.Id,Literal=7});
            var sourceMarkers=globals.Concat(new[]{Marker(prefix[0].Column.Key),Marker(tail[0].Column.Key),Marker(tail[2].Column.Key),Proof(tail[0].Column.Key),"source-only unrelated marker"});
            var targetMarkers=globals.Concat(new[]{Marker(mixedOld[0].Column.Key),"target unrelated marker"});
            var coverageReport=mixedReport with{Source=CatalogSnapshot.Create(Engine.PostgreSql,mixedLeft.Objects,sourceMarkers),Target=CatalogSnapshot.Create(Engine.PostgreSql,mixedRight.Objects,targetMarkers)};
            var coverageRequest=mixedRequest with{SourceFingerprint=coverageReport.SourceFingerprint,TargetFingerprint=coverageReport.TargetFingerprint};
            var coverageDraft=A.BindMixedAdditionalDefaultDraft(coverageReport,coverageRequest,mixedSource,mixedTarget,boundRows)!;
            var predicted=A.ProjectMixedAdditionalDefaultCoverage(coverageReport,coverageDraft);
            Check(predicted is not null&&predicted.CoverageLimits.ToHashSet(StringComparer.Ordinal).SetEquals(targetMarkers.Concat(new[]{Marker(tail[0].Column.Key),Marker(tail[2].Column.Key),Proof(tail[0].Column.Key)})),"mixed native coverage adds observed exact int4 and common integer markers, preserves target unrelated markers only");
            Check(A.ProjectMixedAdditionalDefaultCoverage(coverageReport with{Source=CatalogSnapshot.Create(Engine.PostgreSql,mixedLeft.Objects,sourceMarkers.Where(m=>m!=Proof(tail[0].Column.Key)))},coverageDraft) is null&&
                A.ProjectMixedAdditionalDefaultCoverage(coverageReport with{Target=CatalogSnapshot.Create(Engine.PostgreSql,mixedRight.Objects,targetMarkers.Append(Marker(tail[0].Column.Key)))},coverageDraft) is null,"missing source native proof or target preexisting selected marker prevents coverage projection");
            var placeholder=A.BindMixedAdditionalDefaultDraft(coverageReport,coverageRequest,mixedSource,mixedTarget,empty)!;
            var previewSource=new A.MixedDefaultRead(new(coverageReport.Source,mixedSource,"source_reader",null),[]);
            var previewTarget=new A.MixedDefaultRead(new(coverageReport.Target,mixedTarget,"target_reader",null),[]);
            var metadataProof=A.MixedAdditionalDefaultWebExecution.MetadataDigest(placeholder,predicted!,previewSource,previewTarget,coverageReport,coverageRequest);
            Check(metadataProof==A.MixedAdditionalDefaultWebExecution.MetadataDigest(coverageDraft,predicted!,previewSource,previewTarget,coverageReport,coverageRequest)&&
                A.MixedAdditionalDefaultWebQualified,"mixed Web metadata-only placeholder does not attest or bind a fictional row count");
            Check(metadataProof!=A.MixedAdditionalDefaultWebExecution.MetadataDigest(coverageDraft,predicted!,previewSource,previewTarget with{Revisions=[new(1,new(9,0,1),null,null)]},coverageReport,coverageRequest),"actual target catalog tuple revisions bind mixed Web metadata");
            Check(A.BindMixedAdditionalDefaultDraft(mixedReport,mixedRequest with{ObjectIds=mixedRequest.ObjectIds.RemoveAt(0)},mixedSource,mixedTarget,boundRows) is null&&
                A.BindMixedAdditionalDefaultDraft(mixedReport,mixedRequest,mixedSource,mixedTarget,boundRows with{Digest=H("forged rows")}) is null,"mixed composition partial suffix or detached row digest refused");
            if(needsEmpty)Check(A.BindMixedAdditionalDefaultDraft(mixedReport,mixedRequest,mixedSource,mixedTarget,populated) is null,"required no-default member requires entire target truly empty");
            ImmutableArray<A.DefaultColumn> afterDefs=[..mixedOld,..MixedTail("dst",needsEmpty)];var after=Table(Scope(false,afterDefs),afterDefs,"dst");
            var expectedValues=needsEmpty?ImmutableArray<ImmutableArray<NativeScalarValue>>.Empty:mixedValues.Select(r=>r.AddRange(new[]{Bytes("00000007"),Bytes(cohort[0].Wire),Bytes("0000000000000008"),NativeScalarValue.Null})).ToImmutableArray();
            var afterRows=MixedRows(after,expectedValues);
            Check(mixed!.MatchesNativeAfter(after,afterRows)&&mixed.ExpectedRows==afterRows.Witness,"mixed complete binary projection retains duplicate/negative-zero old values and predicts per-column historical effect");
            Check(!mixed.MatchesNativeAfter(after with{Columns=after.Columns.SetItem(2,after.Columns[2] with{Missing=mixedSource.Columns[2].Missing})},afterRows)&&
                !mixed.MatchesNativeAfter(after with{Raw=H("changed raw")},afterRows)&&!mixed.MatchesNativeAfter(after with{Permissions=H("changed ACL")},afterRows)&&
                !mixed.MatchesNativeAfter(after with{Scope=after.Scope with{FileNode=111}},afterRows),"mixed source historical missing copying, raw/ACL/physical drift rejected");
            if(!needsEmpty)Check(!mixed.MatchesNativeAfter(after,MixedRows(after,expectedValues.RemoveAt(0)))&&
                !mixed.MatchesNativeAfter(after,MixedRows(after,expectedValues.SetItem(0,expectedValues[0].SetItem(1,Bytes("00000000"))))),"mixed duplicate removal or bitwise old value changes refused");
        }
        // Explicit preserve-new-historical-NULL alternative, separate from
        // current mixed/normal ADD with historical default and existing SET.
        ImmutableArray<A.DefaultColumn> PreserveTail(string side)=>[
            CommonDefault(Col("preserve_int",3,integer,true,side),Convert.FromHexString("07000000"),"00000003"),
            Default(Col("preserve_real",4,real,true,side),real,cohort[0].Datum,cohort[0].Wire,cohort[0].Sql,"3fa00000"),
            CommonDefault(Col("preserve_bigint",5,bigint,true,side),Convert.FromHexString("0800000000000000"),"0000000000000001")];
        var preserveTail=PreserveTail("src");ImmutableArray<A.DefaultColumn> preserveDefs=[..prefix,..preserveTail];
        var preserveSource=Table(Scope(true,preserveDefs),preserveDefs,"src");
        string PreserveMarker(ObjectKey k)=>"PostgreSQL independent DEFAULT column: "+k.Id;
        string PreserveProof(ObjectKey k)=>"PostgreSQL independent integer DEFAULT proof: "+ModelJson.Serialize(new{Id=k.Id,Literal=7});
        var preserveGlobals=new[]{A.CheckEnvironmentEvidence,A.DefaultEnvironmentEvidence,A.ViewEnvironmentEvidence,A.UniqueEnvironmentEvidence};
        var preserveTargetCoverage=preserveGlobals.Append(PreserveMarker(mixedOld[0].Column.Key)).Append("target unrelated");
        var preserveSourceCoverage=preserveGlobals.Concat(new[]{PreserveMarker(prefix[0].Column.Key),PreserveMarker(preserveTail[0].Column.Key),PreserveMarker(preserveTail[2].Column.Key),PreserveProof(preserveTail[0].Column.Key),"source unrelated"});
        var preserveLeft=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(preserveDefs.Select(CatalogCol)),preserveSourceCoverage);
        var preserveRight=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(mixedOld.Select(CatalogCol)),preserveTargetCoverage);
        var preserveDiffs=preserveTail.Select(c=>{var o=CatalogCol(c);return new Difference(o.Id,o.Key,ChangeAction.Add,o.Definition,null,true,null,[table.Id],[Risk.Locking]);}).ToImmutableArray();
        var preserveReport=new ComparisonReport(Engine.PostgreSql,preserveLeft,preserveRight,preserveDiffs,[],SourceEndpoint:se,TargetEndpoint:te);
        var preserveSelection=new SelectionRequest(preserveLeft.Fingerprint,preserveRight.Fingerprint,preserveDiffs.Select(d=>d.Id).Reverse().ToImmutableArray(),false,false,se,te){HistoricalDefaultIntent=A.PreserveNewNullableHistoryIntent};
        foreach(var oldRows in new[]{mixedValues,ImmutableArray<ImmutableArray<NativeScalarValue>>.Empty})
        {
            var actual=MixedRows(mixedTarget,oldRows);var d=A.BindPreserveHistoryDefaultDraft(preserveReport,preserveSelection,A.PreserveNewNullableHistoryIntent,preserveSource,mixedTarget,actual);
            Check(d is {CanApply:false}&&!A.PreserveNewNullableHistoryNativeQualified&&d.Intent=="preserve_new_nullable_rows_as_null"&&d.Cells.Length==3&&
                d.Cells.All(c=>c.AddSql.EndsWith(" NULL;",StringComparison.Ordinal)&&!c.AddSql.Contains("DEFAULT",StringComparison.Ordinal)&&c.SetSql.Contains(" SET DEFAULT ",StringComparison.Ordinal))&&
                d.Cells.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(3,3))&&d.OldRows.RowCount==oldRows.Length,"explicit independent closed historical preservation, ordered nullable ADD then SET only");
            var capturedSource=new A.MixedDefaultRead(new(preserveLeft,preserveSource,"source_reader",null),[]);
            var capturedTarget=new A.MixedDefaultRead(new(preserveRight,mixedTarget,"target_reader",actual),[]);
            var effect=A.PreserveHistoryDefaultWebExecution.EffectDigest(d!,capturedSource,capturedTarget,preserveReport,preserveSelection);
            var changed=A.PreserveHistoryDefaultWebExecution.EffectDigest(d!,capturedSource,capturedTarget with{Read=capturedTarget.Read with{Rows=actual with{Digest=H("different actual row witness")}}},preserveReport,preserveSelection);
            var metadata=A.PreserveHistoryDefaultWebExecution.MetadataDigest(d!,capturedSource,capturedTarget,effect);
            Check(effect!=changed&&metadata!=A.PreserveHistoryDefaultWebExecution.MetadataDigest(d!,capturedSource,capturedTarget with{Revisions=[new(1,new(9,0,1),null,null)]},effect)&&!A.PreserveHistoryDefaultWebQualified,
                "exact actual read-only historical row digest/count and target native revisions bound by closed explicit Web review");
            var witnessOnly=A.PreserveHistoryDefaultWitnessOnly(capturedTarget);
            Check(witnessOnly.Rows is {} retainedRows&&retainedRows.Values.IsEmpty&&retainedRows.Witness==actual.Witness&&retainedRows.Digest==actual.Digest&&
                A.PreserveHistoryDefaultWebExecution.EffectDigest(d!,capturedSource,witnessOnly,preserveReport,preserveSelection)==effect&&
                A.PreserveHistoryDefaultWebExecution.MetadataDigest(d!,capturedSource,witnessOnly,effect)==metadata,"sealed preserve preview retains only complete witness and digest, not raw tuple values; fresh effect and metadata identity unchanged");
            Check(d!.ExpectedTarget.CoverageLimits.Contains(PreserveProof(preserveTail[0].Column.Key),StringComparer.Ordinal)&&!d.Intermediate.CoverageLimits.Contains(PreserveProof(preserveTail[0].Column.Key),StringComparer.Ordinal)&&
                d.Intermediate.CoverageLimits.Contains(PreserveMarker(preserveTail[0].Column.Key),StringComparer.Ordinal)&&d.ExpectedTarget.CoverageLimits.Contains("target unrelated",StringComparer.Ordinal)&&!d.ExpectedTarget.CoverageLimits.Contains("source unrelated",StringComparer.Ordinal),"exact intermediate no-default vs final current DEFAULT coverage preserved");
            Check(A.BindPreserveHistoryDefaultDraft(preserveReport,preserveSelection,"fill_new_nullable_rows_with_default",preserveSource,mixedTarget,actual) is null&&
                A.BindPreserveHistoryDefaultDraft(preserveReport,preserveSelection,"",preserveSource,mixedTarget,actual) is null&&
                A.BindPreserveHistoryDefaultDraft(preserveReport,preserveSelection with{ObjectIds=preserveSelection.ObjectIds.RemoveAt(0)},A.PreserveNewNullableHistoryIntent,preserveSource,mixedTarget,actual) is null&&
                A.BindPreserveHistoryDefaultDraft(preserveReport,preserveSelection,A.PreserveNewNullableHistoryIntent,preserveSource,mixedTarget,actual with{Digest=H("forged rows")}) is null,"absent/other intent, partial selection or detached full rows rejected");
            var expectedRows=oldRows.Select(r=>r.AddRange(Enumerable.Repeat(NativeScalarValue.Null,3))).ToImmutableArray();
            ImmutableArray<A.DefaultColumn> middleDefs=[..mixedOld,..preserveTail.Select(c=>NoDefault(c.Column with{NativeSha256=H("middle "+c.Column.Key.Id)}))];
            var middle=Table(Scope(false,middleDefs),middleDefs,"dst");
            ImmutableArray<A.DefaultColumn> finalDefs=[..mixedOld,..PreserveTail("dst").Select(c=>c with{Historical=missing,Missing=(c.Column.Extra is not null?X.DecodeMissing(c.Column.Native,missing):L.DecodeMissing(c.Column.Native,missing))!,Digest=H("preserve final "+c.Column.Key.Id)})];
            var final=Table(Scope(false,finalDefs),finalDefs,"dst");
            var actualMiddle=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(middleDefs.Select(CatalogCol)),d.Intermediate.CoverageLimits);
            var actualFinal=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(finalDefs.Select(CatalogCol)),d.ExpectedTarget.CoverageLimits);
            Check(actualMiddle.Fingerprint==d.Intermediate.Fingerprint&&actualFinal.Fingerprint==d.ExpectedTarget.Fingerprint&&
                d.IntermediateMatches(actualMiddle,middle,MixedRows(middle,expectedRows))&&d.After(actualFinal,final,MixedRows(final,expectedRows)),"both independently formed catalog stages exactly retain all old cells plus NEW historical NULLs and final no missing values");
            Check(!d.IntermediateMatches(d.ExpectedTarget,final,MixedRows(final,expectedRows))&&!d.After(d.Intermediate,middle,MixedRows(middle,expectedRows))&&
                !d.After(d.ExpectedTarget,final with{Columns=final.Columns.SetItem(2,final.Columns[2] with{Historical=preserveTail[0].Historical,Missing=preserveTail[0].Missing})},MixedRows(final,expectedRows))&&
                !d.After(d.ExpectedTarget,final with{Raw=H("changed raw")},MixedRows(final,expectedRows)),"cannot skip intermediate or substitute source historical missing bytes/raw drift");
            if(!oldRows.IsEmpty)Check(!d.After(d.ExpectedTarget,final,MixedRows(final,expectedRows.SetItem(0,expectedRows[0].SetItem(2,Bytes("00000007"))))),"normal ADD DEFAULT historical fill cannot satisfy explicit preserve-NULL contract");
        }
    }
    internal static void Run()
    {
        var real=Type(700,"float4",-1,"real",4,true,"float4send");var dbl=Type(701,"float8",-1,"double precision",8,true,"float8send");
        var timetz=Type(1266,"timetz",-1,"time with time zone",12,false,"timetz_send");
        var interval=Type(1186,"interval",-1,"interval",16,false,"interval_send");
        var t=new byte[12];BinaryPrimitives.WriteInt64LittleEndian(t,86400000000L);BinaryPrimitives.WriteInt32LittleEndian(t.AsSpan(8),-19800);
        var i=new byte[16];BinaryPrimitives.WriteInt64LittleEndian(i,-1234567);BinaryPrimitives.WriteInt32LittleEndian(i.AsSpan(8),3);BinaryPrimitives.WriteInt32LittleEndian(i.AsSpan(12),-2);
        var cohort=new[]{(real,Convert.FromHexString("00002040"),"40200000","'2.5'::pg_catalog.float4"),
            (dbl,Convert.FromHexString("0000000000000080"),"8000000000000000","'-0'::pg_catalog.float8"),
            (timetz,t,"000000141dd76000ffffb2a8","'24:00:00.000000+05:30:00'::pg_catalog.timetz"),
            (interval,i,"ffffffffffed297900000003fffffffe","'-2 mons 3 days -1234567 microseconds'::pg_catalog.interval")};
        foreach(var (type,bytes,wire,sql) in cohort)
        {
            var raw=Raw(type,bytes);var decoded=X.Normalize(type,raw);
            Check(decoded is not null&&decoded.BinaryHex==wire&&decoded.Sql==sql,"exact generated typed binary literal "+type.Native.Name);
            var n=new L.NativeDefault(12,raw,"independent observed deparse",wire,H("native"));
            Check(X.Bind(type,n)?.Value==decoded&&X.Bind(type,n with{IndependentBinaryHex="00"}) is null,"independent send equality "+type.Native.Name);
            Check(X.DecodeMissing(type,Missing(type,wire)) is {Present:true} m&&m.BinaryHex==wire,"historical array exact "+type.Native.Name);
            var bad=Missing(type,wire);var malformed=bad.ArraySend.ToArray();malformed[15]=2;
            Check(X.DecodeMissing(type,bad with{ArraySend=malformed.ToImmutableArray()}) is null&&X.DecodeMissing(type,bad with{NativeEvidenceSha256="no"}) is null,"malformed historic array rejected "+type.Native.Name);
            Check(X.Normalize(type,"{FUNCEXPR "+raw+"}") is null&&X.Normalize(type,raw.Replace(":constisnull false",":constisnull true")) is null,"non singleton/nonvalue rejected "+type.Native.Name);
        }
        Check(X.Normalize(real,Raw(real,Convert.FromHexString("0000807f"))) is null&&X.Normalize(real,Raw(real,Convert.FromHexString("0100c07f"))) is null,"unqualified special floating defaults fail closed");
        Check(X.Normalize(timetz with{Native=timetz.Native with{Typmod=3,FormatType="time(3) with time zone"}},Raw(timetz,t)) is not null,"exact precision-valid temporal descriptor");
        Check(X.Normalize(timetz with{SendOid=20000},Raw(timetz,t)) is null&&X.Normalize(interval,Raw(interval,i[..12])) is null,"wrong native send or datum width refused");
        DraftChecks(cohort);
        Check(!A.AdditionalDefaultNativeQualified,"additional literal route remains closed");
    }
}
