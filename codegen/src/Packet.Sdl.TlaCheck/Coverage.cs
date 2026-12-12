using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Packet.Sdl.TlaCheck;

/// <summary>
/// Arm coverage: which rows of one machine's current tables the compared runs
/// ever fired. Both tools record a transition as "State/id" and a subroutine
/// path as "Subroutine:id"; coverage keys carry the machine in front,
/// "machine:State/id" and "machine:Subroutine:id" (for instance
/// <c>data_link:Connected/t02_dl_data_request</c>), so rows of different
/// machines with the same state name (the Management Data Link, the
/// Reassembler and the Simplex physical layer all have <c>Ready</c>) cannot
/// collide. An arm no scenario fires is an arm neither checker says anything
/// about.
/// </summary>
public static class Coverage
{
    /// <summary>The machine the calibration suite runs.</summary>
    public const string DataLink = "data_link";

    private sealed record Arm(string Key, string Where, string Input);

    /// <summary>The coverage key of <paramref name="row"/> (a key as the tools record it) in <paramref name="machine"/>.</summary>
    public static string Key(string machine, string row) => machine + ":" + row;

    /// <summary>A key with its machine prefix removed, as the tools record it.</summary>
    private static string Row(string machine, string key) => key[(machine.Length + 1)..];

    /// <summary>The runs' fired keys, which the tools record without a machine, as coverage keys of <paramref name="machine"/>.</summary>
    private static HashSet<string> Fired(string machine, IEnumerable<string> rows) =>
        rows.Select(r => Key(machine, r)).ToHashSet(StringComparer.Ordinal);

