using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Packet.Sdl.TlaCheck;

/// <summary>
/// The accounting check (unfired.txt) for a calibration suite split by
/// <c>--shard K/N</c> (packet-net/ax25sdl#168). Each shard writes the rows it
/// ran and the rows of each machine its runs fired (<c>--fired-out</c>); the
/// check (<c>--accounting DIR</c>) reads every shard's file, requires shards
/// 0 to N-1 each exactly once and every calibration row run exactly once
/// across them, and then checks the union of the rows fired against
/// unfired.txt as a whole run would. A row fired in any shard counts.
/// </summary>
public static class ShardCoverage
{
    /// <summary>The rows of one machine fired by the runs of one shard, by each tool, as the tools record them (no machine prefix).</summary>
    public sealed record MachineFired(List<string> Explorer, List<string> Tlc);

    /// <summary>What one shard ran and fired.</summary>
    public sealed record ShardFired(int K, int N, List<string> Rows, List<string> MdlRows, Dictionary<string, MachineFired> Fired);

    /// <summary>The machines whose accounting the calibration suite checks, with the name the report gives each.</summary>
    public static readonly IReadOnlyList<(string Machine, string Label)> Machines =
    [
        (Coverage.DataLink, "Data Link"),
        (global::Packet.Sdl.Explorer.LinkMultiplexer.Machine, "Link Multiplexer"),
        (MdlCheck.Machine, "Management Data Link"),
    ];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// The union over <paramref name="runs"/> of the rows each tool fired.
    /// The accounting only ever uses the union (<see cref="Coverage.NeverFired"/>),
    /// so a shard's union stands for its runs exactly.
    /// </summary>
    public static MachineFired Union(IEnumerable<(IReadOnlySet<string> Explorer, IReadOnlySet<string> Tlc)> runs)
    {
        var ex = new SortedSet<string>(StringComparer.Ordinal);
        var tlc = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (e, t) in runs)
        {
            ex.UnionWith(e);
            tlc.UnionWith(t);
        }
        return new MachineFired([.. ex], [.. tlc]);
    }

    public static void Write(string path, ShardFired shard)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir is not null) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(shard, Json));
    }

    /// <summary>
    /// Reads every <c>*.json</c> in <paramref name="dir"/> and checks the
    /// shards and the accounting. Fails when no file is found, the files
    /// disagree on N, a shard is missing or repeated, a calibration row is
    /// missing, repeated or unknown, or the accounting does not hold.
    /// </summary>
    public static (bool Ok, string Text) Check(string dir, IReadOnlyList<string> rows, IReadOnlyList<string> mdlRows, string currentDir, string unfiredPath)
    {
        var sb = new StringBuilder();
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList() : [];
        if (files.Count == 0) return (false, $"no shard coverage files (*.json) under {dir}");
        var shards = new List<ShardFired>();
        foreach (var f in files)
        {
            try { shards.Add(JsonSerializer.Deserialize<ShardFired>(File.ReadAllText(f)) ?? throw new JsonException("empty")); }
            catch (JsonException ex) { return (false, $"{f}: not a shard coverage file: {ex.Message}"); }
        }
        var ok = true;
        var ns = shards.Select(s => s.N).Distinct().ToList();
        if (ns.Count != 1)
            return (false, $"the shard files disagree on N: {string.Join(", ", ns.Order())}");
        var n = ns[0];
        var ks = shards.Select(s => s.K).ToList();
        var missing = Enumerable.Range(0, n).Where(k => !ks.Contains(k)).ToList();
        var repeated = ks.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        var outside = ks.Where(k => k < 0 || k >= n).ToList();
        if (missing.Count > 0 || repeated.Count > 0 || outside.Count > 0)
        {
            ok = false;
            if (missing.Count > 0) sb.Append(CultureInfo.InvariantCulture, $"shard(s) missing: {string.Join(", ", missing.Select(k => $"{k}/{n}"))}\n");
            if (repeated.Count > 0) sb.Append(CultureInfo.InvariantCulture, $"shard(s) given more than once: {string.Join(", ", repeated.Select(k => $"{k}/{n}"))}\n");
            if (outside.Count > 0) sb.Append(CultureInfo.InvariantCulture, $"shard(s) out of range: {string.Join(", ", outside.Select(k => $"{k}/{n}"))}\n");
        }
        ok &= Partition("Data Link calibration", rows, shards.Select(s => s.Rows), sb);
        ok &= Partition("MDL calibration", mdlRows, shards.Select(s => s.MdlRows), sb);
        sb.Append(CultureInfo.InvariantCulture, $"Shards: {shards.Count} of {n}, {string.Join(", ", shards.OrderBy(s => s.K).Select(s => $"{s.K}/{n} ran {s.Rows.Count}+{s.MdlRows.Count} rows"))}; {rows.Count} Data Link and {mdlRows.Count} MDL calibration rows in all.\n");
        foreach (var (machine, label) in Machines)
        {
            var ex = new HashSet<string>(StringComparer.Ordinal);
            var tlc = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in shards)
            {
                if (!s.Fired.TryGetValue(machine, out var f)) continue;
                ex.UnionWith(f.Explorer);
                tlc.UnionWith(f.Tlc);
            }
            var (machineOk, text) = Coverage.CheckExpectedUnfired(currentDir, machine, unfiredPath, Coverage.NeverFired(currentDir, machine, [(ex, tlc)]));
            sb.Append(label).Append(", all shards: ").Append(text.TrimEnd()).Append('\n');
            ok &= machineOk;
        }
        return (ok, sb.ToString());
    }

    /// <summary>Every row of <paramref name="expected"/> exactly once across the shards' lists, and no other.</summary>
    private static bool Partition(string what, IReadOnlyList<string> expected, IEnumerable<List<string>> perShard, StringBuilder sb)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in perShard.SelectMany(x => x)) counts[r] = counts.GetValueOrDefault(r) + 1;
        var want = expected.ToHashSet(StringComparer.Ordinal);
        var absent = expected.Where(r => !counts.ContainsKey(r)).ToList();
        var twice = counts.Where(kv => kv.Value > 1).Select(kv => kv.Key).Order(StringComparer.Ordinal).ToList();
        var unknown = counts.Keys.Where(r => !want.Contains(r)).Order(StringComparer.Ordinal).ToList();
        if (absent.Count > 0) sb.Append(CultureInfo.InvariantCulture, $"{what} row(s) no shard ran: {string.Join(", ", absent)}\n");
        if (twice.Count > 0) sb.Append(CultureInfo.InvariantCulture, $"{what} row(s) run by more than one shard: {string.Join(", ", twice)}\n");
        if (unknown.Count > 0) sb.Append(CultureInfo.InvariantCulture, $"{what} row(s) not in the suite: {string.Join(", ", unknown)}\n");
        return absent.Count == 0 && twice.Count == 0 && unknown.Count == 0;
    }
}
