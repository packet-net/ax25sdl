using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Packet.Sdl.CodeGen.Tla;
using Packet.Sdl.Explorer;

namespace Packet.Sdl.TlaCheck;

/// <summary>
/// One state of a TLC counterexample: the fields read from its <c>viol</c>
/// and <c>last</c> variables (viol, violAt, violMsg, move, at, tid, lossy).
/// </summary>
public sealed record TlcStep(int Number, string Header, IReadOnlyDictionary<string, string> Fields)
{
    public string Field(string name) => Fields.TryGetValue(name, out var v) ? v : "";
}

/// <summary>What one TLC run reported.</summary>
/// <param name="Kind">"clean", "invariant", "deadlock", "temporal", "error" or "timeout".</param>
/// <param name="Invariant">The violated invariant's name, for <c>invariant</c>.</param>
/// <param name="Arms">A Coverage run's table arms fired (<see cref="Tlc.ReadArms(TextReader, ISet{string})"/>); empty when it timed out, null for the other phases.</param>
public sealed record TlcResult(
    string Kind,
    string? Invariant,
    long Generated,
    long Distinct,
    int Depth,
    IReadOnlyList<TlcStep> Trace,
    TimeSpan Elapsed,
    string Message,
    IReadOnlySet<string>? Arms = null)
{
    /// <summary>How a resumed cell got this result: "" run from the start, "reused" read back from an earlier run, "recovered" continued from a checkpoint.</summary>
    public string Resumed { get; init; } = "";

    /// <summary>TLC was killed by a signal (SIGKILL, SIGTERM: an out-of-memory kill, a stop) rather than exiting on its own.</summary>
    public bool Killed { get; init; }

    /// <summary>A verdict a resumed cell can read back: not a timeout and not a failure.</summary>
    public bool IsVerdict => Kind is "clean" or "invariant" or "deadlock" or "temporal";
}

/// <summary>Which of the explorer's checks one TLC run stands in for.</summary>
public enum Phase
{
    /// <summary>Per-step and state invariants, breadth-first, no deadlock check: the explorer's search.</summary>
    Safety,
    /// <summary>TLC's deadlock check, which the Rest stutter makes exactly the explorer's deadlock (a terminal, non-quiescent state).</summary>
    Deadlock,
    /// <summary>[]&lt;&gt;Quiescent under weak fairness of the non-fault moves (the explorer's Quiescence).</summary>
    Quiescence,
    /// <summary>The same with no fairness for T1 (the explorer's SelectiveProgress).</summary>
    TimerFree,
    /// <summary>
    /// The safety search again without the VIEW, dumping every state, so the
    /// step record of every edge survives and the table arms fired can be read
    /// off (TwoStation.tla's last.arms). The dump goes through a named pipe
    /// where the platform has them (<see cref="DumpPipe"/>), so it is read as
    /// it is written and never stored. For coverage only; it stops at the
    /// first violation, as the explorer does.
    /// </summary>
    Coverage,
    /// <summary>
    /// Two meanings side by side (Lockstep.tla over LockstepSemantics.tla):
    /// breadth-first, stopping at the first dispatch on which they differ.
    /// </summary>
    Lockstep,
}

/// <summary>Writes a TLC model for an explorer scenario and runs it.</summary>
public sealed class Tlc
{
    private readonly string _jar;
    private readonly string _harness;
    private readonly string _tlaDir;
    private readonly string _meaning;
    private readonly int _workers;
    private readonly string _heap;
    private readonly TimeSpan _timeout;
    private readonly bool _lockstep;

    /// <summary>The meaning module Ax25Semantics.tla names when no other is selected.</summary>
    public const string DefaultMeaning = "Ax25Meaning";

    /// <param name="tlaDir">The hand-written modules (spec/tla): the runner, the shared values, the meanings and Ax25Semantics.tla.</param>
    /// <param name="meaning">
    /// The meaning module the runner is instantiated with: a module name in
    /// <paramref name="tlaDir"/>, or a path to a .tla file elsewhere.
    /// </param>
    /// <param name="lockstep">
    /// Run <see cref="DefaultMeaning"/> and <paramref name="meaning"/> side by side
    /// (LockstepSemantics.tla, Lockstep.tla, next to the harness) instead of
    /// <paramref name="meaning"/> alone.
    /// </param>
    public Tlc(string jar, string harness, string tlaDir, string meaning, int workers, string heap, TimeSpan timeout, bool lockstep = false)
    {
        _lockstep = lockstep;
        _jar = jar;
        _harness = harness;
        _tlaDir = tlaDir;
        _meaning = meaning;
        _workers = workers;
        _heap = heap;
        _timeout = timeout;
    }

    /// <summary>
    /// Minutes between TLC checkpoints on the Safety, Deadlock and liveness
    /// passes (TLC's <c>-checkpoint</c>), 0 for none. With checkpoints a pass
    /// runs with a fingerprint polynomial TlaCheck chooses and records
    /// (<c>-fp</c>): TLC picks one at random otherwise, and a recovery under
    /// another polynomial counts states again (docs/tla.md, "Grid runs").
    /// </summary>
    public int CheckpointMinutes { get; init; }

    /// <summary>
    /// The machine whose harness this runs: the Data Link (TwoStation.tla) by
    /// default; for the Management Data Link (MdlTwoStation.tla) Prepare also
    /// renders that machine's tables module from the row's tables.
    /// </summary>
    public string Machine { get; init; } = TlaEmitter.DataLink;

    /// <summary>
    /// Leave in the model directory what a resumed run needs: each finished
    /// pass's record (<c>tlc_&lt;Phase&gt;.done</c>) and, for an interrupted
    /// pass, its metadir.
    /// </summary>
    public bool KeepProgress { get; init; }

    /// <summary>Read back finished passes and recover interrupted ones from what an earlier run left (<see cref="Checkpoint.Plan"/>).</summary>
    public bool Resume { get; init; }

    /// <summary>The MDL meaning module Ax25MdlSemantics.tla names when no other is selected.</summary>
    public const string DefaultMdlMeaning = "Ax25MdlMeaning";

    /// <summary>
    /// The Management Data Link's meaning (spec/tla/MdlMeaningInterface.md):
    /// a module name in the hand-written modules, or a path to a .tla file
    /// elsewhere. Used by both harnesses, the MDL rows' and the coupled Data
    /// Link rows'.
    /// </summary>
    public string MdlMeaning { get; init; } = DefaultMdlMeaning;

    /// <summary>
    /// Run <see cref="DefaultMdlMeaning"/> and <see cref="MdlMeaning"/> side by
    /// side (MdlLockstepSemantics.tla, next to the harness) for the MDL, with
    /// the Data Link on its own meaning: the Lockstep phase's root is then
    /// MdlLockstep.tla (MDL rows) or MdlCoupledLockstep.tla (Data Link rows).
    /// Not with the constructor's Data Link lockstep.
    /// </summary>
    public bool MdlLockstep { get; init; }

