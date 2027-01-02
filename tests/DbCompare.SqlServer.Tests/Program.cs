using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
if(args is ["--typed-existing-default-fill-lab"])return await TypedExistingDefaultFillLab.Run();
if(args is ["--typed-null-fill-offline"])return SqlServerTypedNullFillTests.Run();
if(args is ["--additional-scalar-offline"])return SqlServerAdditionalScalarTests.Run();
if(args is ["--additional-nullable-append-offline"])return SqlServerAdditionalNullableAppendTests.Run();
if(args is ["--additional-required-empty-native-lab"])return await AdditionalRequiredEmptyAppendNativeLab.Run();
if(args is ["--additional-nullable-append-native-lab"])return await AdditionalNullableAppendNativeLab.Run();
if(args is ["--additional-scalar-native-lab"])return await AdditionalScalarNativeLab.Run();
if(args is ["--integer-default-native-lab"])return await IntegerDefaultNativeLab.Run();
if(args is ["--additional-default-native-lab"])return await AdditionalDefaultNativeLab.Run();
if(args is ["--additional-direct-null-offline"])return AdditionalDirectNullabilityOffline.Run();
if(args is ["--additional-direct-null-lab"])return await AdditionalDirectNullabilityLab.Run();
if(args is ["--additional-existing-fill-lab"])return await AdditionalExistingDefaultFillLab.Run();
if(args is ["--additional-existing-fill-offline"])return AdditionalFillNativeOffline.Run();
if(args is ["--additional-default-native-offline"])return AdditionalDefaultNativeOffline.Run();
if(args is ["--typed-default-native-offline"])return TypedDefaultNativeOffline.Run();
if(args is ["--nullable-with-values-native-lab"])return await NullableWithValuesNativeLab.Run();
if(args is ["--typed-default-native-lab"])return await TypedDefaultNativeLab.Run();
if(args is ["--integer-default-contract-offline"])return SqlServerIntegerDefaultContractTests.Run();
if(args is ["--typed-literal-default-offline"])return SqlServerTypedLiteralDefaultTests.Run();
if(args is ["--required-empty-append-native-lab"])return await RequiredEmptyAppendNativeLab.Run();
if(args is ["--append-nullable-native-lab"])return await AppendNullableNativeLab.Run();
if(args is ["--mixed-additional-suffix-offline"])return MixedAdditionalSuffixOffline.Run();
if(args is ["--mixed-additional-suffix-native-lab"])return await MixedAdditionalSuffixNativeLab.Run();
if(args is ["--multi-default-append-native-lab"])return await MultiDefaultAppendNativeLab.Run();
if(args is ["--append-nullable-offline"])return SqlServerAppendNullableColumnsOffline.Run();
if(args is ["--native-widening-lab"])return await NativeWideningLab.Run();
if(args is ["--closed-widening-offline"])return SqlServerClosedWideningContractTests.Run();
if(args is ["--native-existing-default-fill-lab"])return await NativeExistingDefaultFillLab.Run();
if(args is ["--native-direct-nullability-lab"])return await NativeDirectNullabilityLab.Run();
if(args is ["--direct-nullability-contract-offline"])return SqlServerDirectNullabilityContractTests.Run();
if(args is ["--ordinary-table-commands-offline"])return SqlServerOrdinaryTableCommandsTests.Run();
if(args is ["--new-table-components-offline"])return SqlServerNewTableComponentContractTests.Run();
if(args is ["--schema-composition-observation-readonly"])return await SchemaCompositionReadOnlyLab.Run();
if(args is ["--schema-composition-writer-rollback-lab"])return await SchemaCompositionWriterRollbackLab.Run();
if(args is ["--schema-composition-observation-offline"])return SchemaCompositionObservationOffline.Run();
if(args is ["--schema-composition-graph-offline"])return SchemaCompositionGraphOffline.Run();
if(args is ["--abs-default-closed-offline"])return AbsDefaultClosedLab.Offline();
if (args is ["--variable-table-native-lab"])return await VariableTableNativeLab.Run();
if (args is ["--compound-identity-native-lab"])return await CompoundIdentityNativeLab.Run();
if (args is ["--ordinary-schema-composition-native-lab"])return await OrdinarySchemaCompositionNativeLab.Run();
if (args is ["--ordinary-schema-composition-offline"])return OrdinarySchemaCompositionOffline.Run();
if (args is ["--reorder-draft"])
{
    static CatalogSnapshot Side(bool reverse, bool nullable = false, bool indexed = false)
    {
        var set = RelaxSet("items", false);
        var root = JsonNode.Parse(set[0].Definition)!.AsObject();
        var left = root["columns"]![0]!.DeepClone().AsObject();
        var right = left.DeepClone().AsObject();
        left["name"] = reverse ? "code" : "id";
        right["name"] = reverse ? "id" : "code";
        right["ordinal"] = 2;
        right["is_nullable"] = nullable;
        root["columns"] = new JsonArray(left, right);
        if (indexed) root["indexes"] = new JsonArray(new JsonObject());
        var objects = TypedTable("items", left, right);
        objects[0] = objects[0] with { Definition = root.ToJsonString() };
        return AutoRelaxSnap(objects);
    }
    var table = new ObjectKey(ObjectKind.Table, "dbo", "items");
    var source = Side(true);
    var target = Side(false);
    var src = DropObs("source","10.1.1.2",source);
    var dst = DropObs("destination","10.1.1.3",target);
    var selection = new SelectionRequest(source.Fingerprint,target.Fingerprint,[table.Id],false,false,
        new("source","fixture"),new("destination","fixture"));
    var data = new SqlServerReorderDraft.Destination(table,dst.Identity!,dst.Objects[table.Id].ObjectId,
        target.Fingerprint,3,[new(1,7),new(1,7),new(int.MinValue,int.MaxValue)],8192);
    SqlServerReorderDraft.Review? Plan(SqlServerReorderDraft.Destination d) =>
        SqlServerReorderDraft.Plan(source,target,src,dst,selection,d);
    var review = Plan(data) ?? throw new Exception("Missing draft");
    Check(review.First.Name=="code" && review.Second.Name=="id" && review.PayloadBytes==24, "Ordinal mapping and payload");
    Check(SqlServerReorderDraft.PreservesRows(review,data.Rows,[new(int.MaxValue,int.MinValue),new(7,1),new(7,1)]), "Tuple multiset");
    Check(!SqlServerReorderDraft.PreservesRows(review,data.Rows,[new(7,1),new(7,1),new(7,1)]), "Duplicate drift");
    Check(!SqlServerReorderDraft.PreservesRows(review,data.Rows,data.Rows), "Wrong order");
    Check(!SqlServerReorderDraft.PreservesRows(review,[new(1,8),new(1,8),new(1,8)],[new(8,1),new(8,1),new(8,1)]), "Unreviewed initial data");
    var expectedRows = ImmutableArray.Create(new SqlServerReorderDraft.Row(7,1),new(7,1),new(int.MaxValue,int.MinValue));
    var originalPhysical = dst.Objects[table.Id];
    var replacement = originalPhysical with { ObjectId = originalPhysical.ObjectId + 1000, Modified="2026-12-31T19:00:00" };
    var post = dst with { Objects=dst.Objects.SetItem(table.Id,replacement) };
    Check(review.Postcondition.Matches(source,post,expectedRows), "Expected observed reconstructed catalog and duplicate multiset");
    Check(!review.Postcondition.Matches(source,dst,expectedRows), "Physical replacement required");
    Check(!review.Postcondition.Matches(target,post,expectedRows), "Exact selected ordinals required");
    Check(!review.Postcondition.Matches(source,post,[new(7,1),new(7,1),new(7,1)]), "Expected duplicate multiset required");
    Check(!review.Postcondition.Matches(source,post with { Identity=src.Identity },expectedRows), "Destination physical identity required");
    Check(!review.Postcondition.Matches(source,post with { DdlSafe=false },expectedRows), "Observed DDL safety required");
    var schemaEntry = dst.Objects.Values.Single(o=>o.Key.Kind==ObjectKind.Schema);
    Check(!review.Postcondition.Matches(source,post with { Objects=post.Objects.SetItem(schemaEntry.Key.Id,schemaEntry with {SchemaId=schemaEntry.SchemaId+99}) },expectedRows), "Unselected physical schema preserved");
    var alteredPost = CatalogSnapshot.Create(Engine.SqlServer,source.Objects.Select(o=>o.Key.Kind==ObjectKind.Schema?o with {Supported=false}:o),source.CoverageLimits);
    Check(!review.Postcondition.Matches(alteredPost,post,expectedRows), "Unselected logical objects preserved");
    Check(!review.Postcondition.Matches(CatalogSnapshot.Create(Engine.SqlServer,source.Objects,source.CoverageLimits.Add("unknown")),post,expectedRows), "Observed coverage preserved");
    Check(!review.MatchesConsent("old",true,true,true) && !review.MatchesConsent(review.ReviewHash,true,false,true), "Review and maintenance");
    Check(Plan(data with { Rows = data.Rows.Reverse().ToImmutableArray() }) == review, "Stable heap order");
    Check(Plan(data with { ObjectId = 999 }) is null, "Physical binding");
    Check(SqlServerReorderDraft.Plan(source,target,src,dst,selection with { ObjectIds = [] },data) is null, "Explicit table selection");
    Check(review.MatchesConsent(review.ReviewHash,true,true,true) && !review.MatchesConsent(review.ReviewHash,false,true,true)
        && !review.MatchesConsent(review.ReviewHash,true,true,false), "Backup and specific consent");
    Check(Plan(data with { Rows = [new(1,8),new(1,7),new(int.MinValue,int.MaxValue)] })?.ReviewHash != review.ReviewHash, "Destination values bound");
    Check(Plan(data with { TotalRows = 4 }) is null, "Partial data");
    Check(Plan(data with { Database = src.Identity! }) is null, "Source rows excluded");
    Check(Plan(data with { ReservedBytes = null })?.Preview.Contains("desconhecida")==true, "Unknown storage");
    var state=SqlServerAdapter.CatalogOnly(source,target,
        "Server=source;Database=fixture;Integrated Security=true",
        "Server=destination;Database=fixture;Integrated Security=true",src,dst);
    var diff=state.Report.Differences.Single(c=>c.Id==table.Id);
    Check(diff.ExportSupported && diff.SelectionGranularity==SqlServerReorderDraft.PreviewLabel &&
        state.Report.Rows.Single(r=>r.Key==table).Selectable,"Ordinary reorder visible for explicit review");
    Check(state.Report.Differences.Where(c=>c.Key.Kind==ObjectKind.Column).All(c=>!c.ExportSupported),
        "Columns cannot be individually applied or exported");
    var preview=SqlServerReorderDraft.PreviewPlan(state.Report,selection,review);
    Check(SqlServerAdapter.IsReorderPreview(preview) && preview.Included.SequenceEqual([table.Id]) &&
        preview.Script.Split('\n',StringSplitOptions.RemoveEmptyEntries).All(l=>l.StartsWith("--")),
        "Only non-executable comments through normal export model");
    Check(preview.Script.Contains("3 linhas")&&!preview.Script.Contains(int.MinValue.ToString()) &&
        preview.Script.Contains(review.ReviewHash) && preview.Script.Contains(review.Postcondition.Fingerprint), "Review binds count, mapping and expected observed postcondition without exposing row values");
    Check(preview.PlanSha256 != SqlServerReorderDraft.PreviewPlan(state.Report,selection,
        Plan(data with { Rows=[new(1,8),new(1,7),new(int.MinValue,int.MaxValue)] })!).PlanSha256,
        "Changed reviewed pairs change plan hash");
    var restored = DropObs("restored-copy","10.1.1.4",target);
    SqlServerReorderDraft.Review? Recovery(CatalogSnapshot catalog,DropObservation observation,ImmutableArray<SqlServerReorderDraft.Row> values) =>
        SqlServerReorderDraft.BindRecovery(review,target,src,dst,catalog,observation,values);
    var withRecovery=Recovery(target,restored,data.Rows)??throw new Exception("Matching independent copy unavailable");
    Check(withRecovery.RecoveryHash?.Length==64&&withRecovery.ReviewHash!=review.ReviewHash,"Independent matching copy binds a different review");
    Check(Recovery(target,restored,data.Rows.Reverse().ToImmutableArray())==withRecovery,"Copy row order irrelevant and duplicates preserved");
    Check(Recovery(target,dst,data.Rows) is null&&Recovery(target,src,data.Rows) is null,"Source and target rejected as recovery copy");
    Check(Recovery(target,restored with {Identity=dst.Identity! with {Address="10.1.1.99"}},data.Rows) is null,"Same database identity via another interface rejected");
    Check(Recovery(source,restored,data.Rows) is null&&Recovery(Side(false,true),restored,data.Rows) is null,"Copy must match original target ordinal and nullability");
    Check(Recovery(target,restored,[]) is null&&Recovery(target,restored,[new(1,7),new(1,7),new(1,7)]) is null,"Copy row count and complete duplicate multiset must match");
    Check(Recovery(target,restored with {DdlSafe=false},data.Rows) is null,"Unqualified observed catalog rejected");
    Check(SqlServerReorderDraft.BindRecovery(review,source,src,dst,target,restored,data.Rows) is null,"Copy cannot bind different original review catalog");
    var recoveryPlan=SqlServerReorderDraft.PreviewPlan(state.Report,selection,withRecovery);
    var trial=SqlServerReorderPreparation.Bind(recoveryPlan,recoveryPlan,withRecovery)??throw new Exception("Missing typed trial");
    Check(!SqlServerReorderPreparation.SpaceQualified(3,null,8L*1024*1024)&&!SqlServerReorderPreparation.SpaceQualified(3,8L*1024*1024,1)&&SqlServerReorderPreparation.SpaceQualified(10000,8L*1024*1024,8L*1024*1024)&&!SqlServerReorderPreparation.SpaceQualified(10001,long.MaxValue,long.MaxValue),"Native capacity evidence required, bounded reserve");
    Check(trial.CreateShadow=="CREATE TABLE [dbo].[__bluegate_reorder_trial] ([code] int NOT NULL, [id] int NOT NULL);"&&
        trial.CopyRows=="INSERT INTO [dbo].[__bluegate_reorder_trial] ([code], [id]) SELECT [code], [id] FROM [dbo].[items];",
        "Fixed shadow and named bounded copy only");
    Check(SqlServerReorderPreparation.Bind(preview,preview,review) is null,"Preparation requires recovered copy");
    Check(SqlServerReorderPreparation.Bind(recoveryPlan,preview,withRecovery) is null,"Preparation requires unchanged reviewed plan");
    Check(SqlServerReorderPreparation.Bind(recoveryPlan,recoveryPlan,withRecovery with {ReviewHash="different"}) is null,"Preparation binds exact review evidence");
    Check(trial.Accepts(recoveryPlan,trial.ConsentHash,trial.Consent,true,true,true,true),"Separate preparation approval binds exact evidence");
    Check(trial.FinalConsentHash.Length==64&&trial.FinalConsentHash!=trial.ConsentHash&&trial.FinalConsent!=trial.Consent,"Final approval distinct from rollback trial");
    Check(trial.AcceptsFinal(recoveryPlan,trial.FinalConsentHash,trial.FinalConsent,true,true,true,true),"Final approval exact recovery plan, typed operation and distinct identity confirmation");
    Check(!trial.AcceptsFinal(recoveryPlan,trial.ConsentHash,trial.Consent,true,true,true,true)&&!trial.AcceptsFinal(recoveryPlan,trial.FinalConsentHash,trial.FinalConsent,true,true,true,false)&&!trial.AcceptsFinal(recoveryPlan,trial.FinalConsentHash,trial.FinalConsent,true,false,true,true),"Trial or missing destructive/backup confirmation cannot authorize replacement");
    Check(!trial.AcceptsFinal(preview,trial.FinalConsentHash,trial.FinalConsent,true,true,true,true),"Final rejects plan without reviewed recovery");
    Check(trial.FinalCommands==trial.CreateShadow+"\n"+trial.CopyRows+"\nDROP TABLE [dbo].[items];\nEXEC sys.sp_rename @objname=N'[dbo].[__bluegate_reorder_trial]', @newname=N'items', @objtype=N'OBJECT';", "Exact bounded final typed commands");

    var trialShadow=new ObjectKey(ObjectKind.Table,"dbo","__bluegate_reorder_trial");
    var shadowObjects=source.Objects.Where(o=>o.Key==table||o.Key.Kind==ObjectKind.Column&&o.Key.Parent==table.Name&&o.Key.Schema==table.Schema)
        .Select(o=>o.Key==table?o with {Key=trialShadow}:o with {Key=new(ObjectKind.Column,trialShadow.Schema,o.Key.Name,trialShadow.Name),Dependencies=[trialShadow.Id]});
    var shadowSnapshot=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Concat(shadowObjects),target.CoverageLimits.Append(SqlServerSimpleIndexApply.UniqueTableEvidence(trialShadow)));
    var shadowObservation=dst with {Objects=dst.Objects.Add(trialShadow.Id,originalPhysical with {Key=trialShadow,ObjectId=originalPhysical.ObjectId+1000,Modified="trial-only"})};
    var sourceObserved=new SqlServerAdapter.ObservedCatalog(source,src,null);var originalObserved=new SqlServerAdapter.ObservedCatalog(target,dst,null);
    var shadowObserved=new SqlServerAdapter.ObservedCatalog(shadowSnapshot,shadowObservation,null);
    Check(trial.Baseline(sourceObserved,originalObserved),"Exact original independent baseline");
    Check(trial.FinalSource(sourceObserved),"Final source physical identity matches exact review");
    Check(!trial.FinalSource(sourceObserved with {Drop=src with {Objects=src.Objects.SetItem(table.Id,src.Objects[table.Id] with {ObjectId=src.Objects[table.Id].ObjectId+1000})}}),"Replaced source physical identity is refused even with equal logical catalog");

    Check(!trial.Baseline(sourceObserved,shadowObserved),"Shadow must be absent before trial and after rollback");
    Check(trial.OnlyShadowAdded(originalObserved,shadowObserved,sourceObserved),"Only expected typed shadow differs, original retained");
    Check(!trial.OnlyShadowAdded(originalObserved,shadowObserved with { Drop=shadowObservation with {Objects=shadowObservation.Objects.SetItem(table.Id,originalPhysical with {Modified="unexpected"})}},sourceObserved),"Original physical drift rejected");
    Check(!trial.OnlyShadowAdded(originalObserved,shadowObserved with { Snapshot=CatalogSnapshot.Create(Engine.SqlServer,shadowSnapshot.Objects,shadowSnapshot.CoverageLimits.Append("unexpected scope"))},sourceObserved),"Unselected coverage drift rejected");

    Check(!trial.Accepts(recoveryPlan,trial.ConsentHash,"APLICAR fixture",true,true,true,true),"Ordinary Apply confirmation cannot authorize trial");
    Check(!trial.Accepts(recoveryPlan,"different",trial.Consent,true,true,true,true)&&
        !trial.Accepts(recoveryPlan,trial.ConsentHash,trial.Consent,true,true,true,false)&&
        !trial.Accepts(recoveryPlan,trial.ConsentHash,trial.Consent,true,false,true,true),"Missing evidence or separate consent refused");

    Check(recoveryPlan.PlanSha256!=preview.PlanSha256&&recoveryPlan.Script.Contains(withRecovery.RecoveryHash!)&&
        !recoveryPlan.Script.Contains("restored-copy")&&!recoveryPlan.Script.Contains("10.1.1.4")&&
        recoveryPlan.Script.Split('\n',StringSplitOptions.RemoveEmptyEntries).All(l=>l.StartsWith("--"))&&
        SqlServerAdapter.IsReorderPreview(recoveryPlan),"Recovery proof in normal review without connection or executable SQL");
    var mixedBlocked=false;
    try { SqlServerReorderDraft.PreviewPlan(state.Report,selection with { AllowDestructive=true },review); }
    catch(PlanBlockedException) { mixedBlocked=true; }
    Check(mixedBlocked,"Destructive opt-in is not accepted in read-only review");
    var catalogBlocked=false;
    try { SqlServerAdapter.PlanCatalog(state,selection); }
    catch(PlanBlockedException e) { catalogBlocked=e.Code=="reorder_read_scope"; }
    Check(catalogBlocked,"Generic catalog planner cannot manufacture reorder preview without read");

    foreach (var other in new[] { target, Side(true,true), Side(true,indexed:true), CatalogSnapshot.Create(Engine.SqlServer,source.Objects,[]) })
        Check(SqlServerReorderDraft.Plan(other,target,src,dst,selection with { SourceFingerprint=other.Fingerprint },data) is null,
            "No reorder, conversion, index or missing proof excluded");
    return 0;
}
static void PermissionColumns(System.Data.DataTable table)
{
    foreach (var name in new[] { "class_id", "major_id", "minor_id" }) table.Columns.Add(name, typeof(int));
    table.Columns.Add("grantee_principal_id", typeof(int)).DefaultValue = 0;
    table.Columns.Add("grantor_principal_id", typeof(int)).DefaultValue = 1;
    table.Columns.Add("type", typeof(string)).DefaultValue = "SL  ";
    table.Columns.Add("permission_name", typeof(string)).DefaultValue = "SELECT";
    table.Columns.Add("state", typeof(string)).DefaultValue = "G";
}
if (args is ["--permission-rows"])
{
    static SqlServerAdapter.NullabilityPermissionEvidence Evidence(params SqlServerAdapter.PermissionRow[] rows)
        => new([.. rows], new(true, true));
    static bool Missing(SqlServerAdapter.PermissionRow row)
    {
        try { Evidence(row); return false; }
        catch (PlanBlockedException) { return true; }
    }
    using var table = new System.Data.DataTable();
    PermissionColumns(table);
    table.Rows.Add(1, 42, 2, 7, 3, "UP  ", "UPDATE", "W");
    using var reader = table.CreateDataReader();
    var snapshot = CatalogSnapshot.Create(Engine.SqlServer, [], []);
    var capture = await SqlServerAdapter.ReadPermissionTargets(snapshot, reader, default);
    var a = capture.Rows.Single();
    Check(a == new SqlServerAdapter.PermissionRow(new(1, 42, 2), 7, 3, "UP  ", "UPDATE", "W"), "Native mapping");
    var b = a with { GranteeId = 0 };
    var prior = Evidence(a, a, b);
    Check(prior.PreservedBy(Evidence(b, a, a)), "Same assignments reordered");
    Check(!prior.PreservedBy(Evidence(a, b, b)), "Multiplicity per assignment");
    Check(!Evidence(a).PreservedBy(Evidence(b)), "Grantee");
    Check(!Evidence(a).PreservedBy(Evidence(a with { GrantorId = 4 })), "Grantor");
    Check(!Evidence(a).PreservedBy(Evidence(a with { State = "G" })), "State");
    Check(!Evidence(a).PreservedBy(Evidence(a with { TypeCode = "SL  ", PermissionName = "SELECT" })), "Permission");
    var c = a with { Target = new(1, 42, 3) };
    Check(!Evidence(a, c with { GranteeId = 0 }).PreservedBy(Evidence(b, c)), "Assignments bound to columns");
    Check(Missing(a with { State = "?" }), "Unknown state");
    Check(Missing(a with { TypeCode = "" }), "Missing type");
    Check(Missing(a with { GrantorId = -1 }), "Missing principal");
    Check(capture.PermissionCoverageComplete is null, "No coverage assertion");
    return 0;
}
if (args is ["--nullability-policy"])
{
    var key = new ObjectKey(ObjectKind.Table, "lab", "items");
    void Profile(string? rows, SqlServerNullabilityExport.NullabilityProfile expected, bool indexed = false)
    {
        List<CatalogObject> objects = [new(key, "{}", true, null, [])];
        if (rows != null) objects.Add(new(new(ObjectKind.Permission, "dbo", "database_permissions"), rows, false, null, []));
        if (indexed) objects.Add(new(new(ObjectKind.Index, "lab", "ix", "items"), "{}", true, null, [key.Id]));
        var catalog = CatalogSnapshot.Create(Engine.SqlServer, objects, []);
        var result = SqlServerNullabilityExport.AssessNullability(catalog, key);
        Check(result == expected && SqlServerNullabilityExport.Independent(catalog, key) ==
            (expected == SqlServerNullabilityExport.NullabilityProfile.Ordinary), expected.ToString());
    }
    const SqlServerNullabilityExport.NullabilityProfile ordinary = SqlServerNullabilityExport.NullabilityProfile.Ordinary;
    const SqlServerNullabilityExport.NullabilityProfile acl = SqlServerNullabilityExport.NullabilityProfile.ExplicitAclUnqualified;
    const SqlServerNullabilityExport.NullabilityProfile missing = SqlServerNullabilityExport.NullabilityProfile.IncompleteObservation;
    Profile("[]", ordinary);
    Profile("""[{"class_desc":"DATABASE"}]""", ordinary);
    Profile("""[{"class_desc":"SCHEMA","objectName":"other"}]""", ordinary);
    Profile("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"lab","objectName":"other"}]""", ordinary);
    Profile("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"other","objectName":"items"}]""", ordinary);
    Profile("""[{"class_desc":"SCHEMA","objectName":"lab"}]""", acl);
    Profile("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"lab","objectName":"items","columnName":null}]""", acl);
    Profile("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"lab","objectName":"items","columnName":"score"}]""", acl);
    Profile(null, missing);
    Profile("[{}]", missing);
    Profile("""[{"class_desc":"SCHEMA","objectName":null}]""", missing);
    Profile("""[{"class_desc":"OBJECT_OR_COLUMN","objectName":"items"}]""", missing);
    Profile("[]", SqlServerNullabilityExport.NullabilityProfile.IndependenceUnproven, true);
    return 0;
}
if (args is ["--permission-visibility"])
{
    var snapshot = CatalogSnapshot.Create(Engine.SqlServer, [], []);
    using var targets = new System.Data.DataTable();
    PermissionColumns(targets);
    targets.Rows.Add(1, 42, 0);
    foreach (bool? definition in new bool?[] { true, false, null })
    foreach (bool? security in new bool?[] { true, false, null })
    {
        static object Value(bool? flag) => flag switch { true => 1, false => 0, null => DBNull.Value };
        using var flags = new System.Data.DataTable();
        flags.Columns.Add("view_definition", typeof(int));
        flags.Columns.Add("view_security_definition", typeof(int));
        flags.Rows.Add(Value(definition), Value(security));
        using var reader = new System.Data.DataTableReader([targets, flags]);
        var capture = await SqlServerAdapter.ReadPermissionTargets(snapshot, reader, default);
        bool confirmed;
        try
        {
            _ = new SqlServerAdapter.NullabilityPermissionEvidence(capture.Rows, capture.Visibility);
            confirmed = true;
        }
        catch (PlanBlockedException) { confirmed = false; }
        Check(capture.Visibility == new SqlServerAdapter.PermissionVisibility(definition, security) &&
            capture.PermissionCoverageComplete is null && confirmed == (definition == true && security == true),
            $"Read conditions {definition}/{security}");
    }
    using var single = targets.CreateDataReader();
    Check((await SqlServerAdapter.ReadPermissionTargets(snapshot, single, default)).Visibility == default,
        "Missing result leaves both observations unknown");
    return 0;
}
if (args is ["--nullability-permissions"])
{
    static SqlServerAdapter.NullabilityPermissionEvidence Evidence(params SqlServerAdapter.PermissionTarget[] rows)
        => new([.. rows.Select(t => new SqlServerAdapter.PermissionRow(t, 0, 1, "SL  ", "SELECT", "G"))], new(true, true));
    static bool Blocked(params SqlServerAdapter.PermissionTarget[] rows)
    {
        try { Evidence(rows); return false; }
        catch (PlanBlockedException) { return true; }
    }
    var obj = new SqlServerAdapter.PermissionTarget(1, 32, 0);
    var col = new SqlServerAdapter.PermissionTarget(1, 32, 2);
    var prior = Evidence(obj, obj, col);
    Check(prior.PreservedBy(Evidence(col, obj, obj)), "Order independent");
    Check(!prior.PreservedBy(Evidence(obj, col, col)), "Different multiplicity at equal size");
    Check(!prior.PreservedBy(Evidence(obj, col)), "Removed duplicate");
    Check(!prior.PreservedBy(Evidence(obj, obj, col, col)), "Added duplicate");
    Check(!prior.PreservedBy(Evidence(obj, obj, col with { MinorId = 3 })), "Changed column");
    Check(!prior.PreservedBy(Evidence(obj, obj, col with { MajorId = 33 })), "Changed object");
    Check(!Evidence(obj).PreservedBy(Evidence(new SqlServerAdapter.PermissionTarget(3, 32, 0))), "Changed class");
    Check(Blocked(obj, new SqlServerAdapter.PermissionTarget(6, 1, 0)), "Unknown class");
    Check(Blocked(), "No observation");
    Check(System.Text.Json.JsonSerializer.Serialize(prior) == "{}", "Opaque evidence");
    return 0;
}
if (args is ["--native-permission-targets"])
{
    var snapshot = CatalogSnapshot.Create(Engine.SqlServer,
        [new(new(ObjectKind.Permission, "dbo", "database_permissions"), "[]", false, null, [])], []);
    var original = snapshot.Fingerprint;
    using var rows = new System.Data.DataTable();
    PermissionColumns(rows);
    using (var empty = rows.CreateDataReader())
        Check((await SqlServerAdapter.ReadPermissionTargets(snapshot, empty, default)).Targets.IsEmpty, "Empty projection");
    rows.Rows.Add(0, 0, 0);
    rows.Rows.Add(1, 42, 0);
    rows.Rows.Add(1, 42, 3);
    rows.Rows.Add(1, 42, 3);
    rows.Rows.Add(3, 7, 0);
    rows.Rows.Add(6, 10, 0);
    using var reader = rows.CreateDataReader();
    var result = await SqlServerAdapter.ReadPermissionTargets(snapshot, reader, default);
    var targets = result.Targets;
    Check(targets[0].Scope == SqlServerAdapter.PermissionScope.Database, "Database");
    Check(targets[1].Scope == SqlServerAdapter.PermissionScope.Object && targets[1].MinorId == 0, "Object");
    Check(targets[2].Scope == SqlServerAdapter.PermissionScope.Column && targets[2].MinorId == 3 &&
        targets[2].MajorId == targets[1].MajorId, "Column on same object");
    Check(targets.Length == 6 && targets[2] == targets[3], "Repeated targets retained");
    Check(targets[4].Scope == SqlServerAdapter.PermissionScope.Schema, "Schema");
    Check(targets[5].Scope == SqlServerAdapter.PermissionScope.Unknown, "Other class");
    Check(result.PermissionCoverageComplete is null, "Unknown visibility");
    Check(ReferenceEquals(result.Snapshot, snapshot) && result.Snapshot.Fingerprint == original, "Original fingerprint");
    Check(System.Text.Json.JsonSerializer.Serialize(result) == "{}", "Diagnostic details stay internal");
    return 0;
}
if (args is ["--nullability-metadata"])
{
    var heapKey = new ObjectKey(ObjectKind.Table, "lab", "items");
    var fieldKey = new ObjectKey(ObjectKind.Column, "lab", "score", "items");
    Dictionary<string, CatalogObject> Inventory(bool nullable)
    {
        var field = new JsonObject { ["is_nullable"] = nullable };
        return new()
        {
            [heapKey.Id] = new(heapKey, new JsonObject { ["columns"] = new JsonArray(field.DeepClone()) }.ToJsonString(), true, null, []),
            [fieldKey.Id] = new(fieldKey, field.ToJsonString(), true, null, [heapKey.Id])
        };
    }
    foreach (bool nullable in new[] { true, false })
    {
        var prior = Inventory(!nullable);
        var next = Inventory(nullable);
        bool Matches() => SqlServerNullabilityApply.PreservesSelectedMetadata(fieldKey, prior, next);
        Check(Matches(), $"Preserved metadata nullable={nullable}");
        next[fieldKey.Id] = next[fieldKey.Id] with { Dependencies = [] };
        Check(!Matches(), "Missing column parent");
        next = Inventory(nullable);
        next[heapKey.Id] = next[heapKey.Id] with { Dependencies = [fieldKey.Id] };
        Check(!Matches(), "Changed table dependencies");
        next = Inventory(nullable);
        next[fieldKey.Id] = next[fieldKey.Id] with { Supported = false, UnsupportedReason = "Inventory only" };
        Check(!Matches(), "Column support changed");
    }
    return 0;
}
if(args.Length!=0)return args.Length==1&&args[0]=="--existing-default-typed-lab"?await ExistingDefaultTypedLab.Run():2;
static void Check(bool success,string name){if(!success)throw new Exception(name);Console.WriteLine("PASS "+name);}
static JsonObject Meta(params JsonObject[] refs)=>new()
{
    ["uses_ansi_nulls"]=true,["uses_quoted_identifier"]=true,["is_schema_bound"]=false,["uses_database_collation"]=false,["is_recompiled"]=false,
    ["null_on_null_input"]=false,["execute_as_principal_id"]=null,["uses_native_compilation"]=false,["is_signed"]=false,["has_bound_dependents"]=false,
    ["trigger_disabled"]=null,["trigger_not_for_replication"]=null,["trigger_instead_of"]=null,["refs"]=new JsonArray(refs.Select(r=>(JsonNode?)r).ToArray()),["parameters"]=null
};
static JsonObject Ref(string name,string kind="V",string? schema="dbo")=>new()
{
    ["referenced_class"]=1,["referenced_server_name"]=null,["referenced_database_name"]=null,["refSchema"]=schema,["refName"]=name,["refType"]=kind,
    ["refColumn"]=null,["is_caller_dependent"]=false,["is_ambiguous"]=false,["is_schema_bound_reference"]=false
};
static CatalogObject View(string name,string body,JsonObject? meta=null)
{
    var key=new ObjectKey(ObjectKind.View,"dbo",name);
    var obj=new JsonObject{["objectType"]="VIEW",["has_explicit_owner"]=false,["has_security_policy"]=false,["module"]=body,["moduleMeta"]=meta??Meta(),["columns"]=null,["indexes"]=null};
    return new(key,SqlServerModuleExport.NormalizeCatalog(key,obj.ToJsonString()),true,null,[]);
}
static CatalogSnapshot Snap(params CatalogObject[] objs)=>CatalogSnapshot.Create(Engine.SqlServer,objs.Prepend(new(new(ObjectKind.Schema,"dbo","dbo"),"same owner",true,null,[])),[]);
static string Body(CatalogObject o)=>JsonNode.Parse(o.Definition)!["module"]!.GetValue<string>();
var v=View("v","CREATE VIEW dbo.v AS SELECT 1 AS n;");
var altered=View("v","ALTER   VIEW dbo.v AS SELECT 1 AS n;");
Check(v.Definition==altered.Definition,"module header-only normalization equals CREATE and ALTER");
Check(Body(v)=="CREATE OR ALTER VIEW dbo.v AS SELECT 1 AS n;","module body preserved exactly");
Check(SqlServerModuleExport.Build(Snap(v),Snap()).ContainsKey(v.Id),"source-only qualified ordinary view");
Check(SqlServerModuleExport.Build(Snap(v),Snap(altered)).Count==0,"canonical equal module no delta");
foreach(var sql in new[]{"CREATE VIEW dbo.other AS SELECT 1 AS n;","CREATE VIEW v AS SELECT 1 AS n;","CREATE VIEW dbo.v AS SELECT * FROM x;","CREATE VIEW dbo.v AS SELECT * FROM other.dbo.x;","CREATE VIEW dbo.v AS SELECT 1 AS n;\nGO\nDROP TABLE dbo.x;","CREATE VIEW dbo.v AS SELECT 1 AS n; DROP TABLE dbo.x;","CREATE /* comment */ OR ALTER VIEW dbo.v AS SELECT 1 AS n;"})
{
    var obj=View("v",sql);Check(SqlServerModuleExport.Build(Snap(obj),Snap()).Count==0,"reject unproven module: "+sql.Replace("\n"," "));
}
foreach(var flag in new[]{"is_schema_bound","uses_database_collation","is_recompiled","uses_native_compilation","is_signed","has_bound_dependents"})
{
    var m=Meta();m[flag]=true;Check(SqlServerModuleExport.Build(Snap(View("v","CREATE VIEW dbo.v AS SELECT 1 AS n;",m)),Snap()).Count==0,"reject metadata "+flag);
}
var execution=Meta();execution["execute_as_principal_id"]=1;Check(SqlServerModuleExport.Build(Snap(View("v","CREATE VIEW dbo.v AS SELECT 1 AS n;",execution)),Snap()).Count==0,"reject EXECUTE AS metadata");
var unknown=View("v","CREATE VIEW dbo.v AS SELECT * FROM dbo.unknown;",Meta(Ref("unknown")));
Check(SqlServerModuleExport.Build(Snap(unknown),Snap()).Count==0,"reject unresolved dependency");
var dep=View("dep","CREATE VIEW dbo.dep AS SELECT * FROM dbo.v;",Meta(Ref("v")));
var map=SqlServerModuleExport.Build(Snap(v,dep),Snap());Check(map.Count==2&&map[dep.Id].Dependencies.SequenceEqual([v.Id]),"catalog dependency closure recorded");
var output=SqlServerModuleExport.Script("odd'db",[dep.Id,v.Id],map);
Check(output.IndexOf("VIEW dbo.v AS",StringComparison.Ordinal)<output.IndexOf("VIEW dbo.dep AS",StringComparison.Ordinal)&&output.Contains("N'odd''db'")&&output.Contains("ROLLBACK"),"topological export with escaped DB guard and rollback");
var cyclic=View("v","CREATE VIEW dbo.v AS SELECT * FROM dbo.dep;",Meta(Ref("dep")));
Check(SqlServerModuleExport.Build(Snap(cyclic,dep),Snap()).Count==0,"cycles rejected without implicit SQL");
var refs=Ref("v");refs["referenced_database_name"]="remote";
Check(SqlServerModuleExport.Build(Snap(v,View("dep","CREATE VIEW dbo.dep AS SELECT * FROM dbo.v;",Meta(refs))),Snap()).Count==1,"external reference metadata blocks dependent only");
static CatalogObject Proc(string body)
{
    var key=new ObjectKey(ObjectKind.Procedure,"dbo","p");
    var obj=new JsonObject{["objectType"]="SQL_STORED_PROCEDURE",["has_explicit_owner"]=false,["has_security_policy"]=false,["module"]=body,["moduleMeta"]=Meta(),["columns"]=null,["indexes"]=null};
    return new(key,SqlServerModuleExport.NormalizeCatalog(key,obj.ToJsonString()),false,"inventory",[]);
}
var p1=Proc("CREATE PROCEDURE dbo.p @n int=1 AS SELECT @n;");
var p2=Proc("CREATE PROCEDURE dbo.p @n int=2 AS SELECT @n;");
var p3=Proc("CREATE PROCEDURE dbo.p @n int=1 AS SELECT @n+1;");
Check(SqlServerModuleExport.Build(Snap(p1),Snap(p2)).Count==0,"changed T-SQL parameter default blocked despite equal catalog parameter metadata");
Check(SqlServerModuleExport.Build(Snap(p1),Snap(p3)).ContainsKey(p1.Id),"same exact parameter declaration permits body-only export");
var dyn=Proc("CREATE PROCEDURE dbo.p AS EXEC(N'SELECT 1');");
Check(SqlServerModuleExport.Build(Snap(dyn),Snap()).Count==0,"dynamic SQL module blocked");
using var ix=System.Text.Json.JsonDocument.Parse("""{"is_hypothetical":false,"is_padded":false,"fill_factor":0,"ignore_dup_key":false,"allow_row_locks":true,"allow_page_locks":true,"optimize_for_sequential_key":false,"stats_no_recompute":false,"stats_incremental":false,"defaultFilegroup":"PRIMARY","partitionCount":1,"compressed":false}""");
Check(SqlServerIndexExport.DefaultOptions(ix.RootElement),"known physical index options accepted");
using var custom=System.Text.Json.JsonDocument.Parse(ix.RootElement.GetRawText().Replace("\"fill_factor\":0","\"fill_factor\":80"));
Check(!SqlServerIndexExport.DefaultOptions(custom.RootElement),"non-default index fill factor blocked");

