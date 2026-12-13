using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Packet.Sdl.TlaCheck;

/// <summary>
/// The lines of a grid run's results file (<see cref="ResultsFile"/>) and the
/// summary printed at the end. A recorded cell is read back into the same row
/// the run would have made, so a resumed run prints the same report.
/// </summary>
internal static class GridRecords
{
    private static JsonArray Strings(IEnumerable<string> items) => new(items.Order(StringComparer.Ordinal).Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());

    private static HashSet<string> Set(JsonNode? array) =>
        array is JsonArray a ? a.Select(n => (string)n!).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);

    private static double Round(double seconds) => Math.Round(seconds, 1);

    /// <summary>
    /// A cross-check cell. The arms are stored once: TLC's (transitions and
    /// subroutine paths), and the transitions only one tool fired (on an
    /// agreeing clean cell, none).
    /// </summary>
    public static JsonObject Cross(string cell, int index, string meaning, Row r)
    {
        var o = new JsonObject
        {
            ["cell"] = cell,
            ["index"] = index,
            ["mode"] = "cross",
            ["meaning"] = meaning,
            ["done"] = r.TlcKind != "error" && r.ExplorerKind.Length > 0,
            ["timedOut"] = r.TlcKind == "timeout",
            ["compared"] = r.Capped.Length == 0,
            ["capped"] = r.Capped,
            ["cappedFinding"] = r.CappedFinding,
            ["agree"] = r.Agree,
            ["explorerKind"] = r.ExplorerKind,
            ["tlcKind"] = r.TlcKind,
            ["explorer"] = r.Explorer,
            ["tlc"] = r.Tlc,
            ["why"] = r.Why,
            ["explorerStates"] = r.ExplorerStates,
            ["tlcStates"] = r.TlcStates,
            ["explorerSeconds"] = Round(r.ExplorerSeconds),
            ["tlcSeconds"] = Round(r.TlcSeconds),
        };
        SetArms(o, r.ExplorerArms, r.TlcArms);
        // Only on a cell that took something from an earlier run, so other records are as before.
        if (r.Resumed.Length > 0) o["resumed"] = r.Resumed;
        // Only on a capped cell, whose Coverage pass is not run: "arms" is then empty and
        // "explorerOnly" holds every transition the explorer fired, as on a cell cut by a
        // timeout, and --merge-coverage can still fill the arms in.
        if (r.CoverageSkipped) o["coverageSkipped"] = true;
        o["finished"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        return o;
    }

    /// <summary>A cross-check record's arm fields: TLC's arms, and the transitions only one tool fired.</summary>
    private static void SetArms(JsonObject o, IReadOnlySet<string> explorerArms, IReadOnlySet<string> tlcArms)
    {
        var tlcTransitions = tlcArms.Where(a => a.Contains('/', StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        o["arms"] = Strings(tlcArms);
        o["explorerOnly"] = Strings(explorerArms.Where(a => !tlcTransitions.Contains(a)));
        o["tlcOnly"] = Strings(tlcTransitions.Where(a => !explorerArms.Contains(a)));
    }

    /// <summary>
    /// <c>--merge-coverage</c>: a cross-check record with the arms of a
    /// coverage-only record for the same cell and meaning. The explorer's arms
    /// are read back from the record (<see cref="Row(JsonObject)"/>), TLC's are
    /// replaced, and <c>explorerOnly</c> and <c>tlcOnly</c> are recomputed as
    /// <see cref="Cross"/> computes them; the verdicts are left as they were.
    /// <c>coverageMerged</c>, <c>coverageSeconds</c> and <c>coverageCommit</c>
    /// say where the arms came from.
    /// </summary>
    public static JsonObject MergeCoverage(JsonObject cross, JsonObject coverage)
    {
        var merged = cross.DeepClone().AsObject();
        SetArms(merged, Row(cross).ExplorerArms, Set(coverage["arms"]));
        // The arms are real now, so the cell is no longer one whose Coverage was skipped.
        merged.Remove("coverageSkipped");
        merged["coverageMerged"] = true;
        merged["coverageSeconds"] = coverage["coverageSeconds"]?.DeepClone();
        merged["coverageCommit"] = coverage["commit"]?.DeepClone();
        return merged;
    }

    /// <summary>A recorded cross-check cell as the row the run would have made.</summary>
    public static Row Row(JsonObject o)
    {
        var tlcArms = Set(o["arms"]);
        var tlcOnly = Set(o["tlcOnly"]);
        var explorerArms = tlcArms.Where(a => a.Contains('/', StringComparison.Ordinal) && !tlcOnly.Contains(a)).Concat(Set(o["explorerOnly"])).ToHashSet(StringComparer.Ordinal);
        return new Row((string?)o["explorer"] ?? "", (string?)o["tlc"] ?? "", (bool?)o["agree"] ?? false, (string?)o["why"] ?? "", explorerArms, tlcArms, null,
            (string?)o["explorerKind"] ?? "", (string?)o["tlcKind"] ?? "", (long?)o["explorerStates"] ?? 0, (long?)o["tlcStates"] ?? 0,
            (double?)o["explorerSeconds"] ?? 0, (double?)o["tlcSeconds"] ?? 0, (string?)o["capped"] ?? "", "", (bool?)o["coverageSkipped"] ?? false);
    }

    /// <summary>
    /// A coverage-only cell (<c>--coverage-only</c>): the arms TLC fired on
    /// the Coverage phase run alone, to merge into the cell's earlier
    /// cross-check record (its <c>arms</c>). <c>coverageOnly</c> marks it.
    /// <c>coverageKind</c> and <c>coverageStates</c> are the coverage search's
    /// own: it runs without the VIEW, so it counts more distinct states than
    /// the cell's <c>tlcStates</c>.
    /// </summary>
    public static JsonObject Coverage(string cell, int index, string meaning, CoverageRow r) => new()
    {
        ["cell"] = cell,
        ["index"] = index,
        ["mode"] = CoverageOnly.Mode,
        ["coverageOnly"] = true,
        ["meaning"] = meaning,
        ["done"] = r.Kind != "error",
        ["timedOut"] = r.Kind == "timeout",
        ["coverageKind"] = r.Kind,
        ["coverageStates"] = r.States,
        ["coverageSeconds"] = Round(r.Seconds),
        ["message"] = r.Message,
        ["arms"] = Strings(r.Arms),
        ["finished"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
    };

    /// <summary>A recorded coverage-only cell as the row the run would have made.</summary>
    public static CoverageRow CoverageRow(JsonObject o) =>
        new((string?)o["coverageKind"] ?? "", (long?)o["coverageStates"] ?? 0, Set(o["arms"]), (double?)o["coverageSeconds"] ?? 0, (string?)o["message"] ?? "");

    /// <summary>A lockstep cell.</summary>
    public static JsonObject Lockstep(string cell, int index, string meaning, int iterate, LockstepRow r) => new()
    {
        ["cell"] = cell,
        ["index"] = index,
        ["mode"] = "lockstep",
        ["meaning"] = meaning,
        ["iterate"] = iterate,
        ["done"] = r.Error.Length == 0 || TimedOut(r),
        ["timedOut"] = TimedOut(r),
        ["result"] = r.Error.Length > 0 ? "error" : r.Diffs.Count == 0 ? "same" : "differ",
        ["states"] = r.States,
        ["exhausted"] = r.Exhausted,
        ["error"] = r.Error,
        ["seconds"] = Round(r.Seconds),
        ["diffs"] = new JsonArray(r.Diffs.Select(d => (JsonNode?)new JsonObject
        {
            ["signature"] = d.Signature,
            ["steps"] = Ordered(d.Steps),
            ["detail"] = d.Detail,
        }).ToArray()),
        ["finished"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
    };

    private static bool TimedOut(LockstepRow r) => r.Error.Contains("timeout:", StringComparison.Ordinal);

    /// <summary>The checkout's commit (git rev-parse HEAD), or "unknown".</summary>
    public static string Commit(string repoRoot)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = repoRoot, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add("rev-parse");
            psi.ArgumentList.Add("HEAD");
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return "unknown";
            var head = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit();
            return p.ExitCode == 0 && head.Length > 0 ? head : "unknown";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "unknown";
        }
    }

    // Steps keep their order.
    private static JsonArray Ordered(IEnumerable<string> items) => new(items.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());

    /// <summary>A recorded lockstep cell as the row the run would have made.</summary>
    public static LockstepRow LockstepRow(JsonObject o)
    {
        var diffs = (o["diffs"] as JsonArray ?? new JsonArray()).Select(n => n!.AsObject()).Select(d => new LockstepDiff(
            (string?)d["signature"] ?? "",
            (d["steps"] as JsonArray ?? new JsonArray()).Select(x => (string)x!).ToList(),
            (string?)d["detail"] ?? "")).ToList();
        return new LockstepRow(diffs, (long?)o["states"] ?? 0, (bool?)o["exhausted"] ?? false, (string?)o["error"] ?? "", (double?)o["seconds"] ?? 0,
            ((string?)o["error"] ?? "").Contains("timeout: ", StringComparison.Ordinal));
    }

    /// <summary>The closing summary of a cross-check grid run: the verdicts, agreement and the time spent.</summary>
    public static string Summary(IReadOnlyList<(string Name, Row Row)> cells, int skipped)
    {
        var rows = cells.Select(c => c.Row).ToList();
        var sb = new StringBuilder();
        var capped = rows.Where(r => r.Capped.Length > 0).ToList();
        var compared = rows.Where(r => r.Capped.Length == 0).ToList();
        var agree = compared.Count(r => r.Agree);
        var failed = compared.Count(r => r.TlcKind == "error" || r.ExplorerKind.Length == 0);
        var timedOut = compared.Count(r => r.TlcKind == "timeout" && r.ExplorerKind.Length > 0);
        sb.Append(CultureInfo.InvariantCulture, $"Grid summary: {rows.Count} cell(s): {agree} agree, {compared.Count - agree - failed - timedOut} disagree, {capped.Count} capped (not compared), {timedOut} timed out (rerun with --resume --retry-timeouts and a larger --timeout), {failed} failed (rerun with --resume)");
        if (skipped > 0) sb.Append(CultureInfo.InvariantCulture, $"; {skipped} read from the results file");
        sb.Append(".\n");
        sb.Append("Verdicts (explorer): ").Append(string.Join(", ", rows.Where(r => r.ExplorerKind.Length > 0).GroupBy(r => r.ExplorerKind)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count().ToString(CultureInfo.InvariantCulture)}"))).Append(".\n");
        if (capped.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Capped, states not compared: {capped.Count(r => r.Capped == "states")} at the explorer's state cap, {capped.Count(r => r.Capped == "depth")} at its depth limit (TLC has neither); raise them with --grid-max-states and --grid-max-depth.\n");
            foreach (var (name, r) in cells.Where(c => c.Row.Capped.Length > 0 && c.Row.Why.Length > 0))
                sb.Append(CultureInfo.InvariantCulture, $"DISAGREE although capped: {name}: {r.Why}\n");
            foreach (var (name, r) in cells.Where(c => c.Row.CappedFinding))
                sb.Append(CultureInfo.InvariantCulture, $"FINDING to look at: {name} is capped in the explorer, and TLC found {r.Tlc}\n");
        }
        var coverageSkipped = rows.Count(r => r.CoverageSkipped);
        if (coverageSkipped > 0)
            sb.Append(CultureInfo.InvariantCulture, $"Coverage skipped on {coverageSkipped} capped cell(s): TLC's arms were not read and are not in the coverage report (--coverage-only is worth running only for uncapped cells).\n");
        var largest = rows.OrderByDescending(r => r.TlcStates).FirstOrDefault();
        sb.Append(CultureInfo.InvariantCulture, $"Time: explorer {rows.Sum(r => r.ExplorerSeconds):0} s, TLC {rows.Sum(r => r.TlcSeconds):0} s in all; largest cell {largest?.TlcStates ?? 0} distinct states.\n");
        return sb.ToString();
    }
}