    /// <summary>
    /// Lay out a model directory: the tables rendered from <paramref name="tablesDir"/>, the
    /// hand-written modules, the selected meaning and the harness. The meaning is selected by
    /// rewriting the one EXTENDS line of Ax25Semantics.tla, so TLC sees the same modules as
    /// for the default, under another name, with no runtime indirection.
    /// </summary>
    public void Prepare(string workDir, string tablesDir, string? mdlTablesDir = null, string? lmTablesDir = null)
    {
        Directory.CreateDirectory(workDir);
        // The tables are rendered afresh from the row's tables. No generated tables module
        // is copied from spec/tla: a committed module may not match a fixture's tables.
        // The Data Link's is always rendered; another machine's only for its own harness
        // (packet-net/ax25sdl#158), as a fixture may carry another machine's older tables.
        File.WriteAllText(Path.Combine(workDir, TlaEmitter.FileName), TlaEmitter.EmitFromJsonDir(tablesDir));
        if (Machine != TlaEmitter.DataLink)
            File.WriteAllText(Path.Combine(workDir, TlaEmitter.FileNameFor(Machine)), TlaEmitter.EmitFromJsonDir(tablesDir, Machine));
        else
        {
            // TwoStation.tla instantiates the MDL's semantics (packet-net/ax25sdl#158 PR 3): its
            // tables come from the row's MDL tables, else the row's own when they carry the MDL,
            // else MdlTablesFallback (an older Data Link fixture carries none).
            var mdlDir = mdlTablesDir ?? (HasMdlTables(tablesDir) ? tablesDir : MdlTablesFallback
                ?? throw new InvalidOperationException($"{tablesDir} carries no MDL tables and no fallback is set"));
            File.WriteAllText(Path.Combine(workDir, TlaEmitter.FileNameFor(MdlMachine)), TlaEmitter.EmitFromJsonDir(mdlDir, MdlMachine));
            // And the Link Multiplexer's (packet-net/ax25sdl#158 PR 4), the same way.
            var lmDir = lmTablesDir ?? (HasLmTables(tablesDir) ? tablesDir : MdlTablesFallback
                ?? throw new InvalidOperationException($"{tablesDir} carries no LM tables and no fallback is set"));
            File.WriteAllText(Path.Combine(workDir, TlaEmitter.FileNameFor(LmMachine)), TlaEmitter.EmitFromJsonDir(lmDir, LmMachine));
        }
        foreach (var file in Directory.GetFiles(_tlaDir, "*.tla"))
        {
            var name = Path.GetFileName(file);
            if (name == SemanticsFile || IsGeneratedTables(name)) continue;
            File.Copy(file, Path.Combine(workDir, name), overwrite: true);
        }
        var module = _meaning;
        if (_meaning.EndsWith(".tla", StringComparison.Ordinal))
        {
            module = Path.GetFileNameWithoutExtension(_meaning);
            File.Copy(_meaning, Path.Combine(workDir, module + ".tla"), overwrite: true);
        }
        else if (CheckMeaning(_tlaDir, _meaning, _harness) is { } why)
        {
            throw new InvalidOperationException(why);
        }
        if (_lockstep)
        {
            // The lockstep semantics stand in for Ax25Semantics.tla, so the harness extends them unchanged.
            var dir = Path.GetDirectoryName(_harness)!;
            File.WriteAllText(Path.Combine(workDir, SemanticsFile), LockstepSemantics(File.ReadAllText(Path.Combine(dir, LockstepTemplate)), module));
            File.Copy(Path.Combine(dir, LockstepRoot), Path.Combine(workDir, LockstepRoot), overwrite: true);
        }
        else
        {
            File.WriteAllText(Path.Combine(workDir, SemanticsFile), SelectMeaning(File.ReadAllText(Path.Combine(_tlaDir, SemanticsFile)), module));
        }
        PrepareMdl(workDir);
        File.Copy(_harness, Path.Combine(workDir, Path.GetFileName(_harness)), overwrite: true);
    }

    /// <summary>The MDL's meaning in a model directory: the default, another one, or two in lockstep.</summary>
    private void PrepareMdl(string workDir)
    {
        if (_lockstep && MdlLockstep) throw new InvalidOperationException("one lockstep at a time: the Data Link's or the MDL's");
        var module = MdlMeaning;
        if (MdlMeaning.EndsWith(".tla", StringComparison.Ordinal))
        {
            module = Path.GetFileNameWithoutExtension(MdlMeaning);
            File.Copy(MdlMeaning, Path.Combine(workDir, module + ".tla"), overwrite: true);
        }
        else if (CheckMeaning(_tlaDir, MdlMeaning, _harness) is { } why)
        {
            throw new InvalidOperationException(why);
        }
        if (MdlLockstep)
        {
            WriteMdlLockstep(workDir, Array.Empty<string>());
            File.Copy(Path.Combine(Path.GetDirectoryName(_harness)!, LockstepRoot), Path.Combine(workDir, LockstepRoot), overwrite: true);
        }
        else if (module != DefaultMdlMeaning)
        {
            File.WriteAllText(Path.Combine(workDir, MdlSemanticsFile), SelectMeaning(File.ReadAllText(Path.Combine(_tlaDir, MdlSemanticsFile)), module, DefaultMdlMeaning, MdlSemanticsFile));
        }
    }

    /// <summary>
    /// With <see cref="MdlLockstep"/>, write the model directory's
    /// Ax25MdlSemantics.tla afresh: MdlLockstepSemantics.tla with the second
    /// meaning and the differences to look past (<paramref name="known"/>).
    /// </summary>
    public void WriteMdlLockstep(string workDir, IReadOnlyCollection<string> known)
    {
        var module = MdlMeaning.EndsWith(".tla", StringComparison.Ordinal) ? Path.GetFileNameWithoutExtension(MdlMeaning) : MdlMeaning;
        var template = File.ReadAllText(Path.Combine(Path.GetDirectoryName(_harness)!, MdlLockstepTemplate));
        File.WriteAllText(Path.Combine(workDir, MdlSemanticsFile), MdlLockstepSemantics(template, module, known));
    }

    private const string MdlSemanticsFile = "Ax25MdlSemantics.tla";
    private const string MdlLockstepTemplate = "MdlLockstepSemantics.tla";