// M7b direct-projection proof requires exact existing ordinary table metadata
// and complete permission inventory; all other SQL remains manual export only.
static CatalogObject BaseTable(bool policy=false,bool sensitive=false)
{
    var col=new JsonObject{["name"]="id",["typeSchema"]="sys",["is_computed"]=false,["is_hidden"]=false,["is_masked"]=false,["is_sensitive"]=sensitive,["encryption_type"]=null,["generated_always_type"]=0};
    return new(new(ObjectKind.Table,"dbo","t"),new JsonObject{["explicitOwner"]=null,["has_explicit_owner"]=false,["has_security_policy"]=policy,["columns"]=new JsonArray(col)}.ToJsonString(),true,null,[]);
}
static CatalogObject Projection(string body)
{
    var key=new ObjectKey(ObjectKind.View,"dbo","pv");
    var obj=new JsonObject{["objectType"]="VIEW",["explicitOwner"]=null,["has_explicit_owner"]=false,["has_security_policy"]=false,["module"]=body,["moduleMeta"]=Meta(Ref("t","U")),["columns"]=null,["indexes"]=null};
    return new(key,SqlServerModuleExport.NormalizeCatalog(key,obj.ToJsonString()),true,null,[]);
}
static CatalogObject Permissions(string raw="[]")=>new(new(ObjectKind.Permission,"dbo","database_permissions"),raw,false,"inventory",[]);
var tab=BaseTable();var perms=Permissions();var pv=Projection("CREATE VIEW dbo.pv AS SELECT id FROM dbo.t;");
var ps=Snap(tab,pv,perms);var pd=Snap(tab,perms);
var pm=SqlServerModuleExport.Build(ps,pd);
Check(pm.TryGetValue(pv.Id,out var auto)&&auto.AutoViewTable==tab.Key&&auto.Sql.StartsWith("CREATE VIEW",StringComparison.Ordinal),"M7b direct projection source-only creates, never alters");
var pdiff=new Difference(pv.Id,pv.Key,ChangeAction.Add,auto!.Sql,null,true,null,[],[Risk.Locking]);
var preport=new ComparisonReport(Engine.SqlServer,ps,pd,[pdiff],[],SourceEndpoint:new("src","db"),TargetEndpoint:new("dst","db"));
var preq=new SelectionRequest(preport.SourceFingerprint,preport.TargetFingerprint,[pv.Id],SourceEndpoint:preport.SourceEndpoint,TargetEndpoint:preport.TargetEndpoint);
var pplan=Planning.CreatePlan(preport,preq,[pv.Id],SqlServerModuleExport.Script("db",[pv.Id],pm),[]);
var approvedView=SqlServerSimpleViewApply.Prepare(pplan,preport);
Check(approvedView is not null&&approvedView.Tables.SequenceEqual([tab.Key])&&approvedView.Expected.Single().Id==pv.Id&&approvedView.Sql.Contains("CREATE VIEW")&&!approvedView.Sql.Contains("ALTER VIEW"),"M7b exact script/proven parent/postcondition");
Check(SqlServerSimpleViewApply.Prepare(pplan with{Script=pplan.Script+";DROP TABLE dbo.t;"},preport) is null,"M7b changed script rejected");
foreach(var body in new[]{"CREATE VIEW dbo.pv AS SELECT * FROM dbo.t;","CREATE VIEW dbo.pv AS SELECT id FROM dbo.t WHERE id>0;","CREATE VIEW dbo.pv AS SELECT ABS(id) AS id FROM dbo.t;","CREATE VIEW dbo.pv AS SELECT id FROM dbo.t AS t;"})
{
    var uncertain=Projection(body);
    Check(SqlServerModuleExport.Build(Snap(tab,uncertain,perms),pd).Values.All(x=>x.AutoViewTable is null),"M7b expression/where/star/alias export-only: "+body);
}
foreach(var unsafeTable in new[]{BaseTable(policy:true),BaseTable(sensitive:true)})
    Check(SqlServerModuleExport.Build(Snap(unsafeTable,pv,perms),Snap(unsafeTable,perms)).Values.All(x=>x.AutoViewTable is null),"M7b sensitive/security policy table export-only");
Check(SqlServerModuleExport.Build(ps,Snap(tab)).Values.All(x=>x.AutoViewTable is null),"M7b missing permission inventory export-only");
var denied=Permissions("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"dbo","objectName":"t","state_desc":"DENY"}]""");
Check(SqlServerModuleExport.Build(ps,Snap(tab,denied)).Values.All(x=>x.AutoViewTable is null),"M7b explicit underlying table deny prevents auto creation");
var grant=Permissions("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"dbo","objectName":"pv","state_desc":"GRANT"}]""");
Check(SqlServerModuleExport.Build(Snap(tab,pv,grant),pd).Values.All(x=>x.AutoViewTable is null),"M7b source view grants require manual review");

var revoke=Permissions("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"dbo","objectName":"t","state_desc":"REVOKE"}]""");
Check(SqlServerModuleExport.Build(ps,Snap(tab,revoke)).Values.All(x=>x.AutoViewTable is null),"M7b underlying table column revoke prevents auto creation");
var collision=new CatalogObject(new(ObjectKind.Table,"dbo","PV"),"collision",true,null,[]);
Check(SqlServerModuleExport.Build(ps,Snap(tab,perms,collision)).Values.All(x=>x.AutoViewTable is null),"M7b cross-kind case-insensitive name collision prevents auto creation");


// Catalog-only distribution spike: same typed assembler through the actual
// plan generator. Unsupported changes remain visible; no guessed native SQL.
static JsonObject TypedColumn(string name,int ordinal,bool nullable=true,string type="int",string? defaultSql=null)=>new()
{
    ["ordinal"]=ordinal,["name"]=name,["typeSchema"]="sys",["typeName"]=type,["max_length"]=4,["precision"]=10,["scale"]=0,
    ["is_nullable"]=nullable,["is_identity"]=false,["is_computed"]=false,["is_sparse"]=false,["is_hidden"]=false,
    ["is_rowguidcol"]=false,["is_filestream"]=false,["is_column_set"]=false,["is_masked"]=false,["is_sensitive"]=false,
    ["generated_always_type"]=0,["xml_collection_id"]=0,["encryption_type"]=null,["has_user_statistics"]=false,["defaultDefinition"]=defaultSql,["collation_name"]=null
};
static CatalogObject[] TypedTable(string name,params JsonObject[] cols)
{
    var tableKey=new ObjectKey(ObjectKind.Table,"dbo",name);
    var table=new CatalogObject(tableKey,new JsonObject{["objectType"]="USER_TABLE",["explicitOwner"]=null,["has_explicit_owner"]=false,["has_security_policy"]=false,["databaseCollation"]="SQL_Latin1_General_CP1_CI_AS",
        ["columns"]=new JsonArray(cols.Select(c=>(JsonNode?)c.DeepClone()).ToArray()),["children"]=new JsonArray(),["indexes"]=new JsonArray()}.ToJsonString(),true,null,[]);
    return [table,..cols.Select(c=>new CatalogObject(new(ObjectKind.Column,"dbo",c["name"]!.GetValue<string>(),name),c.ToJsonString(),true,null,[table.Id]))];
}
static CatalogSnapshot VersionSnap(int version,params CatalogObject[] objs)=>CatalogSnapshot.Create(Engine.SqlServer,
    objs.Prepend(new(new(ObjectKind.Schema,"dbo","dbo"),"same owner",true,null,[])),["SQL Server catalog major version: "+version]);
static SqlServerAdapter.State State(CatalogSnapshot a,CatalogSnapshot b)=>SqlServerAdapter.CatalogOnly(a,b,"Server=fixture-src;Database=fixture","Server=fixture-dst;Database=fixture");
static SelectionRequest Selection(ComparisonReport report,params string[] ids)=>new(report.SourceFingerprint,report.TargetFingerprint,ids.ToImmutableArray(),SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
// Offline multi-object schema composition is a stopped proposal only.
static CatalogObject[] CompositionHeap(string schema,string name,string type)
{
    var c=TypedColumn("n]x",1,nullable:true,type:type);c["max_length"]=type=="bigint"?8:4;c["precision"]=type=="bigint"?19:10;
    c["has_legacy_default"]=false;c["has_bound_rule"]=false;
    foreach(var p in new[]{"identitySeed","identityIncrement","identityNotForReplication","computedDefinition"})c[p]=null;
    var o=TypedTable(name,c);var oldTable=o[0];var tk=new ObjectKey(ObjectKind.Table,schema,name);
    var t=JsonNode.Parse(oldTable.Definition)!.AsObject();
    foreach(var p in new[]{"is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled","has_change_tracking","has_fulltext_index","has_extended_properties","is_dropped_ledger_table"})t[p]=false;
    foreach(var p in new[]{"temporal_type","ledger_type","text_in_row_limit","durability"})t[p]=0;
    t["uses_ansi_nulls"]=true;t["lock_escalation_desc"]="TABLE";
    return [oldTable with{Key=tk,Definition=t.ToJsonString()},o[1] with{Key=new(ObjectKind.Column,schema,"n]x",name),Dependencies=[tk.Id]}];
}
var composeSchema=new ObjectKey(ObjectKind.Schema,"s]draft","s]draft");
var composeSchemaObject=new CatalogObject(composeSchema,new JsonObject{["owner"]="dbo"}.ToJsonString(),true,null,[]);
var composeA=CompositionHeap(composeSchema.Name,"a]table","int");var composeB=CompositionHeap(composeSchema.Name,"b'table","bigint");
var composeSource=VersionSnap(16,[composeSchemaObject,..composeB,..composeA]);var composeTarget=VersionSnap(16);
var compose=SqlServerSchemaCompositionDraft.Build(composeSource,composeTarget,composeSchema);
Check(compose is not null&&!compose.NativeQualified&&compose.Tables.Length==2&&compose.Tables[0].Table==composeA[0].Key&&
    compose.Tables[1].Table==composeB[0].Key&&compose.Closure.Length==5&&compose.Tables.All(t=>t.Dependencies.SequenceEqual([composeSchema.Id]))&&
    compose.Script.StartsWith("-- Offline proposal:",StringComparison.Ordinal)&&compose.Script.Contains("THROW 50000")&&
    compose.Script.Contains("-- CREATE TABLE [s]]draft].[a]]table] ([n]]x] int NULL);")&&
    compose.Script.Contains("-- CREATE TABLE [s]]draft].[b'table] ([n]]x] bigint NULL);")&&!compose.Script.Contains("INSERT",StringComparison.Ordinal),
    "Offline schema composition orders typed independent tables and remains stopped");
Check(compose!.ReviewSha256==SqlServerSchemaCompositionDraft.Build(composeSource,composeTarget,composeSchema)!.ReviewSha256&&
    SqlServerSchemaTableApply.NativeGatePassed==false,"Offline schema composition review deterministic and native gate closed");
var composeCollision=new CatalogObject(new(ObjectKind.Schema,"S]DRAFT","S]DRAFT"),"{}",true,null,[]);
Check(SqlServerSchemaCompositionDraft.Build(composeSource,VersionSnap(16,composeCollision),composeSchema) is null,"Offline schema composition rejects observed namespace collision");
var composeOther=new CatalogObject(new(ObjectKind.Constraint,composeSchema.Name,"unknown","a]table"),"{}",true,null,[]);
Check(SqlServerSchemaCompositionDraft.Build(VersionSnap(16,[composeSchemaObject,..composeA,..composeB,composeOther]),composeTarget,composeSchema) is null,"Offline schema composition rejects unproved child and dependency closure");
var composeUnknown=composeA.ToArray();var composeMeta=JsonNode.Parse(composeUnknown[0].Definition)!.AsObject();composeMeta.Remove("has_extended_properties");
composeUnknown[0]=composeUnknown[0] with{Definition=composeMeta.ToJsonString()};
Check(SqlServerSchemaCompositionDraft.Build(VersionSnap(16,[composeSchemaObject,..composeUnknown,..composeB]),composeTarget,composeSchema) is null,"Offline schema composition rejects incomplete table metadata");
Check(SqlServerSchemaCompositionDraft.Build(VersionSnap(17,[composeSchemaObject,..composeA,..composeB]),composeTarget,composeSchema) is null,"Offline schema composition rejects unqualified engine version");

var composeLine=CompositionHeap(composeSchema.Name,"unsafe\u2028table","int");
Check(SqlServerSchemaCompositionDraft.Build(VersionSnap(16,[composeSchemaObject,..composeLine]),composeTarget,composeSchema) is null,
    "Offline schema composition rejects Unicode line separator in commented proposal");
var composeExternal=new CatalogObject(new(ObjectKind.View,"dbo","external"),"{}",true,null,[composeA[0].Id]);
Check(SqlServerSchemaCompositionDraft.Build(VersionSnap(16,[composeSchemaObject,..composeA,..composeB,composeExternal]),composeTarget,composeSchema) is null,
    "Offline schema composition refuses observed external dependency");
var ts=TypedTable("odd]table",TypedColumn("id",1,false),TypedColumn("new]a",2),TypedColumn("new_b",3));
var td=TypedTable("odd]table",TypedColumn("id",1,false));
var cs=State(VersionSnap(16,ts),VersionSnap(16,td));
Check(cs.Report.Differences.Count(d=>d.ExportSupported)==2,"Catalog-only independent additions remain separately selectable");
var cplan=SqlServerAdapter.PlanCatalog(cs,Selection(cs.Report,ts[2].Id));
Check(cplan.Script.Contains("ALTER TABLE [dbo].[odd]]table] ADD [new]]a] int NULL;")&&!cplan.Script.Contains("[new_b]")&&cplan.Included.SequenceEqual([ts[2].Id]),"Catalog-only exact selected column and escaped identifiers");
var unsupportedSource=TypedTable("odd]table",TypedColumn("id",1,false),TypedColumn("unsafe_default",2,defaultSql:"(42)"));
var unsupportedState=State(VersionSnap(16,unsupportedSource),VersionSnap(16,td));
Check(!unsupportedState.Report.Differences.Any(x=>x.ExportSupported),"Unproven default addition remains inventory-only");
try{SqlServerAdapter.PlanCatalog(unsupportedState,Selection(unsupportedState.Report,unsupportedSource[2].Id));throw new Exception("Unsafe catalog DDL exported");}
catch(PlanBlockedException e){Check(e.Code=="unsupported_difference","Unsupported catalog DDL cannot produce a script");}
var same=State(VersionSnap(16,td),VersionSnap(16,td));
Check(same.Report.Rows.Any(r=>r.Key.Name=="Native schema comparison not included"&&r.State==AlignmentState.Indeterminate&&!r.Selectable),"No false global equality in otherwise identical catalog");
var modern=State(VersionSnap(17,ts),VersionSnap(17,td));
Check(modern.Report.Differences.Count(x=>x.ExportSupported)==2,"SQL Server 2025 known typed catalog family");
var future=State(VersionSnap(18,ts),VersionSnap(18,td));
Check(!future.Report.Differences.Any(x=>x.ExportSupported),"Unknown future version inventory-only");
var manual=State(VersionSnap(16,v),VersionSnap(16));
Check(manual.Report.Differences.Any(x=>x.Id==v.Id&&x.ExportSupported&&x.SelectionGranularity!.Contains("manual review")),"Verified ordinary module remains manual export");
Check(SqlServerAdapter.PlanCatalog(manual,Selection(manual.Report,v.Id)).Script.Contains("CREATE OR ALTER VIEW"),"Exact manual module SQL retained");
var direct=State(VersionSnap(16,tab,pv,perms),VersionSnap(16,tab,perms));
Check(direct.Report.Differences.Any(x=>x.Id==pv.Id&&x.ExportSupported&&x.SelectionGranularity!.Contains("simple view creation")),"Direct projection view retains auto-eligible classification");
var directPlan=SqlServerAdapter.PlanCatalog(direct,Selection(direct.Report,pv.Id));
Check(SqlServerSimpleViewApply.Prepare(directPlan,direct.Report) is not null,"Direct projection review still passes exact execution proof");
var schemaOnly=new CatalogObject(new(ObjectKind.Schema,"other","other"),"owner",true,null,[]);
var nativeOnly=State(VersionSnap(16,schemaOnly),VersionSnap(16));
Check(nativeOnly.Report.Differences.Any(x=>x.Id==schemaOnly.Id&&!x.ExportSupported),"Removed native schema creation is explicitly inventory-only");
static CatalogObject SchemaP1(string name,string owner="dbo")=>new(new(ObjectKind.Schema,name,name),new JsonObject{["owner"]=owner}.ToJsonString(),true,null,[]);
static CatalogObject PermissionsP1(string raw="[]")=>new(new(ObjectKind.Permission,"dbo","database_permissions"),raw,false,null,[]);
static CatalogObject SequenceP1(string schema,string name, bool alias=false,bool dependent=false,string inc="2")=>new(new(ObjectKind.Sequence,schema,name),new JsonObject{
 ["objectType"]="SEQUENCE_OBJECT",["has_explicit_owner"]=false,["has_security_policy"]=false,
 ["sequence"]=new JsonArray(new JsonObject{["typeName"]="int",["startValue"]="11",["incrementValue"]=inc,["minValue"]="-10",["maxValue"]="100",
 ["is_cycling"]=false,["is_cached"]=true,["cache_size"]=20,["is_user_defined"]=alias,["has_catalog_dependents"]=dependent})}.ToJsonString(),true,null,[]);
var sch=SchemaP1("p1]schema");var seq=SequenceP1(sch.Key.Name,"a]seq");
var p1struct=State(VersionSnap(16,sch,seq,PermissionsP1()),VersionSnap(16,PermissionsP1()));
Check(p1struct.Report.Differences.Single(x=>x.Id==sch.Id).ExportSupported,"P1 dbo-owned source-only schema export");
Check(p1struct.Report.Differences.Single(x=>x.Id==seq.Id).Dependencies.SequenceEqual([sch.Id]),"P1 sequence names new schema dependency");
var pp=SqlServerAdapter.PlanCatalog(p1struct,Selection(p1struct.Report,sch.Id));
Check(pp.Script.Contains("CREATE SCHEMA [p1]]schema] AUTHORIZATION [dbo]")&&!pp.Script.Contains("CREATE SEQUENCE"),"P1 single schema export excludes sequence");
var both=SqlServerAdapter.PlanCatalog(p1struct,Selection(p1struct.Report,seq.Id,sch.Id));
Check(both.Script.IndexOf("CREATE SCHEMA",StringComparison.Ordinal)<both.Script.IndexOf("CREATE SEQUENCE",StringComparison.Ordinal)&&both.Script.Contains("[p1]]schema].[a]]seq] AS int START WITH 11 INCREMENT BY 2 MINVALUE -10 MAXVALUE 100 NO CYCLE CACHE 20"),"P1 topologically ordered exact escaped schema and sequence");
foreach(var bad in new[]{SequenceP1(sch.Key.Name,"a]seq",alias:true),SequenceP1(sch.Key.Name,"a]seq",dependent:true),SequenceP1(sch.Key.Name,"a]seq",inc:"2; DROP TABLE t"),SequenceP1(sch.Key.Name,"a]seq",inc:"0")})
 Check(!State(VersionSnap(16,sch,bad,PermissionsP1()),VersionSnap(16,PermissionsP1())).Report.Differences.Single(x=>x.Id==bad.Id).ExportSupported,"P1 sequence unsupported metadata rejected");
Check(!State(VersionSnap(16,sch,seq),VersionSnap(16)).Report.Differences.Any(x=>x.ExportSupported),"P1 absent permissions metadata rejects structural export");
Check(!State(VersionSnap(16,SchemaP1("unsafe","guest"),PermissionsP1()),VersionSnap(16,PermissionsP1())).Report.Differences.Any(x=>x.ExportSupported),"P1 non-dbo owner rejected");
Check(!State(VersionSnap(16,sch,PermissionsP1("[{\"class_desc\":\"SCHEMA\",\"objectName\":\"p1]schema\"}]")),VersionSnap(16,PermissionsP1())).Report.Differences.Any(x=>x.ExportSupported),"P1 explicit schema permissions rejected");
Check(!State(VersionSnap(16,sch,seq,PermissionsP1()),VersionSnap(16,sch,SequenceP1(sch.Key.Name,seq.Key.Name,inc:"-3"),PermissionsP1())).Report.Differences.Any(x=>x.ExportSupported),"P1 sequence direction reversal rejected");
static CatalogObject[] ConstraintTable(string name,JsonObject[] columns,params JsonObject[] constraints)
{
    var set=TypedTable(name,columns);var root=JsonNode.Parse(set[0].Definition)!.AsObject();root["children"]=new JsonArray(constraints.Select(c=>(JsonNode?)c.DeepClone()).ToArray());
    set[0]=set[0] with { Definition=root.ToJsonString() };
    return [..set,..constraints.Select(c=>new CatalogObject(new(ObjectKind.Constraint,"dbo",c["name"]!.GetValue<string>(),name),c.ToJsonString(),true,null,[set[0].Id]))];
}
static JsonObject DefaultP1(string definition="((42))")=>new(){["name"]="DF_one",["type_desc"]="DEFAULT_CONSTRAINT",["definition"]=definition,["constraintColumn"]="n"};
static JsonObject CheckP1(string definition="([n]>=(0))",bool untrusted=false,bool disabled=false,string? column="n")=>new(){["name"]="CK_one",["type_desc"]="CHECK_CONSTRAINT",["definition"]=definition,["constraintColumn"]=column,
    ["check_disabled"]=disabled,["check_not_trusted"]=untrusted,["check_not_for_replication"]=false,["check_uses_database_collation"]=true};
var dsrc=ConstraintTable("defaults",[TypedColumn("n",1,defaultSql:"((42))")],DefaultP1());
var ddst=ConstraintTable("defaults",[TypedColumn("n",1)]);
var dp=State(VersionSnap(16,dsrc),VersionSnap(16,ddst));
Check(dp.Report.Differences.Single(x=>x.Id==dsrc[^1].Id).ExportSupported,"P1 literal default independently selectable");
var dsql=SqlServerAdapter.PlanCatalog(dp,Selection(dp.Report,dsrc[^1].Id)).Script;
Check(dsql.Contains("ALTER TABLE [dbo].[defaults] ADD CONSTRAINT [DF_one] DEFAULT ((42)) FOR [n];")&&!dsql.Contains("WITH VALUES"),"P1 default exact existing rows untouched");
foreach(var definition in new[]{"(getdate())","(NEXT VALUE FOR dbo.seq)","((42));DROP TABLE dbo.defaults;","(dbo.unproven())"})
{
    var ds=ConstraintTable("defaults",[TypedColumn("n",1,defaultSql:definition)],DefaultP1(definition));
    Check(!State(VersionSnap(16,ds),VersionSnap(16,ddst)).Report.Differences.Any(x=>x.ExportSupported),"P1 default nonliteral or multiple statements blocked");
}
var changed=ConstraintTable("defaults",[TypedColumn("n",1,defaultSql:"(7)")],DefaultP1("(7)"));
Check(!State(VersionSnap(16,dsrc),VersionSnap(16,changed)).Report.Differences.Any(x=>x.ExportSupported),"P1 existing default change blocked");
// Existing DEFAULT replacement: structural proposal is review-only and must
// not accidentally become selectable or share the generic destructive path.
static CatalogObject[] ExistingDefaultFixture(string literal,string name="DF_one")
{
    var column=TypedColumn("n",1,defaultSql:literal);
    column["is_ansi_padded"]=false;column["has_legacy_default"]=false;column["has_bound_rule"]=false;
    foreach(var key in new[]{"computedDefinition","identitySeed","identityIncrement","identityNotForReplication"})column[key]=null;
    var constraint=DefaultP1(literal);constraint["name"]=name;
    var result=ConstraintTable("defaults",[column],constraint);
    var table=JsonNode.Parse(result[0].Definition)!.AsObject();
    foreach(var key in new[]{"is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table","has_change_tracking","has_fulltext_index","has_extended_properties","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled"})table[key]=false;
    foreach(var key in new[]{"temporal_type","ledger_type","text_in_row_limit","durability"})table[key]=0;
    table["uses_ansi_nulls"]=true;table["lock_escalation_desc"]="TABLE";table["defaultTableFilegroup"]="PRIMARY";
    result[0]=result[0] with{Definition=table.ToJsonString()};return result;
}
static ExistingDefaultReviewEvidence DefaultEvidence(CatalogSnapshot a,CatalogSnapshot b,CatalogObject selected)
{
    var sourcePhysical=DropObs("source","10.1.1.2",a);var targetPhysical=DropObs("target","10.1.1.3",b);
    ExistingDefaultEvidence Side(CatalogSnapshot snap,DropObservation physical,int id)
    {
        var constraint=snap.Objects.Single(x=>x.Id==selected.Id);
        var j=JsonNode.Parse(constraint.Definition)!;var name=j["constraintColumn"]!.GetValue<string>();
        var table=new ObjectKey(ObjectKind.Table,selected.Key.Schema,selected.Key.Parent!);
        var observed=physical.Objects[table.Id];
        return new(selected.Key,new(ObjectKind.Column,selected.Key.Schema,name,selected.Key.Parent),observed.SchemaId,observed.ObjectId,
            "2026-01-01T00:00:00.000",1,id,"2026-01-01T00:00:00.000",j["definition"]!.GetValue<string>(),"dbo",true,true,true);
    }
    return new(a.Fingerprint,b.Fingerprint,sourcePhysical,targetPhysical,Side(a,sourcePhysical,201),Side(b,targetPhysical,301));
}
static ExistingDefaultProposal? ReviewDefault(CatalogSnapshot a,CatalogSnapshot b,CatalogObject selected)=>
    SqlServerExistingDefaultReview.Analyze(a,b,selected,DefaultEvidence(a,b,selected));
var replacementSource=ExistingDefaultFixture("((42))");var replacementTarget=ExistingDefaultFixture("((7))");
var replacementSrc=VersionSnap(16,replacementSource);var replacementDst=VersionSnap(16,replacementTarget);
var proposal=ReviewDefault(replacementSrc,replacementDst,replacementSource[^1]);
Check(proposal is not null&&proposal.OldValue==7&&proposal.NewValue==42&&proposal.ExpectedSelected.Length==3&&
    proposal.ProposedSql=="ALTER TABLE [dbo].[defaults] DROP CONSTRAINT [DF_one];\nALTER TABLE [dbo].[defaults] ADD CONSTRAINT [DF_one] DEFAULT (42) FOR [n];",
    "Existing DEFAULT typed proposal has exact reviewed identifiers and expected catalog objects");
Check(proposal is not null&&proposal.ExpectedTarget.Objects.Single(x=>x.Id==replacementSource[^1].Id).Definition==replacementSource[^1].Definition&&
    proposal.ExpectedTarget.Objects.Where(x=>!proposal.ExpectedSelected.Any(y=>y.Id==x.Id)).SequenceEqual(
        replacementDst.Objects.Where(x=>!proposal.ExpectedSelected.Any(y=>y.Id==x.Id)))&&
    proposal.ExpectedTarget.CoverageLimits.SequenceEqual(replacementDst.CoverageLimits),
    "Existing DEFAULT expected post-state retains all other target objects and coverage");
var escapedSource=ExistingDefaultFixture("((-2147483648))","DF_odd]name");
var escapedTarget=ExistingDefaultFixture("((2147483647))","DF_odd]name");
var escapedProposal=ReviewDefault(VersionSnap(16,escapedSource),VersionSnap(16,escapedTarget),escapedSource[^1]);
Check(escapedProposal is not null&&escapedProposal.ProposedSql.Contains("[DF_odd]]name]",StringComparison.Ordinal)&&
    escapedProposal.NewValue==int.MinValue&&escapedProposal.OldValue==int.MaxValue,
    "Existing DEFAULT escapes constraint name and retains integer boundaries");
static CatalogObject[] BigintDefaultFixture(string literal)
{
    var result=ExistingDefaultFixture(literal);
    var column=JsonNode.Parse(result[1].Definition)!.AsObject();column["typeName"]="bigint";column["max_length"]=8;column["precision"]=19;
    result[1]=result[1] with{Definition=column.ToJsonString()};
    var table=JsonNode.Parse(result[0].Definition)!.AsObject();table["columns"]![0]=column.DeepClone();
    result[0]=result[0] with{Definition=table.ToJsonString()};return result;
}
// Ordinary named DEFAULT removal uses explicit native type rather than
// guessing from the literal; both old and new scope keep exact catalog shape.
static CatalogObject[] RemovalSource(CatalogObject[] target)
{
    var col=JsonNode.Parse(target[1].Definition)!.AsObject();col["defaultDefinition"]=null;
    var table=JsonNode.Parse(target[0].Definition)!.AsObject();table["columns"]![0]=col.DeepClone();table["children"]=null;
    return [target[0] with{Definition=table.ToJsonString()},target[1] with{Definition=col.ToJsonString()}];
}
foreach(var (native,targetSet) in new[]{(RemoveDefaultValueType.Int32,ExistingDefaultFixture("((7))")),(RemoveDefaultValueType.Int64,BigintDefaultFixture("((7))"))})
{
    var sourceSet=RemovalSource(targetSet);var sourceSnap=VersionSnap(16,sourceSet);var targetSnap=VersionSnap(16,targetSet);
    var removal=SqlServerExistingDefaultReview.AnalyzeRemoval(sourceSnap,targetSnap,targetSet[^1].Key);
    Check(removal is not null&&removal.ValueType==native&&removal.Definition=="((7))"&&removal.Sql=="ALTER TABLE [dbo].[defaults] DROP CONSTRAINT [DF_one];"&&
        removal.ExpectedSelected.Length==2&&removal.ExpectedTarget.Fingerprint==sourceSnap.Fingerprint,"Named DEFAULT removal exact typed nullable "+native+" contract");
}
var removeIntMax=ExistingDefaultFixture("((2147483647))");
Check(SqlServerExistingDefaultReview.AnalyzeRemoval(VersionSnap(16,RemovalSource(removeIntMax)),VersionSnap(16,removeIntMax),removeIntMax[^1].Key)?.ValueType==RemoveDefaultValueType.Int32,"Named int DEFAULT removal canonical positive upper bound");
var removeIntZero=ExistingDefaultFixture("((0))");
Check(SqlServerExistingDefaultReview.AnalyzeRemoval(VersionSnap(16,RemovalSource(removeIntZero)),VersionSnap(16,removeIntZero),removeIntZero[^1].Key) is null,"Named int zero DEFAULT remains outside positive literal slice");
var removeTypedInt=ExistingDefaultFixture("((7))");var removeTypedBig=BigintDefaultFixture("((7))");
Check(SqlServerExistingDefaultReview.AnalyzeRemoval(VersionSnap(16,RemovalSource(removeTypedInt)),VersionSnap(16,removeTypedBig),removeTypedBig[^1].Key) is null,"Named DEFAULT removal cannot change native column type");
var bigintSrc=BigintDefaultFixture("((-9223372036854775808))");var bigintDst=BigintDefaultFixture("((9223372036854775807))");
var bigintProposal=ReviewDefault(VersionSnap(16,bigintSrc),VersionSnap(16,bigintDst),bigintSrc[^1]);
Check(bigintProposal is not null&&bigintProposal.NewValue==long.MinValue&&bigintProposal.OldValue==long.MaxValue,
    "Existing DEFAULT bigint boundaries retained in typed proposal");
var bigintOverflow=BigintDefaultFixture("((9223372036854775808))");
Check(ReviewDefault(VersionSnap(16,bigintOverflow),VersionSnap(16,bigintDst),bigintOverflow[^1]) is null,
    "Existing DEFAULT rejects bigint overflow");
var reviewEvidence=DefaultEvidence(replacementSrc,replacementDst,replacementSource[^1]);
Check(SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],null) is null&&
    SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { Target=reviewEvidence.Target with { ColumnId=0 } }) is null&&
    SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { TargetFingerprint="stale" }) is null&&
    SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { TargetPhysical=reviewEvidence.SourcePhysical }) is null,
    "Existing DEFAULT missing, incomplete, stale or same-physical evidence blocks proposal");
