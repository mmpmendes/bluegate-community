namespace DbCompare.Data;

// Pure workspace contract. The executor, not request cancellation or local
// cleanup, establishes whether a database transaction is terminal.
internal static class ApplyTerminalReceipt
{
    internal static ApplyOutcome Require(ApplyOutcome? observed)
    {
        if(observed is {State:"committed",Changes:>=0} ||
           observed is {State:"rejected" or "rolled_back" or "unknown",Changes:0})
            return observed;
        return new("unknown",0,"execution_unconfirmed",
            "Execution could not be confirmed. Do not retry; recompare and inspect destination.");
    }
}
