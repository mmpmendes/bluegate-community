using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DbCompare.Core;
using Microsoft.Data.Sqlite;

namespace DbCompare.Data;
internal sealed class RowStore : IDisposable
{
    internal static readonly JsonSerializerOptions Compact=new(ModelJson.Options){WriteIndented=false};
    internal const string SpoolName="rows.sqlite",ManifestName="manifest.json";
    private readonly SqliteConnection connection;
    private readonly bool writing;
    private SqliteTransaction? batch;
    private SqliteCommand? insertRow,insertCell;
    private int pending;
    private long pendingBytes;
    private readonly string? path;
    private readonly long diskReserve;
    private RowStore(SqliteConnection connection,bool writing,string? path=null,long diskReserve=0)
    {this.connection=connection;this.writing=writing;this.path=path;this.diskReserve=diskReserve;}
    internal static long AvailableBytes(string path)
    {
        // Unix statvfs via DriveInfo on the actual directory/mount; fall back
        // to the longest matching mounted root if the runtime requires one.
        var full=Path.GetFullPath(path);
        try{return new DriveInfo(full).AvailableFreeSpace;}
        catch(ArgumentException)
        {
            var drive=DriveInfo.GetDrives().Where(d=>d.IsReady&&(full==d.RootDirectory.FullName||full.StartsWith(d.RootDirectory.FullName.EndsWith(Path.DirectorySeparatorChar)?d.RootDirectory.FullName:d.RootDirectory.FullName+Path.DirectorySeparatorChar,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)))
                .OrderByDescending(d=>d.RootDirectory.FullName.Length).FirstOrDefault();
            return drive?.AvailableFreeSpace??throw new PlanBlockedException("disk_headroom","Cannot determine free storage for comparison spool");
        }
    }
    private void CheckReserve()
    {
        if(path is not null&&AvailableBytes(Path.GetDirectoryName(path)!)<diskReserve)
            throw new PlanBlockedException("disk_headroom","Storage reserve reached; unfinished comparison removed");
    }
    public static void PrivateFile(string path,string content)
    {
        var opt=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None};
        if(!OperatingSystem.IsWindows())opt.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
        using var file=new FileStream(path,opt);using var writer=new StreamWriter(file,new UTF8Encoding(false));writer.Write(content);
    }
    public static RowStore Create(string dir,long maxSpoolBytes,long diskReserve)
    {
        var path=Path.Combine(dir,SpoolName);PrivateFile(path,"");
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadWrite,Pooling=false,Cache=SqliteCacheMode.Private}.ConnectionString);
        c.Open();var store=new RowStore(c,true,path,diskReserve);
        using var cmd=c.CreateCommand();
        cmd.CommandText="PRAGMA page_size";var pageSize=Convert.ToInt64(cmd.ExecuteScalar());
        cmd.CommandText="PRAGMA max_page_count="+Math.Max(1,maxSpoolBytes/pageSize).ToString(System.Globalization.CultureInfo.InvariantCulture);
        cmd.ExecuteScalar();
        cmd.CommandText="""
PRAGMA journal_mode=DELETE;
PRAGMA synchronous=NORMAL;
PRAGMA cache_size=-16384;
PRAGMA temp_store=FILE;
PRAGMA user_version=2;
CREATE TABLE aligned(ordinal INTEGER PRIMARY KEY, id BLOB NOT NULL UNIQUE, state INTEGER NOT NULL,
 source_values TEXT, target_values TEXT, selectable INTEGER NOT NULL, reason TEXT);
CREATE INDEX aligned_state_ordinal ON aligned(state,ordinal);
CREATE INDEX aligned_differences_ordinal ON aligned(ordinal) WHERE state<>0;
CREATE TABLE changes(id BLOB PRIMARY KEY, row_id BLOB NOT NULL, column_name TEXT NOT NULL);
""";cmd.ExecuteNonQuery();
        store.StartBatch();
        return store;
    }
    private void StartBatch()
    {
        batch=connection.BeginTransaction();
        if(insertRow is null)
        {
            insertRow=connection.CreateCommand();insertRow.CommandText="INSERT INTO aligned VALUES ($ordinal,$id,$state,$source,$target,$selectable,$reason)";
            insertRow.Parameters.Add("$ordinal",SqliteType.Integer);insertRow.Parameters.Add("$id",SqliteType.Blob);insertRow.Parameters.Add("$state",SqliteType.Integer);insertRow.Parameters.Add("$source",SqliteType.Text);insertRow.Parameters.Add("$target",SqliteType.Text);insertRow.Parameters.Add("$selectable",SqliteType.Integer);insertRow.Parameters.Add("$reason",SqliteType.Text);
            insertCell=connection.CreateCommand();insertCell.CommandText="INSERT INTO changes VALUES ($id,$row,$column)";
            insertCell.Parameters.Add("$id",SqliteType.Blob);insertCell.Parameters.Add("$row",SqliteType.Blob);insertCell.Parameters.Add("$column",SqliteType.Text);
        }
        insertRow.Transaction=batch;insertCell!.Transaction=batch;
    }
    public void Add(AlignedDataRow row,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var cmd=insertRow!;var rowId=IdBytes(row.Id,"row:");cmd.Parameters[0].Value=row.Ordinal;cmd.Parameters[1].Value=rowId;cmd.Parameters[2].Value=(int)row.State;
        // The manifest owns column types/order/key schema. Store just value arrays,
        // never repeat per-cell property names or key values. Equal target rows are
        // reconstructed exactly from the source values.
        var source=row.Source is null?null:JsonSerializer.Serialize(row.Source.Cells.Select(c=>c.Value).ToArray(),Compact);
        var target=row.Target is null||row.State==AlignmentState.Equal?null:JsonSerializer.Serialize(row.Target.Cells.Select(c=>c.Value).ToArray(),Compact);
        cmd.Parameters[3].Value=(object?)source??DBNull.Value;cmd.Parameters[4].Value=(object?)target??DBNull.Value;
        pendingBytes+=(source is null?0:Encoding.UTF8.GetByteCount(source))+(target is null?0:Encoding.UTF8.GetByteCount(target))+128;
        cmd.Parameters[5].Value=row.RowSelectable?1:0;cmd.Parameters[6].Value=(object?)row.UnsupportedReason??DBNull.Value;cmd.ExecuteNonQuery();
        foreach(var change in row.Changes)
        {
            var c=insertCell!;c.Parameters[0].Value=IdBytes(change.Id,"cell:");c.Parameters[1].Value=rowId;c.Parameters[2].Value=change.Column;c.ExecuteNonQuery();
        }
        if(++pending>=2048||pendingBytes>=8L*1024*1024){batch!.Commit();batch.Dispose();pending=0;pendingBytes=0;CheckReserve();StartBatch();}
    }
    public void Complete(){if(!writing)throw new InvalidOperationException();batch!.Commit();batch.Dispose();batch=null;CheckReserve();}
    public static string Sha(string path)
    {using var file=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();}
    public static (DataManifest Manifest,RowStore Store) Open(string job,bool verifyHash)
    {
        var manifestPath=Path.Combine(job,ManifestName);var spool=Path.Combine(job,SpoolName);
        if(!File.Exists(manifestPath)||!File.Exists(spool))throw new PlanBlockedException("incomplete_job","Completed data job required");
        var manifest=JsonSerializer.Deserialize<DataManifest>(File.ReadAllText(manifestPath),ModelJson.Options)??throw new PlanBlockedException("invalid_manifest","Invalid data manifest");
        if(new FileInfo(spool).Length!=manifest.Metrics.SpoolBytes||verifyHash&&Sha(spool)!=manifest.SpoolSha256)throw new PlanBlockedException("spool_changed","Stored comparison changed since generation");
        if(manifest.SpoolFormat!="compact-values-v2")throw new PlanBlockedException("spool_format","Recompare using the current spool format");
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=spool,Mode=SqliteOpenMode.ReadOnly,Pooling=false,Cache=SqliteCacheMode.Private}.ConnectionString);
        c.Open();using(var q=c.CreateCommand()){q.CommandText="PRAGMA user_version";if(Convert.ToInt32(q.ExecuteScalar())!=2){c.Dispose();throw new PlanBlockedException("spool_format","Recompare using the current spool format");}}
        return (manifest,new(c,false));
    }
    public DataPage Page(DataManifest manifest,AlignmentFilter filter,long after,int limit)
    {
        if(after<0||limit<1||limit>1000)throw new PlanBlockedException("invalid_page","Cursor must be nonnegative and page limit 1–1000");
        var filterSql=filter switch{AlignmentFilter.Equal=>" AND state=0",AlignmentFilter.Different=>" AND state<>0",_=>""};
        using var cmd=connection.CreateCommand();
        cmd.CommandText="SELECT ordinal,id,state,source_values,target_values,selectable,reason FROM aligned WHERE ordinal>$after"+filterSql+" ORDER BY ordinal LIMIT $limit";
        cmd.Parameters.AddWithValue("$after",after);cmd.Parameters.AddWithValue("$limit",limit+1);
        using var r=cmd.ExecuteReader();var rows=ImmutableArray.CreateBuilder<AlignedDataRow>();long pageBytes=0;var more=false;
        while(r.Read())
        {
            if(rows.Count>=limit){more=true;break;}
            var row=Decode(manifest,r);
            // Bound emitted JSON size too, including duplicated equal sides and
            // changed-cell details, not just row count. One row is itself capped.
            var encodedBytes=Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(row,Compact));
            if(pageBytes+encodedBytes>32L*1024*1024&&rows.Count>0){more=true;break;}
            rows.Add(row);pageBytes+=encodedBytes;
        }
        return new(filter,after,limit,rows.ToImmutable(),more?rows[^1].Ordinal:null,manifest.Counts);
    }
    public (AlignedDataRow Row,string? SelectedColumn) Resolve(DataManifest manifest,string id)
    {
        using var cmd=connection.CreateCommand();
        var byRow=id.StartsWith("row:",StringComparison.Ordinal);var byCell=id.StartsWith("cell:",StringComparison.Ordinal);
        if(!byRow&&!byCell)throw new PlanBlockedException("unknown_difference","Unknown data difference identity");
        cmd.CommandText=byRow?"SELECT ordinal,id,state,source_values,target_values,selectable,reason,NULL FROM aligned WHERE id=$id":
            "SELECT a.ordinal,a.id,a.state,a.source_values,a.target_values,a.selectable,a.reason,c.column_name FROM changes c JOIN aligned a ON a.id=c.row_id WHERE c.id=$id";
        cmd.Parameters.Add("$id",SqliteType.Blob).Value=IdBytes(id,byRow?"row:":"cell:");
        using var reader=cmd.ExecuteReader();
        if(!reader.Read())throw new PlanBlockedException("unknown_difference","Unknown data difference ID");
        return(Decode(manifest,reader),reader.IsDBNull(7)?null:reader.GetString(7));
    }
    private static byte[] IdBytes(string id,string prefix)
    {
        if(!id.StartsWith(prefix,StringComparison.Ordinal)||id.Length!=prefix.Length+64)throw new PlanBlockedException("unknown_difference","Invalid data difference identity");
        try{return Convert.FromHexString(id[prefix.Length..]);}
        catch(FormatException){throw new PlanBlockedException("unknown_difference","Invalid data difference identity");}
    }
    private static AlignedDataRow Decode(DataManifest manifest,SqliteDataReader reader)
    {
        var ordinal=reader.GetInt64(0);var id="row:"+Convert.ToHexString((byte[])reader.GetValue(1)).ToLowerInvariant();var state=(AlignmentState)reader.GetInt32(2);
        DataRow? Side(int index,TableShape shape)
        {
            if(reader.IsDBNull(index))return null;
            var raw=JsonSerializer.Deserialize<string?[]>(reader.GetString(index),Compact)??throw new InvalidOperationException("Invalid stored values");
            if(raw.Length!=shape.Columns.Length)throw new PlanBlockedException("spool_row_invalid","Stored row shape differs from manifest");
            var cells=raw.Select((v,i)=>new Cell(shape.Columns[i].Kind,v)).ToImmutableArray();
            var key=manifest.Key.Select(k=>cells[shape.Columns.FindIndex(c=>c.Name==k)]).ToImmutableArray();
            return new(key,cells);
        }
        var a=Side(3,manifest.Source);var b=state==AlignmentState.Equal?a:Side(4,manifest.Target);
        var effective=manifest.Source with{HasTriggers=manifest.Source.HasTriggers||manifest.Target.HasTriggers,SpecialTable=manifest.Source.SpecialTable||manifest.Target.SpecialTable};
        var row=DataRules.Align(effective,ordinal,a,b);
        if(row.Id!=id||row.State!=state||row.RowSelectable!=(reader.GetInt32(5)!=0)||row.UnsupportedReason!=(reader.IsDBNull(6)?null:reader.GetString(6)))
            throw new PlanBlockedException("spool_row_invalid","Stored row metadata is inconsistent with its compact values");
        return row;
    }
    public void Dispose()
    {insertRow?.Dispose();insertCell?.Dispose();batch?.Dispose();connection.Dispose();}
}