Check(SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { Target=reviewEvidence.Target with { Owner="guest" } }) is null&&
    SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { Target=reviewEvidence.Target with { DependenciesAbsent=false } }) is null&&
    SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { Target=reviewEvidence.Target with { MetadataVisible=false } }) is null&&
    SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { Target=reviewEvidence.Target with { UnpreservedMetadataAbsent=false } }) is null&&
    SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { Target=reviewEvidence.Target with { Definition="((8))" } }) is null&&
    SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { Target=reviewEvidence.Target with { TableId=9999 } }) is null&&
    SqlServerExistingDefaultReview.Analyze(replacementSrc,replacementDst,replacementSource[^1],reviewEvidence with { SourcePhysical=reviewEvidence.SourcePhysical with { DdlSafe=false } }) is null,
    "Existing DEFAULT rejects owner, definition, physical table and trigger-visibility drift");
Check(reviewEvidence.Fingerprint!=(reviewEvidence with{Target=reviewEvidence.Target with{ConstraintId=302}}).Fingerprint&&
    reviewEvidence.Fingerprint!=(reviewEvidence with{TargetPhysical=reviewEvidence.TargetPhysical with{DdlSafe=false}}).Fingerprint,
    "Existing DEFAULT review fingerprint binds constraint identity and DDL observation");
var replacementState=SqlServerAdapter.CatalogOnly(replacementSrc,replacementDst,"Server=fixture-src;Database=fixture","Server=fixture-dst;Database=fixture",defaultReview:reviewEvidence);
var replacementDiff=replacementState.Report.Differences.Single(x=>x.Id==replacementSource[^1].Id);
Check(!replacementDiff.ExportSupported&&replacementDiff.UnsupportedReason==SqlServerExistingDefaultReview.Blocked+". Review fingerprint: "+reviewEvidence.Fingerprint&&
    !replacementState.ModuleSql.ContainsKey(replacementDiff.Id)&&!replacementState.DropSql.ContainsKey(replacementDiff.Id)&&
    !replacementState.Report.Rows.Single(x=>x.Id==replacementDiff.Id).Selectable,
    "Existing DEFAULT candidate remains nonselectable and cannot enter export or destructive path");
foreach(var bad in new[]{"(getdate())","((2147483648))","((42));DROP TABLE dbo.defaults;","(1+2)","((7))"})
{
    var rejected=ExistingDefaultFixture(bad);
    Check(ReviewDefault(VersionSnap(16,rejected),replacementDst,rejected[^1]) is null,
        "Existing DEFAULT rejects expressions, overflow, injection and no-op: "+bad);
}
var unknownMeta=ExistingDefaultFixture("((42))");
var unknownTable=JsonNode.Parse(unknownMeta[0].Definition)!.AsObject();unknownTable.Remove("has_extended_properties");
unknownMeta[0]=unknownMeta[0] with{Definition=unknownTable.ToJsonString()};
Check(ReviewDefault(VersionSnap(16,unknownMeta),replacementDst,unknownMeta[^1]) is null,
    "Existing DEFAULT rejects missing metadata");
var changedNullability=ExistingDefaultFixture("((42))");
var changedColumn=JsonNode.Parse(changedNullability[1].Definition)!.AsObject();changedColumn["is_nullable"]=false;
changedNullability[1]=changedNullability[1] with{Definition=changedColumn.ToJsonString()};
var changedTable=JsonNode.Parse(changedNullability[0].Definition)!.AsObject();changedTable["columns"]![0]!["is_nullable"]=false;
changedNullability[0]=changedNullability[0] with{Definition=changedTable.ToJsonString()};
Check(ReviewDefault(VersionSnap(16,changedNullability),replacementDst,changedNullability[^1]) is null,
    "Existing DEFAULT rejects nullability drift");
Check(ReviewDefault(VersionSnap(17,replacementSource),replacementDst,replacementSource[^1]) is null,
    "Existing DEFAULT review restricted to SQL Server 2022");

// Ordinary SQL Server NULL fill read preview remains observational, not selectable.
var fillDst=ExistingDefaultFixture("((7))"); var fillSrc=ExistingDefaultFixture("((7))");
var fillSourceColumn=JsonNode.Parse(fillSrc[1].Definition)!.AsObject(); fillSourceColumn["is_nullable"]=false;
fillSrc[1]=fillSrc[1] with {Definition=fillSourceColumn.ToJsonString()};
var fillSourceTable=JsonNode.Parse(fillSrc[0].Definition)!.AsObject(); fillSourceTable["columns"]![0]!["is_nullable"]=false;
fillSrc[0]=fillSrc[0] with {Definition=fillSourceTable.ToJsonString()};
var fillState=State(VersionSnap(16,fillSrc),VersionSnap(16,fillDst));
var fillReport=fillState.Report;var fillRequest=Selection(fillReport,fillSrc[1].Id);
var fillCandidate=SqlServerNullFillPreview.Observe(fillReport,fillRequest);
Check(SqlServerNativeFillReview.Describe(fillReport,fillSrc[1].Key)is null&&SqlServerNativeFillReview.Promote(fillReport)==fillReport,"legacy positive single-column fill remains on existing review path");
Check(fillCandidate is {Literal:7} && fillCandidate.Column==fillSrc[1].Key && fillCandidate.Constraint==fillSrc[^1].Key,
    "SQL NULL fill identifies same named literal DEFAULT in ordinary int heap");
Check(!fillReport.Differences.Single(x=>x.Id==fillSrc[1].Id).ExportSupported &&
    !fillReport.Rows.Single(x=>x.Id==fillSrc[1].Id).Selectable,"SQL NULL fill remains nonselectable");
Check(SqlServerNullFillPreview.Observe(fillReport,fillRequest with {AllowDestructive=true}) is null &&
    SqlServerNullFillPreview.Observe(fillReport,fillRequest with {IncludeDependencies=true}) is null &&
    SqlServerNullFillPreview.Observe(fillReport,fillRequest with {SourceFingerprint="stale"}) is null,
    "SQL NULL fill requires one unchanged reviewed selection");
var fillMismatch=State(VersionSnap(16,fillSrc),VersionSnap(16,ExistingDefaultFixture("((8))"))).Report;
Check(SqlServerNullFillPreview.Observe(fillMismatch,Selection(fillMismatch,fillSrc[1].Id)) is null,
    "SQL NULL fill refuses mismatched DEFAULT");
var fillSummary=SqlServerNullFillPreview.Summary(7,5,2);
Check(fillSummary.Contains("DEFAULT: 7") && fillSummary.Contains("destino: 5") && fillSummary.Contains("Com NULL: 2") &&
    fillSummary.Contains("não executável") && fillSummary.Contains("não autoriza aplicação"),"SQL NULL fill visible estimate, no apply claim");
Check(SqlServerNullFillPreview.Summary(7,10001,2).Contains("indisponível") &&
    SqlServerNullFillPreview.Summary(7,5,6).Contains("indisponível"),"SQL NULL fill count cap and malformed counts");

Check(SqlServerNullFillExecution.RowsMatch([null,-2,7,0,null],[7,-2,7,0,7],7,2),"SQL fill preserves duplicates and non-NULL rows");
Check(SqlServerNullFillExecution.RowsMatch([null,-2,7,0,null],[7,0,null,null,-2],7,null),"SQL fill binds reviewed pre-state multiset");
Check(!SqlServerNullFillExecution.RowsMatch([null,-2,7,0,null],[7,-2,7,0,7],7,1)&&
    !SqlServerNullFillExecution.RowsMatch([null,-2,7,0,null],[7,-2,7,1,7],7,2)&&
    !SqlServerNullFillExecution.RowsMatch([null,-2,7,0,null],[7,-2,0,7],7,2)&&
    !SqlServerNullFillExecution.RowsMatch([7,0],[7,0],7,0),"SQL fill refuses unreviewed counts and row changes");
Check(SqlServerNullFillExecution.Canonical([..Enumerable.Repeat((int?)null,10001)]).IsDefault,"SQL fill exact bounded multiset cap");
var fillProof=DefaultEvidence(fillReport.Source,fillReport.Target,fillSrc[^1]);
var fillMarked=SqlServerNullFillExecution.Classify(fillReport,fillRequest,fillProof);
Check(fillMarked.Differences.Single(d=>d.Id==fillSrc[1].Id).ExportSupported&&SqlServerNullFillExecution.Marked(fillMarked.Differences.Single(d=>d.Id==fillSrc[1].Id).SelectionGranularity),"SQL fill typed promotion only with same existing DEFAULT proof");
Check(SqlServerNullFillExecution.Classify(fillReport,fillRequest,null)==fillReport&&
    SqlServerNullFillExecution.Classify(fillReport,fillRequest,fillProof with {Target=fillProof.Target with {ConstraintId=0}})==fillReport&&
    SqlServerNullFillExecution.Classify(fillReport,fillRequest,fillProof with {Target=fillProof.Target with {DependenciesAbsent=false}})==fillReport,"SQL fill refuses absent or incomplete native witness");
var fillExecution=SqlServerNullFillExecution.FromEvidence(fillMarked,fillRequest,fillProof,[null,-2,7,0,null]);
Check(fillExecution is not null&&fillExecution.Affected==2&&fillExecution.Update=="UPDATE [dbo].[defaults] SET [n] = DEFAULT WHERE [n] IS NULL;"&&
    fillExecution.Tighten=="ALTER TABLE [dbo].[defaults] ALTER COLUMN [n] int NOT NULL;"&&fillExecution.Expected.Length==2,"SQL fill typed exact update and ALTER definitions");
var fillPlan=fillExecution!.Plan();
Check(fillPlan.Script.Split('\n').All(line=>line.Length==0||line.StartsWith("-- "))&&fillExecution.Accepts(fillPlan,fillExecution.Effect,true)&&
    !fillExecution.Accepts(fillPlan,fillExecution.Effect,false)&&!fillExecution.Accepts(fillPlan,"other",true)&&!fillExecution.Accepts(fillPlan with {Script="different"},fillExecution.Effect,true),"SQL fill review binds plan digest, reviewed effect and explicit approval; script is comments only");
Check(SqlServerNullFillExecution.FromEvidence(fillMarked,fillRequest,fillProof with {Target=fillProof.Target with {ConstraintId=999}},[null,7]) is null&&
    SqlServerNullFillExecution.FromEvidence(fillMarked,fillRequest,fillProof,[7]) is null&&
    SqlServerNullFillExecution.FromEvidence(fillMarked,fillRequest,fillProof,[..Enumerable.Repeat((int?)null,10001)]) is null,"SQL fill stale constraint identity, absent NULL or out-of-limit rows refuse review");
// Disconnected, inactive typed replacement candidate. The real engine proof
// only established native administrative semantics, not an authorized product apply.
var typedDefaultSource=BigintDefaultFixture("((2))");var typedDefaultTarget=BigintDefaultFixture("((1))");
var typedDefaultSentinel=new CatalogObject(new(ObjectKind.Table,"dbo","sentinel"),"{\"kind\":\"sentinel\"}",true,null,[]);
var typedDefaultSrc=VersionSnap(16,[..typedDefaultSource,typedDefaultSentinel]);var typedDefaultDst=VersionSnap(16,[..typedDefaultTarget,typedDefaultSentinel]);
var typedDefaultEvidence=DefaultEvidence(typedDefaultSrc,typedDefaultDst,typedDefaultSource[^1]);
var typedDefaultState=SqlServerAdapter.CatalogOnly(typedDefaultSrc,typedDefaultDst,"Server=fixture-src;Database=fixture","Server=fixture-dst;Database=fixture",defaultReview:typedDefaultEvidence);
var typedDefaultReport=typedDefaultState.Report;
var typedDefaultRequest=new SelectionRequest(typedDefaultSrc.Fingerprint,typedDefaultDst.Fingerprint,[typedDefaultSource[^1].Id],
    SourceEndpoint:typedDefaultReport.SourceEndpoint,TargetEndpoint:typedDefaultReport.TargetEndpoint);
var typedDefaultDraft=SqlServerExistingDefaultReplacementCandidate.Prepare(typedDefaultReport,typedDefaultRequest,typedDefaultEvidence);
Check(typedDefaultDraft is not null&&typedDefaultDraft.Table==typedDefaultSource[0].Key&&
    typedDefaultDraft.Constraint==typedDefaultSource[^1].Key&&typedDefaultDraft.ExpectedSelected.Length==3&&
    typedDefaultDraft.ReviewedSql=="ALTER TABLE [dbo].[defaults] DROP CONSTRAINT [DF_one];\nALTER TABLE [dbo].[defaults] ADD CONSTRAINT [DF_one] DEFAULT (2) FOR [n];"&&
    typedDefaultDraft.SqlSha256==ModelJson.Hash(typedDefaultDraft.ReviewedSql)&&typedDefaultDraft.ReviewedCommands.Length==2&&
    string.Join("\n",typedDefaultDraft.ReviewedCommands)==typedDefaultDraft.ReviewedSql,
    "Existing bigint NULL DEFAULT draft binds exact single reviewed replacement and selected post-state");
var defaultDraft=typedDefaultDraft!;
Check(defaultDraft.MatchesReview(defaultDraft.ReviewSha256,defaultDraft.SqlSha256)&&
    !defaultDraft.MatchesReview("different",defaultDraft.SqlSha256)&&!defaultDraft.MatchesReview(defaultDraft.ReviewSha256,"different"),
    "Existing DEFAULT draft refuses altered review or SQL digest");
foreach(var request in new[]{typedDefaultRequest with{ObjectIds=[]},typedDefaultRequest with{ObjectIds=[typedDefaultSource[^1].Id,typedDefaultSource[1].Id]},
    typedDefaultRequest with{ObjectIds=[typedDefaultSource[^1].Id,typedDefaultSource[^1].Id]},typedDefaultRequest with{IncludeDependencies=true},
    typedDefaultRequest with{AllowDestructive=true},typedDefaultRequest with{TargetFingerprint="stale"},typedDefaultRequest with{SourceEndpoint=null},
    typedDefaultRequest with{TargetEndpoint=typedDefaultReport.SourceEndpoint}})
    Check(SqlServerExistingDefaultReplacementCandidate.Prepare(typedDefaultReport,request,typedDefaultEvidence) is null,
        "Existing DEFAULT candidate rejects mixed selection, closure, destructive mode or changed endpoint/catalog");
Check(SqlServerExistingDefaultReplacementCandidate.Prepare(replacementState.Report,
    typedDefaultRequest with{SourceFingerprint=replacementSrc.Fingerprint,TargetFingerprint=replacementDst.Fingerprint,ObjectIds=[replacementSource[^1].Id]},reviewEvidence) is null,
    "Existing DEFAULT typed candidate remains limited to bigint, not int review metadata");
Check(SqlServerExistingDefaultReplacementCandidate.Prepare(typedDefaultReport,typedDefaultRequest,null) is null&&
    SqlServerExistingDefaultReplacementCandidate.Prepare(typedDefaultReport,typedDefaultRequest,typedDefaultEvidence with{Target=typedDefaultEvidence.Target with{DependenciesAbsent=false}}) is null,
    "Existing DEFAULT typed candidate rejects missing or incomplete native evidence");
Check(defaultDraft.MatchesBefore(typedDefaultSrc,typedDefaultDst,typedDefaultEvidence)&&
    !defaultDraft.MatchesBefore(typedDefaultSrc,typedDefaultDst,typedDefaultEvidence with{Target=typedDefaultEvidence.Target with{ConstraintId=302}})&&
    !defaultDraft.MatchesBefore(typedDefaultSrc,typedDefaultDst,typedDefaultEvidence with{TargetPhysical=typedDefaultEvidence.TargetPhysical with{DdlSafe=false}}),
    "Existing DEFAULT precondition rechecks old native constraint identity and DDL observation");
var typedDefaultAfter=defaultDraft.ExpectedTarget;
var tableId=defaultDraft.Table.Id;
var defaultNewTable=typedDefaultEvidence.TargetPhysical.Objects[tableId] with{Modified="2026-01-02T00:00:00.000"};
var defaultAfterEvidence=typedDefaultEvidence with{TargetFingerprint=typedDefaultAfter.Fingerprint,
    TargetPhysical=typedDefaultEvidence.TargetPhysical with{Objects=typedDefaultEvidence.TargetPhysical.Objects.SetItem(tableId,defaultNewTable)},
    Target=typedDefaultEvidence.Target with{ConstraintId=401,ConstraintCreated="2026-01-02T00:00:00.000",Definition="((2))"}};
Check(defaultDraft.MatchesAfter(typedDefaultSrc,typedDefaultAfter,defaultAfterEvidence),
    "Existing DEFAULT postcondition accepts observed replacement identity and preserved table plus catalog");
foreach(var evidence in new[]{defaultAfterEvidence with{Target=defaultAfterEvidence.Target with{ConstraintId=typedDefaultEvidence.Target.ConstraintId}},
    defaultAfterEvidence with{Target=defaultAfterEvidence.Target with{TableCreated="changed"}},
    defaultAfterEvidence with{Target=defaultAfterEvidence.Target with{ColumnId=2}},
    defaultAfterEvidence with{Target=defaultAfterEvidence.Target with{Definition="((3))"}},
    defaultAfterEvidence with{Target=defaultAfterEvidence.Target with{UnpreservedMetadataAbsent=false}},
    defaultAfterEvidence with{TargetPhysical=defaultAfterEvidence.TargetPhysical with{Identity=typedDefaultEvidence.SourcePhysical.Identity}},
    defaultAfterEvidence with{TargetPhysical=defaultAfterEvidence.TargetPhysical with{Objects=defaultAfterEvidence.TargetPhysical.Objects.SetItem(tableId,defaultNewTable with{ObjectId=9999})}}})
    Check(!defaultDraft.MatchesAfter(typedDefaultSrc,typedDefaultAfter,evidence),"Existing DEFAULT postcondition rejects changed identity, association, metadata or definition");
Check(!defaultDraft.MatchesAfter(typedDefaultSrc,typedDefaultDst,defaultAfterEvidence)&&
    !defaultDraft.MatchesAfter(typedDefaultDst,typedDefaultAfter,defaultAfterEvidence)&&
    !defaultDraft.MatchesAfter(typedDefaultSrc,CatalogSnapshot.Create(Engine.SqlServer,typedDefaultAfter.Objects,typedDefaultAfter.CoverageLimits.Append("changed")),defaultAfterEvidence),
    "Existing DEFAULT postcondition rejects stale source, destination or unselected coverage");
Check(ModelJson.Serialize(typedDefaultAfter.Objects.Single(x=>x.Id==typedDefaultSentinel.Id))==ModelJson.Serialize(typedDefaultSentinel)&&
    !defaultDraft.MatchesAfter(typedDefaultSrc,CatalogSnapshot.Create(Engine.SqlServer,typedDefaultAfter.Objects.Where(x=>x.Id!=typedDefaultSentinel.Id),typedDefaultAfter.CoverageLimits),defaultAfterEvidence),
    "Existing DEFAULT postcondition preserves a concrete unselected object");
var defaultSentinelChanged=defaultAfterEvidence.TargetPhysical.Objects[typedDefaultSentinel.Id] with{Modified="different"};
Check(!defaultDraft.MatchesAfter(typedDefaultSrc,typedDefaultAfter,defaultAfterEvidence with{TargetPhysical=defaultAfterEvidence.TargetPhysical with{
    Objects=defaultAfterEvidence.TargetPhysical.Objects.SetItem(typedDefaultSentinel.Id,defaultSentinelChanged)}}),
    "Existing DEFAULT postcondition rejects unselected physical drift");
var defaultReviewChanged=typedDefaultEvidence with{TargetPhysical=typedDefaultEvidence.TargetPhysical with{
    Objects=typedDefaultEvidence.TargetPhysical.Objects.SetItem(typedDefaultSentinel.Id,defaultSentinelChanged)}};
var defaultReviewChangedReport=SqlServerAdapter.CatalogOnly(typedDefaultSrc,typedDefaultDst,"Server=fixture-src;Database=fixture","Server=fixture-dst;Database=fixture",defaultReview:defaultReviewChanged).Report;
var defaultReviewChangedDraft=SqlServerExistingDefaultReplacementCandidate.Prepare(defaultReviewChangedReport,typedDefaultRequest,defaultReviewChanged);
Check(defaultReviewChangedDraft is not null&&defaultReviewChangedDraft.ReviewSha256!=defaultDraft.ReviewSha256&&
    !defaultDraft.MatchesBefore(typedDefaultSrc,typedDefaultDst,defaultReviewChanged),
    "Existing DEFAULT review binds unselected physical observations beyond the original evidence fingerprint");
foreach(var literal in new[]{"((0))","((-1))","((2147483648))","(2)","((02))"})
{
    var variant=BigintDefaultFixture(literal);var variants=VersionSnap(16,variant);
    var variantEvidence=DefaultEvidence(variants,typedDefaultDst,variant[^1]);
    var variantReport=SqlServerAdapter.CatalogOnly(variants,typedDefaultDst,"Server=fixture-src;Database=fixture","Server=fixture-dst;Database=fixture",defaultReview:variantEvidence).Report;
    Check(SqlServerExistingDefaultReplacementCandidate.Prepare(variantReport,typedDefaultRequest with{SourceFingerprint=variants.Fingerprint},variantEvidence) is null,
        "Existing DEFAULT typed draft rejects unsupported literal range or noncanonical representation");
}
static CatalogObject[] RequiredBigintDefaultFixture(string literal)
{
    var result=BigintDefaultFixture(literal);var column=JsonNode.Parse(result[1].Definition)!.AsObject();column["is_nullable"]=false;
    result[1]=result[1] with{Definition=column.ToJsonString()};var table=JsonNode.Parse(result[0].Definition)!.AsObject();table["columns"]![0]=column.DeepClone();
    result[0]=result[0] with{Definition=table.ToJsonString()};return result;
}
var requiredDefaultSource=RequiredBigintDefaultFixture("((2))");var requiredDefaultTarget=RequiredBigintDefaultFixture("((1))");
var requiredDefaultSrc=VersionSnap(16,requiredDefaultSource);var requiredDefaultDst=VersionSnap(16,requiredDefaultTarget);
var requiredDefaultEvidence=DefaultEvidence(requiredDefaultSrc,requiredDefaultDst,requiredDefaultSource[^1]);
var requiredDefaultReport=SqlServerAdapter.CatalogOnly(requiredDefaultSrc,requiredDefaultDst,"Server=fixture-src;Database=fixture","Server=fixture-dst;Database=fixture",defaultReview:requiredDefaultEvidence).Report;
Check(SqlServerExistingDefaultReplacementCandidate.Prepare(requiredDefaultReport,typedDefaultRequest with{SourceFingerprint=requiredDefaultSrc.Fingerprint,TargetFingerprint=requiredDefaultDst.Fingerprint},requiredDefaultEvidence) is null,
    "Existing DEFAULT typed draft excludes bigint NOT NULL even when both sides agree");
Check(!typedDefaultReport.Rows.Single(x=>x.Id==defaultDraft.Constraint.Id).Selectable&&!typedDefaultState.ModuleSql.ContainsKey(defaultDraft.Constraint.Id)&&
    !typedDefaultState.DropSql.ContainsKey(defaultDraft.Constraint.Id),"Existing DEFAULT typed draft remains disconnected from product export/apply");

// Authoritative promotion has separate plan policy; inventory-only and
// fabricated/cloned reports do not inherit execution authority.
var promotedDefault=SqlServerAdapter.PromoteExistingDefault(typedDefaultState,typedDefaultEvidence);
var promotedReport=promotedDefault.Report;
Check(promotedDefault.DefaultReplacement is not null&&promotedReport.Rows.Single(x=>x.Id==defaultDraft.Constraint.Id).Selectable&&
    !promotedDefault.ModuleSql.ContainsKey(defaultDraft.Constraint.Id)&&!promotedDefault.DropSql.ContainsKey(defaultDraft.Constraint.Id)&&
    promotedReport.Differences.Single(x=>x.Id==defaultDraft.Constraint.Id).SourceDefinition!.Contains("THROW 50000, 'Application-only review",StringComparison.Ordinal),
    "Existing DEFAULT authority promotes only the dedicated typed selection, never generic export/drop");
var defaultPlan=SqlServerAdapter.PlanCatalog(promotedDefault,typedDefaultRequest);
var defaultApply=SqlServerExistingDefaultApply.Prepare(defaultPlan,promotedReport);
Check(defaultApply is not null&&defaultApply.Sql==defaultDraft.ReviewedSql&&defaultApply.SqlSha256==ModelJson.Hash(defaultApply.Sql)&&
    defaultApply.ReviewSha256==defaultDraft.ReviewSha256&&defaultPlan.Script.Contains("THROW 50000, 'Application-only review",StringComparison.Ordinal)&&
    defaultPlan.Script.Contains(defaultApply.Sql,StringComparison.Ordinal)&&defaultPlan.Script.Contains(defaultApply.ReviewSha256,StringComparison.Ordinal)&&
    defaultPlan.Script.Contains(defaultApply.SqlSha256,StringComparison.Ordinal)&&defaultPlan.Included.SequenceEqual([defaultDraft.Constraint.Id])&&defaultPlan.AddedDependencies.IsEmpty,
    "Existing DEFAULT application-only artifact binds exact two commands and review hash");
var defaultWithDeps=SqlServerAdapter.PlanCatalog(promotedDefault,typedDefaultRequest with{IncludeDependencies=true});
Check(defaultWithDeps.AddedDependencies.IsEmpty&&defaultWithDeps.Included.SequenceEqual([defaultDraft.Constraint.Id])&&SqlServerExistingDefaultApply.Prepare(defaultWithDeps,promotedReport) is not null,
    "Existing DEFAULT dependency opt-in with zero additional operations remains exact single selection");
Check(SqlServerExistingDefaultApply.Prepare(defaultPlan,typedDefaultReport) is null&&SqlServerExistingDefaultApply.Prepare(defaultPlan,promotedReport with{}) is null,
    "Existing DEFAULT unpromoted or cloned comparison cannot prepare execution");
foreach(var tampered in new[]{defaultPlan with{Script=defaultPlan.Script+"\n-- changed"},defaultPlan with{TargetFingerprint="stale"},defaultPlan with{DestructiveAllowed=true},
    defaultPlan with{AddedDependencies=[defaultDraft.Table.Id]},defaultPlan with{Requested=[defaultDraft.Constraint.Id,defaultDraft.Table.Id]}})
    Check(SqlServerExistingDefaultApply.Prepare(tampered,promotedReport) is null,"Existing DEFAULT rejects tampered plan, scope, physical review or closure");
foreach(var defaultInvalidSelection in new[]{typedDefaultRequest with{AllowDestructive=true},typedDefaultRequest with{ObjectIds=[defaultDraft.Constraint.Id,defaultDraft.Constraint.Id]},
    typedDefaultRequest with{ObjectIds=[defaultDraft.Constraint.Id,defaultDraft.Table.Id]}})
{
    try{_ = SqlServerAdapter.PlanCatalog(promotedDefault,defaultInvalidSelection);throw new Exception("Existing DEFAULT mixed or destructive request unexpectedly accepted");}
    catch(PlanBlockedException){Check(true,"Existing DEFAULT refuses mixed, duplicate or generic destructive review");}
}
Check(SqlServerAdapter.PromoteExistingDefault(replacementState,reviewEvidence).DefaultReplacement is null&&
    SqlServerAdapter.PromoteExistingDefault(typedDefaultState,typedDefaultEvidence with{Target=typedDefaultEvidence.Target with{DependenciesAbsent=false}}).DefaultReplacement is null,
    "Existing DEFAULT authority cannot promote unproven variants or metadata");

var checkSrc=ConstraintTable("checks",[TypedColumn("n",1)],CheckP1());
var checkDst=ConstraintTable("checks",[TypedColumn("n",1)]);
var checkState=State(VersionSnap(16,checkSrc),VersionSnap(16,checkDst));
Check(checkState.Report.Differences.Single(x=>x.Id==checkSrc[^1].Id).ExportSupported,"P1 trusted table CHECK selectable");
Check(SqlServerAdapter.PlanCatalog(checkState,Selection(checkState.Report,checkSrc[^1].Id)).Script.Contains("ALTER TABLE [dbo].[checks] WITH CHECK ADD CONSTRAINT [CK_one] CHECK ([n]>=(0));"),"P1 CHECK validates existing rows and preserves expression");
foreach(var unsafeCheck in new[]{CheckP1(untrusted:true),CheckP1(disabled:true),CheckP1(column:"wrong"),CheckP1("([missing]>0)"),CheckP1("(dbo.fn([n])>0)"),CheckP1("([n]>0);DROP TABLE dbo.checks;")})
{
    var cs2=ConstraintTable("checks",[TypedColumn("n",1)],unsafeCheck);
    Check(!State(VersionSnap(16,cs2),VersionSnap(16,checkDst)).Report.Differences.Any(x=>x.ExportSupported),"P1 CHECK unsafe metadata/expression blocked");
}

static CatalogObject[] NullEmptyArrays(CatalogObject[] set)
{
    var clone=set.ToArray();var root=JsonNode.Parse(clone[0].Definition)!.AsObject();
    foreach(var key in new[]{"indexes","children"})if(root[key] is JsonArray v&&v.Count==0)root[key]=null;
    clone[0]=clone[0] with { Definition=root.ToJsonString() };return clone;
}
Check(State(VersionSnap(16,NullEmptyArrays(dsrc)),VersionSnap(16,NullEmptyArrays(ddst))).Report.Differences.Single(x=>x.Id==dsrc[^1].Id).ExportSupported,"P1 actual SQL Server explicit null empty JSON arrays supported");
var missingIndexes=NullEmptyArrays(ddst);var mroot=JsonNode.Parse(missingIndexes[0].Definition)!.AsObject();mroot.Remove("indexes");missingIndexes[0]=missingIndexes[0] with { Definition=mroot.ToJsonString() };
Check(!State(VersionSnap(16,NullEmptyArrays(dsrc)),VersionSnap(16,missingIndexes)).Report.Differences.Any(x=>x.ExportSupported),"P1 missing array metadata remains blocked");

