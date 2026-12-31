using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Review model only. No SQL, execution spec or approval capability.
internal static class SqlServerReorderDraft
{
    internal const string PreviewLabel = "SQL Server ordinal rebuild review (non-executable)";
    internal readonly record struct Row(int First, int Second);
    internal sealed record Destination(ObjectKey Table, ObservedSqlDatabase Database, int ObjectId,
        string Fingerprint, int TotalRows, ImmutableArray<Row> Rows, long? ReservedBytes);
    internal sealed record Mapping(string Name, int From, int To)
    {
        internal string Type => "int NOT NULL";
        internal int Read(Row row) => From switch { 1 => row.First, 2 => row.Second, _ => throw new InvalidOperationException() };
    }
    // An explicit, bounded expected-result contract for observed metadata and
    // values. This is not authority or completeness of the permission catalog.
    internal sealed record ObservedPostcondition(ObjectKey Table, ObservedSqlDatabase Database,
        DropPhysicalObject Original, string ExpectedCatalog, string UnselectedPhysical,
        string ExpectedRows, int Count)
    {
        internal string Fingerprint => ModelJson.Hash(ModelJson.Serialize(new {
            Table, Database, Original, ExpectedCatalog, UnselectedPhysical, ExpectedRows, Count
        }));

        internal bool Matches(CatalogSnapshot after, DropObservation observation, ImmutableArray<Row> data)
        {
            if (after.Engine != Engine.SqlServer || after.Fingerprint != ExpectedCatalog ||
                observation.Identity != Database || !observation.DdlSafe || data.IsDefault || data.Length != Count ||
                Digest(data) != ExpectedRows || !observation.Objects.TryGetValue(Table.Id,out var replacement) ||
                replacement.Key != Table || replacement.Type != Original.Type || replacement.SchemaId != Original.SchemaId ||
                replacement.ObjectId <= 0 || replacement.ObjectId == Original.ObjectId ||
                string.IsNullOrWhiteSpace(replacement.Modified) || replacement.ModuleHash != null || replacement.SequenceCurrent != null ||
                observation.Objects.Values.Any(o=>o.ObjectId==Original.ObjectId) ||
                observation.Objects.Values.Count(o=>o.ObjectId==replacement.ObjectId)!=1)
                return false;
            return PhysicalDigest(observation,Table)==UnselectedPhysical;
        }
    }

    internal sealed record Review(ObjectKey Table, Mapping First, Mapping Second, int Rows,
        long? ExistingReservedBytes, string ValuesHash, ObservedPostcondition Postcondition, string ReviewHash, ObservedSqlDatabase SourceDatabase, string OriginalCatalog, DropPhysicalObject SourceObject, string? RecoveryHash=null)
    {
        internal long PayloadBytes => 8L * Rows;
        internal string Preview => $"Pré-visualização não executável. {Table.DisplayName}: " +
            $"ALTER COLUMN não muda a ordem ordinal. {First.Name} {First.Type} (2 → 1), " +
            $"{Second.Name} {Second.Type} (1 → 2). Copiar {Rows} linhas do destino sem conversão. " +
            $"Dados úteis: {PayloadBytes} bytes. Reserva atual: {ExistingReservedBytes?.ToString() ?? "desconhecida"}. " +
            "Espaço adicional e log por estimar. A identidade física muda. Rever consumidores posicionais. " +
            "Inventário observado sem índices, constraints, triggers, referências ou ACL aplicáveis. " +
            (RecoveryHash is null ? "Cópia de recuperação não observada. " :
            "Cópia de recuperação indicada pelo operador: definição e multiconjunto de linhas observados da tabela coincidem. " +
            "Não comprova a origem do backup nem a recuperação integral da base. ") +
            "Exige backup recuperável, janela exclusiva e confirmação específica.";
        internal bool MatchesConsent(string hash, bool backup, bool maintenance, bool confirmRebuild) =>
            backup && maintenance && confirmRebuild && hash == ReviewHash;
        internal Row Map(Row destination) => new(First.Read(destination), Second.Read(destination));
    }

