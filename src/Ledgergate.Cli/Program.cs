using Ledgergate.Core.Audit;

// ledgergate verify <log.jsonl>
// Proves a hash-chained audit log has not been edited, truncated in the middle or reordered.
// Weekend 4 adds checkpoint signature checks (--public-key).

if (args is not ["verify", var path])
{
    Console.Error.WriteLine("usage: ledgergate verify <log.jsonl>");
    return 2;
}

if (!File.Exists(path))
{
    Console.Error.WriteLine($"file not found: {path}");
    return 2;
}

var result = HashChain.Verify(File.ReadLines(path));
if (result.IsValid)
{
    Console.WriteLine($"OK: {result.LinesChecked} lines, last hash {result.LastHash}");
    return 0;
}

Console.Error.WriteLine($"FAILED at line {result.FailedAtLine}: {result.Reason}");
return 1;