var altCollation=checkDst.ToArray();var altRoot=JsonNode.Parse(altCollation[0].Definition)!.AsObject();altRoot["databaseCollation"]="Latin1_General_100_CI_AS";altCollation[0]=altCollation[0] with { Definition=altRoot.ToJsonString() };
Check(!State(VersionSnap(16,checkSrc),VersionSnap(16,altCollation)).Report.Differences.Any(x=>x.ExportSupported),"P1 different database collation blocks CHECK");
static JsonObject KeyIndexP1(string name,string col,bool pk=false,bool uniqueConstraint=false,bool unique=true,string type="NONCLUSTERED")=>new()
{
 ["name"]=name,["type_desc"]=type,["is_unique"]=unique,["is_primary_key"]=pk,["is_unique_constraint"]=uniqueConstraint,["is_disabled"]=false,["has_filter"]=false,["filter_definition"]=null,
 ["is_hypothetical"]=false,["is_padded"]=false,["fill_factor"]=0,["serverDefaultFillFactor"]=0,["ignore_dup_key"]=false,["allow_row_locks"]=true,["allow_page_locks"]=true,["optimize_for_sequential_key"]=false,
 ["stats_no_recompute"]=false,["stats_incremental"]=false,["defaultFilegroup"]="PRIMARY",["partitionCount"]=1,["compressed"]=false,
 ["columns"]=new JsonArray(new JsonObject{["name"]=col,["key_ordinal"]=1,["is_descending_key"]=false,["is_included_column"]=false,["partition_ordinal"]=0})
};
static JsonObject KeyP1(string name,bool pk)=>new(){["name"]=name,["type_desc"]=pk?"PRIMARY_KEY_CONSTRAINT":"UNIQUE_CONSTRAINT",["definition"]=null};
static JsonObject ForeignP1(string name,string referTable="key_parent",bool cascade=false,bool untrusted=false)=>new()
{
 ["name"]=name,["type_desc"]="FOREIGN_KEY_CONSTRAINT",["definition"]=null,["is_disabled"]=false,["is_not_trusted"]=untrusted,["fk_not_for_replication"]=false,
 ["delete_referential_action_desc"]=cascade?"CASCADE":"NO_ACTION",["update_referential_action_desc"]="NO_ACTION",["referenceSchema"]="dbo",["referenceTable"]=referTable,["referenceIndex"]="PK_parent",
 ["fkColumns"]=new JsonArray(new JsonObject{["parentColumn"]="rid",["referenceColumn"]="id"})
};
static CatalogObject[] PhysicalTableP1(string name,JsonObject[] columns,JsonObject[] indexes,params JsonObject[] constraints)
{
 var set=ConstraintTable(name,columns,constraints);var root=JsonNode.Parse(set[0].Definition)!.AsObject();
 root["indexes"]=indexes.Length==0?null:new JsonArray(indexes.Select(i=>(JsonNode?)i.DeepClone()).ToArray());
 if(constraints.Length==0)root["children"]=null;root["defaultTableFilegroup"]="PRIMARY";root["serverDefaultFillFactor"]=0;
 set[0]=set[0] with{Definition=root.ToJsonString()};
 return [..set,..indexes.Select(i=>new CatalogObject(new(ObjectKind.Index,"dbo",i["name"]!.GetValue<string>(),name),i.ToJsonString(),true,null,[set[0].Id]))];
}
var keyCols=new[]{TypedColumn("id",1,false),TypedColumn("code",2,false)};
var keySrc=PhysicalTableP1("keys",keyCols,[KeyIndexP1("PK_keys","id",pk:true),KeyIndexP1("UQ_keys","code",uniqueConstraint:true)],KeyP1("PK_keys",true),KeyP1("UQ_keys",false));
var keyDst=PhysicalTableP1("keys",keyCols,[]);
var keyState=State(VersionSnap(16,keySrc),VersionSnap(16,keyDst));
var pkDiff=keySrc.Single(x=>x.Key.Kind==ObjectKind.Constraint&&x.Key.Name=="PK_keys");
var uqDiff=keySrc.Single(x=>x.Key.Kind==ObjectKind.Constraint&&x.Key.Name=="UQ_keys");
Check(keyState.Report.Differences.Single(x=>x.Id==pkDiff.Id).ExportSupported&&keyState.Report.Differences.Single(x=>x.Id==uqDiff.Id).ExportSupported,"P1 independent named PK/UNIQUE on proven ordinary heap");
var keySql=SqlServerAdapter.PlanCatalog(keyState,Selection(keyState.Report,uqDiff.Id)).Script;
Check(keySql.Contains("UNIQUE NONCLUSTERED ([code] ASC)")&&!keySql.Contains("[PK_keys]"),"P1 chosen unique key only, includes backing index definition");
Check(!keyState.Report.Differences.Where(x=>x.Key.Kind==ObjectKind.Index).Any(x=>x.ExportSupported),"P1 backing indexes not independently selected as duplicate key creation");
var cluster=PhysicalTableP1("keys",keyCols,[KeyIndexP1("PK_keys","id",pk:true,type:"CLUSTERED")],KeyP1("PK_keys",true));
var clusteredState=State(VersionSnap(16,cluster),VersionSnap(16,keyDst));var clusteredKey=cluster.Single(x=>x.Key.Kind==ObjectKind.Constraint);
Check(clusteredState.Report.Differences.Single(x=>x.Id==clusteredKey.Id).ExportSupported&&SqlServerAdapter.PlanCatalog(clusteredState,Selection(clusteredState.Report,clusteredKey.Id)).Script.Contains("PRIMARY KEY CLUSTERED"),"P1 clustered key on untouched heap manual export");
var indexedHeap=PhysicalTableP1("keys",keyCols,[KeyIndexP1("IX_existing","code",unique:false)]);
var clusteredIndexed=PhysicalTableP1("keys",keyCols,[KeyIndexP1("PK_keys","id",pk:true,type:"CLUSTERED"),KeyIndexP1("IX_existing","code",unique:false)],KeyP1("PK_keys",true));
Check(!State(VersionSnap(16,clusteredIndexed),VersionSnap(16,indexedHeap)).Report.Differences.Single(x=>x.Id==clusteredKey.Id).ExportSupported,"P1 clustered rebuild with existing index remains blocked");
var parentKey=PhysicalTableP1("key_parent",[TypedColumn("id",1,false)],[KeyIndexP1("PK_parent","id",pk:true)],KeyP1("PK_parent",true));
var fkSrc=PhysicalTableP1("key_child",[TypedColumn("rid",1)],[],ForeignP1("FK_child"));
var fkDst=PhysicalTableP1("key_child",[TypedColumn("rid",1)],[]);
var fkState=State(VersionSnap(16,[..parentKey,..fkSrc]),VersionSnap(16,[..parentKey,..fkDst]));
var fk=fkSrc.Single(x=>x.Key.Kind==ObjectKind.Constraint);
Check(fkState.Report.Differences.Single(x=>x.Id==fk.Id).ExportSupported,"P1 trusted NO ACTION FK to equivalent proven unique key");
Check(SqlServerAdapter.PlanCatalog(fkState,Selection(fkState.Report,fk.Id)).Script.Contains("WITH CHECK ADD CONSTRAINT [FK_child] FOREIGN KEY ([rid]) REFERENCES [dbo].[key_parent] ([id]) ON DELETE NO ACTION ON UPDATE NO ACTION"),"P1 exact FK actions and referenced columns");
foreach(var fkc in new[]{ForeignP1("FK_child",cascade:true),ForeignP1("FK_child",untrusted:true),ForeignP1("FK_child",referTable:"missing")})
{
 var fset=PhysicalTableP1("key_child",[TypedColumn("rid",1)],[],fkc);
 Check(!State(VersionSnap(16,[..parentKey,..fset]),VersionSnap(16,[..parentKey,..fkDst])).Report.Differences.Any(x=>x.ExportSupported),"P1 cascade, untrusted or unresolved FK rejected");
}
var noParent=PhysicalTableP1("key_parent",[TypedColumn("id",1,false)],[]);
Check(!State(VersionSnap(16,[..parentKey,..fkSrc]),VersionSnap(16,[..noParent,..fkDst])).Report.Differences.Single(x=>x.Id==fk.Id).ExportSupported,"P1 FK awaits equivalent referenced key");
var standaloneIndex=PhysicalTableP1("standalone",[TypedColumn("n",1,false)],[KeyIndexP1("IX_unique","n")]);
var standaloneHeap=PhysicalTableP1("standalone",[TypedColumn("n",1,false)],[]);
var standaloneState=State(VersionSnap(16,standaloneIndex),VersionSnap(16,standaloneHeap));
var idx=standaloneIndex.Single(x=>x.Key.Kind==ObjectKind.Index);
Check(standaloneState.Report.Differences.Single(x=>x.Id==idx.Id).ExportSupported&&SqlServerAdapter.PlanCatalog(standaloneState,Selection(standaloneState.Report,idx.Id)).Script.Contains("CREATE UNIQUE NONCLUSTERED INDEX"),"P1 standalone unique index on verified target heap");
static JsonObject WideP1(int bytes)
{
 var c=TypedColumn("label",1,true,"nvarchar");c["max_length"]=bytes;c["collation_name"]="SQL_Latin1_General_CP1_CI_AS";return c;
}
var wideSrc=PhysicalTableP1("wide",[WideP1(80)],[]);var wideDst=PhysicalTableP1("wide",[WideP1(20)],[]);
var wideState=State(VersionSnap(16,wideSrc),VersionSnap(16,wideDst));var wideCol=wideSrc.Single(x=>x.Key.Kind==ObjectKind.Column);
Check(wideState.Report.Differences.Single(x=>x.Id==wideCol.Id).ExportSupported,"P1 independent finite nvarchar widening selectable");
Check(SqlServerAdapter.PlanCatalog(wideState,Selection(wideState.Report,wideCol.Id)).Script.Contains("ALTER COLUMN [label] nvarchar(40) COLLATE SQL_Latin1_General_CP1_CI_AS NULL"),"P1 exact widening preserves collation and nullability");
Check(!State(VersionSnap(16,wideDst),VersionSnap(16,wideSrc)).Report.Differences.Any(x=>x.ExportSupported),"P1 narrowing blocked");
var indexedWide=PhysicalTableP1("wide",[WideP1(80)],[KeyIndexP1("IX_wide","label",unique:false)]);
var indexedNarrow=PhysicalTableP1("wide",[WideP1(20)],[KeyIndexP1("IX_wide","label",unique:false)]);
Check(!State(VersionSnap(16,indexedWide),VersionSnap(16,indexedNarrow)).Report.Differences.Any(x=>x.ExportSupported),"P1 widening indexed column blocked");
var heapOnly=PhysicalTableP1("simple_heap",[TypedColumn("n",1)],[]);
var heapState=State(VersionSnap(16,heapOnly),VersionSnap(16));
Check(heapState.Report.Differences.Single(x=>x.Id==heapOnly[0].Id).ExportSupported&&SqlServerAdapter.PlanCatalog(heapState,Selection(heapState.Report,heapOnly[0].Id)).Script.Contains("CREATE TABLE [dbo].[simple_heap]"),"P1 actual null metadata supports new simple heap table");

var statsWide=WideP1(80);statsWide["has_user_statistics"]=true;var statsNarrow=WideP1(20);statsNarrow["has_user_statistics"]=true;
Check(!State(VersionSnap(16,PhysicalTableP1("wide",[statsWide],[])),VersionSnap(16,PhysicalTableP1("wide",[statsNarrow],[]))).Report.Differences.Any(x=>x.ExportSupported),"P1 widening with explicit stats blocked");
var filtered=KeyIndexP1("IX_filtered","id",unique:false);filtered["has_filter"]=true;filtered["filter_definition"]="([label] IS NOT NULL)";
var flWide=WideP1(80);flWide["ordinal"]=2;var flNarrow=WideP1(20);flNarrow["ordinal"]=2;
Check(!State(VersionSnap(16,PhysicalTableP1("wide",[TypedColumn("id",1),flWide],[filtered])),VersionSnap(16,PhysicalTableP1("wide",[TypedColumn("id",1),flNarrow],[filtered]))).Report.Differences.Any(x=>x.ExportSupported),"P1 widening with filtered index dependencies blocked");

Check(!State(VersionSnap(16,SchemaP1("Collision"),PermissionsP1()),VersionSnap(16,SchemaP1("collision"),PermissionsP1())).Report.Differences.Any(x=>x.ExportSupported),"P1 potential schema collation name collision blocked");
var dauto=State(VersionSnap(16,NullEmptyArrays(dsrc)),VersionSnap(16,NullEmptyArrays(ddst)));
var dplan=SqlServerAdapter.PlanCatalog(dauto,Selection(dauto.Report,dsrc[^1].Id));
var dex=SqlServerSimpleConstraintApply.Prepare(dplan,dauto.Report);
Check(dex is not null&&dex.Tables.Length==1&&dex.Expected.Length==3&&dex.Sql.Contains("DEFAULT ((42)) FOR [n]"),"P1d DEFAULT exact execution proof includes constraint, column and parent");
Check(SqlServerSimpleConstraintApply.Prepare(dplan with{Script=dplan.Script+"\nDROP TABLE dbo.defaults;"},dauto.Report) is null,"P1d modified script refused");
var cauto=State(VersionSnap(16,NullEmptyArrays(checkSrc)),VersionSnap(16,NullEmptyArrays(checkDst)));
var cplan2=SqlServerAdapter.PlanCatalog(cauto,Selection(cauto.Report,checkSrc[^1].Id));
var cexec=SqlServerSimpleConstraintApply.Prepare(cplan2,cauto.Report);
Check(cexec is not null&&cexec.Expected.Length==2&&cexec.Sql.Contains("WITH CHECK ADD CONSTRAINT"),"P1d CHECK exact execution proof includes constraint and parent");
var keyExec=SqlServerSimpleConstraintApply.Prepare(SqlServerAdapter.PlanCatalog(keyState,Selection(keyState.Report,uqDiff.Id)),keyState.Report);
Check(keyExec is not null&&keyExec.Tables.Length==1&&keyExec.Expected.Length==3&&keyExec.Expected.Any(o=>o.Key.Kind==ObjectKind.Index&&o.Key.Name=="UQ_keys"),"P1f independent nonclustered key execution proof includes backing index and parent");
Check(SqlServerSimpleConstraintApply.Prepare(SqlServerAdapter.PlanCatalog(clusteredState,Selection(clusteredState.Report,clusteredKey.Id)),clusteredState.Report) is null,"P1f clustered physical rearrangement remains manual");
var fkExec=SqlServerSimpleConstraintApply.Prepare(SqlServerAdapter.PlanCatalog(fkState,Selection(fkState.Report,fk.Id)),fkState.Report);
Check(fkExec is not null&&fkExec.Tables.Length==2&&fkExec.Tables.Any(t=>t.Name=="key_parent")&&fkExec.Expected.Length==2,"P1f FK execution locks referenced and parent tables, expected selected objects");
Check(SqlServerSimpleConstraintApply.Prepare(SqlServerAdapter.PlanCatalog(standaloneState,Selection(standaloneState.Report,idx.Id)),standaloneState.Report) is null,"P1f standalone index never uses constraint executor");

// P2 conservative static procedure EXEC and manual trigger export.
static CatalogObject StaticProcP2(string name,string body,params JsonObject[] refs)
{
    var k=new ObjectKey(ObjectKind.Procedure,"dbo",name);
    var root=new JsonObject{["objectType"]="SQL_STORED_PROCEDURE",["has_explicit_owner"]=false,["has_security_policy"]=false,["module"]=body,["moduleMeta"]=Meta(refs),["columns"]=null,["indexes"]=null};
    return new(k,SqlServerModuleExport.NormalizeCatalog(k,root.ToJsonString()),false,"inventory",[]);
}
var p2callee=StaticProcP2("callee","CREATE PROCEDURE dbo.callee @n int=1 AS SELECT @n;");
var p2caller=StaticProcP2("caller","CREATE PROCEDURE dbo.caller AS EXEC dbo.callee @n=7;",Ref("callee","P"));
var p2map=SqlServerModuleExport.Build(Snap(p2callee,p2caller),Snap());
Check(p2map.Count==2&&p2map[p2caller.Id].Dependencies.SequenceEqual([p2callee.Id])&&p2map.Values.All(m=>m.AutoViewTable is null&&m.AutoConstraintTable is null),"P2 static fully qualified EXEC has exact manual dependency");
var p2sql=SqlServerModuleExport.Script("fixture",[p2caller.Id,p2callee.Id],p2map);
Check(p2sql.IndexOf("CREATE PROCEDURE dbo.callee",StringComparison.Ordinal)<p2sql.IndexOf("CREATE PROCEDURE dbo.caller",StringComparison.Ordinal)&&p2sql.Contains("EXEC dbo.callee @n=7;")&&!p2sql.Contains("CREATE OR ALTER"),"P2 source-only procedure CREATE exact ordered without replacing a late collision");
var p2existing=SqlServerModuleExport.Build(Snap(p2callee,p2caller),Snap(p2callee));
Check(p2existing.Count==1&&p2existing[p2caller.Id].Dependencies.Length==0,"P2 equal verified inventory-only procedure can satisfy dependency");
var p2oldcallee=StaticProcP2("callee","CREATE PROCEDURE dbo.callee @n int=1 AS SELECT @n+1;");
var p2changed=SqlServerModuleExport.Build(Snap(p2callee,p2caller),Snap(p2oldcallee));
Check(p2changed.Count==2&&p2changed[p2caller.Id].Dependencies.SequenceEqual([p2callee.Id])&&p2changed[p2callee.Id].Sql.StartsWith("CREATE OR ALTER PROCEDURE",StringComparison.Ordinal),"P2 changed compatible callee ordered before new caller");
var p2missing=StaticProcP2("caller","CREATE PROCEDURE dbo.caller AS EXEC dbo.callee;");
Check(SqlServerModuleExport.Build(Snap(p2callee,p2missing),Snap(p2callee)).Count==0,"P2 AST call missing from catalog blocked");
var p2extra=StaticProcP2("caller","CREATE PROCEDURE dbo.caller AS SELECT 1;",Ref("callee","P"));
Check(SqlServerModuleExport.Build(Snap(p2callee,p2extra),Snap(p2callee)).Count==0,"P2 unseen catalog procedure reference blocked");
var p2dep=Ref("callee","P");p2dep["is_caller_dependent"]=true;
var p2amb=Ref("callee","P");p2amb["is_ambiguous"]=true;
var p2remote=Ref("callee","P");p2remote["referenced_database_name"]="other";
foreach(var bad in new[]{p2dep,p2amb,p2remote,Ref("callee","V")})
 Check(SqlServerModuleExport.Build(Snap(p2callee,StaticProcP2("caller","CREATE PROCEDURE dbo.caller AS EXEC dbo.callee;",bad)),Snap(p2callee)).Count==0,"P2 unresolved or ambiguous EXEC catalog blocked");
foreach(var body in new[]{
    "CREATE PROCEDURE dbo.caller AS EXEC callee;",
    "CREATE PROCEDURE dbo.caller AS EXEC other.dbo.callee;",
    "CREATE PROCEDURE dbo.caller AS EXEC(N'SELECT 1');",
    "CREATE PROCEDURE dbo.caller AS BEGIN DECLARE @p sysname=N'dbo.callee'; EXEC @p; END;",
    "CREATE PROCEDURE dbo.caller AS BEGIN DECLARE @r int; EXEC @r=dbo.callee; END;",
    "CREATE PROCEDURE dbo.caller AS EXEC dbo.callee WITH RECOMPILE;",
    "CREATE PROCEDURE dbo.caller AS EXEC dbo.callee;2;",
    "CREATE PROCEDURE dbo.caller AS EXEC (N'SELECT 1') AT linked;",
    "CREATE PROCEDURE dbo.caller AS EXECUTE AS USER='dbo';",
    "CREATE PROCEDURE dbo.caller AS INSERT INTO dbo.t EXEC dbo.callee;",
    "CREATE PROCEDURE dbo.caller AS SELECT * FROM OPENQUERY(linked,'SELECT 1');",
    "CREATE PROCEDURE dbo.caller AS EXEC sys.sp_executesql N'SELECT 1';"})
 Check(SqlServerModuleExport.Build(Snap(p2callee,StaticProcP2("caller",body,Ref("callee","P"))),Snap(p2callee)).Count==0,"P2 unsafe AST blocked: "+body);
var cycleA=StaticProcP2("cycle_a","CREATE PROCEDURE dbo.cycle_a AS EXEC dbo.cycle_b;",Ref("cycle_b","P"));
var cycleB=StaticProcP2("cycle_b","CREATE PROCEDURE dbo.cycle_b AS EXEC dbo.cycle_a;",Ref("cycle_a","P"));
Check(SqlServerModuleExport.Build(Snap(cycleA,cycleB),Snap()).Count==0,"P2 procedure dependency cycles blocked");
var outer=StaticProcP2("outer","CREATE PROCEDURE dbo.outer AS EXEC dbo.cycle_a;",Ref("cycle_a","P"));
Check(SqlServerModuleExport.Build(Snap(cycleA,cycleB,outer),Snap(cycleA,cycleB)).Count==0,"P2 equal cyclic callee is not proof of transitive closure");
var transitive=StaticProcP2("middle","CREATE PROCEDURE dbo.middle AS EXEC dbo.callee @n=1;",Ref("callee","P"));
var transitiveCaller=StaticProcP2("root_call","CREATE PROCEDURE dbo.root_call AS EXEC dbo.middle;",Ref("middle","P"));
Check(SqlServerModuleExport.Build(Snap(p2callee,transitive,transitiveCaller),Snap(p2oldcallee,transitive)).ContainsKey(p2callee.Id)&&!SqlServerModuleExport.Build(Snap(p2callee,transitive,transitiveCaller),Snap(p2oldcallee,transitive)).ContainsKey(transitiveCaller.Id),"P2 equal middle with changed transitive callee not silently assumed equivalent");
var explicitOwner=JsonNode.Parse(p2caller.Definition)!.AsObject();explicitOwner["has_explicit_owner"]=true;
Check(SqlServerModuleExport.Build(Snap(p2callee,p2caller with {Definition=explicitOwner.ToJsonString()}),Snap(p2callee)).Count==0,"P2 explicit module owner blocked");
var p2collision=new CatalogObject(new(ObjectKind.Table,"dbo","CALLER"),"collision",true,null,[]);
Check(SqlServerModuleExport.Build(Snap(p2callee,p2caller),Snap(p2callee,p2collision)).Count==0,"P2 new proc name collision under possible collation blocked");

static CatalogObject TriggerP2(string name,string parent,string body,params JsonObject[] refs)
{
    var k=new ObjectKey(ObjectKind.Trigger,"dbo",name,parent);var m=Meta(refs);
    m["trigger_disabled"]=false;m["trigger_not_for_replication"]=false;m["trigger_instead_of"]=false;
    foreach(var flag in new[]{"FirstInsert","LastInsert","FirstUpdate","LastUpdate","FirstDelete","LastDelete"})m["trigger_order_"+flag]=false;
    m["trigger_events"]=new JsonArray(new JsonObject{["type_desc"]="INSERT",["is_first"]=false,["is_last"]=false});
    var root=new JsonObject{["objectType"]="SQL_TRIGGER",["has_explicit_owner"]=false,["has_security_policy"]=false,["module"]=body,["moduleMeta"]=m,["columns"]=null,["indexes"]=null};
    return new(k,SqlServerModuleExport.NormalizeCatalog(k,root.ToJsonString()),false,"inventory",[]);
}
static CatalogObject TriggerParentP2(string name,CatalogObject? trigger)
{
    var root=new JsonObject{["objectType"]="USER_TABLE",["has_explicit_owner"]=false,["has_security_policy"]=false,["temporal_type"]=0,
        ["ledger_type"]=0,["is_dropped_ledger_table"]=false,["is_memory_optimized"]=false,["is_filetable"]=false,["is_external"]=false,["is_node"]=false,["is_edge"]=false,["defaultTableFilegroup"]="PRIMARY",
        ["columns"]=new JsonArray(new JsonObject{["name"]="id",["typeSchema"]="sys",["generated_always_type"]=0,["xml_collection_id"]=0,["encryption_type"]=null,["is_sparse"]=false,["is_hidden"]=false,["is_filestream"]=false,["is_column_set"]=false,["is_masked"]=false,["is_sensitive"]=false,["is_computed"]=false}),
        ["indexes"]=null,["children"]=trigger is null?null:new JsonArray(new JsonObject{["name"]=trigger.Key.Name,["type_desc"]="SQL_TRIGGER",["definition"]=Body(trigger),["moduleUsesQuotedIdentifier"]=true})};
    var k=new ObjectKey(ObjectKind.Table,"dbo",name);
    return new(k,SqlServerModuleExport.NormalizeCatalog(k,root.ToJsonString()),trigger is null,null,[]);
}
var p2tr=TriggerP2("p2_trigger","p2_heap","CREATE TRIGGER dbo.p2_trigger ON dbo.p2_heap AFTER INSERT AS INSERT INTO dbo.p2_audit(id) SELECT id FROM inserted;",Ref("p2_audit","U"));
var p2heapA=TriggerParentP2("p2_heap",p2tr);var p2heapB=TriggerParentP2("p2_heap",null);var p2audit=TriggerParentP2("p2_audit",null);
var p2triggerMap=SqlServerModuleExport.Build(Snap(p2heapA,p2audit,p2tr),Snap(p2heapB,p2audit));
Check(p2triggerMap.TryGetValue(p2tr.Id,out var p2manualTrigger)&&p2manualTrigger.Sql.StartsWith("CREATE TRIGGER",StringComparison.Ordinal)&&p2manualTrigger.AutoViewTable is null&&p2manualTrigger.AutoConstraintTable is null,"P2 new manual trigger on ordinary heap with explicit null children");
foreach(var badRoot in new[]{"children","ledger_type","is_dropped_ledger_table","has_security_policy","has_explicit_owner"})
{
 var bad=JsonNode.Parse(p2heapB.Definition)!.AsObject();
 if(badRoot=="children")bad.Remove(badRoot);else if(badRoot=="ledger_type")bad[badRoot]=1;else bad[badRoot]=true;
 Check(!SqlServerModuleExport.Build(Snap(p2heapA,p2audit,p2tr),Snap(p2heapB with{Definition=bad.ToJsonString()},p2audit)).ContainsKey(p2tr.Id),"P2 unproven trigger parent blocked: "+badRoot);
}
var p2trDisabled=JsonNode.Parse(p2tr.Definition)!.AsObject();p2trDisabled["moduleMeta"]!["trigger_disabled"]=true;
Check(!SqlServerModuleExport.Build(Snap(p2heapA,p2audit,p2tr with{Definition=p2trDisabled.ToJsonString()}),Snap(p2heapB,p2audit)).ContainsKey(p2tr.Id),"P2 disabled trigger remains inventory only");

var p2computed=JsonNode.Parse(p2heapB.Definition)!.AsObject();p2computed["columns"]![0]!["is_computed"]=true;
Check(!SqlServerModuleExport.Build(Snap(p2heapA,p2audit,p2tr),Snap(p2heapB with{Definition=p2computed.ToJsonString()},p2audit)).ContainsKey(p2tr.Id),"P2 computed/unknown trigger parent dependency blocked");

var p2deepChain=Enumerable.Range(0,130).Select(i=>i==129?
    StaticProcP2("deep_"+i,"CREATE PROCEDURE dbo.deep_"+i+" AS SELECT 1;"):
    StaticProcP2("deep_"+i,"CREATE PROCEDURE dbo.deep_"+i+" AS EXEC dbo.deep_"+(i+1)+";",Ref("deep_"+(i+1),"P"))).ToArray();
var p2deepCaller=StaticProcP2("deep_caller","CREATE PROCEDURE dbo.deep_caller AS EXEC dbo.deep_0;",Ref("deep_0","P"));
Check(!SqlServerModuleExport.Build(Snap([..p2deepChain,p2deepCaller]),Snap(p2deepChain)).ContainsKey(p2deepCaller.Id),"P2 deeply equal dependency chain is bounded fail-closed");
var sameSequence=State(VersionSnap(16,sch,seq,PermissionsP1()),VersionSnap(16,sch,SequenceP1(sch.Key.Name,seq.Key.Name,inc:"3"),PermissionsP1()));
var alterSequence=SqlServerAdapter.PlanCatalog(sameSequence,Selection(sameSequence.Report,seq.Id));
Check(alterSequence.Script.Contains("ALTER SEQUENCE [p1]]schema].[a]]seq] INCREMENT BY 2")&&!alterSequence.Script.Contains("RESTART")&&!alterSequence.Script.Contains("START WITH"),"P1 verified monotone sequence configuration only, no live counter restart");
static JsonObject IntegerP1(string type,int bytes,int precision)
{var c=TypedColumn("n",1,false,type);c["max_length"]=bytes;c["precision"]=precision;c["scale"]=0;return c;}
static JsonObject DecimalP1(int precision,int scale,int bytes)
{var c=TypedColumn("n",1,false,"decimal");c["max_length"]=bytes;c["precision"]=precision;c["scale"]=scale;return c;}
var intWide=PhysicalTableP1("number",[IntegerP1("bigint",8,19)],[]);
var intNarrow=PhysicalTableP1("number",[IntegerP1("int",4,10)],[]);
var intState=State(VersionSnap(16,intWide),VersionSnap(16,intNarrow));var intCol=intWide.Single(x=>x.Key.Kind==ObjectKind.Column);
Check(intState.Report.Differences.Single(x=>x.Id==intCol.Id).ExportSupported&&SqlServerAdapter.PlanCatalog(intState,Selection(intState.Report,intCol.Id)).Script.Contains("ALTER COLUMN [n] bigint NOT NULL"),"P1 nested integer ranges widen exactly");
Check(!State(VersionSnap(16,intNarrow),VersionSnap(16,intWide)).Report.Differences.Any(x=>x.ExportSupported),"P1 integer range narrowing blocked");
var decimalWide=PhysicalTableP1("amount",[DecimalP1(14,4,9)],[]);
var decimalNarrow=PhysicalTableP1("amount",[DecimalP1(10,2,9)],[]);
var decState=State(VersionSnap(16,decimalWide),VersionSnap(16,decimalNarrow));var decCol=decimalWide.Single(x=>x.Key.Kind==ObjectKind.Column);
Check(decState.Report.Differences.Single(x=>x.Id==decCol.Id).ExportSupported&&SqlServerAdapter.PlanCatalog(decState,Selection(decState.Report,decCol.Id)).Script.Contains("ALTER COLUMN [n] decimal(14,4) NOT NULL"),"P1 decimal widening retains fractional and integral capacity");
foreach(var bad in new[]{DecimalP1(11,4,9),DecimalP1(14,1,9)})
 Check(!State(VersionSnap(16,PhysicalTableP1("amount",[bad],[])),VersionSnap(16,decimalNarrow)).Report.Differences.Any(x=>x.ExportSupported),"P1 decimal integral or fractional narrowing refused");
static CatalogObject SeqConfig(CatalogObject o,string field,JsonNode value)
{
 var root=JsonNode.Parse(o.Definition)!.AsObject();root["sequence"]!.AsArray()[0]!.AsObject()[field]=value;return o with{Definition=root.ToJsonString()};
}
foreach(var targetSequence in new[]{SeqConfig(seq,"minValue",JsonValue.Create("-20")!),SeqConfig(seq,"maxValue",JsonValue.Create("200")!),SeqConfig(seq,"startValue",JsonValue.Create("12")!),SeqConfig(seq,"is_cycling",JsonValue.Create(true)!),SeqConfig(seq,"has_catalog_dependents",JsonValue.Create(true)!)})
 Check(!State(VersionSnap(16,sch,seq,PermissionsP1()),VersionSnap(16,sch,targetSequence,PermissionsP1())).Report.Differences.Any(x=>x.ExportSupported),"P1 sequence unsafe bounds, start, cycle or dependency alteration rejected");

// Extended source-only table: one selected atomic object, never auto apply.
static CatalogObject[] ExtendedFixture(string name, bool identity=true, bool defaultValue=true, bool inlineCheck=true, bool primary=true)
{
 var id=TypedColumn("id",1,false);var n=TypedColumn("n",2,defaultSql:defaultValue?"((42))":null);
 foreach(var col in new[]{id,n}){col["is_ansi_padded"]=false;col["has_legacy_default"]=false;col["has_bound_rule"]=false;col["computedDefinition"]=null;col["is_persisted"]=null;col["identitySeed"]=null;col["identityIncrement"]=null;col["identityNotForReplication"]=null;}
 if(identity){id["is_identity"]=true;id["identitySeed"]="-3";id["identityIncrement"]="2";id["identityNotForReplication"]=false;}
 var constraints=new List<JsonObject>();if(defaultValue)constraints.Add(DefaultP1());constraints.Add(CheckP1(column:inlineCheck?"n":null));
 JsonObject[] ix=primary?[KeyIndexP1("PK_ext","id",pk:true)]:[];if(primary)constraints.Add(KeyP1("PK_ext",true));
 var set=PhysicalTableP1(name,[id,n],ix,constraints.ToArray());var root=JsonNode.Parse(set[0].Definition)!.AsObject();
 foreach(var f in new[]{"is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled","has_change_tracking","has_fulltext_index","has_extended_properties","is_dropped_ledger_table"})root[f]=false;
 root["temporal_type"]=0;root["ledger_type"]=0;root["uses_ansi_nulls"]=true;root["lock_escalation_desc"]="TABLE";root["text_in_row_limit"]=0;root["durability"]=0;set[0]=set[0] with{Definition=root.ToJsonString()};return set;
}
static CatalogSnapshot ExtendedSnapshot(CatalogObject[] objects,string collation="SQL_Latin1_General_CP1_CI_AS",string fg="PRIMARY",int compatibility=160,int fill=0,string permissions="[]")=>CatalogSnapshot.Create(Engine.SqlServer,objects.Concat([SchemaP1("dbo"),PermissionsP1(permissions)]),["SQL Server catalog major version: 16",SqlServerExtendedTableExport.ContextPrefix+new JsonObject{["databaseCollation"]=collation,["defaultTableFilegroup"]=fg,["serverDefaultFillFactor"]=fill,["compatibilityLevel"]=compatibility}.ToJsonString()]);
var ex=ExtendedFixture("extended]table");var es=State(ExtendedSnapshot(ex),ExtendedSnapshot([]));
var exdiff=es.Report.Differences.Single(x=>x.Id==ex[0].Id);
Check(exdiff.ExportSupported&&exdiff.Components?.Length==ex.Length-1&&exdiff.SelectionGranularity!.Contains("manual review only"),"Extended source-only table atomic manual grouping");
var explan=SqlServerAdapter.PlanCatalog(es,Selection(es.Report,ex[0].Id));
Check(explan.Script.Contains("CREATE TABLE [dbo].[extended]]table]")&&explan.Script.Contains("IDENTITY(-3, 2)")&&explan.Script.Contains("CONSTRAINT [DF_one] DEFAULT ((42))")&&explan.Script.Contains("CONSTRAINT [CK_one] CHECK ([n]>=(0))")&&explan.Script.Contains("PRIMARY KEY NONCLUSTERED ([id] ASC)")&&explan.Included.SequenceEqual([ex[0].Id]),"Extended table exact identity/DEFAULT/CHECK/PK SQL");
Check(SqlServerSimpleConstraintApply.Prepare(explan,es.Report) is null&&SqlServerSimpleViewApply.Prepare(explan,es.Report) is null&&!es.TypedColumnSql.ContainsKey(ex[0].Id),"Extended table deliberately excluded from existing auto paths");
Check(es.Report.Rows.Where(r=>r.Key.Parent==ex[0].Key.Name).All(r=>!r.Selectable&&r.RelatedDifferenceIds.Contains(ex[0].Id)),"Extended table children related, not separately selected");
foreach(var t in new[]{ExtendedSnapshot([],collation:"Latin1_General_100_CI_AS"),ExtendedSnapshot([],fg:"Different"),ExtendedSnapshot([],fill:80),ExtendedSnapshot([],compatibility:150),VersionSnap(16),ExtendedSnapshot([],permissions:"[{\"class_desc\":\"SCHEMA\",\"objectName\":\"dbo\"}]")})
 Check(!State(ExtendedSnapshot(ex),t).Report.Differences.Single(x=>x.Id==ex[0].Id).ExportSupported,"Extended table mismatched/absent DDL context or permissions fails closed");
static CatalogObject[] ChangeExtended(CatalogObject[] set,string field,string? nodeName,Action<JsonObject> edit)
{
 var copy=set.ToArray();var root=JsonNode.Parse(copy[0].Definition)!.AsObject();
 if(nodeName is null)edit(root);else{var node=root[field]!.AsArray().OfType<JsonObject>().Single(c=>c["name"]!.GetValue<string>()==nodeName);edit(node);var kind=field switch{"columns"=>ObjectKind.Column,"indexes"=>ObjectKind.Index,_=>ObjectKind.Constraint};var i=Array.FindIndex(copy,x=>x.Key.Kind==kind&&x.Key.Name==nodeName);copy[i]=copy[i] with{Definition=node.ToJsonString()};}
 copy[0]=copy[0] with{Definition=root.ToJsonString()};return copy;
}
foreach(var bad in new[]{
 ChangeExtended(ex,"columns","id",c=>c["identityNotForReplication"]=true),
 ChangeExtended(ex,"columns","id",c=>c["identityIncrement"]="0"),
 ChangeExtended(ex,"columns","id",c=>c["identitySeed"]="1); DROP TABLE evil; --"),
 ChangeExtended(ex,"children","CK_one",c=>c["check_not_trusted"]=true),
 ChangeExtended(ex,"children","CK_one",c=>c["check_not_for_replication"]=true),
 ChangeExtended(ex,"children","CK_one",c=>c["definition"]="(dbo.unproven([n])=1)"),
 ChangeExtended(ex,"children","DF_one",c=>c["definition"]="(getdate())"),
 ChangeExtended(ex,"indexes","PK_ext",c=>c["is_padded"]=true),
}) { if(bad[0].Definition==ex[0].Definition)continue;Check(!State(ExtendedSnapshot(bad),ExtendedSnapshot([])).Report.Differences.Single(x=>x.Id==bad[0].Id).ExportSupported,"Extended table unproven metadata/predicate/identity/key fails closed"); }
var tableCheck=ExtendedFixture("table_check",inlineCheck:false,primary:false);
Check(State(ExtendedSnapshot(tableCheck),ExtendedSnapshot([])).Report.Differences.Single(x=>x.Id==tableCheck[0].Id).ExportSupported,"Extended exact table-level CHECK metadata accepted");
foreach(var bad in new[]{ChangeExtended(ex,"children","CK_one",c=>c.Remove("check_uses_database_collation")),ChangeExtended(ex,"",null,c=>c["is_replicated"]=true),ChangeExtended(ex,"",null,c=>c["lock_escalation_desc"]="DISABLE"),ex.Where(x=>x.Key.Name!="DF_one").ToArray()})
 Check(!State(ExtendedSnapshot(bad),ExtendedSnapshot([])).Report.Differences.Single(x=>x.Id==bad[0].Id).ExportSupported,"Extended missing/unsupported physical/catalog metadata fails closed");
