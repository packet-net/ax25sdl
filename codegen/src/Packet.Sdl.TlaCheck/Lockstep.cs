using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Packet.Sdl.TlaCheck;

/// <summary>One difference between the two meanings: the first counterexample TLC found for it.</summary>
/// <param name="Signature">The station's state, the event and the components that differ.</param>
/// <param name="Steps">The moves from the seed to the dispatch that differed, the last being that dispatch.</param>
/// <param name="Detail">The harness message: where, what each meaning did.</param>
public sealed record LockstepDiff(string Signature, IReadOnlyList<string> Steps, string Detail);

/// <summary>
/// One row to run in lockstep: how its model directory is laid out, and one
/// TLC run of it with the signatures already found set aside.
/// </summary>
public sealed record LockstepCase(string Name, string Tables, Action<string> Prepare, Func<string, IReadOnlyCollection<string>, TlcResult> Run);

/// <summary>A row's lockstep result.</summary>
/// <param name="Error">Set when a TLC run gave no verdict (a parse error, a timeout, a failure that is not a difference).</param>
/// <param name="TimedOut">The error is a TLC timeout.</param>
public sealed record LockstepRow(IReadOnlyList<LockstepDiff> Diffs, long States, bool Exhausted, string Error, double Seconds, bool TimedOut = false);

/// <summary>
/// How a lockstep run's exit code treats what it finds (ax25sdl#166).
/// </summary>
/// <param name="KnownTimeouts">Rows whose TLC timeout is known (docs/tla-independent/differences.md): reported, not counted as a failure.</param>
/// <param name="DifferencesPass">Differences between the meanings do not fail the run; only errors do (rows that failed to run, timeouts not known).</param>
public sealed record LockstepPolicy(IReadOnlySet<string> KnownTimeouts, bool DifferencesPass)
{
    public static readonly LockstepPolicy Strict = new(new HashSet<string>(StringComparer.Ordinal), false);
}

/// <summary>
/// TlaCheck --lockstep: every calibration row under Lockstep.tla, the default
/// meaning and another one side by side (docs/tla.md, "Lockstep").
/// </summary>
public static class Lockstep
{
    private static readonly Regex Sig = new(@"lockstep\{([^}]*)\}");
    private static readonly string[] Seeding = ["(while seeding)"];

    /// <param name="grid">
    /// A grid run: a cell that throws is recorded as an error and the run
    /// goes on, and a cell's model directory is deleted once it shows no
    /// difference.
    /// </param>
    /// <param name="resultsFile">With a grid run, the results file: cells it records with a verdict are skipped, the others appended.</param>
    /// <param name="cellIndex">With a grid run, each cell's index in the whole grid.</param>
    /// <param name="policy">What fails the run (default: any difference or error).</param>
    public static int Run(IReadOnlyList<Scenario> scenarios, Tlc tlc, string work, int iterate, int parallel, string meaning,
        bool grid = false, ResultsFile? resultsFile = null, IReadOnlyDictionary<string, int>? cellIndex = null, LockstepPolicy? policy = null)
    {
        var results = new ConcurrentDictionary<int, LockstepRow>();
        var skipped = 0;
        void Each(Action<int> body)
        {
            if (grid) GridOptions.LargestFirst(scenarios, parallel, body);
            else Parallel.For(0, scenarios.Count, new ParallelOptions { MaxDegreeOfParallelism = parallel }, body);
        }
        Each(idx =>
        {
            var s = scenarios[idx];
            if (resultsFile?.Done(s.Name, "lockstep", MeaningName(meaning), iterate) is { } done)
            {
                results[idx] = GridRecords.LockstepRow(done);
                Interlocked.Increment(ref skipped);
                return;
            }
            // A row that throws is recorded as an error and the run goes on.
            var row = Guarded(Case(s, tlc), work, iterate);
            if (grid)
            {
                resultsFile?.Append(GridRecords.Lockstep(s.Name, cellIndex is not null && cellIndex.TryGetValue(s.Name, out var i) ? i : idx, MeaningName(meaning), iterate, row));
                if (row.Error.Length == 0 && row.Diffs.Count == 0)
                {
                    var dir = Path.Combine(work, s.Name);
                    if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                }
            }
            results[idx] = row;
            Print(s.Name, row);
        });

        var header = $"Lockstep: Ax25Meaning (A) against {Path.GetFileNameWithoutExtension(meaning)} (B), up to {iterate} run(s) per row.";
        var extra = grid ? $"Grid: {skipped} cell(s) read from the results file; {results.Values.Sum(r => r.Seconds):0} s of TLC in all; largest cell {results.Values.Select(r => r.States).DefaultIfEmpty(0).Max()} distinct states.\n" : "";
        return Report(header, scenarios.Select(s => (s.Name, s.Tables.ToString())).ToList(), results, extra, policy ?? LockstepPolicy.Strict);
    }