    private static List<Arm> Inventory(string jsonDir, string machine)
    {
        var arms = new List<Arm>();
        using var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(jsonDir, "index.json")));
        foreach (var entry in index.RootElement.GetProperty("pages").EnumerateArray())
        {
            if (entry.GetProperty("machine").GetString() != machine) continue;
            using var page = JsonDocument.Parse(File.ReadAllText(Path.Combine(jsonDir, entry.GetProperty("file").GetString()!)));
            var root = page.RootElement;
            if (root.GetProperty("kind").GetString() == "state")
            {
                var st = root.GetProperty("state").GetString()!;
                foreach (var t in root.GetProperty("transitions").EnumerateArray())
                    arms.Add(new Arm(Key(machine, st + "/" + t.GetProperty("id").GetString()), st, t.GetProperty("on").GetString()!));
            }
            else
            {
                foreach (var sub in root.GetProperty("subroutines").EnumerateArray())
                {
                    var name = sub.GetProperty("name").GetString()!;
                    foreach (var p in sub.GetProperty("paths").EnumerateArray())
                        arms.Add(new Arm(Key(machine, name + ":" + p.GetProperty("id").GetString()), "subroutine " + name, ""));
                }
            }
        }
        return arms;
    }

    /// <summary>The coverage keys of <paramref name="machine"/>'s rows neither tool fired across the runs.</summary>
    public static IReadOnlyList<string> NeverFired(string currentDir, string machine, IReadOnlyList<(IReadOnlySet<string> Explorer, IReadOnlySet<string> Tlc)> runs)
    {
        var ex = Fired(machine, runs.SelectMany(r => r.Explorer));
        var tlc = Fired(machine, runs.SelectMany(r => r.Tlc));
        return Inventory(currentDir, machine).Where(a => !ex.Contains(a.Key) && !tlc.Contains(a.Key)).Select(a => a.Key).ToList();
    }

    /// <summary>The number of <paramref name="machine"/>'s rows in the current tables.</summary>
    public static int RowCount(string currentDir, string machine) => Inventory(currentDir, machine).Count;

    /// <summary>
    /// The accounting check: the rows never fired must be exactly the rows
    /// <c>unfired.txt</c> records as not fired, each with its group, status and
    /// reason. A listed row that fires, or an unfired row that is not
    /// listed, is reported and fails the run, so the list cannot rot. Rows
    /// are coverage keys (<see cref="Key"/>). Every row must name a machine of
    /// the tables and be a row of that machine's current tables, whichever
    /// machine this check is for; only rows of <paramref name="machine"/> are
    /// then checked against the fired set.
    /// </summary>
    public static (bool Ok, string Text) CheckExpectedUnfired(string currentDir, string machine, string listPath, IReadOnlyList<string> neverFired)
    {
        var machines = KnownMachines(currentDir);
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        var status = new Dictionary<string, string>(StringComparer.Ordinal);
        var groups = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var listed = new List<string>();
        string? group = null;
        foreach (var raw in File.ReadAllLines(listPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("group ", StringComparison.Ordinal))
            {
                var parts = line[6..].Split(':', 3);
                if (parts.Length < 3 || parts[1].Trim() is not ("spec" or "harness" or "not-yet"))
                    throw new InvalidOperationException($"{listPath}: `{line}` is not \"group <name>: spec|harness|not-yet: <reason>\"");
                group = parts[0].Trim();
                status[group] = parts[1].Trim();
                groups.Add(group);
                continue;
            }
            if (group is null) throw new InvalidOperationException($"{listPath}: row `{line}` before any group line");
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0 || !machines.Contains(line[..colon]))
                throw new InvalidOperationException($"{listPath}: row `{line}` does not start with a machine of the tables (\"<machine>:State/id\" or \"<machine>:Subroutine:id\", machines: {string.Join(", ", machines.Order(StringComparer.Ordinal))})");
            if (!seen.Add(line)) throw new InvalidOperationException($"{listPath}: row `{line}` listed twice");
            listed.Add(line);
            if (line[..colon] == machine) expected.Add(line, group);
        }
        var inventory = Inventory(currentDir, machine).Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        var rowsOf = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal) { [machine] = inventory };
        HashSet<string> RowsOf(string m) => rowsOf.TryGetValue(m, out var r) ? r
            : rowsOf[m] = Inventory(currentDir, m).Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        var unknown = listed.Where(k => !RowsOf(k[..k.IndexOf(':', StringComparison.Ordinal)]).Contains(k)).ToList();
        var never = neverFired.ToHashSet(StringComparer.Ordinal);
        var firedButListed = expected.Keys.Where(k => inventory.Contains(k) && !never.Contains(k)).ToList();
        var unlisted = neverFired.Where(k => !expected.ContainsKey(k)).ToList();
        var sb = new StringBuilder();
        var total = inventory.Count;
        int Count(string st) => expected.Count(kv => status[kv.Value] == st && never.Contains(kv.Key));
        groups = groups.Where(g => expected.ContainsValue(g)).ToList();
        sb.Append(CultureInfo.InvariantCulture, $"Accounting: {total - never.Count} of {total} rows fired, {never.Count - unlisted.Count} not fired and each accounted for with a reason in {groups.Count} groups ({Path.GetFileName(listPath)}): {Count("spec")} unreachable in the specification as transcribed, {Count("harness")} not reachable in this harness, {Count("not-yet")} not yet reached; {unlisted.Count} unaccounted.\n");
        foreach (var k in unknown) sb.Append("  listed but not a row of the current tables: ").Append(k).Append('\n');
        foreach (var k in firedButListed) sb.Append("  listed as not fired but fired: ").Append(k).Append(" (group ").Append(expected[k]).Append(")\n");
        foreach (var k in unlisted) sb.Append("  never fired and not listed: ").Append(k).Append('\n');
        return (unknown.Count == 0 && firedButListed.Count == 0 && unlisted.Count == 0, sb.ToString());
    }

    /// <summary>The machine ids the tables' index names.</summary>
    private static HashSet<string> KnownMachines(string jsonDir)
    {
        using var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(jsonDir, "index.json")));
        return index.RootElement.GetProperty("pages").EnumerateArray()
            .Select(e => e.GetProperty("machine").GetString()!).ToHashSet(StringComparer.Ordinal);
    }

    /// <param name="explorerReportsPaths">The explorer reports subroutine paths too (the MDL explorer does; the Data Link explorer does not).</param>
    public static string Report(string currentDir, string machine, IReadOnlyList<(IReadOnlySet<string> Explorer, IReadOnlySet<string> Tlc)> runs, int coverageSkipped = 0, bool explorerReportsPaths = false)
    {
        var arms = Inventory(currentDir, machine);
        var transitions = arms.Where(a => Row(machine, a.Key).Contains('/', StringComparison.Ordinal)).ToList();
        var paths = arms.Where(a => !Row(machine, a.Key).Contains('/', StringComparison.Ordinal)).ToList();
        var ex = Fired(machine, runs.SelectMany(r => r.Explorer));
        var tlc = Fired(machine, runs.SelectMany(r => r.Tlc));
        int Count(IEnumerable<Arm> set, HashSet<string> fired) => set.Count(a => fired.Contains(a.Key));
        string Pct(int n, int d) => d == 0 ? "0" : (100.0 * n / d).ToString("0", CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        var tlcT = Count(transitions, tlc);
        var exT = Count(transitions, ex);
        var tlcP = Count(paths, tlc);
        var all = tlcT + tlcP;
        sb.Append(CultureInfo.InvariantCulture, $"Arm coverage over the current tables, across the {runs.Count} scenario(s) run on them: {all} of {arms.Count} rows fired ({Pct(all, arms.Count)}%).\n");
        sb.Append(CultureInfo.InvariantCulture, $"  transitions: TLC {tlcT} of {transitions.Count}, explorer {exT} of {transitions.Count}{(tlcT == exT && transitions.All(a => tlc.Contains(a.Key) == ex.Contains(a.Key)) ? " (the same set)" : " (the sets differ)")}\n");
        if (explorerReportsPaths)
        {
            var exP = Count(paths, ex);
            sb.Append(CultureInfo.InvariantCulture, $"  subroutine paths: TLC {tlcP} of {paths.Count}, explorer {exP} of {paths.Count}{(tlcP == exP && paths.All(a => tlc.Contains(a.Key) == ex.Contains(a.Key)) ? " (the same set)" : " (the sets differ)")}\n");
        }
        else
        {
            sb.Append(CultureInfo.InvariantCulture, $"  subroutine paths: TLC {tlcP} of {paths.Count} (the explorer does not report paths)\n");
        }
        if (coverageSkipped > 0)
            sb.Append(CultureInfo.InvariantCulture, $"  coverage skipped on {coverageSkipped} capped cell(s): TLC's arms on them are not counted\n");
        sb.Append("Never fired, by state and input:\n");
        foreach (var g in arms.Where(a => !tlc.Contains(a.Key) && !ex.Contains(a.Key)).GroupBy(a => a.Where))
        {
            sb.Append("  ").Append(g.Key).Append('\n');
            foreach (var byInput in g.GroupBy(a => a.Input))
                sb.Append("    ").Append(byInput.Key.Length == 0 ? "(paths)" : byInput.Key).Append(": ")
                  .Append(string.Join(", ", byInput.Select(a => Row(machine, a.Key)).Select(r => r[(r.IndexOfAny(['/', ':']) + 1)..]))).Append('\n');
        }
        return sb.ToString();
    }
}