foreach(var raw in new[]{"(GETDATE())","(dbo.unproven())","(1); DROP TABLE dbo.evil; --","('01/02/2026')"})
{
 var bad=ChangeExtended(ChangeExtended(ex,"columns","n",c=>c["defaultDefinition"]=raw),"children","DF_one",c=>c["definition"]=raw);
 Check(!State(ExtendedSnapshot(bad),ExtendedSnapshot([])).Report.Differences.Single(x=>x.Id==bad[0].Id).ExportSupported,"Extended matched column/default metadata still requires literal-only AST with compatible type");
}
var extendedCollision=ConstraintTable("different_table",[TypedColumn("n",1,defaultSql:"((42))")],DefaultP1());
Check(!State(ExtendedSnapshot(ex),ExtendedSnapshot(extendedCollision)).Report.Differences.Single(x=>x.Id==ex[0].Id).ExportSupported,"Extended target constraint namespace collision blocks entire creation");
var inlineOther=ChangeExtended(ex,"children","CK_one",c=>c["definition"]="([id]>=0)");
Check(!State(ExtendedSnapshot(inlineOther),ExtendedSnapshot([])).Report.Differences.Single(x=>x.Id==ex[0].Id).ExportSupported,"Extended inline CHECK associated column exact");

foreach(var physical in new[]{"has_change_tracking","has_fulltext_index","has_extended_properties","is_replicated","is_dropped_ledger_table"})
{
 var bad=ChangeExtended(ex,"",null,c=>c[physical]=true);
 Check(!State(ExtendedSnapshot(bad),ExtendedSnapshot([])).Report.Differences.Single(x=>x.Id==bad[0].Id).ExportSupported,"Extended physical feature not reconstructed fails closed");
}
foreach(var legacy in new[]{"has_legacy_default","has_bound_rule"})
{
 var bad=ChangeExtended(ex,"columns","id",c=>c[legacy]=true);
 Check(!State(ExtendedSnapshot(bad),ExtendedSnapshot([])).Report.Differences.Single(x=>x.Id==bad[0].Id).ExportSupported,"Extended legacy bound default/rule not reconstructed");
 var old=TypedColumn("old",1);old[legacy]=true;
 var oldTable=TypedTable("legacy",old);
 Check(!State(VersionSnap(16,oldTable),VersionSnap(16)).Report.Differences.Single(x=>x.Id==oldTable[0].Id).ExportSupported,"Simple auto table also refuses discovered legacy bound column metadata");
}

var absentCollation=ChangeExtended(ex,"columns","id",c=>c.Remove("collation_name"));
Check(!State(ExtendedSnapshot(absentCollation),ExtendedSnapshot([])).Report.Differences.Single(x=>x.Id==absentCollation[0].Id).ExportSupported,"Extended absent collation metadata fails closed");

// Relaxation-only integer heap: never infer a conversion or tighten a column.
static CatalogObject[] RelaxSet(string name,bool nullable,string type="int",int length=4,int precision=10,Action<JsonObject>? mutColumn=null,Action<JsonObject>? mutParent=null)
{
    var c=TypedColumn("n",1,nullable,type);c["max_length"]=length;c["precision"]=precision;
    c["has_bound_rule"]=false;c["has_legacy_default"]=false;c["is_ansi_padded"]=false;c["identityNotForReplication"]=null;c["computedDefinition"]=null;c["identitySeed"]=null;c["identityIncrement"]=null;c["is_persisted"]=null;
    mutColumn?.Invoke(c);
    var set=PhysicalTableP1(name,[c],[]);
    var p=JsonNode.Parse(set[0].Definition)!.AsObject();
    foreach(var flag in new[]{"is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","has_change_tracking","has_fulltext_index","has_extended_properties","large_value_types_out_of_row","is_remote_data_archive_enabled"})p[flag]=false;
    p["temporal_type"]=0;p["ledger_type"]=0;p["text_in_row_limit"]=0;p["uses_ansi_nulls"]=true;p["lock_escalation_desc"]="TABLE";p["durability"]=0;
    mutParent?.Invoke(p);
    set[0]=set[0] with{Definition=p.ToJsonString()};
    return set;
}
static CatalogSnapshot RelaxSnap(params CatalogObject[] set)=>CatalogSnapshot.Create(Engine.SqlServer,
    set.Prepend(new(new(ObjectKind.Schema,"dbo","dbo"),"{\"owner\":\"dbo\"}",true,null,[])).Append(Permissions("[]")),
    ["SQL Server catalog major version: 16"]);
var relaxA=RelaxSet("odd]table",true);var relaxB=RelaxSet("odd]table",false);
var relaxPhysical="IF 1<>1 THROW 50000,'test physical guard',1;";
var relax=SqlServerNullabilityExport.Build(RelaxSnap(relaxA),RelaxSnap(relaxB),_=>relaxPhysical);
Check(relax.TryGetValue(relaxA[1].Id,out var relaxExport)&&relaxExport.AutoViewTable is null&&relaxExport.AutoConstraintTable is null&&relaxExport.RequiresPhysicalObservation&&
    relaxExport.Sql.Contains("ALTER TABLE [dbo].[odd]]table] ALTER COLUMN [n] int NULL;")&&relaxExport.Sql.Contains("Reviewed NOT NULL column changed")&&
    relaxExport.Sql.Contains("Relaxation postcondition failed")&&relaxExport.Sql.StartsWith(relaxPhysical),"SQL Server manual integer NOT NULL relaxation guarded and exact quoted table");
Check(SqlServerNullabilityExport.Build(RelaxSnap(relaxA),RelaxSnap(relaxB),null).Count==0,"Relaxation without physical observation rejected");
Check(SqlServerNullabilityExport.Build(RelaxSnap(relaxB),RelaxSnap(relaxA),_=>relaxPhysical).Count==0,"Nullability tightening without native evidence rejected");
foreach(var tuple in new[]{("tinyint",1,3),("smallint",2,5),("bigint",8,19)})
{
    var x=RelaxSet("ints",true,tuple.Item1,tuple.Item2,tuple.Item3);var y=RelaxSet("ints",false,tuple.Item1,tuple.Item2,tuple.Item3);
    Check(SqlServerNullabilityExport.Build(RelaxSnap(x),RelaxSnap(y),_=>relaxPhysical).Values.Single().Sql.Contains("ALTER COLUMN [n] "+tuple.Item1+" NULL;"),"Relaxation exact integer type "+tuple.Item1);
}
Check(SqlServerNullabilityExport.Build(RelaxSnap(RelaxSet("ints",true,"int")),RelaxSnap(RelaxSet("ints",false,"smallint",2,5)),_=>relaxPhysical).Count==0,"Relaxation may not convert integer type");
foreach(var flag in new[]{"is_identity","is_computed","is_sparse","is_hidden","is_masked","is_sensitive","has_user_statistics","has_bound_rule","has_legacy_default"})
{
    var x=RelaxSet("ints",true,mutColumn:c=>c[flag]=true);
    var y=RelaxSet("ints",false,mutColumn:c=>c[flag]=true);
    Check(SqlServerNullabilityExport.Build(RelaxSnap(x),RelaxSnap(y),_=>relaxPhysical).Count==0,"Relaxation blocks column feature "+flag);
}
foreach(var field in new[]{"indexes","children","is_edge","ledger_type","databaseCollation","has_change_tracking","has_fulltext_index","is_replicated","is_tracked_by_cdc"})
{
    var x=RelaxSet("ints",true,mutParent:p=>p.Remove(field));var y=RelaxSet("ints",false,mutParent:p=>p.Remove(field));
    Check(SqlServerNullabilityExport.Build(RelaxSnap(x),RelaxSnap(y),_=>relaxPhysical).Count==0,"Relaxation blocks missing table metadata "+field);
}
var relaxIndexA=RelaxSet("ints",true,mutParent:p=>p["indexes"]=new JsonArray(new JsonObject{["name"]="IX"}));
var relaxIndexB=RelaxSet("ints",false,mutParent:p=>p["indexes"]=new JsonArray(new JsonObject{["name"]="IX"}));
Check(SqlServerNullabilityExport.Build(RelaxSnap(relaxIndexA),RelaxSnap(relaxIndexB),_=>relaxPhysical).Count==0,"Relaxation blocks any index");
var relaxDefaultA=RelaxSet("ints",true,mutColumn:p=>p["defaultDefinition"]="(9)");
var relaxDefaultB=RelaxSet("ints",false,mutColumn:p=>p["defaultDefinition"]="(9)");
Check(SqlServerNullabilityExport.Build(RelaxSnap(relaxDefaultA),RelaxSnap(relaxDefaultB),_=>relaxPhysical).Count==0,"Relaxation blocks default");
var relaxFK=new CatalogObject(new(ObjectKind.Constraint,"dbo","FK_external","other"),ForeignP1("FK_external","odd]table").ToJsonString(),true,null,[]);
Check(SqlServerNullabilityExport.Build(RelaxSnap([..relaxA,relaxFK]),RelaxSnap([..relaxB,relaxFK]),_=>relaxPhysical).Count==0,"Relaxation blocks inbound FK");
var relaxUnknown=new CatalogObject(new(ObjectKind.Other,"dbo","synonym"),"{}",false,null,[]);
Check(SqlServerNullabilityExport.Build(RelaxSnap([..relaxA,relaxUnknown]),RelaxSnap([..relaxB,relaxUnknown]),_=>relaxPhysical).Count==0,"Relaxation blocks unknown object dependency");
var relaxRelated=View("relax_view","CREATE VIEW dbo.relax_view AS SELECT n FROM dbo.[odd]]table];",Meta(Ref("odd]table","U")));
Check(SqlServerNullabilityExport.Build(RelaxSnap([..relaxA,relaxRelated]),RelaxSnap([..relaxB,relaxRelated]),_=>relaxPhysical).Count==0,"Relaxation blocks known view reference");
var unresolvedRelax=View("relax_unresolved","CREATE VIEW dbo.relax_unresolved AS SELECT n FROM dbo.missing;",Meta(Ref("missing","U")));
Check(SqlServerNullabilityExport.Build(RelaxSnap([..relaxA,unresolvedRelax]),RelaxSnap([..relaxB,unresolvedRelax]),_=>relaxPhysical).Count==0,"Relaxation blocks unresolved module dependency");
Check(SqlServerNullabilityExport.Build(RelaxSnap([..relaxA,v]),RelaxSnap([..relaxB,v]),_=>relaxPhysical).ContainsKey(relaxA[1].Id),"Relaxation allows proven independent ordinary view");

static CatalogSnapshot DropSnap(params CatalogObject[] objects)=>CatalogSnapshot.Create(Engine.SqlServer,
    objects.Prepend(SchemaP1("dbo")).Append(PermissionsP1()).Append(new(new(ObjectKind.Principal,"dbo","database_principals"),"[]",false,null,[])),
    ["SQL Server catalog major version: 16"]);
static CatalogObject DropView(string name,string sql,JsonObject? meta=null)
{
    var v=View(name,sql,meta);var root=JsonNode.Parse(v.Definition)!.AsObject();root["has_explicit_owner"]=false;root["has_security_policy"]=false;
    return v with {Definition=root.ToJsonString()};
}
static DropObservation DropObs(string server,string addr,CatalogSnapshot catalog,bool safe=true)
{
    var objects=ImmutableDictionary.CreateBuilder<string,DropPhysicalObject>(StringComparer.Ordinal);var i=100;
    foreach(var o in catalog.Objects.Where(o=>o.Key.Kind is ObjectKind.Schema or ObjectKind.Table or ObjectKind.Sequence or ObjectKind.View or ObjectKind.Procedure or ObjectKind.Function or ObjectKind.Trigger))
    {
        var type=o.Key.Kind switch{ObjectKind.Schema=>"SCHEMA",ObjectKind.Table=>"U",ObjectKind.Sequence=>"SO",ObjectKind.View=>"V",ObjectKind.Procedure=>"P",ObjectKind.Function=>"FN",_=>"TR"};
        objects.Add(o.Id,new(o.Key,o.Key.Schema=="dbo"?1:7,o.Key.Kind==ObjectKind.Schema?0:i++,type,o.Key.Kind==ObjectKind.Schema?null:"2026-01-01T00:00:00.000",o.Key.Kind is ObjectKind.View or ObjectKind.Procedure or ObjectKind.Function or ObjectKind.Trigger?new string('A',64):null,o.Key.Kind==ObjectKind.Sequence?"11":null));
    }
    return new(new(server,"fixture",5,addr,1433),safe,objects.ToImmutable());
}
var dropSchema=SchemaP1("drop_empty");var dropSeq=SequenceP1("dbo","drop_seq");var dropView=DropView("drop_v","CREATE VIEW dbo.drop_v AS SELECT 1 AS n;");
var emptySource=DropSnap();var dropTarget=DropSnap(dropSchema,dropSeq,dropView);
var fromObs=DropObs("source-instance","10.1.1.2",emptySource);var toObs=DropObs("target-instance","10.1.1.3",dropTarget);
static SqlServerAdapter.State DropState(CatalogSnapshot a,CatalogSnapshot b,DropObservation? sa,DropObservation? sb)=>SqlServerAdapter.CatalogOnly(a,b,"Server=fixture-src;Database=fixture","Server=fixture-dst;Database=fixture",sa,sb);
var drops=DropState(emptySource,dropTarget,fromObs,toObs);
Check(drops.Report.Differences.Count(x=>x.ExportSupported)==3&&drops.Report.Differences.Where(x=>x.ExportSupported).All(x=>x.Action==ChangeAction.Remove&&x.Risks.Contains(Risk.PossibleDataLoss)),"P1g only proven target-only independent drop candidates destructive");
try{SqlServerAdapter.PlanCatalog(drops,Selection(drops.Report,dropSeq.Id));throw new Exception("DROP exported without destructive approval");}
catch(PlanBlockedException e){Check(e.Code=="destructive_not_approved","P1g explicit destructive selection required");}
var dpDrop=SqlServerAdapter.PlanCatalog(drops,Selection(drops.Report,dropSeq.Id) with{AllowDestructive=true});
Check(dpDrop.Script.Contains("DROP SEQUENCE [dbo].[drop_seq]")&&!dpDrop.Script.Contains("DROP VIEW")&&dpDrop.Script.Contains("SERVERPROPERTY('ServerName')")&&dpDrop.Script.Contains("target-instance")&&dpDrop.Script.Contains("CONNECTIONPROPERTY('local_net_address')")&&dpDrop.Script.Contains("Reviewed object metadata changed")&&dpDrop.Script.Contains("Reviewed sequence configuration or counter changed")&&dpDrop.Script.Contains("VIEW ANY DEFINITION")&&dpDrop.Script.Contains("sys.server_triggers"),"P1g exact selected DROP with target identity, object and metadata/trigger guards");
Check(SqlServerSimpleConstraintApply.Prepare(dpDrop,drops.Report) is null,"P1g destructive drop never eligible automatic apply");
Check(!DropState(emptySource,dropTarget,fromObs,toObs with{Identity=fromObs.Identity}).Report.Differences.Any(x=>x.ExportSupported),"P1g same physical identity blocked");
Check(!DropState(emptySource,dropTarget,fromObs,toObs with{DdlSafe=false}).Report.Differences.Any(x=>x.ExportSupported),"P1g server metadata/trigger safety unproven blocked");
Check(!DropState(emptySource,dropTarget,fromObs,null).Report.Differences.Any(x=>x.ExportSupported),"P1g absent physical observation blocked");
var nonemptyTarget=DropSnap(dropSchema,SequenceP1(dropSchema.Key.Name,"existing"));
Check(!DropState(emptySource,nonemptyTarget,fromObs,DropObs("target-instance","10.1.1.3",nonemptyTarget)).Report.Differences.Single(x=>x.Id==dropSchema.Id).ExportSupported,"P1g nonempty schema blocked");
var dependentSeq=DropSnap(SequenceP1("dbo","drop_seq",dependent:true));
Check(!DropState(emptySource,dependentSeq,fromObs,DropObs("target-instance","10.1.1.3",dependentSeq)).Report.Differences.Any(x=>x.ExportSupported),"P1g referenced sequence blocked");
var dependentView=DropSnap(dropView,DropView("consumer","CREATE VIEW dbo.consumer AS SELECT * FROM dbo.drop_v;",Meta(Ref("drop_v"))));
Check(!DropState(emptySource,dependentView,fromObs,DropObs("target-instance","10.1.1.3",dependentView)).Report.Differences.Single(x=>x.Id==dropView.Id).ExportSupported,"P1g dependent view blocks removal");
var unknownCaller=DropSnap(dropView,DropView("unknown","CREATE VIEW dbo.unknown AS SELECT * FROM table_unqualified;"));
Check(!DropState(emptySource,unknownCaller,fromObs,DropObs("target-instance","10.1.1.3",unknownCaller)).Report.Differences.Any(x=>x.ExportSupported),"P1g unproven module dependencies block drop");
var changedGuard=toObs with {Objects=toObs.Objects.SetItem(dropSeq.Id,toObs.Objects[dropSeq.Id] with{Modified="2026-01-02T00:00:00.000"})};
Check(!SqlServerDropExport.SameObservation(toObs,changedGuard),"P1g changed physical object invalidates destructive review");

var unknownFamily=new CatalogObject(new(ObjectKind.Other,"dbo","some_synonym","SN"),"{}",false,"Inventory only",[]);
var unknownDrop=DropSnap(dropSeq,unknownFamily);
Check(!DropState(emptySource,unknownDrop,fromObs,DropObs("target-instance","10.1.1.3",unknownDrop)).Report.Differences.Any(x=>x.ExportSupported),"P1g unmodelled synonym/object dependencies block destructive candidates");

var movingCounter=toObs with {Objects=toObs.Objects.SetItem(dropSeq.Id,toObs.Objects[dropSeq.Id] with{SequenceCurrent="12"})};
Check(!SqlServerDropExport.SameObservation(toObs,movingCounter),"P1g live counter change invalidates destructive sequence review");

// Integrating the two manual classes must not let an ordinary CREATE carry DROP.
var principals=new CatalogObject(new(ObjectKind.Principal,"dbo","database_principals"),"[]",false,null,[]);
var mixedSource=ExtendedSnapshot([..ex,principals]);var mixedTarget=ExtendedSnapshot([dropSeq,principals]);
var mixedState=DropState(mixedSource,mixedTarget,DropObs("source-instance","10.1.1.2",mixedSource),DropObs("target-instance","10.1.1.3",mixedTarget));
Check(mixedState.Report.Differences.Single(x=>x.Id==ex[0].Id).ExportSupported&&mixedState.Report.Differences.Single(x=>x.Id==dropSeq.Id).ExportSupported,"Extended create and independent destructive candidate both visible");
try{SqlServerAdapter.PlanCatalog(mixedState,Selection(mixedState.Report,ex[0].Id,dropSeq.Id) with{AllowDestructive=true});throw new Exception("Mixed CREATE and DROP export accepted");}
catch(PlanBlockedException e){Check(e.Code=="mixed_destructive_export","Extended CREATE cannot carry an approved destructive DROP in same plan");}

// Automatic namespace creation, unlike the broader manual schema export.
var greenOne=SchemaP1("auto]schema","writer");var greenTwo=SchemaP1("auto_other","writer");var greenSeq=SequenceP1("dbo","auto_seq");
static CatalogSnapshot EmptyEvidence(CatalogSnapshot snap,params CatalogObject[] schemas)=>CatalogSnapshot.Create(snap.Engine,snap.Objects,snap.CoverageLimits.Concat(schemas.Select(s=>SqlServerEmptySchemaApply.Evidence(s.Id))));
static CatalogSnapshot GreenPrincipals(CatalogSnapshot snapshot)=>CatalogSnapshot.Create(snapshot.Engine,
    snapshot.Objects.Where(o=>o.Key.Kind!=ObjectKind.Principal).Append(new CatalogObject(new(ObjectKind.Principal,"dbo","database_principals"),
    """[{"name":"writer","type_desc":"SQL_USER","authentication_type_desc":"INSTANCE","default_schema_name":"dbo","is_fixed_role":false,"roles":null}]""",false,null,[])),snapshot.CoverageLimits);
var greenSource=GreenPrincipals(EmptyEvidence(DropSnap(greenOne,greenTwo,greenSeq),greenOne,greenTwo));
var greenTarget=GreenPrincipals(DropSnap());
var greenState=State(greenSource,greenTarget);
var greenPlan=SqlServerAdapter.PlanCatalog(greenState,Selection(greenState.Report,greenOne.Id));
var greenSpec=SqlServerEmptySchemaApply.Prepare(greenPlan,greenState.Report);
Check(greenSpec is not null&&greenSpec.Expected.Length==1&&greenSpec.Expected[0].Id==greenOne.Id&&greenSpec.ExpectedCoverage.SequenceEqual([SqlServerEmptySchemaApply.Evidence(greenOne.Id)])&&greenSpec.Owner=="writer"&&greenSpec.Sql.Contains("CREATE SCHEMA [auto]]schema] AUTHORIZATION [writer]")&&!greenSpec.Sql.Contains("auto_other"),"Schema auto exact selected writer-owned namespace, evidence and SQL only");
Check(greenPlan.Script.StartsWith("-- SQL Server reviewed empty schema creation")&&greenPlan.Script.Contains("CREATE SCHEMA [auto]]schema]"),"Schema auto approved strict quoted SQL");
Check(SqlServerEmptySchemaApply.Prepare(greenPlan with {Script=greenPlan.Script+"DROP SCHEMA dbo;"},greenState.Report) is null,"Schema auto altered script rejected");
var evidenceMissing=State(GreenPrincipals(DropSnap(greenOne)),greenTarget);
Check(!evidenceMissing.Report.Differences.Single(x=>x.Id==greenOne.Id).ExportSupported,"Schema missing independent metadata blocks new owner class");
var occupied=State(GreenPrincipals(EmptyEvidence(DropSnap(greenOne,SequenceP1(greenOne.Key.Name,"inside")),greenOne)),greenTarget);
Check(!occupied.Report.Differences.Single(x=>x.Id==greenOne.Id).ExportSupported,"Schema known contained object independently blocks automatic");
var mixed=SqlServerAdapter.PlanCatalog(greenState,Selection(greenState.Report,greenOne.Id,greenSeq.Id));
Check(SqlServerEmptySchemaApply.Prepare(mixed,greenState.Report) is null,"Schema mixed sequence remains manual");
Check(!State(greenSource,DropSnap()).Report.Differences.Single(x=>x.Id==greenOne.Id).ExportSupported,"Schema owner absent or different target principal blocked");
var twoSchema=SqlServerAdapter.PlanCatalog(greenState,Selection(greenState.Report,greenOne.Id,greenTwo.Id));
Check(SqlServerEmptySchemaApply.Prepare(twoSchema,greenState.Report)?.Expected.Length==2,"Schema multiple independently empty selected namespaces atomic");
Check(SqlServerEmptySchemaApply.Prepare(greenPlan,greenState.Report with {Source=DropSnap(greenOne,greenTwo,greenSeq)}) is null,"Schema newly unproven snapshot cannot reconstruct approved auto SQL");
var changedPrincipal=greenTarget.Objects.Single(o=>o.Key.Kind==ObjectKind.Principal);
var differentPrincipal=changedPrincipal with {Definition=changedPrincipal.Definition.Replace("\"INSTANCE\"","\"DATABASE\"",StringComparison.Ordinal)};
var principalMismatch=CatalogSnapshot.Create(Engine.SqlServer,greenTarget.Objects.Where(o=>o.Id!=changedPrincipal.Id).Append(differentPrincipal),greenTarget.CoverageLimits);
Check(!State(greenSource,principalMismatch).Report.Differences.Single(x=>x.Id==greenOne.Id).ExportSupported,"Schema equivalent observed principal metadata required, name alone insufficient");

var reservedPrincipal=changedPrincipal with {Definition=changedPrincipal.Definition.Replace("\"default_schema_name\":\"dbo\"","\"default_schema_name\":\"auto]schema\"",StringComparison.Ordinal)};
var reservedTarget=CatalogSnapshot.Create(Engine.SqlServer,greenTarget.Objects.Where(o=>o.Id!=changedPrincipal.Id).Append(reservedPrincipal),greenTarget.CoverageLimits);
Check(!State(greenSource,reservedTarget).Report.Differences.Single(x=>x.Id==greenOne.Id).ExportSupported,"Schema destination default namespace reservation blocks automatic creation");

var dboManual=SchemaP1("dbo_owned_manual");
var dboState=State(GreenPrincipals(EmptyEvidence(DropSnap(dboManual),dboManual)),greenTarget);
Check(dboState.Report.Differences.Single(x=>x.Id==dboManual.Id).ExportSupported&&SqlServerEmptySchemaApply.Prepare(SqlServerAdapter.PlanCatalog(dboState,Selection(dboState.Report,dboManual.Id)),dboState.Report) is null,"Schema dbo without built-in owner evidence stays manual");
var dboOne=SchemaP1("dbo]own");var dboTwo=SchemaP1("dbo_other");
static CatalogSnapshot DboPrincipals(CatalogSnapshot snapshot,bool observe=true,bool independent=true)=>CatalogSnapshot.Create(snapshot.Engine,
    snapshot.Objects.Where(o=>o.Key.Kind!=ObjectKind.Principal).Append(new CatalogObject(new(ObjectKind.Principal,"dbo","database_principals"),
    """[{"name":"writer","type_desc":"SQL_USER","authentication_type_desc":"INSTANCE","default_schema_name":"dbo","is_fixed_role":false,"roles":null},{"name":"dbo","type_desc":"SQL_USER","authentication_type_desc":"INSTANCE","default_schema_name":"dbo","is_fixed_role":false,"roles":null}]""",false,null,[])),
    observe?snapshot.CoverageLimits.Append(SqlServerEmptySchemaApply.DboPrincipalEvidence).Concat(independent?
        snapshot.Objects.Where(o=>o.Key.Kind==ObjectKind.Schema&&snapshot.CoverageLimits.Contains(SqlServerEmptySchemaApply.Evidence(o.Id))&&
            JsonNode.Parse(o.Definition)?["owner"]?.GetValue<string>()=="dbo").Select(o=>SqlServerEmptySchemaApply.DboIndependenceEvidence(o.Id)):[]):snapshot.CoverageLimits);
var dboSource=DboPrincipals(EmptyEvidence(DropSnap(dboOne,dboTwo),dboOne,dboTwo));
var dboTarget=DboPrincipals(DropSnap());
var dboEligible=State(dboSource,dboTarget);
var dboPlan=SqlServerAdapter.PlanCatalog(dboEligible,Selection(dboEligible.Report,dboOne.Id));
var dboSpec=SqlServerEmptySchemaApply.Prepare(dboPlan,dboEligible.Report);
Check(dboSpec is not null&&dboSpec.Owner=="dbo"&&dboSpec.Expected.Length==1&&dboSpec.Expected[0].Id==dboOne.Id&&
    dboSpec.ExpectedCoverage.SequenceEqual([SqlServerEmptySchemaApply.Evidence(dboOne.Id),SqlServerEmptySchemaApply.DboIndependenceEvidence(dboOne.Id)])&&dboSpec.Sql.Contains("CREATE SCHEMA [dbo]]own] AUTHORIZATION [dbo]")&&
    !dboSpec.Sql.Contains("dbo_other")&&!dboSpec.Sql.Contains("EXECUTE AS"),"Schema dbo candidate exact independently empty typed selection, built-in owner and no elevation");
Check(SqlServerEmptySchemaApply.Prepare(dboPlan with{Script=dboPlan.Script+"SELECT 1;"},dboEligible.Report) is null,"Schema dbo altered reviewed SQL rejected");
var dboBoth=SqlServerAdapter.PlanCatalog(dboEligible,Selection(dboEligible.Report,dboOne.Id,dboTwo.Id));
Check(SqlServerEmptySchemaApply.Prepare(dboBoth,dboEligible.Report) is null,"Schema dbo grouped creation remains manual; multi-command rollback is not proven");
Check(SqlServerEmptySchemaApply.Prepare(dboPlan with{Requested=[dboTwo.Id]},dboEligible.Report) is null,"Schema dbo requires the exact explicitly selected namespace");
static bool DboAutomatic(CatalogSnapshot source,CatalogSnapshot target,CatalogObject s)
{
    var state=State(source,target);
    if(state.Report.Differences.SingleOrDefault(x=>x.Id==s.Id)?.ExportSupported!=true)return false;
    return SqlServerEmptySchemaApply.Prepare(SqlServerAdapter.PlanCatalog(state,Selection(state.Report,s.Id)),state.Report) is not null;
}
Check(!DboAutomatic(DboPrincipals(EmptyEvidence(DropSnap(dboOne),dboOne),observe:false),dboTarget,dboOne),"Schema dbo missing source built-in evidence stays manual");
Check(!DboAutomatic(dboSource,DboPrincipals(DropSnap(),observe:false),dboOne),"Schema dbo missing destination built-in evidence stays manual");
Check(!DboAutomatic(DboPrincipals(DropSnap(dboOne)),dboTarget,dboOne),"Schema dbo missing independent empty evidence stays manual");
Check(!DboAutomatic(DboPrincipals(EmptyEvidence(DropSnap(dboOne),dboOne),independent:false),dboTarget,dboOne),"Schema dbo generic empty evidence alone is insufficient");
Check(!DboAutomatic(DboPrincipals(EmptyEvidence(DropSnap(dboOne,SequenceP1(dboOne.Key.Name,"inside")),dboOne)),dboTarget,dboOne),"Schema dbo contained object stays manual");
var dboDep=new CatalogObject(new(ObjectKind.Procedure,"dbo","future_ref"),"{\"moduleMeta\":{\"refs\":[{\"refSchema\":\"dbo]own\",\"refName\":\"future\"}]}}",false,null,[]);
Check(!DboAutomatic(dboSource,DboPrincipals(DropSnap(dboDep)),dboOne),"Schema dbo destination statically named dependency blocked");
Check(!DboAutomatic(DboPrincipals(EmptyEvidence(DropSnap(dboOne,dboDep),dboOne)),dboTarget,dboOne),"Schema dbo source statically named dependency blocked");
var dboAcl=PermissionsP1("[{\"class_desc\":\"SCHEMA\",\"objectName\":\"dbo]own\"}]");
var dboAclSource=CatalogSnapshot.Create(dboSource.Engine,dboSource.Objects.Where(o=>o.Key.Kind!=ObjectKind.Permission).Append(dboAcl),dboSource.CoverageLimits);
Check(!DboAutomatic(dboAclSource,dboTarget,dboOne),"Schema dbo explicit schema grant remains outside automatic scope");
var dboP=dboTarget.Objects.Single(o=>o.Key.Kind==ObjectKind.Principal);
var dboPrincipalMismatch=CatalogSnapshot.Create(dboTarget.Engine,dboTarget.Objects.Where(o=>o.Id!=dboP.Id).Append(dboP with{Definition=dboP.Definition.Replace("\"authentication_type_desc\":\"INSTANCE\"","\"authentication_type_desc\":\"DATABASE\"",StringComparison.Ordinal)}),dboTarget.CoverageLimits);
Check(!DboAutomatic(dboSource,dboPrincipalMismatch,dboOne),"Schema dbo principal metadata mismatch remains manual even with built-in marker");
var dboReserved=CatalogSnapshot.Create(dboTarget.Engine,dboTarget.Objects.Where(o=>o.Id!=dboP.Id).Append(dboP with{Definition=dboP.Definition.Replace("\"default_schema_name\":\"dbo\"","\"default_schema_name\":\"dbo]own\"",StringComparison.Ordinal)}),dboTarget.CoverageLimits);
Check(!DboAutomatic(dboSource,dboReserved,dboOne),"Schema dbo destination default namespace reservation blocked");
var dboV17=CatalogSnapshot.Create(dboSource.Engine,dboSource.Objects,dboSource.CoverageLimits.Select(x=>x=="SQL Server catalog major version: 16"?"SQL Server catalog major version: 17":x));
Check(!DboAutomatic(dboV17,dboTarget,dboOne),"Schema dbo SQL Server 2025 remains manual even with forged 2022 marker");
var mixedOwnerSource=DboPrincipals(EmptyEvidence(DropSnap(dboOne,greenOne),dboOne,greenOne));
var mixedOwnerState=State(mixedOwnerSource,dboTarget);
Check(SqlServerEmptySchemaApply.Prepare(SqlServerAdapter.PlanCatalog(mixedOwnerState,Selection(mixedOwnerState.Report,dboOne.Id,greenOne.Id)),mixedOwnerState.Report) is null,"Schema mixed dbo and ordinary owner selections remain manual");

static CatalogObject[] AutoIndexHeap(string name,params JsonObject[] indexes)
{
    var id=TypedColumn("id",1,false);var code=TypedColumn("code",2);
    foreach(var c in new[]{id,code}){c["has_legacy_default"]=false;c["has_bound_rule"]=false;c["computedDefinition"]=null;c["is_persisted"]=null;c["identitySeed"]=null;c["identityIncrement"]=null;c["identityNotForReplication"]=null;}
    var set=PhysicalTableP1(name,[id,code],indexes);var root=JsonNode.Parse(set[0].Definition)!.AsObject();
    foreach(var f in new[]{"is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled","has_change_tracking","has_fulltext_index","has_extended_properties","is_dropped_ledger_table"})root[f]=false;
    root["temporal_type"]=0;root["ledger_type"]=0;root["uses_ansi_nulls"]=true;root["lock_escalation_desc"]="TABLE";root["text_in_row_limit"]=0;root["durability"]=0;
    set[0]=set[0] with{Definition=root.ToJsonString()};return set;
}
var autoIndexOne=KeyIndexP1("IX_auto]one","id",unique:false);var autoIndexOther=KeyIndexP1("IX_auto_other","code",unique:false);
var autoIndexSrc=AutoIndexHeap("ordinary_index",autoIndexOne,autoIndexOther);var autoIndexDst=AutoIndexHeap("ordinary_index");
var autoIndexState=State(ExtendedSnapshot(autoIndexSrc),ExtendedSnapshot(autoIndexDst));
var autoIndexObj=autoIndexSrc.Single(x=>x.Key.Kind==ObjectKind.Index&&x.Key.Name=="IX_auto]one");
var autoIndexPlan=SqlServerAdapter.PlanCatalog(autoIndexState,Selection(autoIndexState.Report,autoIndexObj.Id));
var autoIndexExec=SqlServerSimpleIndexApply.Prepare(autoIndexPlan,autoIndexState.Report);
Check(autoIndexExec is not null&&autoIndexExec.Tables.SequenceEqual([autoIndexSrc[0].Key])&&autoIndexExec.Expected.Length==2&&
    autoIndexExec.Sql.Contains("CREATE NONCLUSTERED INDEX [IX_auto]]one]")&&!autoIndexExec.Sql.Contains("IX_auto_other"),
    "Index auto single selected nonunique index locks existing heap, exact SQL and expected parent");
Check(autoIndexExec is not null&&JsonNode.Parse(autoIndexExec.Expected.Single(o=>o.Key.Kind==ObjectKind.Table).Definition)!["indexes"] is JsonArray {Count:1},
    "Index auto expected parent excludes unselected index");
