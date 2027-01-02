using DbCompare.Core;
using S=DbCompare.SqlServer.SqlServerWideningStatistics;

namespace DbCompare.SqlServer;

// Closed additional-fill proof. An ordinary two-column independent heap may
// initially be statistics-free, or have exactly one native automatic
// statistic on the selected ordinal. The engine can create it at UPDATE
// and invalidate it at ALTER; rollback can retain only the same witnessed
// automatic statistic. All other inventories are rejected, not normalized.
internal static class SqlServerAdditionalFillStatistics
{
    internal static bool Valid(S.Observation? o,ObjectKey table,ObjectKey col)=>
        table.Kind==ObjectKind.Table&&col.Kind==ObjectKind.Column&&col.Parent==table.Name&&col.Schema==table.Schema&&
        (S.Empty(o,table)||o is {ObjectId:>0}&&o.Schema==table.Schema&&o.Table==table.Name&&!o.Rows.IsDefault&&o.Rows is [{StatisticsId:>0,StatisticsName:{Length:>0},
            AutoCreated:true,UserCreated:false,StatisticsColumnId:1,ColumnId:2,NoRecompute:false,HasFilter:false,IndexBacked:false} row]&&row.ColumnName==col.Name);
    internal static bool Same(S.Observation? a,S.Observation? b,ObjectKey table,ObjectKey col)=>
        Valid(a,table,col)&&Valid(b,table,col)&&a!.ObjectId==b!.ObjectId&&a.Rows.SequenceEqual(b.Rows);
    internal static bool Updated(S.Observation? a,S.Observation? b,ObjectKey table,ObjectKey col)=>
        Same(a,b,table,col)||Valid(a,table,col)&&Valid(b,table,col)&&a!.ObjectId==b!.ObjectId&&S.Empty(a,table)&&!S.Empty(b,table);
    internal static bool Tightened(S.Observation? a,S.Observation? b,ObjectKey table,ObjectKey col)=>
        Same(a,b,table,col)||Valid(a,table,col)&&Valid(b,table,col)&&a!.ObjectId==b!.ObjectId&&!S.Empty(a,table)&&S.Empty(b,table);
    internal static bool RolledBack(S.Observation? a,S.Observation? updated,S.Observation? b,ObjectKey table,ObjectKey col)=>
        Updated(a,updated,table,col)&&Updated(a,b,table,col)&&(Same(a,b,table,col)||Same(updated,b,table,col));
}