    /// <summary>
    /// TlaCheck --lockstep --mdl-meaning M: the MDL against MDL rows
    /// (MdlTwoStation.tla under MdlLockstep.tla) and the Data Link rows with
    /// the MDL coupled (TwoStation.tla under MdlCoupledLockstep.tla), each with
    /// the default MDL meaning and M side by side (docs/tla.md, "Lockstep for
    /// the Management Data Link").
    /// </summary>
    /// <param name="mdlTlc">TLC for MdlTwoStation.tla, with <see cref="Tlc.MdlLockstep"/>.</param>
    /// <param name="dlTlc">TLC for TwoStation.tla, with <see cref="Tlc.MdlLockstep"/>.</param>
    public static int RunMdl(IReadOnlyList<MdlScenario> mdlRows, IReadOnlyList<Scenario> coupledRows, Tlc mdlTlc, Tlc dlTlc,
        string work, int iterate, int parallel, string mdlMeaning, LockstepPolicy? policy = null)
    {
        var cases = new List<LockstepCase>();
        foreach (var s in mdlRows)
        {
            var o = s.Options;
            cases.Add(new LockstepCase(s.Name, s.Tables == MdlTables.Current ? "MDL, current" : "MDL, seeded " + MdlCheck.FixtureName(s.Tables)[7..],
                dir => mdlTlc.Prepare(dir, o.TablesDir),
                (dir, known) =>
                {
                    mdlTlc.WriteMdlLockstep(dir, known);
                    return mdlTlc.RunConfig(dir, MdlCheck.Config(o, Phase.Lockstep), Phase.Lockstep);
                }));
        }
        foreach (var s in coupledRows)
        {
            var o = s.Options;
            cases.Add(new LockstepCase(s.Name, "coupled, " + s.Tables,
                dir => dlTlc.Prepare(dir, o.TablesDir, o.Mdl?.TablesDir, o.Lm?.TablesDir),
                (dir, known) =>
                {
                    dlTlc.WriteMdlLockstep(dir, known);
                    return dlTlc.Run(dir, o, Phase.Lockstep, s.DepthBound);
                }));
        }
        var dup = cases.GroupBy(c => c.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new InvalidOperationException($"two lockstep rows share the name {dup.Key}");
        var results = new ConcurrentDictionary<int, LockstepRow>();
        Parallel.For(0, cases.Count, new ParallelOptions { MaxDegreeOfParallelism = parallel }, idx =>
        {
            var row = Guarded(cases[idx], work, iterate);
            results[idx] = row;
            Print(cases[idx].Name, row);
        });
        var header = $"MDL lockstep: {Tlc.DefaultMdlMeaning} (A) against {MeaningName(mdlMeaning)} (B), up to {iterate} run(s) per row; "
            + $"{mdlRows.Count} MDL against MDL row(s), {coupledRows.Count} Data Link row(s) with the MDL coupled (the Data Link on its default meaning).";
        return Report(header, cases.Select(c => (c.Name, c.Tables)).ToList(), results, "", policy ?? LockstepPolicy.Strict);
    }

    private static void Print(string name, LockstepRow row) =>
        Console.Error.WriteLine(row.Error.Length > 0 ? $"ERROR    {name}: {row.Error}"
            : row.Diffs.Count == 0 ? $"same     {name}: {row.States} states ({row.Seconds:0.0} s)"
            : $"DIFFER   {name}: {string.Join("; ", row.Diffs.Select(d => d.Signature + " (" + d.Steps.Count + " steps)"))}");

    /// <summary>
    /// The differences report, printed; the exit code: 0 when no row differed or
    /// failed, except that under <paramref name="policy"/> a known timeout is
    /// not a failure and, with <see cref="LockstepPolicy.DifferencesPass"/>, only
    /// a failure fails the run.
    /// </summary>
    private static int Report(string header, IReadOnlyList<(string Name, string Tables)> rows, IReadOnlyDictionary<int, LockstepRow> results, string extra, LockstepPolicy policy)
    {
        var sb = new StringBuilder();
        sb.Append(header).Append("\n\n");
        sb.Append("| Scenario | Tables | Result |\n| --- | --- | --- |\n");
        for (var i = 0; i < rows.Count; i++)
        {
            var r = results[i];
            var text = r.Error.Length > 0 ? string.Concat(r.Diffs.Select(d => $"`{d.Signature}` ({d.Steps.Count} steps)<br>")) + "error: " + r.Error
                : r.Diffs.Count == 0 ? $"same, {r.States} states"
                : string.Join("<br>", r.Diffs.Select(d => $"`{d.Signature}` ({d.Steps.Count} steps)")) + (r.Exhausted ? "<br>(more not looked for)" : "");
            sb.Append(CultureInfo.InvariantCulture, $"| {rows[i].Name} | {rows[i].Tables} | {text} |\n");
        }

        // Every row's own differences, in the order found, each with its counterexample.
        sb.Append("\n## Each row's differences\n");
        for (var i = 0; i < rows.Count; i++)
        {
            var r = results[i];
            if (r.Diffs.Count == 0) continue;
            sb.Append(CultureInfo.InvariantCulture, $"\n### {rows[i].Name}\n");
            for (var n = 0; n < r.Diffs.Count; n++)
            {
                var d = r.Diffs[n];
                sb.Append(CultureInfo.InvariantCulture, $"\n{n + 1}. `{d.Signature}`, {d.Steps.Count} steps: {string.Join("; ", d.Steps.Select((st, j) => $"{j + 1}. {st}"))}\n\n   `{d.Detail}`\n");
            }
        }

        // Each distinct signature once, with its shortest first counterexample.
        sb.Append("\n## Each signature\n");
        var bySig = new SortedDictionary<string, List<(string Row, LockstepDiff Diff)>>(StringComparer.Ordinal);
        for (var i = 0; i < rows.Count; i++)
            foreach (var d in results[i].Diffs)
            {
                if (!bySig.TryGetValue(d.Signature, out var l)) bySig[d.Signature] = l = new();
                l.Add((rows[i].Name, d));
            }
        var same = results.Values.Count(r => r.Error.Length == 0 && r.Diffs.Count == 0);
        var errors = results.Values.Count(r => r.Error.Length > 0);
        bool Known(int i) => results[i].TimedOut && policy.KnownTimeouts.Contains(rows[i].Name);
        var known = Enumerable.Range(0, rows.Count).Count(Known);
        var failed = Enumerable.Range(0, rows.Count).Where(i => results[i].Error.Length > 0 && !Known(i)).Select(i => rows[i].Name).ToList();
        sb.Append(CultureInfo.InvariantCulture, $"\nRows run: {rows.Count}; the same throughout: {same}; with a difference: {rows.Count - same - errors}; errors: {errors} ({known} of them known timeouts); distinct differences: {bySig.Count}.\n");
        if (failed.Count > 0) sb.Append(CultureInfo.InvariantCulture, $"\nRows that failed to run (not a known timeout): {string.Join(", ", failed)}.\n");
        var finished = rows.Select((r, i) => (r.Name, i)).Where(x => policy.KnownTimeouts.Contains(x.Name) && !results[x.i].TimedOut).Select(x => x.Name).ToList();
        if (finished.Count > 0) sb.Append(CultureInfo.InvariantCulture, $"\nListed as known timeouts but did not time out: {string.Join(", ", finished)}.\n");
        sb.Append(extra);
        foreach (var (sig, list) in bySig)
        {
            var (row, first) = list.OrderBy(x => x.Diff.Steps.Count).First();
            sb.Append(CultureInfo.InvariantCulture, $"\n### {sig}\n\nRows: {string.Join(", ", list.Select(x => x.Row))}\n\nShortest: {row}, {first.Steps.Count} steps:\n\n");
            for (var j = 0; j < first.Steps.Count; j++) sb.Append(CultureInfo.InvariantCulture, $"{j + 1}. {first.Steps[j]}\n");
            sb.Append("\n```\n").Append(first.Detail).Append("\n```\n");
        }
        Console.WriteLine(sb.ToString());
        if (failed.Count > 0) return 1;
        return policy.DifferencesPass || same == rows.Count ? 0 : 1;
    }

    /// <summary>The meaning's module name, as the results file records it.</summary>
    public static string MeaningName(string meaning) => meaning.EndsWith(".tla", StringComparison.Ordinal) ? Path.GetFileNameWithoutExtension(meaning) : meaning;

    private static LockstepCase Case(Scenario s, Tlc tlc) =>
        new(s.Name, s.Tables.ToString(), dir => tlc.Prepare(dir, s.Options.TablesDir), (dir, known) => tlc.Run(dir, s.Options, Phase.Lockstep, s.DepthBound, known));

    private static LockstepRow Guarded(LockstepCase s, string work, int iterate)
    {
        try { return One(s, work, iterate); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new LockstepRow(Array.Empty<LockstepDiff>(), 0, false, $"{ex.GetType().Name}: {ex.Message}", 0);
        }
    }

    private static LockstepRow One(LockstepCase s, string work, int iterate)
    {
        var dir = Path.Combine(work, s.Name);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        s.Prepare(dir);
        var known = new List<string>();
        var diffs = new List<LockstepDiff>();
        long states = 0;
        var seconds = 0.0;
        for (var run = 1; run <= iterate; run++)
        {
            var r = s.Run(dir, known);
            seconds += r.Elapsed.TotalSeconds;
            states = r.Distinct;
            File.Copy(Path.Combine(dir, "tlc_Lockstep.out"), Path.Combine(dir, $"tlc_Lockstep_{run}.out"), overwrite: true);
            if (r.Kind == "clean") return new LockstepRow(diffs, states, false, "", seconds);
            var d = Difference(r, dir);
            if (d is null) return new LockstepRow(diffs, states, false, (diffs.Count > 0 ? $"after {diffs.Count} difference(s), " : "") + r.Kind + ": " + r.Message, seconds, r.Kind == "timeout");
            if (known.Contains(d.Signature, StringComparer.Ordinal))
                return new LockstepRow(diffs, states, false, "difference " + d.Signature + " found again after it was set aside", seconds);
            diffs.Add(d);
            known.Add(d.Signature);
        }
        return new LockstepRow(diffs, states, true, "", seconds);
    }

    /// <summary>The difference a TLC run stopped on, or null when it stopped on something else.</summary>
    private static LockstepDiff? Difference(TlcResult r, string dir)
    {
        if (r.Kind == "invariant" && r.Invariant == "LockstepAgree" && r.Trace.Count > 0)
        {
            var msg = r.Trace[^1].Field("violMsg");
            var m = Sig.Match(msg);
            if (!m.Success) return null;
            // The last step is the dispatch that differed: it failed, so it has no transition of its own.
            var moves = r.Trace.Skip(1).ToList();
            var steps = moves.Select((t, i) => $"{t.Field("move")} at {t.Field("at")}: "
                + (i == moves.Count - 1 ? "(the dispatch on which the meanings differ)" : t.Field("tid").Length > 0 ? t.Field("tid") : "(no transition)")).ToList();
            return new LockstepDiff(m.Groups[1].Value, steps, msg);
        }
        // A difference while seeding stops TLC in its initial state (Seeded's Assert).
        if (r.Kind == "error")
        {
            var text = File.ReadAllText(Path.Combine(dir, "tlc_Lockstep.out"));
            var m = Sig.Match(text);
            if (!m.Success) return null;
            var at = text.IndexOf("seeding failed", StringComparison.Ordinal);
            var line = at >= 0 ? text[at..].Split('\n')[0].Trim().TrimEnd('"') : m.Value;
            return new LockstepDiff(m.Groups[1].Value, Seeding, line);
        }
        return null;
    }
}