Check(SqlServerSimpleIndexApply.Prepare(autoIndexPlan with{Script=autoIndexPlan.Script+"DROP INDEX bad ON dbo.bad;"},autoIndexState.Report) is null,
    "Index auto modified SQL rejected");
var autoIndexCommon=AutoIndexHeap("ordinary_index",autoIndexOther);
var subsetIndexState=State(ExtendedSnapshot(autoIndexSrc),ExtendedSnapshot(autoIndexCommon));
var subsetExecution=SqlServerSimpleIndexApply.Prepare(SqlServerAdapter.PlanCatalog(subsetIndexState,Selection(subsetIndexState.Report,autoIndexObj.Id)),subsetIndexState.Report);
Check(subsetExecution is not null&&JsonNode.Parse(subsetExecution.Expected.Single(o=>o.Key.Kind==ObjectKind.Table).Definition)!["indexes"] is JsonArray {Count:2},
    "Index auto exact existing ordinary index preserved in expected parent");
var twoIndexPlan=SqlServerAdapter.PlanCatalog(autoIndexState,Selection(autoIndexState.Report,autoIndexObj.Id,autoIndexSrc.Single(x=>x.Key.Kind==ObjectKind.Index&&x.Id!=autoIndexObj.Id).Id));
Check(SqlServerSimpleIndexApply.Prepare(twoIndexPlan,autoIndexState.Report)?.Expected.Length==3,"Index auto multiple exact source-only indexes atomic");
var uniqueAutoIndex=AutoIndexHeap("ordinary_index",KeyIndexP1("IX_unique_auto","id"));
var uniqueAutoState=State(ExtendedSnapshot(uniqueAutoIndex),ExtendedSnapshot(autoIndexDst));
Check(SqlServerSimpleIndexApply.Prepare(SqlServerAdapter.PlanCatalog(uniqueAutoState,Selection(uniqueAutoState.Report,uniqueAutoIndex.Single(x=>x.Key.Kind==ObjectKind.Index).Id)),uniqueAutoState.Report) is null,"Index auto unique without independent evidence stays manual");
var autoFiltered=KeyIndexP1("IX_filtered_auto","id",unique:false);autoFiltered["has_filter"]=true;autoFiltered["filter_definition"]="([id]>(0))";
var filteredAutoState=State(ExtendedSnapshot(AutoIndexHeap("ordinary_index",autoFiltered)),ExtendedSnapshot(autoIndexDst));
Check(SqlServerSimpleIndexApply.Prepare(SqlServerAdapter.PlanCatalog(filteredAutoState,Selection(filteredAutoState.Report,filteredAutoState.Report.Differences.Single(x=>x.Key.Kind==ObjectKind.Index&&x.Key.Name=="IX_filtered_auto").Id)),filteredAutoState.Report) is null,"Index auto filtered stays manual");
var autoInclude=KeyIndexP1("IX_included_auto","id",unique:false);autoInclude["columns"]!.AsArray().Add(new JsonObject{["name"]="code",["key_ordinal"]=0,["is_descending_key"]=false,["is_included_column"]=true,["partition_ordinal"]=0});
var includeState=State(ExtendedSnapshot(AutoIndexHeap("ordinary_index",autoInclude)),ExtendedSnapshot(autoIndexDst));
Check(SqlServerSimpleIndexApply.Prepare(SqlServerAdapter.PlanCatalog(includeState,Selection(includeState.Report,includeState.Report.Differences.Single(x=>x.Key.Kind==ObjectKind.Index&&x.Key.Name=="IX_included_auto").Id)),includeState.Report) is null,"Index auto INCLUDE stays manual");
var obscureIndexSrc=autoIndexSrc.ToArray();var obscureRoot=JsonNode.Parse(obscureIndexSrc[0].Definition)!.AsObject();obscureRoot.Remove("has_change_tracking");obscureIndexSrc[0]=obscureIndexSrc[0] with{Definition=obscureRoot.ToJsonString()};
Check(!SqlServerSimpleIndexApply.IsAutomatic(ExtendedSnapshot(obscureIndexSrc),ExtendedSnapshot(autoIndexDst),autoIndexObj,obscureIndexSrc[0],autoIndexDst[0]),"Index auto unknown table feature metadata fails closed");

Check(SqlServerSimpleIndexApply.Prepare(autoIndexPlan with{TargetFingerprint="different"},autoIndexState.Report) is null,"Index auto fingerprint mismatch rejected before execution");

var rSource=RelaxSnap(relaxA);var rTarget=RelaxSnap(relaxB);
var rSrcObs=DropObs("src-instance","10.0.0.2",rSource);var rDstObs=DropObs("dst-instance","10.0.0.3",rTarget);
var rState=DropState(rSource,rTarget,rSrcObs,rDstObs);
Check(rState.Report.Differences.Single(x=>x.Id==relaxA[1].Id).ExportSupported,"Relaxation physical integration selectable exact column");
var rPlan=SqlServerAdapter.PlanCatalog(rState,Selection(rState.Report,relaxA[1].Id));
Check(rPlan.Script.Contains("Reviewed physical destination mismatch")&&rPlan.Script.Contains("Reviewed object metadata changed")&&rPlan.Script.Contains("Enabled DDL trigger")&&rPlan.Script.Contains("TABLOCKX,HOLDLOCK")&&rPlan.Script.Contains("SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;")&&rPlan.Script.Contains("ALTER TABLE [dbo].[odd]]table] ALTER COLUMN [n] int NULL;"),"Relaxation exact physical guard, exclusive table lock and reviewed integer SQL");
Check(SqlServerSimpleConstraintApply.Prepare(rPlan,rState.Report) is null,"Relaxation never automatic constraint apply");
Check(SqlServerNullabilityApply.Prepare(rPlan,rState.Report) is null,"SQL relaxation without native independent table evidence remains manual");
static CatalogSnapshot AutoRelaxSnap(CatalogObject[] objects,int major=16)
{
    var snapshot=RelaxSnap(objects);
    return CatalogSnapshot.Create(Engine.SqlServer,snapshot.Objects,
        snapshot.CoverageLimits.Where(x=>!x.StartsWith("SQL Server catalog major version:",StringComparison.Ordinal)).Append("SQL Server catalog major version: "+major)
            .Concat(objects.Where(o=>o.Key.Kind==ObjectKind.Table).Select(o=>SqlServerSimpleIndexApply.UniqueTableEvidence(o.Key))));
}
static SqlServerAdapter.State AutoRelaxState(CatalogSnapshot a,CatalogSnapshot b)=>DropState(a,b,DropObs("src-instance","10.0.0.2",a),DropObs("dst-instance","10.0.0.3",b));
// Native qualified ordinary nullable varchar is a separate narrowly admitted
// scope, retaining legacy finite string and independent physical evidence.
static CatalogObject[] VarcharWidenSet(int bytes,bool nullable=true,string type="varchar",string collation="SQL_Latin1_General_CP1_CI_AS")=>
    RelaxSet("widen_null",nullable,type,bytes,0,c=>{c["is_ansi_padded"]=true;c["collation_name"]=collation;});
var vwOld=VarcharWidenSet(10);var vwNew=VarcharWidenSet(40);
Check(SqlServerFiniteWideningApply.Classify(AutoRelaxSnap(vwNew),AutoRelaxSnap(vwOld),vwNew[1],vwOld[1],vwNew[0].Key)==SqlServerFiniteWideningApply.Scope.NullableVarchar&&
    SqlServerFiniteWideningApply.Candidate(AutoRelaxSnap(vwNew),AutoRelaxSnap(vwOld),vwNew[1],vwOld[1],vwNew[0].Key),"nullable varchar precise native scope admitted");
foreach(var (oldWidth,newWidth) in new[]{(1,2),(1,8000),(10,41),(12,48),(128,512),(7999,8000)})
{
    var oldV=VarcharWidenSet(oldWidth);var newV=VarcharWidenSet(newWidth);
    Check(SqlServerFiniteWideningApply.Classify(AutoRelaxSnap(newV),AutoRelaxSnap(oldV),newV[1],oldV[1],newV[0].Key)==SqlServerFiniteWideningApply.Scope.NullableVarcharGeneral&&SqlServerFiniteWideningApply.Candidate(AutoRelaxSnap(newV),AutoRelaxSnap(oldV),newV[1],oldV[1],newV[0].Key),$"nullable varchar general native width {oldWidth}->{newWidth}");
}
foreach(var (oldWidth,newWidth) in new[]{(0,40),(10,10),(40,10),(10,8001),(-1,40),(40,-1)})
{
    var oldV=VarcharWidenSet(oldWidth);var newV=VarcharWidenSet(newWidth);
    Check(SqlServerFiniteWideningApply.Classify(AutoRelaxSnap(newV),AutoRelaxSnap(oldV),newV[1],oldV[1],newV[0].Key)==SqlServerFiniteWideningApply.Scope.Unsupported,$"nullable varchar invalid or non-widening capacity {oldWidth}->{newWidth}");
}
var otherCollation=VarcharWidenSet(40,collation:"Latin1_General_CI_AS");
Check(!SqlServerFiniteWideningApply.Candidate(AutoRelaxSnap(otherCollation),AutoRelaxSnap(vwOld),otherCollation[1],vwOld[1],vwOld[0].Key),"nullable varchar preserves original exact collation");
var vrOld=VarcharWidenSet(10,false);var vrNew=VarcharWidenSet(40,false);
Check(SqlServerFiniteWideningApply.Classify(AutoRelaxSnap(vrNew),AutoRelaxSnap(vrOld),vrNew[1],vrOld[1],vrNew[0].Key)==SqlServerFiniteWideningApply.Scope.FiniteString,"legacy varchar required scope unchanged");
var vnOld=VarcharWidenSet(20,true,"nvarchar");var vnNew=VarcharWidenSet(80,true,"nvarchar");
Check(SqlServerFiniteWideningApply.Classify(AutoRelaxSnap(vnNew),AutoRelaxSnap(vnOld),vnNew[1],vnOld[1],vnNew[0].Key)==SqlServerFiniteWideningApply.Scope.FiniteString,"legacy nullable nvarchar scope unchanged");
// Multiple independent legacy finite widening differences remain selectable one at a time.
CatalogObject[] OtherWide(int length)=>RelaxSet("widen_unicode_other",true,"nvarchar",length,0,c=>{
    c["is_ansi_padded"]=true;c["collation_name"]="SQL_Latin1_General_CP1_CI_AS";});
var mwOld=AutoRelaxSnap(vwOld.Concat(OtherWide(20)).ToArray());
var mwNew=AutoRelaxSnap(vwNew.Concat(OtherWide(80)).ToArray());
var mwState=AutoRelaxState(mwNew,mwOld);
var unicodeDelta=OtherWide(80)[1].Key;var bothKeys=new[]{vwNew[1].Key,unicodeDelta};
SqlServerWideningStatisticsReview.Review MultiEvidence(ObjectKey t)
{
    SqlServerWideningStatisticsReview.Bound B(DropObservation observation)=>SqlServerWideningStatisticsReview.Bind(observation,t,
        new(observation.Objects[t.Id].ObjectId,t.Schema,t.Name,[new(null,null,null,null,null,null,null)]))!;
    return SqlServerWideningStatisticsReview.Make(B(mwState.SourceDrop!),B(mwState.TargetDrop!))!;
}
var firstReview=MultiEvidence(vwNew[0].Key);
var secondReview=MultiEvidence(OtherWide(80)[0].Key);
SqlServerWideningStatisticsReview.Remember(mwState.Report,firstReview);
SqlServerWideningStatisticsReview.Remember(mwState.Report,secondReview);
Check(bothKeys.All(k=>mwState.Report.Differences.Any(d=>d.Id==k.Id&&d.ExportSupported))&&
    SqlServerWideningStatisticsReview.ForSelection(mwState.Report,bothKeys[0].Id)==firstReview&&
    SqlServerWideningStatisticsReview.ForSelection(mwState.Report,bothKeys[1].Id)==secondReview,
    "mixed actual comparison retains independently keyed native widening reviews");
var firstWidenPlan=SqlServerAdapter.PlanCatalog(mwState,Selection(mwState.Report,bothKeys[0].Id));
var secondWidenPlan=SqlServerAdapter.PlanCatalog(mwState,Selection(mwState.Report,bothKeys[1].Id));
Check(SqlServerFiniteWideningApply.Prepare(firstWidenPlan,mwState.Report)is null&&SqlServerFiniteWideningApply.Prepare(secondWidenPlan,mwState.Report)is null,
    "mixed comparison review alone never authorizes either writer");
SqlServerWideningStatisticsReview.RememberPlan(firstWidenPlan,firstReview);
SqlServerWideningStatisticsReview.RememberPlan(secondWidenPlan,secondReview);
Check(SqlServerFiniteWideningApply.Prepare(firstWidenPlan,mwState.Report)?.Table==firstReview.Source.Table&&
    SqlServerFiniteWideningApply.Prepare(secondWidenPlan,mwState.Report)?.Table==secondReview.Source.Table,
    "each exact independently bound plan retains original legacy execution and physical table");
var crossPlan=SqlServerAdapter.PlanCatalog(mwState,Selection(mwState.Report,bothKeys[0].Id));
SqlServerWideningStatisticsReview.RememberPlan(crossPlan,secondReview);
Check(SqlServerFiniteWideningApply.Prepare(crossPlan,mwState.Report)is null&&
    SqlServerWideningStatisticsReview.ForSelection(mwState.Report with{ },bothKeys[0].Id)is null,
    "cross-table or copied report evidence cannot authorize selected widening");
var groupedWidenPlan=SqlServerAdapter.PlanCatalog(mwState,Selection(mwState.Report,bothKeys[0].Id,bothKeys[1].Id));
SqlServerWideningStatisticsReview.RememberPlan(groupedWidenPlan,firstReview);
Check(SqlServerFiniteWideningApply.Prepare(groupedWidenPlan,mwState.Report)is null,"grouped legacy widening remains manual; one independent selection required");
var vwValues=new[]{SqlServerNullableVarcharWideningRows.Encode(null),SqlServerNullableVarcharWideningRows.Encode([]),SqlServerNullableVarcharWideningRows.Encode([97]),
    SqlServerNullableVarcharWideningRows.Encode([97,32]),SqlServerNullableVarcharWideningRows.Encode([97,32])}.Order(StringComparer.Ordinal).ToImmutableArray();
Check(SqlServerNullableVarcharWideningRows.Equivalent(vwValues,vwValues),"nullable varchar multiset distinguishes null, empty, bytes, spaces and duplicates");
Check(SqlServerNullableVarcharWideningRows.Equivalent(["N","V","V00","VFF"],["N","V","V00","VFF"]),"nullable varchar native arbitrary single-byte values represented exactly");
Check(!SqlServerNullableVarcharWideningRows.Equivalent(vwValues,vwValues.RemoveAt(4)),"nullable varchar multiset requires duplicate counts");
Check(!SqlServerNullableVarcharWideningRows.Equivalent(["N","V"],["V","V"]),"nullable varchar null remains distinct from empty bytes");
Check(!SqlServerNullableVarcharWideningRows.Equivalent(["V"+new string('A',22)],["V"+new string('A',22)]),"nullable varchar old byte-capacity bound");
Check(SqlServerNullableVarcharWideningRows.Equivalent([],[]),"nullable varchar empty complete multiset");
var fullV="V"+new string('A',2*7999);
Check(SqlServerNullableVarcharWideningRows.Equivalent([fullV],[fullV],7999),"nullable varchar full original finite byte capacity");
Check(!SqlServerNullableVarcharWideningRows.Equivalent([fullV],[fullV],7998),"nullable varchar reviewed original capacity cannot be exceeded");
Check(!SqlServerNullableVarcharWideningRows.Equivalent(["V"],["V"],0)&&!SqlServerNullableVarcharWideningRows.Equivalent(["V"],["V"],8000),"nullable varchar finite original capacity validated");
var beyondV=Enumerable.Repeat(fullV,SqlServerNullableVarcharWideningRows.MaximumTotalBytes/7999+1).ToImmutableArray();
Check(!SqlServerNullableVarcharWideningRows.Equivalent(beyondV,beyondV,7999),"nullable varchar complete byte witness limited to 8 MiB");

// Native-qualified descending named PK and UNIQUE. Keep ordinary ASC PK/UNIQUE
// policy and review digest layout unchanged; direction is separately bound.
static CatalogObject[] ClusterDirectionSet(bool pk,bool descending)
{
    var set=RelaxSet("cluster_direction",false);
    var name=pk?"PK_direction":"UQ_direction";
    var key=KeyP1(name,pk);var ix=KeyIndexP1(name,"n",pk:pk,uniqueConstraint:!pk,type:"CLUSTERED");
    ix["columns"]![0]!["is_descending_key"]=descending;
    var root=JsonNode.Parse(set[0].Definition)!.AsObject();root["children"]=new JsonArray(key.DeepClone());root["indexes"]=new JsonArray(ix.DeepClone());
    set[0]=set[0] with{Definition=root.ToJsonString()};
    return [..set,new(new(ObjectKind.Constraint,"dbo",name,"cluster_direction"),key.ToJsonString(),true,null,[set[0].Id]),
        new(new(ObjectKind.Index,"dbo",name,"cluster_direction"),ix.ToJsonString(),true,null,[set[0].Id])];
}
var cdHeap=AutoRelaxSnap(RelaxSet("cluster_direction",false));
var cdObjects=ClusterDirectionSet(true,true);var cdSource=AutoRelaxSnap(cdObjects);
var cdCandidate=SqlServerClusteredPrimaryKeyApply.Analyze(cdSource,cdHeap,cdObjects[2].Key);
Check(cdCandidate is {Descending:true,Kind:SqlServerClusteredPrimaryKeyApply.ConstraintKind.PrimaryKey}&&cdCandidate.Sql.Contains("PRIMARY KEY CLUSTERED ([n] DESC)",StringComparison.Ordinal)&&cdCandidate.Expected.Length==3,"Clustered PK DESC exact independent typed export");
var caObjects=ClusterDirectionSet(true,false);var caCandidate=SqlServerClusteredPrimaryKeyApply.Analyze(AutoRelaxSnap(caObjects),cdHeap,caObjects[2].Key);
Check(caCandidate is {Descending:false}&&caCandidate.Sql.Contains("PRIMARY KEY CLUSTERED ([n] ASC)",StringComparison.Ordinal),"Clustered PK ASC existing typed scope unchanged");
var cuObjects=ClusterDirectionSet(false,false);var cuCandidate=SqlServerClusteredPrimaryKeyApply.AnalyzeUnique(AutoRelaxSnap(cuObjects),cdHeap,cuObjects[2].Key);
Check(cuCandidate is {Descending:false}&&cuCandidate.Sql.Contains("UNIQUE CLUSTERED ([n] ASC)",StringComparison.Ordinal),"Clustered UNIQUE ASC existing typed scope unchanged");
var udObjects=ClusterDirectionSet(false,true);
var udSource=AutoRelaxSnap(udObjects);
var udCandidate=SqlServerClusteredPrimaryKeyApply.AnalyzeUnique(udSource,cdHeap,udObjects[2].Key);
Check(udCandidate is {Descending:true,Kind:SqlServerClusteredPrimaryKeyApply.ConstraintKind.Unique}&&udCandidate.Sql.Contains("UNIQUE CLUSTERED ([n] DESC)",StringComparison.Ordinal)&&udCandidate.Expected.Length==3,"Clustered UNIQUE DESC exact independent typed export");
Check(SqlServerClusteredPrimaryKeyApply.Gate(SqlServerClusteredPrimaryKeyApply.ConstraintKind.Unique,true),"Clustered DESC UNIQUE has independent native gate");
Check(SqlServerClusteredPrimaryKeyApply.Analyze(udSource,cdHeap,udObjects[2].Key) is null,"Clustered UNIQUE does not qualify as PK");
if(udCandidate is { } ud)
{
    var up=DropObs("src","10.0.0.2",udSource);var physical=up.Objects[ud.Table.Id];
    var layout=new SqlServerClusteredPrimaryKeyApply.Layout(physical.ObjectId,physical.SchemaId,"2026-01-01",1,1,ud.Index.Name,ud.Filegroup,200,"2026-01-01",1,"UQ",false,true,true);
    var stats=new SqlServerWideningStatistics.Observation(physical.ObjectId,ud.Table.Schema,ud.Table.Name,[new(1,ud.Index.Name,false,false,1,1,ud.Column.Name)]);
    var bound=new SqlServerClusteredPrimaryKeyApply.Bound(udSource.Fingerprint,up,stats,layout);
    Check(SqlServerClusteredPrimaryKeyApply.ValidShape(ud,bound,true),"Clustered DESC UNIQUE precise native layout");
    Check(!SqlServerClusteredPrimaryKeyApply.ValidShape(ud,bound with{Layout=layout with{Descending=false}},true),"Clustered DESC UNIQUE needs matching direction");
    Check(!SqlServerClusteredPrimaryKeyApply.ValidShape(ud,bound with{Layout=layout with{ConstraintType="PK",IsPrimaryKey=true,IsUniqueConstraint=false}},true),"Clustered DESC UNIQUE needs matching constraint kind");
}
Check(SqlServerClusteredPrimaryKeyApply.Gate(SqlServerClusteredPrimaryKeyApply.ConstraintKind.PrimaryKey,true),"Clustered DESC PK has independent native gate");
if(cdCandidate is { } cd)
{
    var cp=DropObs("src","10.0.0.2",cdSource);var physical=cp.Objects[cd.Table.Id];
    var layout=new SqlServerClusteredPrimaryKeyApply.Layout(physical.ObjectId,physical.SchemaId,"2026-01-01",1,1,cd.Index.Name,cd.Filegroup,200,"2026-01-01",1,"PK",true,false,true);
    var stats=new SqlServerWideningStatistics.Observation(physical.ObjectId,cd.Table.Schema,cd.Table.Name,[new(1,cd.Index.Name,false,false,1,1,cd.Column.Name)]);
    var bound=new SqlServerClusteredPrimaryKeyApply.Bound(cdSource.Fingerprint,cp,stats,layout);
    Check(SqlServerClusteredPrimaryKeyApply.ValidShape(cd,bound,true),"Clustered DESC precise expected native layout evidence");
    Check(!SqlServerClusteredPrimaryKeyApply.ValidShape(cd,bound with{Layout=layout with{Descending=false}},true),"Clustered DESC candidate requires explicit native direction");
    Check(!ModelJson.Serialize(layout).Contains("descending",StringComparison.OrdinalIgnoreCase),"Legacy layout digest bytes unchanged; new DESC review binds direction separately");
}
// Separately qualified two-column PK, physical ordinal ASC then DESC.
static CatalogObject[] ClusterPair(bool keyed,bool secondDesc=true,bool nullable=false,bool pk=true,bool reverse=false,bool firstDesc=false)
{
    var set=RelaxSet("cluster_pair",false);
    var root=JsonNode.Parse(set[0].Definition)!.AsObject();var second=root["columns"]![0]!.DeepClone();
    second["name"]="m";second["ordinal"]=2;second["is_nullable"]=nullable;
    root["columns"]!.AsArray().Add(second.DeepClone());
    var other=new CatalogObject(new(ObjectKind.Column,"dbo","m","cluster_pair"),second.ToJsonString(),true,null,[set[0].Id]);
    if(!keyed){set[0]=set[0] with{Definition=root.ToJsonString()};return [..set,other];}
    var name=pk?"PK_pair":"UQ_pair";var key=KeyP1(name,pk);var ix=KeyIndexP1(name,"n",pk:pk,uniqueConstraint:!pk,type:"CLUSTERED");
    ix["columns"]![0]!["name"]=reverse?"m":"n";ix["columns"]![0]!["is_descending_key"]=firstDesc;
    var k2=ix["columns"]![0]!.DeepClone();k2["name"]=reverse?"n":"m";k2["key_ordinal"]=2;k2["is_descending_key"]=secondDesc;ix["columns"]!.AsArray().Add(k2);
    if(reverse){var raw=ix["columns"]!.AsArray();var a=raw[0]!.DeepClone();var b=raw[1]!.DeepClone();raw.Clear();raw.Add(b);raw.Add(a);}
    root["children"]=new JsonArray(key.DeepClone());root["indexes"]=new JsonArray(ix.DeepClone());set[0]=set[0] with{Definition=root.ToJsonString()};
    return [..set,other,new(new(ObjectKind.Constraint,"dbo",name,"cluster_pair"),key.ToJsonString(),true,null,[set[0].Id]),new(new(ObjectKind.Index,"dbo",name,"cluster_pair"),ix.ToJsonString(),true,null,[set[0].Id])];
}
var pairObjects=ClusterPair(true);var pairHeap=AutoRelaxSnap(ClusterPair(false));var pairCatalog=AutoRelaxSnap(pairObjects);
var pairCandidate=SqlServerClusteredPrimaryKeyApply.Analyze(pairCatalog,pairHeap,pairObjects[3].Key);
Check(pairCandidate is {SecondColumn.Name:"m",Descending:false}&&pairCandidate.Sql.Contains("PRIMARY KEY CLUSTERED ([n] ASC, [m] DESC)",StringComparison.Ordinal)&&SqlServerClusteredPrimaryKeyApply.Gate(pairCandidate),"Clustered composite PK independent mixed-direction typed candidate");
foreach(var pk in new[]{true,false})foreach(var reverse in new[]{false,true})foreach(var firstDesc in new[]{false,true})foreach(var secondDesc in new[]{false,true})
{
    var objects=ClusterPair(true,secondDesc,pk:pk,reverse:reverse,firstDesc:firstDesc);var snap=AutoRelaxSnap(objects);
    var proposed=pk?SqlServerClusteredPrimaryKeyApply.Analyze(snap,pairHeap,objects[3].Key):SqlServerClusteredPrimaryKeyApply.AnalyzeUnique(snap,pairHeap,objects[3].Key);
    var first=reverse?"m":"n";var second=reverse?"n":"m";var firstOrd=reverse?2:1;var secondOrd=3-firstOrd;
    var sql=$"{(pk?"PRIMARY KEY":"UNIQUE")} CLUSTERED ([{first}] {(firstDesc?"DESC":"ASC")}, [{second}] {(secondDesc?"DESC":"ASC")})";
    Check(proposed is not null&&proposed.Column.Name==first&&proposed.SecondColumn?.Name==second&&proposed.FirstOrdinal==firstOrd&&proposed.SecondOrdinal==secondOrd&&proposed.Descending==firstDesc&&proposed.SecondDescending==secondDesc&&proposed.Sql.Contains(sql,StringComparison.Ordinal),"Clustered pair exact catalog permutation and direction: "+sql);
    if(proposed is not { } cp2)continue;
    var qualified=pk?(SqlServerClusteredPrimaryKeyApply.NativeCompositePkFamilyGatePassed||(!reverse&&!firstDesc&&secondDesc)):SqlServerClusteredPrimaryKeyApply.NativeCompositeUniqueFamilyGatePassed;
    Check(SqlServerClusteredPrimaryKeyApply.Gate(cp2)==qualified,"Clustered pair gate independent of structural candidate: "+sql);
    var phys=DropObs("src","10.0.0.2",snap);var obj=phys.Objects[cp2.Table.Id];
    var lay=new SqlServerClusteredPrimaryKeyApply.Layout(obj.ObjectId,obj.SchemaId,"2026-01-01",1,1,cp2.Index.Name,cp2.Filegroup,200,"2026-01-01",firstOrd,pk?"PK":"UQ",pk,!pk,firstDesc);
    var st=new SqlServerWideningStatistics.Observation(obj.ObjectId,cp2.Table.Schema,cp2.Table.Name,[new(1,cp2.Index.Name,false,false,1,1,"n"),new(1,cp2.Index.Name,false,false,2,2,"m")]);
    var bnd=new SqlServerClusteredPrimaryKeyApply.Bound(snap.Fingerprint,phys,st,lay,lay with{ColumnId=secondOrd,Descending=secondDesc});
    Check(SqlServerClusteredPrimaryKeyApply.ValidShape(cp2,bnd,true),"Clustered pair physical stats and native key order separately proven: "+sql);
    Check(!SqlServerClusteredPrimaryKeyApply.ValidShape(cp2,bnd with{SecondLayout=lay with{ColumnId=secondOrd,Descending=!secondDesc}},true),"Clustered pair requires exact second direction: "+sql);
    Check(!SqlServerClusteredPrimaryKeyApply.ValidShape(cp2,bnd with{Layout=lay with{ColumnId=secondOrd}},true),"Clustered pair requires exact first physical column: "+sql);
}
var pairNullable=ClusterPair(true,nullable:true);
Check(SqlServerClusteredPrimaryKeyApply.Analyze(AutoRelaxSnap(pairNullable),AutoRelaxSnap(ClusterPair(false,nullable:true)),pairNullable[3].Key) is null,"Clustered composite PK needs both NOT NULL keys");
if(pairCandidate is { } pc)
{
    var pairPhysical=DropObs("src","10.0.0.2",pairCatalog);var physical=pairPhysical.Objects[pc.Table.Id];
    var layout=new SqlServerClusteredPrimaryKeyApply.Layout(physical.ObjectId,physical.SchemaId,"2026-01-01",1,1,pc.Index.Name,pc.Filegroup,200,"2026-01-01",1,"PK",true,false,false);
    var stats=new SqlServerWideningStatistics.Observation(physical.ObjectId,pc.Table.Schema,pc.Table.Name,[new(1,pc.Index.Name,false,false,1,1,pc.Column.Name),new(1,pc.Index.Name,false,false,2,2,pc.SecondColumn!.Name)]);
    var bound=new SqlServerClusteredPrimaryKeyApply.Bound(pairCatalog.Fingerprint,pairPhysical,stats,layout,layout with{ColumnId=2,Descending=true});
    Check(SqlServerClusteredPrimaryKeyApply.ValidShape(pc,bound,true),"Clustered composite PK requires exact two native layouts and ordered statistics");
    Check(!SqlServerClusteredPrimaryKeyApply.ValidShape(pc,bound with{SecondLayout=null},true),"Clustered composite PK missing second layout rejected");
    Check(!SqlServerClusteredPrimaryKeyApply.ValidShape(pc,bound with{SecondLayout=layout with{ColumnId=2,Descending=false}},true),"Clustered composite PK mismatched second direction rejected");
    Check(!SqlServerClusteredPrimaryKeyApply.ValidShape(pc,bound with{Statistics=stats with{Rows=stats.Rows.RemoveAt(1)}},true),"Clustered composite PK requires both statistics columns");
    var digest=SqlServerClusteredPrimaryKeyApply.Digest(new(pc,bound,bound));
    Check(digest!=SqlServerClusteredPrimaryKeyApply.Digest(new(pc,bound with{SecondLayout=layout with{ColumnId=2,Descending=false}},bound)),"Composite review independently binds second key direction");
}
// Separately qualified arithmetic CHECK, left one bounded arithmetic term.
static CatalogObject[] ArithCheckSet(string expression,bool nullable=true)
{
    var set=RelaxSet("arith_scope",nullable);var check=CheckP1(expression);var table=JsonNode.Parse(set[0].Definition)!.AsObject();
    table["children"]=new JsonArray(check.DeepClone());set[0]=set[0] with{Definition=table.ToJsonString()};
    return [..set,new(new(ObjectKind.Constraint,"dbo","CK_one","arith_scope"),check.ToJsonString(),true,null,[set[0].Id])];
}
var arithTarget=AutoRelaxSnap(RelaxSet("arith_scope",true));
foreach(var expression in new[]{"([n]+(3)<=(11))","([n]+(-3)>=(-5))","([n]-(4)>=(-6))","([n]*(2)<=(16))","([n]*(-2)>=(-16))","([n]%(2)=(0))"})
{
    var set=ArithCheckSet(expression);var source=AutoRelaxSnap(set);var key=set[2].Key;
    Check(SqlServerConstraintExport.IsArithmeticCheck(set[2])&&SqlServerConstraintExport.Build(source,arithTarget).TryGetValue(key.Id,out var export)&&export.AutoConstraintTable==set[0].Key&&export.Sql.Contains(expression,StringComparison.Ordinal),"qualified exact typed arithmetic CHECK "+expression);
}
foreach(var expression in new[]{"([n]/(2)<=(16))","([n]%(0)=(0))","([n]%(-2)=(0))","([n]+(1000001)=(1))","([n]+(2)+(3)=(1))","([n]+(2)=(1000001))","([n]+(2.5)=(1))"})
{
    var set=ArithCheckSet(expression);
    Check(!SqlServerConstraintExport.IsArithmeticCheck(set[2])&&!SqlServerConstraintExport.Build(AutoRelaxSnap(set),arithTarget).ContainsKey(set[2].Id),"arithmetic CHECK outside finite typed grammar "+expression);
}
var arithRequired=ArithCheckSet("([n]+(3)<=(11))",false);
Check(!SqlServerConstraintExport.Build(AutoRelaxSnap(arithRequired),AutoRelaxSnap(RelaxSet("arith_scope",false))).ContainsKey(arithRequired[2].Id),"new arithmetic CHECK only qualified nullable native int scope");
var autoRelaxA=AutoRelaxSnap(relaxA);var autoRelaxB=AutoRelaxSnap(relaxB);var autoRelaxState=AutoRelaxState(autoRelaxA,autoRelaxB);
// Dedicated explicit ACL path is only a structural candidate here, never native proof.
CatalogSnapshot Acl(CatalogSnapshot snap,string rows)=>CatalogSnapshot.Create(Engine.SqlServer,
    snap.Objects.Where(o=>o.Key.Kind!=ObjectKind.Permission).Append(Permissions(rows)),snap.CoverageLimits);
var explicitRows="""[{"class_desc":"SCHEMA","objectName":"dbo"},{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"dbo","objectName":"odd]table","columnName":"n"}]""";
var explicitRelax=AutoRelaxState(autoRelaxA,Acl(autoRelaxB,explicitRows));
var explicitTighten=AutoRelaxState(autoRelaxB,Acl(autoRelaxA,explicitRows));

Check(SqlServerExplicitAclNullability.Describe(explicitRelax.Report,Selection(explicitRelax.Report,relaxA[1].Id)) is {Tightening:false},"Explicit ACL relaxation structurally qualified");
Check(SqlServerNativeNullabilityReview.Candidate(explicitRelax.Report.Source,explicitRelax.Report.Target,relaxA[1].Key)is null&&SqlServerNativeNullabilityReview.Candidate(explicitTighten.Report.Source,explicitTighten.Report.Target,relaxA[1].Key)is null,"legacy one-column ACL review remains outside multi-column direct scope");
Check(SqlServerExplicitAclNullability.Describe(explicitTighten.Report,Selection(explicitTighten.Report,relaxA[1].Id)) is {Tightening:true},"Explicit ACL tightening structurally qualified");
Check(SqlServerExplicitAclNullability.Describe(autoRelaxState.Report,Selection(autoRelaxState.Report,relaxA[1].Id)) is null,"Ordinary route stays separate");
Check(SqlServerExplicitAclNullability.Describe(explicitRelax.Report,Selection(explicitRelax.Report,relaxA[0].Id)) is null,"Explicit ACL requires exact column selection");
Check(!SqlServerNullabilityExport.Independent(explicitRelax.Report.Target,relaxA[0].Key),"Shared ordinary exclusion remains intact");
var autoRelaxPlan=SqlServerAdapter.PlanCatalog(autoRelaxState,Selection(autoRelaxState.Report,relaxA[1].Id));
var autoRelax=SqlServerNullabilityApply.Prepare(autoRelaxPlan,autoRelaxState.Report);
Check(autoRelax is not null&&autoRelax.Table==relaxA[0].Key&&autoRelax.Expected.Select(x=>x.Id).ToHashSet().SetEquals(relaxA.Select(x=>x.Id))&&
    autoRelax.Sql.Contains("ALTER TABLE [dbo].[odd]]table] ALTER COLUMN [n] int NULL;")&&autoRelax.Sql.Contains("Reviewed physical destination mismatch")&&
    autoRelax.Sql.Contains("Reviewed object metadata changed")&&autoRelax.Sql.Contains("Relaxation postcondition failed")&&!autoRelax.Sql.Contains("BEGIN TRANSACTION;"),
    "SQL relaxation exact guarded executable batch, table and column postconditions in outer transaction");