    /// <summary>
    /// MdlLockstepSemantics.tla renamed to Ax25MdlSemantics, with its second
    /// meaning (the one INSTANCE line for MB) naming <paramref name="module"/>
    /// and MdlLockstepKnown the signatures in <paramref name="known"/>.
    /// </summary>
    public static string MdlLockstepSemantics(string template, string module, IReadOnlyCollection<string> known)
    {
        var header = new Regex("^-+ MODULE MdlLockstepSemantics -+(?=\\r?$)", RegexOptions.Multiline);
        var mb = new Regex("^MB == INSTANCE \\w+(?=\\r?$)", RegexOptions.Multiline);
        var knownLine = new Regex("^MdlLockstepKnown == \\{\\}(?=\\r?$)", RegexOptions.Multiline);
        if (header.Count(template) != 1 || mb.Count(template) != 1 || knownLine.Count(template) != 1)
            throw new InvalidOperationException($"{MdlLockstepTemplate} must contain exactly one MODULE MdlLockstepSemantics line, one 'MB == INSTANCE ...' line and one 'MdlLockstepKnown == {{}}' line");
        var renamed = header.Replace(template, "--------------------------- MODULE Ax25MdlSemantics --------------------------");
        renamed = mb.Replace(renamed, "MB == INSTANCE " + module);
        foreach (var k in known)
            if (k.Contains('"', StringComparison.Ordinal) || k.Contains('\\', StringComparison.Ordinal))
                throw new ArgumentException($"a lockstep signature cannot hold a quote or a backslash: {k}");
        return knownLine.Replace(renamed, "MdlLockstepKnown == " + Set(known));
    }

    private const string SemanticsFile = TlaEmitter.SemanticsModule + ".tla";

    private const string MdlMachine = "management_data_link";

    private const string LmMachine = "link_mux";

    /// <summary>Whether a JSON table directory carries the Link Multiplexer's pages.</summary>
    public static bool HasLmTables(string jsonDir) => File.Exists(Path.Combine(jsonDir, "link_mux_idle.g.json"));

    /// <summary>The MDL tables a Data Link model renders when the row's tables carry none (spec/json).</summary>
    public string? MdlTablesFallback { get; init; }

    /// <summary>Whether a JSON table directory carries the Management Data Link's pages.</summary>
    public static bool HasMdlTables(string jsonDir) => File.Exists(Path.Combine(jsonDir, "negotiating.g.json"));

    /// <summary>Whether <paramref name="name"/> is the file name of a generated tables module.</summary>
    private static bool IsGeneratedTables(string name) =>
        TlaEmitter.Machines.Any(m => string.Equals(TlaEmitter.FileNameFor(m.Machine), name, StringComparison.Ordinal));
    private const string LockstepTemplate = "LockstepSemantics.tla";

    /// <summary>The root module of a Lockstep pass: the Data Link's, or with <see cref="MdlLockstep"/> the MDL's for this harness.</summary>
    private string LockstepRoot => !MdlLockstep ? "Lockstep.tla" : Machine == MdlMachine ? "MdlLockstep.tla" : "MdlCoupledLockstep.tla";

    /// <summary>
    /// LockstepSemantics.tla renamed to Ax25Semantics, with its second meaning
    /// (the one INSTANCE line for MB) naming <paramref name="module"/>.
    /// </summary>
    public static string LockstepSemantics(string template, string module)
    {
        var header = new Regex("^-+ MODULE LockstepSemantics -+(?=\\r?$)", RegexOptions.Multiline);
        var mb = new Regex("^MB == INSTANCE \\w+(?=\\r?$)", RegexOptions.Multiline);
        if (header.Count(template) != 1 || mb.Count(template) != 1)
            throw new InvalidOperationException($"{LockstepTemplate} must contain exactly one MODULE LockstepSemantics line and one 'MB == INSTANCE ...' line");
        var renamed = header.Replace(template, "---------------------------- MODULE " + TlaEmitter.SemanticsModule + " ----------------------------");
        return mb.Replace(renamed, "MB == INSTANCE " + module);
    }

    /// <summary>
    /// Why <paramref name="meaning"/> cannot be selected, or null when it can: a module
    /// name must exist in <paramref name="tlaDir"/>; a .tla path must exist and must not
    /// share its name with a module in <paramref name="tlaDir"/> (it would replace that
    /// module in the model directory) or with the generated tables or the harness.
    /// </summary>
    public static string? CheckMeaning(string tlaDir, string meaning, string harness)
    {
        if (!meaning.EndsWith(".tla", StringComparison.Ordinal))
            return File.Exists(Path.Combine(tlaDir, meaning + ".tla")) ? null : $"meaning module {meaning}.tla not found in {tlaDir}";
        if (!File.Exists(meaning)) return $"meaning file {meaning} not found";
        var name = Path.GetFileName(meaning);
        if (File.Exists(Path.Combine(tlaDir, name)) || IsGeneratedTables(name) || name == Path.GetFileName(harness))
            return $"meaning file {name} has the name of a module the model already uses; rename it (and its MODULE line)";
        return null;
    }

    /// <summary>Ax25Semantics.tla with its EXTENDS line naming <paramref name="module"/> instead of the default meaning.</summary>
    public static string SelectMeaning(string semantics, string module) => SelectMeaning(semantics, module, DefaultMeaning, SemanticsFile);

    /// <summary>A semantics module with its EXTENDS line naming <paramref name="module"/> instead of <paramref name="defaultMeaning"/>.</summary>
    public static string SelectMeaning(string semantics, string module, string defaultMeaning, string file)
    {
        var extends = new Regex("^EXTENDS " + defaultMeaning + "(?=\\r?$)", RegexOptions.Multiline);
        if (extends.Count(semantics) != 1)
            throw new InvalidOperationException($"{file} must contain exactly one line 'EXTENDS {defaultMeaning}'");
        return extends.Replace(semantics, "EXTENDS " + module);
    }

    private static string Bool(bool b) => b ? "TRUE" : "FALSE";

    private static string Inv(int v) => v.ToString(CultureInfo.InvariantCulture);

    private static string Set(IEnumerable<string> items) => "{" + string.Join(", ", items.Select(i => "\"" + i + "\"")) + "}";

    /// <summary>
    /// Rows with T3, a local busy condition or UI datagrams check liveness with a weak
    /// fairness per one-shot layer 3 move as well (TwoStation.tla,
    /// QuiescenceLiveL3): their poll cycles would otherwise meet the
    /// disjunctive fairness while such a move waits.
    /// </summary>
    private static bool OneShotFair(ExplorerOptions o) => o.T3 || o.LocalBusy != FlowControlAt.None || o.UnitData != FlowControlAt.None;

