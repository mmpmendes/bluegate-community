using System.Globalization;
using System.Text.RegularExpressions;

namespace DbCompare.PostgreSql;

// Actual native pg_attribute/pg_attrdef tuple revision; pg_attver in
// attoptions is a separate stable token, not the tuple's MVCC revision.
internal sealed record PostgreSqlCatalogTupleRevision(uint Xmin,uint Block,ushort Offset)
{
    private static readonly Regex Tid=new(@"\A\(([0-9]+),([0-9]+)\)\z",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    internal bool Valid=>Xmin>0&&Offset>0&&Block<uint.MaxValue&&Offset<ushort.MaxValue;
    internal bool ChangedFrom(PostgreSqlCatalogTupleRevision? previous)=>previous is {Valid:true}&&Valid&&
        Xmin!=previous.Xmin&&(Block!=previous.Block||Offset!=previous.Offset);
    internal static PostgreSqlCatalogTupleRevision? Parse(string xmin,string ctid)
    {
        if(xmin is null||ctid is null||xmin.Length>10||ctid.Length>20||
            !uint.TryParse(xmin,NumberStyles.None,CultureInfo.InvariantCulture,out var xid)||xid.ToString(CultureInfo.InvariantCulture)!=xmin)return null;
        var m=Tid.Match(ctid);
        if(!m.Success||!uint.TryParse(m.Groups[1].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var block)||
            !ushort.TryParse(m.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var offset)||
            block.ToString(CultureInfo.InvariantCulture)!=m.Groups[1].Value||offset.ToString(CultureInfo.InvariantCulture)!=m.Groups[2].Value)return null;
        var revision=new PostgreSqlCatalogTupleRevision(xid,block,offset);return revision.Valid?revision:null;
    }
}