Check(autoRelaxPlan.Script.StartsWith("-- SQL Server reviewed independent integer NOT NULL to NULL relaxation",StringComparison.Ordinal),"SQL relaxation automatic reviewed script clearly identified");
Check(SqlServerNullabilityApply.Prepare(autoRelaxPlan with{Script=autoRelaxPlan.Script+"DROP TABLE dbo.bad;"},autoRelaxState.Report) is null,"SQL relaxation mutated reviewed script refused");
Check(SqlServerNullabilityApply.Prepare(autoRelaxPlan with{TargetFingerprint="stale"},autoRelaxState.Report) is null,"SQL relaxation stale fingerprint refused");
Check(SqlServerNullabilityApply.Prepare(autoRelaxPlan with{TargetEndpoint=new("other","dbcmp")},autoRelaxState.Report) is null,"SQL relaxation endpoint mismatch refused");
Check(SqlServerNullabilityApply.Prepare(autoRelaxPlan,autoRelaxState.Report with {Filter=AlignmentFilter.Different}) is null,"SQL relaxation report copy without original physical observation refused");
Check(SqlServerNullabilityApply.Prepare(autoRelaxPlan with{Requested=[relaxA[0].Id]},autoRelaxState.Report) is null,"SQL relaxation implicit/mixed selection refused");
Check(SqlServerNullabilityApply.Prepare(autoRelaxPlan with{Changes=[autoRelaxPlan.Changes[0] with{Action=ChangeAction.Add}]},autoRelaxState.Report) is null,"SQL relaxation non-change refused");
var autoBigA=RelaxSet("big",true,"bigint",8,19);var autoBigB=RelaxSet("big",false,"bigint",8,19);
var autoBigState=AutoRelaxState(AutoRelaxSnap(autoBigA),AutoRelaxSnap(autoBigB));
Check(SqlServerNullabilityApply.Prepare(SqlServerAdapter.PlanCatalog(autoBigState,Selection(autoBigState.Report,autoBigA[1].Id)),autoBigState.Report)?.Sql.Contains("ALTER COLUMN [n] bigint NULL;")==true,"SQL relaxation bigint preserves the native type");
var autoTinyA=RelaxSet("tiny",true,"tinyint",1,3);var autoTinyB=RelaxSet("tiny",false,"tinyint",1,3);
var autoTinyState=AutoRelaxState(AutoRelaxSnap(autoTinyA),AutoRelaxSnap(autoTinyB));
Check(SqlServerNullabilityApply.Prepare(SqlServerAdapter.PlanCatalog(autoTinyState,Selection(autoTinyState.Report,autoTinyA[1].Id)),autoTinyState.Report) is null,"SQL relaxation tinyint manual only");
var auto17State=AutoRelaxState(AutoRelaxSnap(relaxA,17),AutoRelaxSnap(relaxB,17));
Check(SqlServerNullabilityApply.Prepare(SqlServerAdapter.PlanCatalog(auto17State,Selection(auto17State.Report,relaxA[1].Id)),auto17State.Report) is null,"SQL relaxation SQL Server 2025 manual only until real validation");

// Tightening uses the same independently observed physical table and metadata proof;
// only an int/bigint nullability change with no other difference may be selected.
var tightenState=AutoRelaxState(autoRelaxB,autoRelaxA);
var tightenPlan=SqlServerAdapter.PlanCatalog(tightenState,Selection(tightenState.Report,relaxB[1].Id));
var tightenSpec=SqlServerNullabilityApply.Prepare(tightenPlan,tightenState.Report);
Check(tightenSpec is not null&&tightenSpec.Tightening&&tightenSpec.Expected.Select(o=>o.Id).ToHashSet().SetEquals(relaxB.Select(o=>o.Id))&&
    tightenSpec.Sql.Contains("ALTER TABLE [dbo].[odd]]table] ALTER COLUMN [n] int NOT NULL;")&&tightenSpec.Sql.Contains("Existing NULL values prevent tightening")&&
    tightenSpec.Sql.Contains("Reviewed NULL column changed")&&tightenSpec.Sql.Contains("Tightening postcondition failed")&&
    tightenSpec.Sql.IndexOf("WHERE [n] IS NULL",StringComparison.Ordinal)<tightenSpec.Sql.IndexOf("ALTER TABLE [dbo].[odd]]table] ALTER COLUMN",StringComparison.Ordinal)&&
    tightenSpec.Sql.Contains("TABLOCKX,HOLDLOCK")&&tightenSpec.Sql.Contains("Reviewed physical destination mismatch")&&
    tightenSpec.Sql.Contains("HAS_PERMS_BY_NAME(N''[dbo].[odd]]table]'',N''OBJECT'',N''UPDATE'')")&&
    tightenSpec.Sql.Contains("Existing UPDATE permission is required")&&
    !tightenSpec.Sql.Contains("BEGIN TRANSACTION;")&&!tightenSpec.Sql.Contains("UPDATE [dbo]"),"SQL tightening exact locked null validation, native ALTER and postconditions, no data rewriting");
Check(tightenPlan.Script.StartsWith("-- SQL Server reviewed independent integer NULL to NOT NULL tightening",StringComparison.Ordinal)&&
    tightenPlan.Warnings.Any(w=>w.Contains("Future NULL writes will fail")&&w.Contains("existing effective UPDATE permission")),"SQL tightening reviewed direction and future-write warning");
Check(SqlServerNullabilityApply.Prepare(tightenPlan with{Script=tightenPlan.Script.Replace("n] int NOT NULL;","n] bigint NOT NULL;",StringComparison.Ordinal)},tightenState.Report) is null,"SQL tightening altered native type refused");
Check(SqlServerNullabilityApply.Prepare(tightenPlan with{Requested=[relaxB[0].Id]},tightenState.Report) is null,"SQL tightening implicit selection refused");
Check(SqlServerNullabilityApply.Prepare(tightenPlan,tightenState.Report with{Filter=AlignmentFilter.Different}) is null,"SQL tightening copied observation refused");
var tightenBig=AutoRelaxState(AutoRelaxSnap(autoBigB),AutoRelaxSnap(autoBigA));
Check(SqlServerNullabilityApply.Prepare(SqlServerAdapter.PlanCatalog(tightenBig,Selection(tightenBig.Report,autoBigB[1].Id)),tightenBig.Report)?.Sql.Contains("ALTER COLUMN [n] bigint NOT NULL;")==true,"SQL tightening bigint preserves exact native type");
Check(SqlServerNullabilityExport.Build(AutoRelaxSnap(autoTinyB),AutoRelaxSnap(autoTinyA),_=>relaxPhysical).Count==0,"SQL tightening tinyint remains out of scope");
Check(SqlServerNullabilityExport.Build(AutoRelaxSnap(relaxB,17),AutoRelaxSnap(relaxA,17),_=>relaxPhysical).Count==0,"SQL tightening server 2025 remains out of scope");
Check(SqlServerNullabilityExport.Build(AutoRelaxSnap(RelaxSet("ints",false,"int")),AutoRelaxSnap(RelaxSet("ints",true,"bigint",8,19)),_=>relaxPhysical).Count==0,"SQL tightening type conversion refused");
Check(SqlServerNullabilityExport.Build(AutoRelaxSnap(relaxIndexB),AutoRelaxSnap(relaxIndexA),_=>relaxPhysical).Count==0,"SQL tightening indexed column refused");
Check(SqlServerNullabilityExport.Build(AutoRelaxSnap(relaxDefaultB),AutoRelaxSnap(relaxDefaultA),_=>relaxPhysical).Count==0,"SQL tightening default refused");

Check(!DropState(rSource,rTarget,rSrcObs,null).Report.Differences.Any(x=>x.ExportSupported),"Relaxation unavailable without physical target");
Check(!DropState(rSource,rTarget,rSrcObs,rDstObs with{Identity=rSrcObs.Identity}).Report.Differences.Any(x=>x.ExportSupported),"Relaxation same physical database blocked");
Check(!DropState(rSource,rTarget,rSrcObs,rDstObs with{DdlSafe=false}).Report.Differences.Any(x=>x.ExportSupported),"Relaxation missing DDL trigger evidence blocked");
Check(!DropState(rSource,rTarget,rSrcObs,rDstObs with{Objects=rDstObs.Objects.Remove(relaxB[0].Id)}).Report.Differences.Any(x=>x.ExportSupported),"Relaxation missing observed table blocked");
var secondRelaxA=RelaxSet("other",true);var secondRelaxB=RelaxSet("other",false);
var dualA=RelaxSnap([..relaxA,..secondRelaxA]);var dualB=RelaxSnap([..relaxB,..secondRelaxB]);
var dualState=DropState(dualA,dualB,DropObs("src-instance","10.0.0.2",dualA),DropObs("dst-instance","10.0.0.3",dualB));
try{SqlServerAdapter.PlanCatalog(dualState,Selection(dualState.Report,relaxA[1].Id,secondRelaxA[1].Id));throw new Exception("Two relaxation operations exported together");}
catch(PlanBlockedException e){Check(e.Code=="mixed_guarded_relaxation","Relaxation requires single selection");}
var mixA=RelaxSnap([..relaxA,v]);var mixB=RelaxSnap(relaxB);
var mixState=DropState(mixA,mixB,DropObs("src-instance","10.0.0.2",mixA),DropObs("dst-instance","10.0.0.3",mixB));
try{SqlServerAdapter.PlanCatalog(mixState,Selection(mixState.Report,relaxA[1].Id,v.Id));throw new Exception("Mixed relaxation and module exported together");}
catch(PlanBlockedException e){Check(e.Code=="mixed_guarded_relaxation","Relaxation cannot mix with other DDL");}

static CatalogSnapshot UniqueSnap(CatalogObject[] objects,bool evidence=true,int major=16,string schemaOwner="dbo")
{
    var snap=ExtendedSnapshot(objects);
    return CatalogSnapshot.Create(Engine.SqlServer,snap.Objects.Select(o=>o.Key.Kind==ObjectKind.Schema?SchemaP1(o.Key.Name,schemaOwner):o),
        snap.CoverageLimits.Where(x=>!x.StartsWith("SQL Server catalog major version:",StringComparison.Ordinal)).Append("SQL Server catalog major version: "+major)
        .Concat(evidence?objects.Where(o=>o.Key.Kind==ObjectKind.Table).Select(o=>SqlServerSimpleIndexApply.UniqueTableEvidence(o.Key)):[]));
}
var standaloneUnique=AutoIndexHeap("unique_index",KeyIndexP1("IX_unique]id","id"));
var standaloneUniqueTarget=AutoIndexHeap("unique_index");
var standaloneUniqueObj=standaloneUnique.Single(x=>x.Key.Kind==ObjectKind.Index);
var standaloneUniqueState=State(UniqueSnap(standaloneUnique),UniqueSnap(standaloneUniqueTarget));
var standaloneUniquePlan=SqlServerAdapter.PlanCatalog(standaloneUniqueState,Selection(standaloneUniqueState.Report,standaloneUniqueObj.Id));
var standaloneUniqueSpec=SqlServerSimpleIndexApply.Prepare(standaloneUniquePlan,standaloneUniqueState.Report);
Check(standaloneUniqueSpec is not null&&standaloneUniqueSpec.RequireCoverageUnchanged&&standaloneUniqueSpec.Tables.SequenceEqual([standaloneUnique[0].Key])&&
    standaloneUniqueSpec.Expected.Length==2&&standaloneUniquePlan.Script.StartsWith("-- SQL Server reviewed independent UNIQUE index creation")&&
    standaloneUniqueSpec.Sql.Contains("CREATE UNIQUE NONCLUSTERED INDEX [IX_unique]]id]")&&standaloneUniqueSpec.Sql.Contains("IGNORE_DUP_KEY=OFF")&&
    !standaloneUniqueSpec.Sql.Contains("ALTER COLUMN"),"SQL UNIQUE standalone existing int NOT NULL proof exact SQL/lock/parent/index and coverage");
Check(SqlServerSimpleIndexApply.Prepare(standaloneUniquePlan with{Script=standaloneUniquePlan.Script.Replace("IGNORE_DUP_KEY=OFF","IGNORE_DUP_KEY=ON")},standaloneUniqueState.Report) is null,
    "SQL UNIQUE altered duplicate behavior script rejected");
Check(SqlServerSimpleIndexApply.Prepare(standaloneUniquePlan with{TargetFingerprint="different"},standaloneUniqueState.Report) is null,"SQL UNIQUE stale fingerprint rejected");
Check(autoIndexExec is not null&&!autoIndexExec.RequireCoverageUnchanged,"SQL nonunique earlier execution policy unchanged");
foreach(var uniqueCase in new[]{
    State(UniqueSnap(standaloneUnique,false),UniqueSnap(standaloneUniqueTarget)),
    State(UniqueSnap(standaloneUnique),UniqueSnap(standaloneUniqueTarget,false)),
    State(UniqueSnap(standaloneUnique,major:17),UniqueSnap(standaloneUniqueTarget,major:17)),
    State(UniqueSnap(standaloneUnique,schemaOwner:"other"),UniqueSnap(standaloneUniqueTarget,schemaOwner:"other")),
    State(UniqueSnap(AutoIndexHeap("unique_index",KeyIndexP1("IX_unique]id","id"),KeyIndexP1("IX_other","code",unique:false))),UniqueSnap(standaloneUniqueTarget)),
    State(UniqueSnap(AutoIndexHeap("unique_index",KeyIndexP1("IX_unique]id","id"),KeyIndexP1("IX_other","code",unique:false))),UniqueSnap(AutoIndexHeap("unique_index",KeyIndexP1("IX_other","code",unique:false))))
})
    Check(SqlServerSimpleIndexApply.Prepare(SqlServerAdapter.PlanCatalog(uniqueCase,Selection(uniqueCase.Report,standaloneUniqueObj.Id)),uniqueCase.Report) is null,
        "SQL UNIQUE missing evidence, unsupported edition/owner or other indexes remain manual");
foreach(var (kind,length,precision) in new[]{("smallint",2,5),("bigint",8,19)})
{
    Action<JsonObject> native=c=>{c["typeName"]=kind;c["max_length"]=length;c["precision"]=precision;};
    var a=MutateIndexColumn(standaloneUnique,"id",native);var b=MutateIndexColumn(standaloneUniqueTarget,"id",native);
    var state=State(UniqueSnap(a),UniqueSnap(b));var plan=SqlServerAdapter.PlanCatalog(state,Selection(state.Report,standaloneUniqueObj.Id));
    var spec=SqlServerSimpleIndexApply.Prepare(plan,state.Report);
    Check(spec is not null&&spec.RequireCoverageUnchanged&&spec.Sql.Contains("([id] ASC)")&&spec.Sql.Contains("IGNORE_DUP_KEY=OFF")&&
        spec.Expected.Single(o=>o.Key.Kind==ObjectKind.Index).Definition==standaloneUniqueObj.Definition,"SQL UNIQUE native "+kind+" NOT NULL ASC proof");
    foreach(var alter in new Action<JsonObject>[]{c=>c["is_nullable"]=true,c=>c["max_length"]=4,c=>c["scale"]=1,c=>c["typeSchema"]="dbo",c=>c["defaultDefinition"]="(7)"})
    {
        var aa=MutateIndexColumn(a,"id",alter);var bb=MutateIndexColumn(b,"id",alter);
        Check(!SqlServerSimpleIndexApply.IsAutomatic(UniqueSnap(aa),UniqueSnap(bb),aa.Single(o=>o.Key.Kind==ObjectKind.Index),aa[0],bb[0]),"SQL UNIQUE new type unsupported shape rejected");
    }
}
var nullableUnique=AutoIndexHeap("unique_index",KeyIndexP1("IX_unique]id","code"));
var nullableUniqueObj=nullableUnique.Single(o=>o.Key.Kind==ObjectKind.Index);
var nullableUniqueState=State(UniqueSnap(nullableUnique),UniqueSnap(standaloneUniqueTarget));
var nullableUniquePlan=SqlServerAdapter.PlanCatalog(nullableUniqueState,Selection(nullableUniqueState.Report,nullableUniqueObj.Id));
var nullableUniqueSpec=SqlServerSimpleIndexApply.Prepare(nullableUniquePlan,nullableUniqueState.Report);
Check(nullableUniqueSpec is not null&&nullableUniqueSpec.RequireCoverageUnchanged&&nullableUniqueSpec.Tables.SequenceEqual([nullableUnique[0].Key])&&
    nullableUniqueSpec.Expected.Length==2&&nullableUniqueSpec.Sql.Contains("CREATE UNIQUE NONCLUSTERED INDEX [IX_unique]]id] ON [dbo].[unique_index] ([code] ASC)")&&
    nullableUniqueSpec.Sql.Contains("IGNORE_DUP_KEY=OFF")&&!nullableUniqueSpec.Sql.Contains("ALTER COLUMN")&&
    JsonNode.Parse(nullableUniqueSpec.Expected.Single(o=>o.Key.Kind==ObjectKind.Table).Definition)!["columns"]!.AsArray()
        .Single(c=>c?["name"]?.GetValue<string>()=="code")!["is_nullable"]!.GetValue<bool>(),
    "SQL UNIQUE single nullable int key exact typed SQL, lock, expected parent/index and unchanged nullability");
Check(nullableUniquePlan.Script.Contains("at most one NULL")&&nullableUniquePlan.Script.Contains("IGNORE_DUP_KEY=OFF")&&
    !standaloneUniquePlan.Script.Contains("at most one NULL"),"SQL UNIQUE nullable review explicitly explains native single NULL policy only for this recorte");
Check(SqlServerSimpleIndexApply.Prepare(nullableUniquePlan with{Script=nullableUniquePlan.Script.Replace("at most one NULL","any number of NULLs")},nullableUniqueState.Report) is null,
    "SQL UNIQUE altered NULL warning bound to exact reviewed script");
Check(SqlServerSimpleIndexApply.Prepare(nullableUniquePlan with{Script=nullableUniquePlan.Script.Replace("IGNORE_DUP_KEY=OFF","IGNORE_DUP_KEY=ON")},nullableUniqueState.Report) is null,
    "SQL UNIQUE nullable changed duplicate handling rejected");
Check(SqlServerSimpleIndexApply.Prepare(nullableUniquePlan with{TargetFingerprint="different"},nullableUniqueState.Report) is null,
    "SQL UNIQUE nullable stale fingerprint rejected");

static CatalogObject[] MutateIndexColumn(CatalogObject[] objects,string name,Action<JsonObject> change)
{
    var result=objects.ToArray();var table=Array.FindIndex(result,o=>o.Key.Kind==ObjectKind.Table);
    var root=JsonNode.Parse(result[table].Definition)!.AsObject();
    var col=root["columns"]!.AsArray().Single(x=>x?["name"]?.GetValue<string>()==name)!.AsObject();
    change(col);result[table]=result[table] with{Definition=root.ToJsonString()};
    var column=Array.FindIndex(result,o=>o.Key.Kind==ObjectKind.Column&&o.Key.Name==name);
    result[column]=result[column] with{Definition=col.ToJsonString()};return result;
}
// Native GUID metadata passed its independent gate. Exercise the exact reviewed candidate without broadening the old paths.
Action<JsonObject> guidShape=c=>{c["typeName"]="uniqueidentifier";c["max_length"]=16;c["precision"]=0;c["scale"]=0;};
var guidIndexA=MutateIndexColumn(standaloneUnique,"id",guidShape);var guidIndexB=MutateIndexColumn(standaloneUniqueTarget,"id",guidShape);
bool GuidCandidate(CatalogObject[] a,CatalogObject[] b,bool sourceEvidence=true,bool targetEvidence=true,int major=16,string schemaOwner="dbo")=>
    SqlServerSimpleIndexApply.IsGuidCandidate(UniqueSnap(a,sourceEvidence,major,schemaOwner),UniqueSnap(b,targetEvidence,major,schemaOwner),
        a.Single(o=>o.Key.Kind==ObjectKind.Index),a[0],b[0]);
Check(GuidCandidate(guidIndexA,guidIndexB),"SQL GUID candidate admits only observed native NOT NULL ASC shape");
Check(!GuidCandidate(standaloneUnique,standaloneUniqueTarget),"SQL GUID candidate not an alternate integer policy");
Check(SqlServerSimpleIndexApply.IsAutomatic(UniqueSnap(guidIndexA),UniqueSnap(guidIndexB),standaloneUniqueObj,guidIndexA[0],guidIndexB[0]),"SQL GUID exact native ASC shape is a reviewed automatic candidate");
var guidIndexState=State(UniqueSnap(guidIndexA),UniqueSnap(guidIndexB));
var guidIndexPlan=SqlServerAdapter.PlanCatalog(guidIndexState,Selection(guidIndexState.Report,standaloneUniqueObj.Id));
var guidSpec=SqlServerSimpleIndexApply.Prepare(guidIndexPlan,guidIndexState.Report);
Check(guidSpec is not null&&guidSpec.RequireCoverageUnchanged&&guidSpec.Tables.SequenceEqual([guidIndexA[0].Key])&&guidSpec.Expected.Length==2&&
    guidSpec.Sql.Contains("([id] ASC)")&&guidSpec.Sql.Contains("IGNORE_DUP_KEY=OFF")&&!guidSpec.Sql.Contains("ALTER COLUMN")&&
    guidIndexPlan.Script.Contains("native uniqueidentifier UNIQUE")&&guidSpec.Expected.Single(o=>o.Key.Kind==ObjectKind.Index).Definition==standaloneUniqueObj.Definition,
    "SQL GUID exact reviewed native creation, single locked heap and unchanged coverage");
Check(SqlServerSimpleIndexApply.Prepare(guidIndexPlan with{Script=guidIndexPlan.Script.Replace("[id] ASC","[id] DESC")},guidIndexState.Report) is null&&
    SqlServerSimpleIndexApply.Prepare(guidIndexPlan with{Script=guidIndexPlan.Script.Replace("IGNORE_DUP_KEY=OFF","IGNORE_DUP_KEY=ON")},guidIndexState.Report) is null&&
    SqlServerSimpleIndexApply.Prepare(guidIndexPlan with{TargetFingerprint="different"},guidIndexState.Report) is null,
    "SQL GUID altered reviewed order/duplicate flag or stale target fingerprint rejected");
foreach(var alter in new Action<JsonObject>[]{c=>c["is_nullable"]=true,c=>c.Remove("is_nullable"),c=>c["max_length"]=8,c=>c["precision"]=16,c=>c["scale"]=1,c=>c["typeSchema"]="dbo",c=>c["is_rowguidcol"]=true,c=>c["defaultDefinition"]="(newid())",c=>c["has_user_statistics"]=true,c=>c["is_identity"]=true})
{
    var aa=MutateIndexColumn(guidIndexA,"id",alter);var bb=MutateIndexColumn(guidIndexB,"id",alter);
    Check(!GuidCandidate(aa,bb)&&!SqlServerSimpleIndexApply.IsAutomatic(UniqueSnap(aa),UniqueSnap(bb),standaloneUniqueObj,aa[0],bb[0]),"SQL GUID candidate and actual automatic guard reject unknown/unsupported metadata");
}
Check(!GuidCandidate(guidIndexA,guidIndexB,false,true)&&!GuidCandidate(guidIndexA,guidIndexB,true,false)&&
    !GuidCandidate(guidIndexA,guidIndexB,major:17)&&!GuidCandidate(guidIndexA,guidIndexB,schemaOwner:"other"),"SQL GUID candidate requires existing exact native evidence at both endpoints");
Check(!GuidCandidate(guidIndexA,MutateIndexColumn(guidIndexB,"code",guidShape))&&
    !GuidCandidate(MutateIndexColumn(guidIndexA,"code",guidShape),MutateIndexColumn(guidIndexB,"code",guidShape)),"SQL GUID candidate rejects mixed or multiple GUID columns");
var guidDesc=KeyIndexP1("IX_unique]id","id");guidDesc["columns"]!.AsArray()[0]!["is_descending_key"]=true;
Check(!GuidCandidate(MutateIndexColumn(AutoIndexHeap("unique_index",guidDesc),"id",guidShape),guidIndexB),"SQL GUID DESC remains unproven");
var guidMulti=KeyIndexP1("IX_unique]id","id");guidMulti["columns"]!.AsArray().Add(new JsonObject{["name"]="code",["key_ordinal"]=2,["is_descending_key"]=false,["is_included_column"]=false,["partition_ordinal"]=0});
Check(!GuidCandidate(MutateIndexColumn(AutoIndexHeap("unique_index",guidMulti),"id",guidShape),guidIndexB),"SQL GUID compound remains unproven");
var guidOtherA=MutateIndexColumn(AutoIndexHeap("guid_other",KeyIndexP1("IX_guid_other","id")),"id",guidShape);
var guidOtherB=MutateIndexColumn(AutoIndexHeap("guid_other"),"id",guidShape);
var guidOtherObj=guidOtherA.Single(o=>o.Key.Kind==ObjectKind.Index);
var guidMixed=State(UniqueSnap([..guidIndexA,..guidOtherA]),UniqueSnap([..guidIndexB,..guidOtherB]));
Check(SqlServerSimpleIndexApply.Prepare(SqlServerAdapter.PlanCatalog(guidMixed,Selection(guidMixed.Report,standaloneUniqueObj.Id,guidOtherObj.Id)),guidMixed.Report) is null,"SQL GUID still requires a single selected index");
bool NullableUniqueAutomatic(CatalogObject[] a,CatalogObject[] b,bool sourceEvidence=true,bool targetEvidence=true)=>
    SqlServerSimpleIndexApply.IsAutomatic(UniqueSnap(a,sourceEvidence),UniqueSnap(b,targetEvidence),
        a.Single(o=>o.Key.Kind==ObjectKind.Index),a.Single(o=>o.Key.Kind==ObjectKind.Table),b.Single(o=>o.Key.Kind==ObjectKind.Table));
Check(!NullableUniqueAutomatic(nullableUnique,standaloneUniqueTarget,false,true)&&
    !NullableUniqueAutomatic(nullableUnique,standaloneUniqueTarget,true,false),"SQL UNIQUE nullable complete static independence proof required at both endpoints");
foreach(var change in new Action<JsonObject>[]{
    o=>o.Remove("is_nullable"),o=>o["is_nullable"]="true",o=>o["is_nullable"]=null,
    o=>o["defaultDefinition"]="(7)",o=>o["is_computed"]=true,o=>o["typeName"]="bigint",o=>o["has_legacy_default"]=true
})
    Check(!NullableUniqueAutomatic(MutateIndexColumn(nullableUnique,"code",change),MutateIndexColumn(standaloneUniqueTarget,"code",change)),
        "SQL UNIQUE nullable unknown key nullability, non-int/default/computed remains manual");
Check(!NullableUniqueAutomatic(nullableUnique,MutateIndexColumn(standaloneUniqueTarget,"code",x=>x["is_nullable"]=false)),
    "SQL UNIQUE nullable mismatched destination nullability rejected, not changed by CREATE");
var nullableFilter=KeyIndexP1("IX_unique]id","code");nullableFilter["has_filter"]=true;nullableFilter["filter_definition"]="([code] IS NOT NULL)";
var nullableIncl=KeyIndexP1("IX_unique]id","code");nullableIncl["columns"]!.AsArray().Add(new JsonObject{["name"]="id",["key_ordinal"]=0,["is_descending_key"]=false,["is_included_column"]=true,["partition_ordinal"]=0});
var nullableDesc=KeyIndexP1("IX_unique]id","code");nullableDesc["columns"]!.AsArray()[0]!["is_descending_key"]=true;
var nullableMulti=KeyIndexP1("IX_unique]id","code");nullableMulti["columns"]!.AsArray().Add(new JsonObject{["name"]="id",["key_ordinal"]=2,["is_descending_key"]=false,["is_included_column"]=false,["partition_ordinal"]=0});
foreach(var variant in new[]{nullableFilter,nullableIncl,nullableDesc,nullableMulti})
    Check(!NullableUniqueAutomatic(AutoIndexHeap("unique_index",variant),standaloneUniqueTarget),
        "SQL UNIQUE nullable filtered/INCLUDE/DESC/composite variant remains manual");
var uniqueDesc=KeyIndexP1("IX_unique]id","id");uniqueDesc["columns"]!.AsArray()[0]!["is_descending_key"]=true;
var uniqueDescState=State(UniqueSnap(AutoIndexHeap("unique_index",uniqueDesc)),UniqueSnap(standaloneUniqueTarget));
var uniqueDescPlan=SqlServerAdapter.PlanCatalog(uniqueDescState,Selection(uniqueDescState.Report,standaloneUniqueObj.Id));
var uniqueDescSpec=SqlServerSimpleIndexApply.Prepare(uniqueDescPlan,uniqueDescState.Report);
Check(uniqueDescSpec is not null&&uniqueDescSpec.RequireCoverageUnchanged&&uniqueDescSpec.Sql.Contains("([id] DESC)")&&uniqueDescSpec.Sql.Contains("IGNORE_DUP_KEY=OFF"),
    "SQL UNIQUE single NOT NULL DESC preserves observed native key direction");
Check(SqlServerSimpleIndexApply.Prepare(uniqueDescPlan with{Script=uniqueDescPlan.Script.Replace("[id] DESC","[id] ASC")},uniqueDescState.Report) is null,
    "SQL UNIQUE tampered reviewed DESC direction rejected");
foreach(var (kind,length,precision) in new[]{("smallint",2,5),("bigint",8,19)})
{
    Action<JsonObject> native=c=>{c["typeName"]=kind;c["max_length"]=length;c["precision"]=precision;};
    var a=MutateIndexColumn(AutoIndexHeap("unique_index",uniqueDesc),"id",native);var b=MutateIndexColumn(standaloneUniqueTarget,"id",native);
    var state=State(UniqueSnap(a),UniqueSnap(b));var plan=SqlServerAdapter.PlanCatalog(state,Selection(state.Report,standaloneUniqueObj.Id));
    Check(SqlServerSimpleIndexApply.Prepare(plan,state.Report) is { } spec&&spec.Sql.Contains("([id] DESC)"),"SQL UNIQUE native "+kind+" DESC preserved");
}
var uniqueMulti=KeyIndexP1("IX_unique]id","id");uniqueMulti["columns"]!.AsArray().Add(new JsonObject{["name"]="code",["key_ordinal"]=2,["is_descending_key"]=false,["is_included_column"]=false,["partition_ordinal"]=0});
var uniqueMultiState=State(UniqueSnap(AutoIndexHeap("unique_index",uniqueMulti)),UniqueSnap(standaloneUniqueTarget));
Check(SqlServerSimpleIndexApply.Prepare(SqlServerAdapter.PlanCatalog(uniqueMultiState,Selection(uniqueMultiState.Report,standaloneUniqueObj.Id)),uniqueMultiState.Report) is null,"SQL UNIQUE multiple key columns remains manual");
var uniqueIgnore=KeyIndexP1("IX_unique]id","id");uniqueIgnore["ignore_dup_key"]=true;
var uniqueIgnoreState=State(UniqueSnap(AutoIndexHeap("unique_index",uniqueIgnore)),UniqueSnap(standaloneUniqueTarget));
Check(!uniqueIgnoreState.Report.Differences.Single(x=>x.Id==standaloneUniqueObj.Id).ExportSupported,"SQL UNIQUE IGNORE_DUP_KEY ON blocked");
var uniqueOther=AutoIndexHeap("second_unique",KeyIndexP1("IX_unique_other","id"));
var uniqueOtherTarget=AutoIndexHeap("second_unique");
var uniqueMixed=State(UniqueSnap([..standaloneUnique,..uniqueOther]),UniqueSnap([..standaloneUniqueTarget,..uniqueOtherTarget]));
var mixedUniquePlan=SqlServerAdapter.PlanCatalog(uniqueMixed,Selection(uniqueMixed.Report,standaloneUniqueObj.Id,uniqueOther.Single(o=>o.Key.Kind==ObjectKind.Index).Id));
Check(SqlServerSimpleIndexApply.Prepare(mixedUniquePlan,uniqueMixed.Report) is null,"SQL UNIQUE multiple selected indexes remain manual");

// A two-column standalone UNIQUE must prove native ordered distinct int keys,
// both explicitly NOT NULL on both endpoints. No single-column nullable policy
// is inherited by a compound key.
static JsonObject CompositeIndex(string name="IX_compound]id",string first="code",string second="id")
{
    var result=KeyIndexP1(name,first);
    result["columns"]!.AsArray().Add(new JsonObject{["name"]=second,["key_ordinal"]=2,["is_descending_key"]=false,["is_included_column"]=false,["partition_ordinal"]=0});
    return result;
}
var compoundUnique=MutateIndexColumn(AutoIndexHeap("compound_heap",CompositeIndex()),"code",c=>c["is_nullable"]=false);
var compoundTarget=MutateIndexColumn(AutoIndexHeap("compound_heap"),"code",c=>c["is_nullable"]=false);
var compoundIndex=compoundUnique.Single(o=>o.Key.Kind==ObjectKind.Index);
var compoundState=State(UniqueSnap(compoundUnique),UniqueSnap(compoundTarget));
var compoundPlan=SqlServerAdapter.PlanCatalog(compoundState,Selection(compoundState.Report,compoundIndex.Id));
var compoundSpec=SqlServerSimpleIndexApply.Prepare(compoundPlan,compoundState.Report);
Check(compoundSpec is not null&&compoundSpec.RequireCoverageUnchanged&&compoundSpec.Tables.SequenceEqual([compoundTarget[0].Key])&&compoundSpec.Expected.Length==2&&
    compoundSpec.Expected.Single(o=>o.Key.Kind==ObjectKind.Index).Definition==compoundIndex.Definition&&
    compoundSpec.Sql.Contains("CREATE UNIQUE NONCLUSTERED INDEX [IX_compound]]id] ON [dbo].[compound_heap] ([code] ASC, [id] ASC)")&&
    compoundSpec.Sql.Contains("IGNORE_DUP_KEY=OFF")&&!compoundSpec.Sql.Contains("ALTER COLUMN")&&
    compoundPlan.Script.Contains("two-column UNIQUE validates the ordered tuple")&&!compoundPlan.Script.Contains("at most one NULL"),
    "SQL UNIQUE compound exact reviewed order, owner-independent heap, locks and selected catalogue postconditions");
Check(compoundSpec is not null&&JsonNode.DeepEquals(JsonNode.Parse(compoundUnique[0].Definition),JsonNode.Parse(compoundSpec.Expected.Single(o=>o.Key.Kind==ObjectKind.Table).Definition)),
    "SQL UNIQUE compound exact table definition with both nullable flags unchanged");