    /// <summary>The TLC configuration for <paramref name="o"/> in one phase.</summary>
    /// <param name="dlLockstep">The Lockstep phase compares two Data Link meanings (LockstepSemantics.tla declares LockstepKnown), not two MDL meanings.</param>
    public static string Config(ExplorerOptions o, Phase phase, bool depthBound, IReadOnlyCollection<string>? known = null, bool dlLockstep = true)
    {
        bool On(Invariants i) => o.Invariants.HasFlag(i);
        var faults = new List<string>();
        if (o.Faults.HasFlag(FaultKinds.Drop)) faults.Add("drop");
        if (o.Faults.HasFlag(FaultKinds.Duplicate)) faults.Add("dup");
        if (o.Faults.HasFlag(FaultKinds.Reorder)) faults.Add("reorder");
        var flowAt = o.FlowControl switch
        {
            FlowControlAt.A => new[] { "A" },
            FlowControlAt.B => new[] { "B" },
            FlowControlAt.Both => new[] { "A", "B" },
            _ => Array.Empty<string>(),
        };
        var releaseAt = o.Release switch
        {
            ReleaseBy.A => new[] { "A" },
            ReleaseBy.Both => new[] { "A", "B" },
            _ => Array.Empty<string>(),
        };
        var abandonAt = o.Abandon switch
        {
            ReleaseBy.A => new[] { "A" },
            ReleaseBy.Both => new[] { "A", "B" },
            _ => Array.Empty<string>(),
        };
        var reconnectAt = o.Reconnect switch
        {
            ReconnectBy.A => new[] { "A" },
            ReconnectBy.Both => new[] { "A", "B" },
            _ => Array.Empty<string>(),
        };
        var busyAt = o.LocalBusy switch
        {
            FlowControlAt.A => new[] { "A" },
            FlowControlAt.B => new[] { "B" },
            FlowControlAt.Both => new[] { "A", "B" },
            _ => Array.Empty<string>(),
        };
        var unitDataAt = o.UnitData switch
        {
            FlowControlAt.A => new[] { "A" },
            FlowControlAt.B => new[] { "B" },
            FlowControlAt.Both => new[] { "A", "B" },
            _ => Array.Empty<string>(),
        };
        var t3At = o.T3At switch
        {
            FlowControlAt.A => new[] { "A" },
            FlowControlAt.B => new[] { "B" },
            FlowControlAt.Both => new[] { "A", "B" },
            _ => Array.Empty<string>(),
        };
        var stepChecks = new List<string>();
        if (On(Invariants.RejectCoherence)) stepChecks.Add("RejectCoherence");
        if (On(Invariants.Delivery)) stepChecks.Add("Delivery");
        if (On(Invariants.FlowOffDelivery)) stepChecks.Add("FlowOffDelivery");
        if (On(Invariants.BusyTracksFlow)) stepChecks.Add("BusyTracksFlow");
        if (On(Invariants.PeerBusyHold)) stepChecks.Add("PeerBusyHold");
        if (On(Invariants.BusyIndication)) stepChecks.Add("BusyIndication");
        if (On(Invariants.UnitData)) stepChecks.Add("UnitData");
        if (On(Invariants.FrameError)) stepChecks.Add("FrameError");
        if (On(Invariants.DisconnectKept)) stepChecks.Add("DisconnectKept");
        var injectAt = o.Inject switch
        {
            FlowControlAt.A => new[] { "A" },
            FlowControlAt.B => new[] { "B" },
            FlowControlAt.Both => new[] { "A", "B" },
            _ => Array.Empty<string>(),
        };
        var frameErrors = new List<string>();
        if (o.FrameErrors.HasFlag(FrameErrors.ControlField)) frameErrors.Add("control");
        if (o.FrameErrors.HasFlag(FrameErrors.InfoNotPermitted)) frameErrors.Add("info");
        if (o.FrameErrors.HasFlag(FrameErrors.Length)) frameErrors.Add("length");
        if (o.FrameErrors.HasFlag(FrameErrors.N1)) frameErrors.Add("n1");
        if (o.FrameErrors.HasFlag(FrameErrors.IResponse)) frameErrors.Add("iresp");

        var sb = new StringBuilder();
        sb.Append("\\* Generated by Packet.Sdl.TlaCheck from an explorer scenario; phase ").Append(phase).Append('\n');
        sb.Append("CONSTANTS\n");
        void C(string name, string value) => sb.Append("    ").Append(name).Append(" = ").Append(value).Append('\n');
        C("FramesAB", Inv(o.FramesAb));
        C("FramesBA", Inv(o.FramesBa));
        C("K", Inv(o.K));
        C("Srej", Bool(o.Srej));
        C("N2", Inv(o.N2));
        C("Budget", Inv(o.Budget));
        C("Faults", Set(faults));
        C("InteriorDropsOnly", Bool(o.DropScope == DropScope.InteriorI));
        C("Seed", o.Seed switch
        {
            SeedKind.Connected => "\"connected\"",
            SeedKind.Disconnected => "\"disconnected\"",
            _ => "\"awaiting-v22\"",
        });
        C("Mod128A", Bool(o.Modulo128A));
        C("Mod128B", Bool(o.Modulo128B));
        C("DataAfterConfirm", Bool(o.DataAfterConfirm));
        C("PeerDeclinesSabme", Bool(o.PeerDeclinesSabme));
        C("Peer", o.Peer switch
        {
            PeerKind.Tables => "\"tables\"",
            PeerKind.V20Frmr => "\"v20-frmr\"",
            _ => "\"v20-dm\"",
        });
        C("FlowAt", Set(flowAt));
        C("ReleaseAt", Set(releaseAt));
        C("ReleaseEarly", Bool(o.ReleaseEarly));
        C("AbandonAt", Set(abandonAt));
        C("ReconnectAt", Set(reconnectAt));
        C("DataBeforeConfirm", Bool(o.DataBeforeConfirm));
        C("AcceptGiveUp", Bool(o.AcceptGiveUp));
        C("BusyAt", Set(busyAt));
        C("LongBusy", Bool(o.LongBusy));
        C("T3Moves", Bool(o.T3));
        C("T3At", Set(t3At));
        C("DataAfterReconnect", Bool(o.DataAfterReconnect));
        C("UnitDataAt", Set(unitDataAt));
        C("UiForm", o.UiForm switch
        {
            UiForm.Poll => "\"poll\"",
            UiForm.Response => "\"response\"",
            UiForm.Oversize => "\"long\"",
            _ => "\"plain\"",
        });
        C("FrameErrors", Set(frameErrors));
        C("InjectAt", Set(injectAt));
        static string Form(InjectedFrame f) => f switch
        {
            InjectedFrame.RejPoll => "\"rej-poll\"",
            InjectedFrame.SrejCommand => "\"srej-command\"",
            InjectedFrame.SrejPoll => "\"srej-poll\"",
            InjectedFrame.UaF0 => "\"ua-f0\"",
            InjectedFrame.Frmr => "\"frmr\"",
            InjectedFrame.IFrame => "\"i-frame\"",
            InjectedFrame.IPoll => "\"i-poll\"",
            InjectedFrame.IPollAhead => "\"i-poll-ahead\"",
            InjectedFrame.IPollStale => "\"i-poll-stale\"",
            _ => "\"none\"",
        };
        C("InjectForm", Form(o.InjectedFrame));
        C("InjectThen", Form(o.InjectedThen));
        C("FlowRounds", Inv(o.FlowRounds));
        C("FlowOffAfter", Inv(o.FlowOffAfterDelivered));
        C("StepChecks", Set(stepChecks));
        C("TimerRecoveryQuiescent", Bool(o.TimerRecoveryIsQuiescent));
        C("RejMayEqualVs", Bool(o.RejMayEqualVs));
        C("MaxDepth", Inv(o.MaxDepth));
        // The coupled MDL (packet-net/ax25sdl#158 PR 3); constants of no effect without one.
        var mc = o.Mdl ?? new MdlCoupling();
        IEnumerable<string> CapsSet(Station st, bool on) =>
            Packet.Sdl.Interpreter.ManagementDataLinkMachine.CapabilityAtoms.Where(a => mc.Caps(st)[a] == on && Packet.Sdl.Interpreter.ManagementDataLinkMachine.DefaultCapability(a) != on);
        C("Coupled", Bool(o.Mdl is not null));
        C("MdlTiming", mc.Timing switch { MdlTiming.Idle => "\"idle\"", MdlTiming.AfterUa => "\"after-ua\"", _ => "\"before-sabme\"" });
        C("XidRouting", mc.Routing == XidRouting.Demux ? "\"demux\"" : "\"as-drawn\"");
        C("PeerXid", mc.PeerXid switch { PeerXid.Mdl => "\"mdl\"", PeerXid.Frmr => "\"frmr\"", PeerXid.Ignore => "\"ignore\"", _ => "\"dm\"" });
        C("NM201", Inv(mc.Nm201));
        C("MdlLowAt", Set(mc.LowLimitAt.Select(ch => ch.ToString())));
        C("MdlCapOnA", Set(CapsSet(Station.A, true)));
        C("MdlCapOffA", Set(CapsSet(Station.A, false)));
        C("MdlCapOnB", Set(CapsSet(Station.B, true)));
        C("MdlCapOffB", Set(CapsSet(Station.B, false)));
        C("MdlChecks", Set(Enum.GetValues<MdlChecks>().Where(c => c is not (MdlChecks.None or MdlChecks.Default or MdlChecks.CoupledDefault) && mc.Checks.HasFlag(c)).Select(c => c.ToString())));
        C("MdlUndrawnIgnore", Bool(mc.UndrawnIgnore));
        // The Link Multiplexer (packet-net/ax25sdl#158 PR 4); constants of no effect without one.
        var lc = o.Lm ?? new LmCoupling();
        C("LmOn", Bool(o.Lm is not null));
        C("LmPhy", lc.Phy == PhyKind.Immediate ? "\"immediate\"" : "\"move\"");
        C("LmServe", Bool(lc.Readings.ServeQueues));
        C("LmHalt", Bool(lc.Readings.HaltOnReplace));
        C("LmSeizedStays", Bool(lc.Readings.SeizedStays));
        C("LmBusyAt", Set(lc.BusyAt.Select(ch => ch.ToString())));
        C("LmDlRelease", Bool(lc.DlRelease));
        C("LmChecks", Set(Enum.GetValues<LmChecks>().Where(c => c is not (LmChecks.None or LmChecks.Default) && lc.Checks.HasFlag(c)).Select(c => c.ToString())));
        C("LmConfirmDl", Bool(lc.Readings.ConfirmToDl));
        // A second link at station A (packet-net/ax25sdl#158 PR 5).
        C("Link2On", Bool(lc.Link2 is not null));
        C("Link2AB", Inv(lc.Link2?.FramesAc ?? 0));
        C("Link2BA", Inv(lc.Link2?.FramesCa ?? 0));
        if (phase == Phase.Lockstep && dlLockstep) C("LockstepKnown", Set(known ?? Array.Empty<string>()));

        switch (phase)
        {
            case Phase.Safety:
            case Phase.Deadlock:
            case Phase.Coverage:
                sb.Append("INIT Init\nNEXT Next\n");
                sb.Append("INVARIANTS NoStepViolation");
                if (On(Invariants.DefinedState)) sb.Append(" DefinedState");
                if (On(Invariants.SequenceSanity)) sb.Append(" SequenceSanity");
                if (On(Invariants.AckCoherence)) sb.Append(" AckCoherence");
                sb.Append('\n');
                // The VIEW leaves out `last`, so distinct states are the explorer's.
                if (phase != Phase.Coverage) sb.Append("VIEW View\n");
                break;
            case Phase.Lockstep:
                // Only the lockstep check; other violations end a path but are not reported.
                // The row's state invariants become constraints too: a state that breaks one is not
                // explored further, as the safety search would have stopped there.
                sb.Append("INIT Init\nNEXT Next\nINVARIANT LockstepAgree\nCONSTRAINT LockstepGo");
                if (On(Invariants.DefinedState)) sb.Append(" DefinedState");
                if (On(Invariants.SequenceSanity)) sb.Append(" SequenceSanity");
                if (On(Invariants.AckCoherence)) sb.Append(" AckCoherence");
                sb.Append("\nVIEW View\n");
                break;
            case Phase.Quiescence:
                sb.Append("SPECIFICATION Spec\nPROPERTY ").Append(OneShotFair(o) ? "QuiescenceLiveL3" : "QuiescenceLive").Append('\n');
                break;
            case Phase.TimerFree:
                sb.Append("SPECIFICATION Spec\nPROPERTY ").Append(OneShotFair(o) ? "TimerFreeLiveL3" : "TimerFreeLive").Append('\n');
                break;
            default:
                break;
        }
        if (depthBound) sb.Append("CONSTRAINT WithinDepth\n");
        return sb.ToString();
    }