    private static string Digest(ImmutableArray<Row> rows) =>
        ModelJson.Hash(ModelJson.Serialize(rows.OrderBy(x => x.First).ThenBy(x => x.Second).ToArray()));

    internal static string PhysicalDigest(DropObservation observation,ObjectKey table) =>
        ModelJson.Hash(ModelJson.Serialize(observation.Objects.Where(x=>x.Key!=table.Id)
            .OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>new { x.Key, x.Value }).ToArray()));

    private static ObservedPostcondition Expected(CatalogSnapshot source,CatalogSnapshot target,
        DropObservation observation,Destination data,Mapping first,Mapping second)
    {
        var selected = new[] { data.Table, new ObjectKey(ObjectKind.Column,data.Table.Schema,first.Name,data.Table.Name),
            new ObjectKey(ObjectKind.Column,data.Table.Schema,second.Name,data.Table.Name) }.Select(k=>k.Id).ToHashSet(StringComparer.Ordinal);
        // The postcondition differs from the original target only for the three
        // exact reviewed logical objects; coverage and every other object remain.
        var expected = CatalogSnapshot.Create(target.Engine,target.Objects.Where(o=>!selected.Contains(o.Id))
            .Concat(source.Objects.Where(o=>selected.Contains(o.Id))),target.CoverageLimits);
        var mapped = data.Rows.Select(row=>new Row(first.Read(row),second.Read(row))).ToImmutableArray();
        return new(data.Table,data.Database,observation.Objects[data.Table.Id],expected.Fingerprint,
            PhysicalDigest(observation,data.Table),Digest(mapped),data.TotalRows);
    }

    internal static JsonObject? Heap(CatalogSnapshot catalog, ObjectKey table)
    {
        if (catalog.Engine != Engine.SqlServer ||
            !catalog.CoverageLimits.Contains("SQL Server catalog major version: 16") ||
            !catalog.CoverageLimits.Contains(SqlServerSimpleIndexApply.UniqueTableEvidence(table)) ||
            !SqlServerNullabilityExport.Independent(catalog, table)) return null;
        var schema = catalog.Objects.Single(o => o.Key == new ObjectKey(ObjectKind.Schema, "dbo", "dbo"));
        var heap = catalog.Objects.Single(o => o.Key == table);
        var root = JsonNode.Parse(heap.Definition)!.AsObject();
        if (!SqlServerNullabilityExport.DboSchema(schema) || !SqlServerNullabilityExport.OrdinaryTable(heap, root) ||
            !root.ContainsKey("explicitOwner") || root["explicitOwner"] != null ||
            root["columns"] is not JsonArray { Count: 2 } columns) return null;
        var children = catalog.Objects.Where(o => o.Key.Schema == table.Schema && o.Key.Parent == table.Name).ToArray();
        if (children.Length != 2) return null;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < 2; i++)
        {
            var c = columns[i]!.AsObject();
            var name = c["name"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name) || c["ordinal"]?.GetValue<int>() != i + 1 ||
                c["typeName"]?.GetValue<string>() != "int" || c["max_length"]?.GetValue<int>() != 4 ||
                c["precision"]?.GetValue<int>() != 10 || c["scale"]?.GetValue<int>() != 0 ||
                c["is_nullable"]?.GetValue<bool>() != false || !c.ContainsKey("collation_name") || c["collation_name"] != null)
                return null;
            var child = children.Single(o => o.Key == new ObjectKey(ObjectKind.Column, table.Schema, name, table.Name));
            if (!child.Supported || !child.Dependencies.SequenceEqual([table.Id]) ||
                !JsonNode.DeepEquals(c, JsonNode.Parse(child.Definition))) return null;
        }
        return root;
    }

    internal static Review? Plan(CatalogSnapshot source, CatalogSnapshot target, DropObservation from,
        DropObservation to, SelectionRequest request, Destination data)
    {
        var table = data.Table;
        if (table.Kind != ObjectKind.Table || table.Schema != "dbo" || table.Parent != null ||
            request.ObjectIds is not [var id] || id != table.Id || request.IncludeDependencies || request.AllowDestructive ||
            request.SourceFingerprint != source.Fingerprint || request.TargetFingerprint != target.Fingerprint ||
            data.Fingerprint != target.Fingerprint || data.Rows.IsDefault || data.TotalRows != data.Rows.Length ||
            data.TotalRows > 10000 || data.ReservedBytes < 0 || from.Identity is not {} a || to.Identity is not {} b ||
            request.SourceEndpoint != new EndpointIdentity(a.Server,a.Database) ||
            request.TargetEndpoint != new EndpointIdentity(b.Server,b.Database) || data.Database != b ||
            SqlServerDropExport.RelaxationGuard(source,target,from,to,table) is null ||
            from.Objects[id].Key != table || to.Objects[id].Key != table || data.ObjectId != to.Objects[id].ObjectId)
            return null;
        var mappings = Candidate(source,target,from,to,table);
        if (mappings is not { } m) return null;
        var values = Digest(data.Rows);
        var first = m.First; var second = m.Second;
        var postcondition = Expected(source,target,to,data,first,second);
        var hash = ModelJson.Hash(ModelJson.Serialize(new {
            operation = "sql2022-rebuild-ordinal-v1", request, a, b, sourceObject = from.Objects[id],
            targetObject = to.Objects[id], first, second, data.ReservedBytes, data.TotalRows, values,
            observedPostcondition = postcondition.Fingerprint
        }));
        return new(table,first,second,data.TotalRows,data.ReservedBytes,values,postcondition,hash,a,target.Fingerprint,from.Objects[id]);
    }

    // The comparison may identify an ordinary reorder candidate without reading
    // any rows. Only the explicit selection requests the bounded observation.
    internal static (Mapping First, Mapping Second)? Candidate(CatalogSnapshot source, CatalogSnapshot target,
        DropObservation? from, DropObservation? to, ObjectKey table)
    {
        if (table.Kind != ObjectKind.Table || table.Schema != "dbo" || table.Parent != null ||
            SqlServerDropExport.RelaxationGuard(source,target,from,to,table) is null ||
            from!.Objects[table.Id].Key != table || to!.Objects[table.Id].Key != table) return null;
        try
        {
            var desired = Heap(source,table);
            var current = Heap(target,table);
            if (desired is null || current is null) return null;
            var old = current["columns"]!.AsArray();
            var reordered = new JsonArray(old[1]!.DeepClone(), old[0]!.DeepClone());
            reordered[0]!["ordinal"] = 1;
            reordered[1]!["ordinal"] = 2;
            current["columns"] = reordered;
            if (!JsonNode.DeepEquals(current, desired)) return null;
            return (new Mapping(reordered[0]!["name"]!.GetValue<string>(),2,1),
                new Mapping(reordered[1]!["name"]!.GetValue<string>(),1,2));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or NullReferenceException or FormatException)
        { return null; }
    }

    // Only relevant selected-table evidence. Matching a separate user-supplied
    // copy does not establish backup provenance or complete database recovery.
    internal static bool RecoveryScope(CatalogSnapshot target,DropObservation sourceObservation,DropObservation targetObservation,
        CatalogSnapshot recovery,DropObservation recovered,ObjectKey table)
    {
        if(!sourceObservation.DdlSafe||!targetObservation.DdlSafe||!SqlServerDropExport.Distinct(sourceObservation.Identity,targetObservation.Identity)||
           !SqlServerDropExport.Distinct(sourceObservation.Identity,recovered.Identity)||
           !SqlServerDropExport.Distinct(targetObservation.Identity,recovered.Identity)||!recovered.DdlSafe||
           !recovered.Objects.TryGetValue(table.Id,out var native)||native.Key!=table||native.Type!="U"||
           native.ObjectId<=0||native.SchemaId<=0||string.IsNullOrWhiteSpace(native.Modified))return false;
        try
        {
            var current=Heap(target,table); var copy=Heap(recovery,table);
            var schemaKey=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
            return current is not null&&copy is not null&&JsonNode.DeepEquals(current,copy)&&
                JsonNode.DeepEquals(JsonNode.Parse(target.Objects.Single(o=>o.Key==schemaKey).Definition),
                    JsonNode.Parse(recovery.Objects.Single(o=>o.Key==schemaKey).Definition));
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or NullReferenceException)
        {return false;}
    }

    internal static Review? BindRecovery(Review review,CatalogSnapshot target,DropObservation sourceObservation,DropObservation targetObservation,
        CatalogSnapshot recovery,DropObservation recovered,ImmutableArray<Row> rows)
    {
        if(review.RecoveryHash is not null||rows.IsDefault||rows.Length!=review.Rows||Digest(rows)!=review.ValuesHash||
           target.Fingerprint!=review.OriginalCatalog||sourceObservation.Identity!=review.SourceDatabase||
           targetObservation.Identity!=review.Postcondition.Database||
           !targetObservation.Objects.TryGetValue(review.Table.Id,out var original)||original!=review.Postcondition.Original||
           !RecoveryScope(target,sourceObservation,targetObservation,recovery,recovered,review.Table))return null;
        // Do not export the address, database name, user, raw values or connection string.
        // This opaque digest binds the independent physical observation and selected table.
        var recoveryHash=ModelJson.Hash(ModelJson.Serialize(new {
            operation="sql2022-reorder-recovery-observed-v1",review=review.ReviewHash,
            database=recovered.Identity,table=recovered.Objects[review.Table.Id],catalog=recovery.Fingerprint,values=Digest(rows),count=rows.Length
        }));
        return review with { RecoveryHash=recoveryHash, ReviewHash=ModelJson.Hash(ModelJson.Serialize(new{review=review.ReviewHash,recoveryHash})) };
    }

    internal static ExportPlan PreviewPlan(ComparisonReport report, SelectionRequest request, Review review)
    {
        var included = Planning.CloseSelection(report,request);
        if (included is not [var id] || id != review.Table.Id || request.ObjectIds.Length != 1 ||
            request.IncludeDependencies || request.AllowDestructive ||
            !report.Differences.Any(d=>d.Id==id&&d.SelectionGranularity==PreviewLabel))
            throw new PlanBlockedException("reorder_scope","Select exactly one ordinary table reorder for review, without destructive or dependency options.");
        // All text is comments, including hostile-looking legal SQL identifiers
        // and line breaks. Neither commands nor individual row values are exported.
        var safe = review.Preview.Replace("\r","\\r",StringComparison.Ordinal).Replace("\n","\\n",StringComparison.Ordinal);
        var script = "-- Bluegate ordinal rebuild review only; not executable.\n-- " + safe +
            "\n-- Review fingerprint: " + review.ReviewHash + "\n-- Expected observed postcondition fingerprint: " + review.Postcondition.Fingerprint + "\n" +
            (review.RecoveryHash is {} recovery ? "-- Observed recovery copy fingerprint: " + recovery + "\n" : "");
        return Planning.CreatePlan(report,request,included,script,[
            "Revisão de reconstrução apenas: nenhuma alteração ou comando de reconstrução é autorizado.",
            "A leitura é limitada aos pares observados no destino (10 000 linhas); não comprova a elegibilidade de escrita.",
            review.RecoveryHash is null ? "Não foi observada uma cópia de recuperação independente." :
            "A cópia indicada pelo operador coincide para a tabela revista e os pares observados, não certifica a origem do backup ou toda a base.",
            "O espaço, log, backup recuperável e integridade transacional da operação completa ainda não estão qualificados."]);
    }

    internal static bool PreservesRows(Review review, ImmutableArray<Row> before, ImmutableArray<Row> after)
    {
        if (before.IsDefault || after.IsDefault || before.Length != review.Rows || after.Length != review.Rows ||
            Digest(before) != review.ValuesHash) return false;
        var counts = before.Select(review.Map).CountBy(x => x).ToDictionary();
        foreach (var row in after)
            if (!counts.TryGetValue(row, out int count) || count == 0) return false;
            else counts[row] = count - 1;
        return true;
    }
}