Check(SqlServerSimpleIndexApply.Prepare(compoundPlan with{Script=compoundPlan.Script.Replace("[code] ASC, [id] ASC","[id] ASC, [code] ASC")},compoundState.Report) is null&&
    SqlServerSimpleIndexApply.Prepare(compoundPlan with{Script=compoundPlan.Script.Replace("IGNORE_DUP_KEY=OFF","IGNORE_DUP_KEY=ON")},compoundState.Report) is null&&
    SqlServerSimpleIndexApply.Prepare(compoundPlan with{TargetFingerprint="different"},compoundState.Report) is null,
    "SQL UNIQUE compound changed ordered SQL, duplicate semantics or fingerprint blocked");
bool CompoundAutomatic(CatalogObject[] a,CatalogObject[] b,bool sourceEvidence=true,bool targetEvidence=true)=>
    SqlServerSimpleIndexApply.IsAutomatic(UniqueSnap(a,sourceEvidence),UniqueSnap(b,targetEvidence),
        a.Single(o=>o.Key.Kind==ObjectKind.Index),a.Single(o=>o.Key.Kind==ObjectKind.Table),b.Single(o=>o.Key.Kind==ObjectKind.Table));
Check(!CompoundAutomatic(compoundUnique,compoundTarget,false,true)&&!CompoundAutomatic(compoundUnique,compoundTarget,true,false),"SQL UNIQUE compound both dependency observations required");
foreach(var change in new Action<JsonObject>[]{c=>c.Remove("is_nullable"),c=>c["is_nullable"]=true,c=>c["is_nullable"]=null,c=>c["is_nullable"]="false",c=>c["typeName"]="bigint",c=>c["defaultDefinition"]="(2)"})
    Check(!CompoundAutomatic(MutateIndexColumn(compoundUnique,"code",change),MutateIndexColumn(compoundTarget,"code",change)),"SQL UNIQUE compound unknown/nullable/non-int/default key stays manual");
Check(!CompoundAutomatic(compoundUnique,MutateIndexColumn(compoundTarget,"code",c=>c["is_nullable"]=true)),"SQL UNIQUE compound target nullability drift rejected");
foreach(var change in new Action<JsonObject>[]{i=>i["columns"]!.AsArray()[1]!["is_descending_key"]=true,i=>i["columns"]!.AsArray()[1]!["key_ordinal"]=3,i=>i["columns"]!.AsArray()[1]!["name"]="code",i=>i["columns"]!.AsArray()[1]!["is_included_column"]=true,i=>i["ignore_dup_key"]=true,i=>i["fill_factor"]=90})
{
    var candidate=CompositeIndex();change(candidate);
    Check(!CompoundAutomatic(MutateIndexColumn(AutoIndexHeap("compound_heap",candidate),"code",c=>c["is_nullable"]=false),compoundTarget),
        "SQL UNIQUE compound direction, ordinal, duplicate key, INCLUDE or options remain manual");
}
var compoundMixed=State(UniqueSnap([..compoundUnique,..standaloneUnique]),UniqueSnap([..compoundTarget,..standaloneUniqueTarget]));
var compoundMixedPlan=SqlServerAdapter.PlanCatalog(compoundMixed,Selection(compoundMixed.Report,compoundIndex.Id,standaloneUniqueObj.Id));
Check(SqlServerSimpleIndexApply.Prepare(compoundMixedPlan,compoundMixed.Report) is null,"SQL UNIQUE compound mixed selection remains manual");
// Ordinary compound table candidate: pure planner only. No synthetic native
// Review is fabricated, and the actual Web path remains dependent on the real
// read-only qualification attached to a server-generated plan.
var ordinaryCompound=ChangeExtended(ExtendedFixture("ordinary_compound",primary:false),"columns","id",c=>{c["identitySeed"]="1";c["identityIncrement"]="1";});
ordinaryCompound=ChangeExtended(ordinaryCompound,"columns","n",c=>{c["is_nullable"]=false;c["defaultDefinition"]="((7))";});
ordinaryCompound=ChangeExtended(ordinaryCompound,"children","DF_one",c=>c["definition"]="((7))");
var ordinaryCompoundKey=ordinaryCompound[0].Key;
CatalogSnapshot OrdinaryCompoundSnapshot(CatalogObject[] objects,bool present)
{
    var snap=ExtendedSnapshot(objects);
    var coverage=snap.CoverageLimits.Append(SqlServerEmptySchemaApply.DboPrincipalEvidence);
    if(present)coverage=coverage.Append(SqlServerSimpleIndexApply.UniqueTableEvidence(ordinaryCompoundKey));
    return CatalogSnapshot.Create(snap.Engine,snap.Objects,coverage);
}
var ordinaryCompoundSource=OrdinaryCompoundSnapshot(ordinaryCompound,true);var ordinaryCompoundTarget=OrdinaryCompoundSnapshot([],false);
var ordinaryCompoundState=DropState(ordinaryCompoundSource,ordinaryCompoundTarget,DropObs("source-instance","10.0.0.2",ordinaryCompoundSource),DropObs("target-instance","10.0.0.3",ordinaryCompoundTarget));
var ordinaryCompoundPlan=SqlServerAdapter.PlanCatalog(ordinaryCompoundState,Selection(ordinaryCompoundState.Report,ordinaryCompoundKey.Id));
var ordinaryCompoundScope=SqlServerCompoundTableCreate.For(ordinaryCompoundPlan);
Check(ordinaryCompoundScope is not null&&ordinaryCompoundScope.Expected.Length==5&&ordinaryCompoundScope.Expected.Select(o=>o.Id).ToHashSet().SetEquals(ordinaryCompound.Select(o=>o.Id))&&
    ordinaryCompoundScope.After.Fingerprint==ordinaryCompoundSource.Fingerprint&&ordinaryCompoundScope.Body.Contains("[id] int IDENTITY(1, 1) NOT NULL",StringComparison.Ordinal)&&
    ordinaryCompoundScope.Body.Contains("[n] int NOT NULL CONSTRAINT [DF_one] DEFAULT ((7)) CONSTRAINT [CK_one] CHECK ([n]>=(0))",StringComparison.Ordinal),"Ordinary compound exact typed statement and catalog closure");
Check(SqlServerCompoundTableCreate.NativeGatePassed&&SqlServerCompoundTableCreate.IsScope(ordinaryCompoundPlan)&&SqlServerCompoundTableCreate.Prepare(ordinaryCompoundPlan,ordinaryCompoundState.Report) is null&&
    SqlServerTableCreateApply.Prepare(ordinaryCompoundPlan,ordinaryCompoundState.Report) is null&&SqlServerNamedCheckTableApply.Prepare(ordinaryCompoundPlan,ordinaryCompoundState.Report) is null,
    "Ordinary compound planner does not imply live review or automatic execution");
// Bounded compound parameters: exercise only the pure ordinary catalog/AST
// planner. No live or fabricated native review is used in these unit checks.
SqlServerCompoundTableCreate.Scope? OrdinaryParameterizedCompound(long seed,long step,int literal,int minimum,string type="int")
{
    var changed=ChangeExtended(ordinaryCompound,"columns","id",c=>{
        c["identitySeed"]=seed.ToString(System.Globalization.CultureInfo.InvariantCulture);c["identityIncrement"]=step.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var shape=SqlServerCompoundIdentity.Shape(type);c["typeName"]=type;c["max_length"]=shape?.Length??4;c["precision"]=shape?.Precision??10;
    });
    var rawDefault=FormattableString.Invariant($"(({literal}))");
    changed=ChangeExtended(changed,"columns","n",c=>c["defaultDefinition"]=rawDefault);
    changed=ChangeExtended(changed,"children","DF_one",c=>c["definition"]=rawDefault);
    changed=ChangeExtended(changed,"children","CK_one",c=>c["definition"]=FormattableString.Invariant($"([n]>=({minimum}))"));
    var source=OrdinaryCompoundSnapshot(changed,true);
    var state=DropState(source,ordinaryCompoundTarget,DropObs("source-instance","10.0.0.2",source),DropObs("target-instance","10.0.0.3",ordinaryCompoundTarget));
    if(state.Report.Differences.Single(d=>d.Id==ordinaryCompoundKey.Id).ExportSupported!=true)return null;
    var plan=SqlServerAdapter.PlanCatalog(state,Selection(state.Report,ordinaryCompoundKey.Id));
    return SqlServerCompoundTableCreate.For(plan);
}
foreach(var sample in new[]{new SqlServerCompoundTableCreate.ParameterValues(3,2,11,5),new SqlServerCompoundTableCreate.ParameterValues(7,4,-3,-9),
    new SqlServerCompoundTableCreate.ParameterValues(1,1,-1_000_000,-1_000_000),new SqlServerCompoundTableCreate.ParameterValues(1_000_000,1_000_000,1_000_000,-1_000_000)})
{
    var scope=OrdinaryParameterizedCompound(sample.Seed,sample.Increment,sample.Default,sample.Minimum);
    Check(sample.Valid&&scope?.Parameters==sample&&scope.Expected.Length==5,"Ordinary bounded compound catalog equals generated literal AST parameters");
}
foreach(var sample in new[]{new SqlServerCompoundTableCreate.ParameterValues(0,1,7,0),new SqlServerCompoundTableCreate.ParameterValues(1,0,7,0),
    new SqlServerCompoundTableCreate.ParameterValues(1_000_001,1,7,0),new SqlServerCompoundTableCreate.ParameterValues(1,1_000_001,7,0),
    new SqlServerCompoundTableCreate.ParameterValues(1,1,1_000_001,0),new SqlServerCompoundTableCreate.ParameterValues(1,1,0,-1_000_001),new SqlServerCompoundTableCreate.ParameterValues(2,3,4,5)})
    Check(!sample.Valid,"Compound outside ordinary numeric bounds or incompatible DEFAULT remains unsupported");
Check(OrdinaryParameterizedCompound(2,3,4,5) is null,"Compound ordinary planner requires DEFAULT compatible with the selected CHECK");
CatalogObject[] VariableFixture(int count)
{
    var items=ExtendedFixture("bg_variable_scope");
    items=ChangeExtended(items,"columns","id",c=>{c["typeName"]="bigint";c["max_length"]=8;c["precision"]=19;c["identitySeed"]="-3";c["identityIncrement"]="2";});
    items=ChangeExtended(items,"columns","n",c=>{c["is_nullable"]=false;c["defaultDefinition"]="((-3))";});
    items=ChangeExtended(items,"children","DF_one",c=>c["definition"]="((-3))");
    items=ChangeExtended(items,"children","CK_one",c=>c["definition"]="([n]>=(-7))");
    var root=JsonNode.Parse(items[0].Definition)!.AsObject();
    var extra=new List<CatalogObject>();
    var table=items[0].Key;
    void AddCol(string name,int ordinal,bool nullable)
    {
        var c=TypedColumn(name,ordinal,nullable);
        foreach(var flag in new[]{"is_ansi_padded","has_legacy_default","has_bound_rule"})c[flag]=false;
        foreach(var field in new[]{"computedDefinition","is_persisted","identitySeed","identityIncrement","identityNotForReplication"})c[field]=null;
        root["columns"]!.AsArray().Add(c.DeepClone());
        extra.Add(new(new(ObjectKind.Column,"dbo",name,table.Name),c.ToJsonString(),true,null,[table.Id]));
    }
    AddCol("code",3,false);
    if(count==5){AddCol("aux",4,true);AddCol("extra",5,false);}
    var uq=KeyP1("UQ_code",false);root["children"]!.AsArray().Add(uq.DeepClone());
    extra.Add(new(new(ObjectKind.Constraint,"dbo","UQ_code",table.Name),uq.ToJsonString(),true,null,[table.Id]));
    var uqIndex=KeyIndexP1("UQ_code","code",uniqueConstraint:true);root["indexes"]!.AsArray().Add(uqIndex.DeepClone());
    extra.Add(new(new(ObjectKind.Index,"dbo","UQ_code",table.Name),uqIndex.ToJsonString(),true,null,[table.Id]));
    var ix=KeyIndexP1("IX_n","n",unique:false);root["indexes"]!.AsArray().Add(ix.DeepClone());
    extra.Add(new(new(ObjectKind.Index,"dbo","IX_n",table.Name),ix.ToJsonString(),true,null,[table.Id]));
    items[0]=items[0] with{Definition=root.ToJsonString()};return [..items,..extra];
}
CatalogSnapshot VariableSnap(CatalogObject[] objects,bool present,string permissions="[]")
{
    var snap=ExtendedSnapshot(objects,permissions:permissions);var coverage=snap.CoverageLimits.Append(SqlServerEmptySchemaApply.DboPrincipalEvidence);
    if(present)coverage=coverage.Append(SqlServerSimpleIndexApply.UniqueTableEvidence(objects[0].Key));
    return CatalogSnapshot.Create(snap.Engine,snap.Objects,coverage);
}
SqlServerAdapter.State VariableState(CatalogObject[] objects,bool sourceEvidence=true,string permissions="[]",bool physical=true)
{
    var a=VariableSnap(objects,sourceEvidence);var b=VariableSnap([],false,permissions);
    return DropState(a,b,physical?DropObs("variable-source","10.0.0.2",a):null,physical?DropObs("variable-target","10.0.0.3",b):null);
}
foreach(var count in new[]{3,5})
{
    var fixture=VariableFixture(count);var state=VariableState(fixture);var id=fixture[0].Id;
    var diff=state.Report.Differences.Single(o=>o.Id==id);
    Check(diff.ExportSupported&&diff.SelectionGranularity==SqlServerVariableTableCreate.DraftLabel&&diff.Components?.Length==fixture.Length-1&&
        state.Report.Rows.Where(r=>r.Key.Parent==fixture[0].Key.Name).All(r=>!r.Selectable),"Variable ordinary table atomic selectable draft with every child closed");
    var plan=SqlServerAdapter.PlanCatalog(state,Selection(state.Report,id));var scope=SqlServerVariableTableCreate.For(plan);
    Check(scope is not null&&scope.Spec.Columns.Length==count&&scope.Expected.Length==fixture.Length&&scope.Commands.Commands.Length==2&&
        scope.Sql.Contains("IDENTITY(-3, 2)")&&scope.Sql.Contains("PRIMARY KEY NONCLUSTERED")&&scope.Sql.Contains("UNIQUE NONCLUSTERED")&&
        scope.Sql.Contains("CREATE NONCLUSTERED INDEX")&&plan.Script.Contains("Application-only review")&&
        SqlServerVariableTableCreate.NativeGatePassed&&SqlServerVariableTableCreate.Prepare(plan,state.Report) is null,
        "Variable exact structural/command closure does not imply fresh native execution review after independent admission");
    var forgedVariable=plan with{Changes=[plan.Changes.Single() with{SelectionGranularity=SqlServerVariableTableCreate.ApplyLabel}]};
    Check(SqlServerVariableTableCreate.IsScope(forgedVariable)&&SqlServerVariableTableCreate.Prepare(forgedVariable,state.Report) is null,
        "Variable forged admitted label cannot fabricate server-held native execution review");
    Check(scope!.After.Fingerprint==state.Report.Source.Fingerprint,"Variable expected native coverage adds only selected independent table marker");
}
var variableFixture=VariableFixture(5);
foreach(var bad in new[]{ChangeExtended(variableFixture,"indexes","IX_n",c=>c["columns"]![0]!["is_descending_key"]=true),
    ChangeExtended(variableFixture,"columns","id",c=>c["identityNotForReplication"]=true),
    ChangeExtended(variableFixture,"children","CK_one",c=>c["definition"]="([n]+(1)>=(0))"),
    ChangeExtended(variableFixture,"",null,c=>c["is_replicated"]=true)})
    Check(VariableState(bad).Report.Differences.Single(d=>d.Id==bad[0].Id).SelectionGranularity!=SqlServerVariableTableCreate.DraftLabel,
        "Variable unsafe index, identity, arithmetic predicate or replication metadata remains outside native candidate");
Check(VariableState(variableFixture,false).Report.Differences.Single(d=>d.Id==variableFixture[0].Id).SelectionGranularity!=SqlServerVariableTableCreate.DraftLabel&&
    VariableState(variableFixture,permissions:"[{\"class_desc\":\"SCHEMA\",\"objectName\":\"dbo\"}]").Report.Differences.Single(d=>d.Id==variableFixture[0].Id).SelectionGranularity!=SqlServerVariableTableCreate.DraftLabel&&
    VariableState(variableFixture,physical:false).Report.Differences.Single(d=>d.Id==variableFixture[0].Id).SelectionGranularity!=SqlServerVariableTableCreate.DraftLabel,
    "Variable requires exact native physical/independence evidence and schema ACL absence");

foreach(var sample in new[]{
    new SqlServerCompoundTableCreate.ParameterValues(0,1,7,0,"tinyint"),
    new SqlServerCompoundTableCreate.ParameterValues(255,1,7,0,"tinyint"),
    new SqlServerCompoundTableCreate.ParameterValues(-7,-2,7,0,"smallint"),
    new SqlServerCompoundTableCreate.ParameterValues(short.MinValue,-1,7,0,"smallint"),
    new SqlServerCompoundTableCreate.ParameterValues(0,-1,7,0),
    new SqlServerCompoundTableCreate.ParameterValues(int.MaxValue,1,7,0),
    new SqlServerCompoundTableCreate.ParameterValues(long.MinValue,1,7,0,"bigint"),
    new SqlServerCompoundTableCreate.ParameterValues(long.MaxValue,-1,7,0,"bigint"),
    new SqlServerCompoundTableCreate.ParameterValues(0,2147483648L,7,0,"bigint"),
    new SqlServerCompoundTableCreate.ParameterValues(0,long.MinValue,7,0,"bigint")})
{
    var scope=OrdinaryParameterizedCompound(sample.Seed,sample.Increment,sample.Default,sample.Minimum,sample.Type);
    Check(sample.ExtendedValid&&!sample.Valid&&scope?.Parameters==sample&&scope.Expected.Length==5&&scope.ExtendedSpecSha256 is {Length:64}&&
        SqlServerCompoundTableCreate.IsScope(scope.Plan)&&SqlServerCompoundTableCreate.IsAdmitted(scope)==SqlServerCompoundTableCreate.ExtendedIdentityGatePassed&&
        SqlServerCompoundTableCreate.NativeGatePassed,
        "Expanded integral identity exact typed catalog/AST projection uses separate admission: "+sample);
}
foreach(var sample in new[]{new SqlServerCompoundTableCreate.ParameterValues(-1,1,7,0,"tinyint"),
    new SqlServerCompoundTableCreate.ParameterValues(256,1,7,0,"tinyint"),
    new SqlServerCompoundTableCreate.ParameterValues(0,-1,7,0,"tinyint"),
    new SqlServerCompoundTableCreate.ParameterValues(32768,1,7,0,"smallint"),
    new SqlServerCompoundTableCreate.ParameterValues(1,-32769,7,0,"smallint"),
    new SqlServerCompoundTableCreate.ParameterValues(2147483648,1,7,0),
    new SqlServerCompoundTableCreate.ParameterValues(1,0,7,0,"bigint"),
    new SqlServerCompoundTableCreate.ParameterValues(1,1,0,1,"bigint"),
    new SqlServerCompoundTableCreate.ParameterValues(1,1,7,0,"decimal")})
{
    Check(!sample.ExtendedValid&&OrdinaryParameterizedCompound(sample.Seed,sample.Increment,sample.Default,sample.Minimum,sample.Type) is null,
        "Invalid type/range/zero step/default never enters expanded identity review: "+sample);
}
Check(SqlServerCompoundIdentity.Canonical("-9223372036854775808")==long.MinValue&&SqlServerCompoundIdentity.Canonical("9223372036854775807")==long.MaxValue&&
    SqlServerCompoundIdentity.Canonical("9223372036854775808") is null&&SqlServerCompoundIdentity.Canonical("-9223372036854775809") is null&&
    SqlServerCompoundIdentity.Canonical("+1") is null&&SqlServerCompoundIdentity.Canonical("01") is null&&SqlServerCompoundIdentity.Canonical("-0") is null&&
    SqlServerCompoundIdentity.Canonical(" 1") is null,"Canonical signed allocator parameters never truncate, wrap, evaluate or normalize numeric text");
SqlServerCompoundIdentity? IdentityAst(string type,string arguments,string suffix="")
{
    using var sql=new StringReader($"CREATE TABLE dbo.bg_identity_ast(id {type} IDENTITY({arguments}){suffix} NOT NULL);");
    var ast=new Microsoft.SqlServer.TransactSql.ScriptDom.TSql160Parser(true).Parse(sql,out var errors);
    return errors.Count==0&&ast is Microsoft.SqlServer.TransactSql.ScriptDom.TSqlScript{Batches:[var batch]}&&
        batch.Statements is [Microsoft.SqlServer.TransactSql.ScriptDom.CreateTableStatement create]&&
        create.Definition.ColumnDefinitions is [var c]?SqlServerCompoundIdentity.FromAst(c):null;
}
Check(IdentityAst("bigint","-9223372036854775808,-1")==new SqlServerCompoundIdentity("bigint",long.MinValue,-1),
    "Typed parser exactly accepts signed bigint minimum without overflow");
foreach(var bad in new[]{("bigint","9223372036854775808,1",""),("bigint","-9223372036854775809,1",""),
    ("bigint","0,-9223372036854775809",""),("int","1.0,1",""),("int","+1,1",""),("int","-0,1",""),
    ("int","1,0",""),("int","1,1"," NOT FOR REPLICATION"),("tinyint","0,-1",""),("smallint","-32769,1",""),("decimal(19,0)","1,1","")})
    Check(IdentityAst(bad.Item1,bad.Item2,bad.Item3) is null,"Typed identity parser rejects noncanonical, range, replication or unsupported type");
var extendedSpecScope=OrdinaryParameterizedCompound(0,-1,7,0)!;
Check(SqlServerCompoundTableCreate.MatchesExtendedSpec(extendedSpecScope)&&
    !SqlServerCompoundTableCreate.MatchesExtendedSpec(extendedSpecScope with{ExtendedSpecSha256=new string('0',64)})&&
    !SqlServerCompoundTableCreate.MatchesExtendedSpec(extendedSpecScope with{Parameters=extendedSpecScope.Parameters with{Increment=-2}})&&
    !SqlServerCompoundTableCreate.MatchesExtendedSpec(extendedSpecScope with{Expected=extendedSpecScope.Expected.RemoveAt(0)}),
    "Expanded common contract digest binds exact type/configuration and selected catalog closure");


// New bigint required DEFAULT draft is deliberately catalog-only and does not
// enter the existing int required writer. Positive native proof is pending.
static CatalogObject[] BigIntRequiredDraftFixture(bool source,string expression="((2147483648.))")
{
    var prior=ExistingDefaultFixture(expression);var parent=prior[0];var table=JsonNode.Parse(parent.Definition)!.AsObject();
    var added=JsonNode.Parse(prior[1].Definition)!.AsObject();added["ordinal"]=2;added["typeName"]="bigint";added["max_length"]=8;added["precision"]=19;added["is_nullable"]=false;
    var seed=(JsonObject)added.DeepClone();seed["name"]="seed";seed["ordinal"]=1;seed["defaultDefinition"]=null;seed["is_nullable"]=false;
    table["columns"]=source?new JsonArray(seed.DeepClone(),added.DeepClone()):new JsonArray(seed.DeepClone());if(!source)table["children"]=null;
    parent=parent with{Definition=table.ToJsonString()};var seedObj=new CatalogObject(new(ObjectKind.Column,"dbo","seed",parent.Key.Name),seed.ToJsonString(),true,null,[parent.Id]);
    return source?[parent,seedObj,prior[1] with{Definition=added.ToJsonString()},prior[^1]]:[parent,seedObj];
}
var bigRequiredSource=BigIntRequiredDraftFixture(true);var bigRequiredTarget=BigIntRequiredDraftFixture(false);
var bigRequiredA=VersionSnap(16,bigRequiredSource);var bigRequiredB=VersionSnap(16,bigRequiredTarget);
var bigRequiredDraft=SqlServerAddRequiredDefaultProposal.AnalyzeBigIntDraft(bigRequiredA,bigRequiredB,bigRequiredSource[2].Key,bigRequiredSource[3].Key);
Check(bigRequiredDraft is {Literal:2147483648L}&&bigRequiredDraft.Sql.Contains(" bigint NOT NULL CONSTRAINT ",StringComparison.Ordinal)&&bigRequiredDraft.Sql.EndsWith(" DEFAULT ((2147483648.));",StringComparison.Ordinal)&&bigRequiredDraft.ExpectedSelected.Length==3,"Ordinary bigint required draft exact typed literal above int range");
Check(SqlServerAddRequiredDefaultProposal.BigIntDraftNativeGatePassed&&SqlServerAddRequiredDefaultProposal.Analyze(bigRequiredA,bigRequiredB,bigRequiredSource[2].Key,bigRequiredSource[3].Key) is null&&
    SqlServerAddRequiredDefaultProposal.AnalyzeReviewed(bigRequiredA,bigRequiredB,bigRequiredSource[2].Key,bigRequiredSource[3].Key) is {ValueType:RequiredDefaultValueType.Int64,Literal:2147483648L},"Bigint review candidate is native-qualified but remains distinct from the int proposal");
Check(SqlServerAddRequiredDefaultApply.GranularityFor(RequiredDefaultValueType.Int32)==SqlServerAddRequiredDefaultApply.Granularity&&
    SqlServerAddRequiredDefaultApply.GranularityFor(RequiredDefaultValueType.Int64)==SqlServerAddRequiredDefaultApply.BigIntGranularity&&
    SqlServerAddRequiredDefaultApply.Granularity!=SqlServerAddRequiredDefaultApply.BigIntGranularity,"Required DEFAULT approval scope binds native value type explicitly");
var bigRequiredBoundary=BigIntRequiredDraftFixture(true,"((9999999999.))");
Check(SqlServerAddRequiredDefaultProposal.AnalyzeBigIntDraft(VersionSnap(16,bigRequiredBoundary),bigRequiredB,bigRequiredBoundary[2].Key,bigRequiredBoundary[3].Key) is {Literal:9999999999L},"Bigint closed catalog draft preserves exact integral canonical boundary");
foreach(var raw in new[]{"((2147483648))","((2147483648.5))","((2147483647.))","((10000000000.))"})
{
    var other=BigIntRequiredDraftFixture(true,raw);
    Check(SqlServerAddRequiredDefaultProposal.AnalyzeBigIntDraft(VersionSnap(16,other),bigRequiredB,other[2].Key,other[3].Key) is null,"Bigint closed draft admits only bounded canonical integral catalog form");
}
// The formerly qualified int metadata path remains exactly its own type,
// literal and typed SQL even when the bigint review candidate is available.
var intRequiredOrdinary=BigIntRequiredDraftFixture(true,"((7))");
var intRequiredColumn=JsonNode.Parse(intRequiredOrdinary[2].Definition)!.AsObject();
intRequiredColumn["typeName"]="int";intRequiredColumn["max_length"]=4;intRequiredColumn["precision"]=10;
var intRequiredTable=JsonNode.Parse(intRequiredOrdinary[0].Definition)!.AsObject();intRequiredTable["columns"]![1]=intRequiredColumn.DeepClone();
intRequiredOrdinary[0]=intRequiredOrdinary[0] with{Definition=intRequiredTable.ToJsonString()};intRequiredOrdinary[2]=intRequiredOrdinary[2] with{Definition=intRequiredColumn.ToJsonString()};
var intRequiredCatalog=VersionSnap(16,intRequiredOrdinary);
var originalIntProposal=SqlServerAddRequiredDefaultProposal.Analyze(intRequiredCatalog,bigRequiredB,intRequiredOrdinary[2].Key,intRequiredOrdinary[3].Key);
var reviewedIntProposal=SqlServerAddRequiredDefaultProposal.AnalyzeReviewed(intRequiredCatalog,bigRequiredB,intRequiredOrdinary[2].Key,intRequiredOrdinary[3].Key);
Check(originalIntProposal is {ValueType:RequiredDefaultValueType.Int32,Literal:7}&&reviewedIntProposal is {ValueType:RequiredDefaultValueType.Int32,Literal:7}&&
    originalIntProposal.Sql==reviewedIntProposal.Sql&&originalIntProposal.ExpectedTarget.Fingerprint==reviewedIntProposal.ExpectedTarget.Fingerprint,"Required int original and reviewed planner preserve exact SQL and catalog");
// Multiple legacy independently valid selections may coexist in a single full report.
// Synthetic native evidence exercises actual promotion/plan binding, not a live DB proof.
static CatalogObject[] RenameLegacyDefaultTable(CatalogObject[] input,string name)
{
    var old=input.Single(o=>o.Key.Kind==ObjectKind.Table).Key;
    var table=old with{Name=name};
    return input.Select(o=>o with{
        Key=o.Key.Kind==ObjectKind.Table?table:o.Key with{Parent=name,Name=o.Key.Kind==ObjectKind.Constraint?"DF_"+name:o.Key.Name},
        Definition=o.Definition.Replace("DF_one","DF_"+name,StringComparison.Ordinal),
        Dependencies=o.Dependencies.Select(d=>d==old.Id?table.Id:d).ToImmutableArray()
    }).ToArray();
}
var defMultiA=RenameLegacyDefaultTable(BigintDefaultFixture("((2))"),"legacy_one");
var defMultiB=RenameLegacyDefaultTable(BigintDefaultFixture("((4))"),"legacy_two");
var defMultiOldA=RenameLegacyDefaultTable(BigintDefaultFixture("((1))"),"legacy_one");
var defMultiOldB=RenameLegacyDefaultTable(BigintDefaultFixture("((3))"),"legacy_two");
var legacyRequired=RenameLegacyDefaultTable(BigIntRequiredDraftFixture(true),"legacy_required");
var legacyRequiredOld=RenameLegacyDefaultTable(BigIntRequiredDraftFixture(false),"legacy_required");
CatalogObject[] LegacyNullable(bool source)
{
    var a=BigIntRequiredDraftFixture(source,"((7))");
    if(source)
    {
        var c=JsonNode.Parse(a[2].Definition)!.AsObject();c["is_nullable"]=true;
        a[2]=a[2] with{Definition=c.ToJsonString()};
        var table=JsonNode.Parse(a[0].Definition)!.AsObject();table["columns"]![1]=c.DeepClone();
        a[0]=a[0] with{Definition=table.ToJsonString()};
    }
    return RenameLegacyDefaultTable(a,"legacy_nullable");
}
var legacyNullable=LegacyNullable(true);
var legacyNullableOld=LegacyNullable(false);
var legacyMultiSrc=VersionSnap(16,[..defMultiA,..defMultiB,..legacyRequired,..legacyNullable]);
var legacyMultiDst=VersionSnap(16,[..defMultiOldA,..defMultiOldB,..legacyRequiredOld,..legacyNullableOld]);
var legacyState=AutoRelaxState(legacyMultiSrc,legacyMultiDst);
foreach(var selected in new[]{defMultiA[^1],defMultiB[^1]})
{
    var evidence=DefaultEvidence(legacyMultiSrc,legacyMultiDst,selected);
    var blocked=SqlServerAdapter.CatalogOnly(legacyMultiSrc,legacyMultiDst,"Server=fixture-src;Database=fixture","Server=fixture-dst;Database=fixture",defaultReview:evidence)
        .Report.Differences.Single(d=>d.Id==selected.Id);
    legacyState=SqlServerAdapter.PromoteObservedDefault(legacyState,blocked,evidence);
}
SqlServerAddNullableDefaultEvidence.Bound LegacyBound(CatalogSnapshot snapshot,CatalogObject[] selected,bool present)
{
    var table=selected[0].Key;var physical=DropObs(present?"source":"target",present?"10.1.1.2":"10.1.1.3",snapshot);
    var obj=physical.Objects[table.Id];
    return new(snapshot,physical,new(obj.ObjectId,table.Schema,table.Name,[new(null,null,null,null,null,null,null)]),
        new(obj.ObjectId,obj.SchemaId,"2026-01-01T00:00:00.000",1,present?2:null,present?601:null,present?"2026-01-01T00:00:00.000":null,
            present?JsonNode.Parse(selected[^1].Definition)!["definition"]!.GetValue<string>():null));
}
var legacyRequiredReview=SqlServerAddRequiredDefaultEvidence.Bind(LegacyBound(legacyMultiSrc,legacyRequired,true),
    LegacyBound(legacyMultiDst,legacyRequired,false),legacyRequired[2].Key,legacyRequired[^1].Key);
var legacyNullableReview=SqlServerAddNullableDefaultEvidence.Bind(LegacyBound(legacyMultiSrc,legacyNullable,true),
    LegacyBound(legacyMultiDst,legacyNullable,false),legacyNullable[2].Key,legacyNullable[^1].Key);
Check(legacyRequiredReview is not null&&legacyNullableReview is not null,"legacy mixed comparison retains exact independent required and nullable native proposals");
legacyState=SqlServerAdapter.PromoteRequiredDefault(legacyState,legacyRequiredReview!);
legacyState=SqlServerAdapter.PromoteAddDefault(legacyState,legacyNullableReview!);
var legacyMixedReport=legacyState.Report;
var legacyFirstPlan=SqlServerAdapter.PlanCatalog(legacyState,Selection(legacyMixedReport,defMultiA[^1].Id));
var legacySecondPlan=SqlServerAdapter.PlanCatalog(legacyState,Selection(legacyMixedReport,defMultiB[^1].Id));
var legacyRequiredPlan=SqlServerAdapter.PlanCatalog(legacyState,Selection(legacyMixedReport,legacyRequired[2].Id));
var legacyNullablePlan=SqlServerAdapter.PlanCatalog(legacyState,Selection(legacyMixedReport,legacyNullable[2].Id));
Check(SqlServerExistingDefaultApply.Prepare(legacyFirstPlan,legacyMixedReport)?.Table==defMultiA[0].Key&&
    SqlServerExistingDefaultApply.Prepare(legacySecondPlan,legacyMixedReport)?.Table==defMultiB[0].Key,
    "legacy actual comparison: two distinct DEFAULT replacements retain selected review after other promotions");
Check(SqlServerAddRequiredDefaultApply.Prepare(legacyRequiredPlan,legacyMixedReport)is not null&&
    SqlServerAddNullableDefaultApply.Prepare(legacyNullablePlan,legacyMixedReport)is not null,
    "legacy actual comparison: required and nullable DEFAULT addition remain independently applicable alongside replacements");
Check(SqlServerExistingDefaultApply.Prepare(legacyFirstPlan,legacyMixedReport with{})is null&&
    SqlServerExistingDefaultApply.Prepare(legacyFirstPlan with{Included=legacySecondPlan.Included},legacyMixedReport)is null&&
    SqlServerAddRequiredDefaultApply.Prepare(legacyNullablePlan,legacyMixedReport)is null,
    "legacy report-copy/cross-selection/operation evidence cannot authorize a writer");
try{_=SqlServerAdapter.PlanCatalog(legacyState,Selection(legacyMixedReport,defMultiA[^1].Id,legacyRequired[2].Id));throw new Exception("Unexpected grouped legacy DEFAULT");}
catch(PlanBlockedException){Check(true,"legacy mixed DEFAULT operations still require one exact selected operation");}
if(AbsDefaultClosedLab.Offline()!=0)return 1;
return 0;