    public TlcResult Run(string workDir, ExplorerOptions o, Phase phase, bool depthBound, IReadOnlyCollection<string>? known = null) =>
        RunConfig(workDir, Config(o, phase, depthBound, known, dlLockstep: !MdlLockstep), phase);

    /// <summary>One TLC pass of <paramref name="phase"/> under a ready configuration (the MDL harness writes its own, <see cref="MdlCheck.Config"/>).</summary>
    public TlcResult RunConfig(string workDir, string config, Phase phase)
    {
        var identity = PassIdentity(config, phase);
        var plan = Resume && KeepProgress ? Checkpoint.Plan(workDir, phase, identity, _workers) : new PassPlan(PassAction.Fresh);
        if (plan.Why.Length > 0) Console.Error.WriteLine($"resume: {Path.GetFileName(workDir)} {phase} runs from the start: {plan.Why}");
        if (plan.Action == PassAction.Reuse)
        {
            var done = plan.Done!;
            var reused = Parse(File.ReadAllText(Checkpoint.OutFile(workDir, phase)), TimeSpan.FromTicks(done.ElapsedTicks));
            if (phase == Phase.Coverage) reused = reused with { Arms = done.Arms!.ToHashSet(StringComparer.Ordinal) };
            return reused with { Resumed = "reused" };
        }
        for (var attempt = 1; plan.Action == PassAction.Recover; attempt++)
        {
            var recovered = RunTlc(workDir, phase, config, identity, plan);
            if (recovered.Kind != "error") return recovered with { Resumed = "recovered" };
            var done = RecoveryCompleted(Checkpoint.OutFile(workDir, phase));
            // Killed (out of memory, a stop), during or after the recovery: the
            // checkpoint is not at fault, so it stays for the next --resume.
            if (recovered.Killed) return recovered with { Resumed = done ? "recovered" : "recovery interrupted" };
            if (!done)
            {
                // TLC exited on its own without reading the checkpoint back: it is unusable.
                Console.Error.WriteLine($"resume: {Path.GetFileName(workDir)} {phase} failed to recover from its checkpoint ({recovered.Message}); running it from the start");
                break;
            }
            // TLC recovered, then failed on its own. TLC 1.7.4 has been seen to throw at
            // once after "Recovery completed." and then recover cleanly from the
            // checkpoint it writes as it stops on an error, so try once more; after
            // that the checkpoint stays (the failure may be the heap) and the cell
            // is recorded as failed.
            if (attempt >= 2) return recovered with { Resumed = "recovered" };
            plan = Checkpoint.Plan(workDir, phase, identity, _workers);
            Console.Error.WriteLine($"resume: {Path.GetFileName(workDir)} {phase} failed after recovering from its checkpoint ({recovered.Message}); "
                + (plan.Action == PassAction.Recover ? "recovering once more" : "running it from the start"));
        }
        return RunTlc(workDir, phase, config, identity, new PassPlan(PassAction.Fresh));
    }

    /// <summary>TLC's line once it has read a checkpoint back (EC.TLC_CHECKPOINT_RECOVER_END).</summary>
    private const string RecoveryDone = "Recovery completed.";

    private static bool RecoveryCompleted(string outFile) =>
        File.Exists(outFile) && File.ReadLines(outFile).Any(l => l.StartsWith(RecoveryDone, StringComparison.Ordinal));

    /// <summary>
    /// What a pass's verdict depends on besides the model's modules: its
    /// configuration, the TLC options that change what it checks or reports
    /// (workers, deadlock, liveness, dump, the root module) and the jar.
    /// A finished pass or a checkpoint is used again only under the same.
    /// </summary>
    internal string PassIdentity(string config, Phase phase)
    {
        var jar = new FileInfo(_jar);
        return config + "\n" + string.Join(' ', ResultArguments(phase)) + "\n" + jar.Name + " " + (jar.Exists ? jar.Length : 0).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The TLC options that bear on a pass's verdict.</summary>
    private IEnumerable<string> ResultArguments(Phase phase)
    {
        yield return "-workers";
        yield return Inv(_workers);
        // The harness's Rest stutter means TLC's deadlock check is exactly the
        // explorer's; every other phase leaves it to the Deadlock phase.
        if (phase != Phase.Deadlock) yield return "-deadlock";
        if (phase == Phase.Coverage)
        {
            yield return "-dump";
            yield return "states";
        }
        if (phase is Phase.Quiescence or Phase.TimerFree)
        {
            yield return "-lncheck";
            yield return "final";
        }
        yield return phase == Phase.Lockstep ? LockstepRoot : Path.GetFileName(_harness);
    }

    /// <summary>
    /// TLC's command line for one pass. <paramref name="fp"/> is the
    /// fingerprint polynomial, given whenever the pass checkpoints or recovers
    /// (a recovery under another polynomial counts states again);
    /// <paramref name="checkpoint"/> turns on TLC's checkpoints.
    /// </summary>
    internal List<string> Arguments(Phase phase, string meta, string tmp, int? fp, bool checkpoint, string? recoverDir)
    {
        var args = new List<string>
        {
            "-XX:+UseParallelGC", "-Xmx" + _heap, "-Djava.io.tmpdir=" + tmp,
            "-cp", _jar, "tlc2.TLC",
            "-metadir", meta, "-config", "MC_" + phase + ".cfg", "-nowarning",
        };
        if (fp is { } f) args.AddRange(["-fp", Inv(f)]);
        if (checkpoint) args.AddRange(["-checkpoint", Inv(CheckpointMinutes)]);
        if (recoverDir is not null) args.AddRange(["-recover", recoverDir]);
        args.AddRange(ResultArguments(phase));
        return args;
    }

    // The TLC processes running now, so a stopped TlaCheck can stop them too (StopAll).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Process, byte> Running = new();
    private static volatile bool _stopping;

    /// <summary>
    /// TlaCheck is being stopped (SIGTERM, Ctrl-C): stop every TLC it started
    /// and hold the threads that ran them, so nothing more is recorded and no
    /// checkpoint is deleted. TLC's checkpoints are files, so a later
    /// --resume continues from the last one.
    /// </summary>
    public static void StopAll()
    {
        List<Process> running;
        // Under the same lock as starting a TLC, so none starts after this and escapes.
        lock (StartGate)
        {
            _stopping = true;
            running = Running.Keys.ToList();
        }
        foreach (var p in running)
        {
            try
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(10_000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private static readonly Lock StartGate = new();

    /// <summary>Start TLC and register it for <see cref="StopAll"/>, or hold for good once TlaCheck is stopping.</summary>
    private static Process Start(ProcessStartInfo psi)
    {
        lock (StartGate)
        {
            if (!_stopping)
            {
                var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start java");
                Running[p] = 0;
                return p;
            }
        }
        Thread.Sleep(Timeout.Infinite);
        throw new InvalidOperationException("unreachable");
    }

    private static void HoldIfStopping()
    {
        if (_stopping) Thread.Sleep(Timeout.Infinite);
    }

    private TlcResult RunTlc(string workDir, Phase phase, string config, string identity, PassPlan plan)
    {
        var cfgName = "MC_" + phase + ".cfg";
        File.WriteAllText(Path.Combine(workDir, cfgName), config);
        var meta = Checkpoint.MetaDir(workDir, phase);
        var recover = plan.Action == PassAction.Recover;
        if (!recover && Directory.Exists(meta)) Directory.Delete(meta, recursive: true);
        var tmp = Path.Combine(workDir, "jtmp");
        Directory.CreateDirectory(tmp);
        var checkpointing = CheckpointMinutes > 0 && Checkpoint.Recoverable(phase);
        // TLC's time on the pass before this run (up to the checkpoint it resumes from).
        var before = recover ? TimeSpan.FromTicks(plan.Progress!.ElapsedTicks) : TimeSpan.Zero;
        // A recovered pass keeps its recorded polynomial even with checkpoints now off.
        var progress = recover ? plan.Progress!
            : checkpointing ? new PassProgress(Checkpoint.Hash(identity), Random.Shared.Next(Checkpoint.FpCount), _workers, 0)
            : null;
        if (checkpointing)
        {
            Directory.CreateDirectory(meta);
            Checkpoint.WriteProgress(workDir, phase, progress!);
        }

        var psi = new ProcessStartInfo("java")
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // TLC extracts its standard modules into java.io.tmpdir; keep them in
        // the model directory rather than the shared /tmp.
        foreach (var a in Arguments(phase, meta, tmp, progress?.Fp, checkpointing, recover ? plan.CheckpointDir : null)) psi.ArgumentList.Add(a);

        // A Coverage run's dump: a named pipe read as TLC writes it, or (no FIFOs) the file, read after.
        var dump = Path.Combine(workDir, DumpFile);
        Task<HashSet<string>>? pipe = null;
        if (phase == Phase.Coverage)
        {
            if (DumpPipe.TryCreate(dump)) pipe = DumpPipe.Drain(dump);
            else
            {
                File.Delete(dump);
                if (!OperatingSystem.IsWindows() && Interlocked.Exchange(ref _fallbackWarned, 1) == 0)
                    Console.Error.WriteLine($"warning: could not make a named pipe for the coverage dump; writing it to disk ({DumpFile} in each model directory), which can take tens of GB per cell");
            }
        }
        HashSet<string> Arms(bool timedOut)
        {
            if (pipe is not null)
            {
                var reader = pipe;
                pipe = null;
                // As the file read did: a run cut short reports no arms (and stays a timeout if the reader failed).
                if (!timedOut) return DumpPipe.Finish(dump, reader);
                try { DumpPipe.Finish(dump, reader); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
                return new HashSet<string>(StringComparer.Ordinal);
            }
            if (!timedOut) return ReadArms(workDir);
            File.Delete(dump);
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var sw = Stopwatch.StartNew();
        try
        {
            using var p = Start(psi);
            // Each completed checkpoint records TLC's time so far, so a recovered pass counts the time before it.
            Action? onCheckpoint = !checkpointing ? null : () =>
            {
                try { Checkpoint.WriteProgress(workDir, phase, progress! with { ElapsedTicks = (before + sw.Elapsed).Ticks }); }
                catch (IOException ex) { Console.Error.WriteLine($"warning: {Path.GetFileName(workDir)} {phase}: could not record a checkpoint's progress: {ex.Message}"); }
            };
            var stdout = ReadOutput(p.StandardOutput, onCheckpoint, Checkpoint.OutFile(workDir, phase));
            var stderr = p.StandardError.ReadToEndAsync();
            var exited = p.WaitForExit(_timeout);
            HoldIfStopping();
            if (!exited)
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                p.WaitForExit();
                Running.TryRemove(p, out _);
                File.WriteAllText(Checkpoint.OutFile(workDir, phase), stdout.Result + stderr.Result);
                // A checkpointed pass keeps its metadir, so a rerun with a larger --timeout continues it.
                if (progress is not null && KeepProgress) Tidy(tmp);
                else Tidy(meta, tmp);
                return new TlcResult("timeout", null, 0, 0, 0, Array.Empty<TlcStep>(), before + sw.Elapsed, $"no verdict within {_timeout.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s",
                    phase == Phase.Coverage ? Arms(timedOut: true) : null);
            }
            p.WaitForExit();
            Running.TryRemove(p, out _);
            HoldIfStopping();
            var text = stdout.Result + stderr.Result;
            File.WriteAllText(Checkpoint.OutFile(workDir, phase), text);
            var result = Parse(text, before + sw.Elapsed);
            // Exit codes from 128 up are a signal: 137 SIGKILL, 143 SIGTERM (java's own exit on it).
            if (result.Kind == "error") result = result with { Killed = p.ExitCode >= 128 };
            if (result.Kind == "error" && result.Message.Length == 0)
                result = result with { Message = $"TLC stopped without a verdict (exit code {p.ExitCode.ToString(CultureInfo.InvariantCulture)})" };
            // A checkpointed pass that gave no verdict (TLC killed, say) keeps its metadir for a resumed run.
            if (progress is not null && KeepProgress && !result.IsVerdict) Tidy(tmp);
            else Tidy(meta, tmp);
            if (phase == Phase.Coverage) result = result with { Arms = Arms(timedOut: false) };
            if (KeepProgress && result.IsVerdict && Checkpoint.Reusable(phase))
                Checkpoint.WriteDone(workDir, phase, new PassDone(Checkpoint.Hash(identity), result.Elapsed.Ticks, result.Arms?.Order(StringComparer.Ordinal).ToList()));
            return result;
        }
        finally
        {
            // TLC never started, or something threw: the reader still finishes and the pipe goes.
            if (pipe is not null) DumpPipe.Finish(dump, pipe);
        }
    }

    /// <summary>
    /// Read TLC's standard output to its end, exactly as written, copying it
    /// to <paramref name="outFile"/> as it arrives (flushed), so a running
    /// pass's progress can be read (<c>--progress</c>), and calling
    /// <paramref name="onCheckpoint"/> each time TLC reports a checkpoint
    /// completed. Once TLC exits the caller writes the whole output (standard
    /// output, then standard error) over the file, as before. A partial file
    /// is never taken for a finished pass: that needs <c>tlc_&lt;Phase&gt;.done</c>,
    /// written only after a verdict.
    /// </summary>
    private static Task<string> ReadOutput(StreamReader output, Action? onCheckpoint, string outFile) =>
        Task.Run(async () =>
        {
            var text = new StringBuilder();
            var buffer = new char[1 << 14];
            // The start of the current line, enough to recognise the one line wanted.
            var line = new StringBuilder();
            StreamWriter? copy = null;
            try { copy = new StreamWriter(new FileStream(outFile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)); }
            catch (IOException) { }
            try
            {
                int n;
                while ((n = await output.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    text.Append(buffer, 0, n);
                    if (copy is not null)
                    {
                        try
                        {
                            copy.Write(buffer, 0, n);
                            copy.Flush();
                        }
                        catch (IOException)
                        {
                            copy = null;
                        }
                    }
                    if (onCheckpoint is null) continue;
                    for (var i = 0; i < n; i++)
                    {
                        if (buffer[i] == '\n')
                        {
                            if (line.ToString().StartsWith(CheckpointDone, StringComparison.Ordinal)) onCheckpoint();
                            line.Clear();
                        }
                        else if (line.Length < CheckpointDone.Length)
                        {
                            line.Append(buffer[i]);
                        }
                    }
                }
            }
            finally
            {
                try { copy?.Dispose(); } catch (IOException) { }
            }
            return text.ToString();
        });

    /// <summary>TLC's line once a checkpoint is committed (EC.TLC_CHECKPOINT_END).</summary>
    private const string CheckpointDone = "Checkpointing completed";

    // Set once the file fallback has been reported, so the warning prints once per process.
    private static int _fallbackWarned;

    /// <summary>The file TLC's <c>-dump states</c> writes, in the model directory.</summary>
    private const string DumpFile = "states.dump";

    /// <summary>
    /// Removes what a pass left in a model directory: its output and done files, its
    /// config, its metadir (many GB from a killed pass) and, for Coverage, the dump (a
    /// pipe or a file). A cell whose pass is no longer run (a capped cell's Coverage)
    /// would otherwise show as that pass "in progress" in <c>--progress</c> for good.
    /// </summary>
    public static void DropPass(string workDir, Phase phase)
    {
        foreach (var f in new[] { Checkpoint.OutFile(workDir, phase), Checkpoint.DoneFile(workDir, phase), Path.Combine(workDir, "MC_" + phase + ".cfg") }.Concat(phase == Phase.Coverage ? [Path.Combine(workDir, DumpFile)] : []))
            if (File.Exists(f)) File.Delete(f);
        Tidy(Checkpoint.MetaDir(workDir, phase));
    }

    /// <summary>
    /// TLC's fingerprint and queue files and its extracted standard modules are not read
    /// again once a run is over (a checkpointed pass that timed out keeps its metadir); on a shared self-hosted runner, kept for every row, they
    /// fill the disk. (A Coverage run's dump is a pipe, or, without FIFOs, a file deleted by <see cref="ReadArms(string)"/>.)
    /// </summary>
    private static void Tidy(params string[] dirs)
    {
        foreach (var d in dirs)
            if (Directory.Exists(d)) Directory.Delete(d, recursive: true);
    }

    private static readonly Regex Quoted = new(@"""((?:[^""\\]|\\.)*)""");

    /// <summary>
    /// The table arms on any state of a Coverage run's dump left as a file
    /// (where the platform has no FIFOs). The dump of a large cell runs to
    /// tens of gigabytes, so it is streamed a line at a time and deleted once read.
    /// </summary>
    public static HashSet<string> ReadArms(string workDir)
    {
        var arms = new HashSet<string>(StringComparer.Ordinal);
        var dump = Path.Combine(workDir, DumpFile);
        if (!File.Exists(dump)) return arms;
        using (var reader = new StreamReader(dump)) ReadArms(reader, arms);
        File.Delete(dump);
        return arms;
    }

    /// <summary>
    /// Add to <paramref name="arms"/> the table arms (State/transition,
    /// Subroutine:path) in the <c>arms |-></c> field of every state of a
    /// Coverage run's dump, read a line at a time from <paramref name="dump"/>.
    /// </summary>
    public static void ReadArms(TextReader dump, ISet<string> arms)
    {
        StringBuilder? field = null;
        while (dump.ReadLine() is { } line)
        {
            var at = line.IndexOf("arms |->", StringComparison.Ordinal);
            if (field is null && at < 0) continue;
            field ??= new StringBuilder();
            field.Append(at >= 0 ? line[at..] : line).Append(' ');
            var text = field.ToString();
            var open = text.IndexOf('{', StringComparison.Ordinal);
            if (open < 0) continue;
            var close = text.IndexOf('}', open);
            if (close < 0) continue;
            foreach (Match q in Quoted.Matches(text[open..close])) arms.Add(q.Groups[1].Value);
            field = null;
        }
    }

    private static readonly Regex StatesLine = new(@"^(\d+) states generated, (\d+) distinct states found", RegexOptions.Multiline);
    private static readonly Regex DepthLine = new(@"The depth of the complete state graph search is (\d+)\.", RegexOptions.Multiline);
    private static readonly Regex InvariantLine = new(@"^Error: Invariant (\w+) is violated", RegexOptions.Multiline);
    private static readonly Regex StateHeader = new(@"^(?:State )?(\d+): (.*)$");
    private static readonly Regex VariableLine = new(@"^/\\ (\w+) = (.*)$");

    public static TlcResult Parse(string text, TimeSpan elapsed)
    {
        long generated = 0, distinct = 0;
        foreach (Match m in StatesLine.Matches(text))
        {
            generated = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            distinct = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        }
        var depth = 0;
        var dm = DepthLine.Match(text);
        if (dm.Success) depth = int.Parse(dm.Groups[1].Value, CultureInfo.InvariantCulture);

        // Each state prints as "State n: <action>" followed by one "/\ var = value"
        // block per variable, a value possibly running over several lines.
        var trace = new List<TlcStep>();
        Dictionary<string, string>? fields = null;
        string? variable = null;
        var value = new StringBuilder();
        void Flush()
        {
            if (fields is null || variable is null) return;
            var v = value.ToString();
            if (variable == "viol")
            {
                fields["viol"] = Field(v, "kind");
                fields["violAt"] = Field(v, "at");
                fields["violMsg"] = Field(v, "msg");
            }
            else if (variable == "last")
            {
                fields["move"] = Field(v, "move");
                fields["at"] = Field(v, "at");
                fields["tid"] = Field(v, "tid");
                fields["lossy"] = Field(v, "lossy");
            }
            variable = null;
            value.Clear();
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var h = StateHeader.Match(line);
            if (h.Success)
            {
                Flush();
                fields = new Dictionary<string, string>(StringComparer.Ordinal);
                trace.Add(new TlcStep(int.Parse(h.Groups[1].Value, CultureInfo.InvariantCulture), h.Groups[2].Value, fields));
                continue;
            }
            var f = VariableLine.Match(line);
            if (f.Success && fields is not null)
            {
                Flush();
                variable = f.Groups[1].Value;
                value.Append(f.Groups[2].Value);
                continue;
            }
            if (line.Length == 0 || !line.StartsWith(' '))
            {
                Flush();
                if (line.Length == 0) fields = null;
                continue;
            }
            if (variable is not null) value.Append(' ').Append(line.Trim());
        }
        Flush();

        string kind;
        string? invariant = null;
        var im = InvariantLine.Match(text);
        if (im.Success)
        {
            kind = "invariant";
            invariant = im.Groups[1].Value;
        }
        else if (text.Contains("Error: Deadlock reached.", StringComparison.Ordinal)) kind = "deadlock";
        else if (text.Contains("Error: Temporal properties were violated.", StringComparison.Ordinal)) kind = "temporal";
        else if (text.Contains("Model checking completed. No error has been found.", StringComparison.Ordinal)) kind = "clean";
        else kind = "error";

        var message = kind == "error"
            // The harness's start-up check of the meaning interface names the missing fields; put it first.
            ? string.Join(" | ", text.Split('\n').Where(l => l.Contains("meaning interface:", StringComparison.Ordinal)).Select(l => l.Trim().Trim('"'))
                .Concat(text.Split('\n').Where(l => l.StartsWith("Error", StringComparison.Ordinal) || l.Contains("Exception", StringComparison.Ordinal))).Take(4))
            : "";
        return new TlcResult(kind, invariant, generated, distinct, depth, trace, elapsed, message);
    }

    /// <summary>The first string field <paramref name="name"/> in a printed record value.</summary>
    private static string Field(string record, string name)
    {
        var m = Regex.Match(record, @"\b" + name + @" \|-> ""((?:[^""\\]|\\.)*)""");
        return m.Success ? m.Groups[1].Value.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal) : "";
    }
}
