using System.Globalization;
using System.Text;
using System.Text.Json;
using Packet.Sdl.IR;

namespace Packet.Sdl.CodeGen.Tla;

/// <summary>
/// TLA+ emitter. Renders one machine's emitted JSON tables (the
/// <c>spec/json</c> directory, or a fixture copy of it) as a TLA+ module of
/// constant data for the TLC model checker: per state page and event, the
/// transitions in file order; per subroutine, its paths; each with its guard,
/// loop regions, action chain and next state.
/// </summary>
/// <remarks>
/// <para>
/// <b>Input is the JSON, not the YAML IR.</b> The JSON tables are exactly
/// what the reference interpreter and the two-station explorer execute, so
/// generating from them means TLC and the explorer check the same bytes; and
/// the explorer's pre-fix fixtures (<c>tables-pre38</c>, <c>tables-pre40</c>)
/// exist only as JSON.
/// </para>
/// <para>
/// <b>Data, like the other backends.</b> As the C#, Go, TS, Rust, C and
/// Python emitters emit the tables as data for a hand-written runtime, this
/// one emits them as TLA+ values for a hand-written TLA+ runtime,
/// <c>spec/tla/Ax25Semantics.tla</c>, which says what each verb and atom
/// means (the catalogues name them but do not define them) and runs the
/// tables the way the reference interpreter does. Nothing protocol-specific
/// is written by this emitter. Emitting the tables as operators instead was
/// tried first and abandoned: TLC's start-up level analysis unfolds every
/// operator application site separately, and a compiled table cost it about
/// fifteen seconds per run before a single state was explored.
/// </para>
/// <para>
/// One module per machine (<see cref="ModuleNameFor"/>): the Data Link's is
/// <c>Ax25DataLinkTables</c>, the Management Data Link's <c>Ax25MdlTables</c>
/// and the Link Multiplexer's <c>Ax25LmTables</c>. TLA+ module names cannot
/// contain a dot, so the generated files are named after the module rather
/// than with a <c>.g.</c> infix; their headers say they are generated.
/// </para>
/// </remarks>
public static class TlaEmitter
{
    /// <summary>The Data Link machine's id in the JSON tables.</summary>
    public const string DataLink = "data_link";

    /// <summary>The Data Link tables module, the one the harness extends.</summary>
    public const string ModuleName = "Ax25DataLinkTables";
    public const string FileName = ModuleName + ".tla";
    public const string SemanticsModule = "Ax25Semantics";

    /// <summary>
    /// The machines rendered as TLA+ modules, each with its module name: the
    /// Data Link, the Management Data Link (C5) and the Link Multiplexer (C3),
    /// the machines packet-net/ax25sdl#158 brings into both checkers.
    /// </summary>
    public static readonly IReadOnlyList<(string Machine, string Module)> Machines =
    [
        (DataLink, ModuleName),
        ("management_data_link", "Ax25MdlTables"),
        ("link_mux", "Ax25LmTables"),
    ];

    /// <summary>The module name for <paramref name="machine"/>'s tables.</summary>
    /// <exception cref="ArgumentException">The machine is not one of <see cref="Machines"/>.</exception>
    public static string ModuleNameFor(string machine)
    {
        foreach (var (m, module) in Machines)
            if (string.Equals(m, machine, StringComparison.Ordinal)) return module;
        throw new ArgumentException($"no TLA+ module name for machine `{machine}` (known: {string.Join(", ", Machines.Select(x => x.Machine))})", nameof(machine));
    }

    /// <summary>The file name for <paramref name="machine"/>'s tables module.</summary>
    public static string FileNameFor(string machine) => ModuleNameFor(machine) + ".tla";

    /// <summary>Whether <paramref name="jsonDir"/>'s index lists a state page of <paramref name="machine"/> (fixture copies may hold the Data Link only).</summary>
    public static bool HasMachine(string jsonDir, string machine)
    {
        var indexPath = Path.Combine(jsonDir, "index.json");
        if (!File.Exists(indexPath)) return false;
        using var index = JsonDocument.Parse(File.ReadAllText(indexPath));
        return index.RootElement.GetProperty("pages").EnumerateArray().Any(e =>
            string.Equals(e.GetProperty("machine").GetString(), machine, StringComparison.Ordinal)
            && (!e.TryGetProperty("kind", out var k) || k.GetString() == "state"));
    }

    // ─── Table model (read from the JSON) ─────────────────────────────

    private sealed record Action(string Verb, string Kind);

    private sealed record Loop(int Start, int Length, GuardTermIR Predicate, bool TestAtEnd);

    private sealed record Transition(string Id, string On, string GuardText, IReadOnlyList<GuardTermIR> Guard,
        IReadOnlyList<Action> Actions, string Next, IReadOnlyList<Loop> Loops);

    private sealed record StatePage(string State, string Figure, IReadOnlyList<Transition> Transitions, IReadOnlyList<string> Saves);

    private sealed record SubPath(string Id, string GuardText, IReadOnlyList<GuardTermIR> Guard,
        IReadOnlyList<Action> Actions, IReadOnlyList<Loop> Loops);

    private sealed record Subroutine(string Name, string Figure, IReadOnlyList<SubPath> Paths);

    /// <summary>Read the JSON tables of <paramref name="machine"/> from <paramref name="jsonDir"/> and render the module.</summary>
    /// <exception cref="InvalidDataException">The directory has no index.json, a page is malformed, or the tables use a shape the emitter cannot render.</exception>
    public static string EmitFromJsonDir(string jsonDir, string machine = DataLink)
    {
        var moduleName = ModuleNameFor(machine);
        var indexPath = Path.Combine(jsonDir, "index.json");
        if (!File.Exists(indexPath))
            throw new InvalidDataException($"no index.json in {jsonDir}: is this a spec/json output directory?");

        using var index = JsonDocument.Parse(File.ReadAllText(indexPath));
        var states = new List<StatePage>();
        var subs = new List<Subroutine>();
        foreach (var entry in index.RootElement.GetProperty("pages").EnumerateArray())
        {
            if (!string.Equals(entry.GetProperty("machine").GetString(), machine, StringComparison.Ordinal))
                continue;
            var file = entry.GetProperty("file").GetString() ?? throw new InvalidDataException($"{indexPath}: page entry with null file");
            var pagePath = Path.Combine(jsonDir, file);
            using var page = JsonDocument.Parse(File.ReadAllText(pagePath));
            var root = page.RootElement;
            var figure = root.GetProperty("source").GetProperty("figure").GetString() ?? "";
            switch (root.GetProperty("kind").GetString())
            {
                case "state":
                    states.Add(new StatePage(
                        root.GetProperty("state").GetString() ?? throw new InvalidDataException($"{pagePath}: null state"),
                        figure,
                        root.GetProperty("transitions").EnumerateArray().Select(t => new Transition(
                            Str(t, "id"), Str(t, "on"), Str(t, "guard"), GuardExpression.Parse(Str(t, "guard")),
                            ReadActions(t), Str(t, "next"), ReadLoops(t))).ToList(),
                        ReadSaves(root)));
                    break;
                case "subroutines":
                    foreach (var s in root.GetProperty("subroutines").EnumerateArray())
                    {
                        subs.Add(new Subroutine(Str(s, "name"), figure,
                            s.GetProperty("paths").EnumerateArray().Select(p => new SubPath(
                                Str(p, "id"), Str(p, "guard"), GuardExpression.Parse(Str(p, "guard")),
                                ReadActions(p), ReadLoops(p))).ToList()));
                    }
                    break;
                default:
                    throw new InvalidDataException($"{pagePath}: unknown page kind");
            }
        }

        if (states.Count == 0)
            throw new InvalidDataException($"{jsonDir}: no state pages for machine `{machine}`");

        states.Sort((a, b) => string.CompareOrdinal(a.State, b.State));
        return Render(machine, moduleName, states, subs);
    }

    private static string Str(JsonElement e, string name) => e.GetProperty(name).GetString() ?? "";

    /// <summary>A page's saves; absent (tables emitted before saves existed, e.g. the explorer's pre-fix fixtures) reads as none.</summary>
    private static List<string> ReadSaves(JsonElement page) =>
        page.TryGetProperty("saves", out var saves)
            ? saves.EnumerateArray().Select(e => e.GetString() ?? "").ToList()
            : new List<string>();

    private static List<Action> ReadActions(JsonElement owner) =>
        owner.GetProperty("actions").EnumerateArray().Select(a => new Action(Str(a, "verb"), Str(a, "kind"))).ToList();

    private static List<Loop> ReadLoops(JsonElement owner) =>
        owner.GetProperty("loops").EnumerateArray().Select(l => new Loop(
            l.GetProperty("start").GetInt32(), l.GetProperty("length").GetInt32(),
            GuardExpression.ParseSingle(Str(l, "predicate")), l.GetProperty("test_at_end").GetBoolean())).ToList();

    // ─── Rendering ────────────────────────────────────────────────────

    private static string Render(string machine, string moduleName, List<StatePage> states, List<Subroutine> subs)
    {
        var sb = new StringBuilder();
        void Line(string text = "") => sb.Append(text).Append('\n');
        void Box(string text) => Line($"(* {text,-71} *)");

        var title = $" MODULE {moduleName} ";
        var dashes = new string('-', (77 - title.Length) / 2);
        Line(dashes + title + dashes + (((77 - title.Length) % 2 == 1) ? "-" : ""));
        Line("(***************************************************************************)");
        Box($"GENERATED by codegen/src/Packet.Sdl.CodeGen.Tla from the JSON tables of");
        Box($"machine {machine}. Do not edit by hand: fix the figure in");
        Box("packethacking/ax25spec, bump the pin, regenerate spec/json, then");
        Box("  dotnet run --project codegen/src/Packet.Sdl.CodeGen -- --tla");
        Box("");
        Box("Table data only, in the shape of spec/json: per state page, per event,");
        Box("the transitions in file order; per subroutine, its paths. A guard is a");
        Box("sequence of Is(atom) / Not(atom) conjuncts; an action is a box of one");
        Box("shape class naming its verb; a loop is a region of the action chain.");
        if (machine == DataLink)
        {
            Box($"{SemanticsModule}.tla says what the verbs and atoms mean and runs the");
            Box("tables as the reference interpreter does. See docs/tla.md.");
        }
        else if (machine == "management_data_link")
        {
            Box("Ax25MdlSemantics.tla says what the verbs and atoms mean and runs the");
            Box("tables as the MDL interpreter does. See docs/tla.md.");
        }
        else
        {
            Box("No meaning module reads these tables yet: packet-net/ax25sdl#158");
            Box("brings this machine into the checkers. See docs/tla.md.");
        }
        Line("(***************************************************************************)");
        Line("EXTENDS TLC");
        Line();
        Line("\\* An action box: its SDL shape class and its canonical verb.");
        Line("Box(kind, verb) == [kind |-> kind, verb |-> verb]");
        Line();
        Line("\\* A guard conjunct: <<atom, negated>>.");
        Line("Is(atom) == <<atom, FALSE>>");
        Line("Not(atom) == <<atom, TRUE>>");
        Line();
        Line("\\* A loop region over actions[start .. start+len-1] (1-based); pred is the");
        Line("\\* continue condition; atEnd is do-while (TRUE) or while (FALSE).");
        Line("Loop(start, len, pred, atEnd) == [start |-> start, len |-> len, pred |-> pred, atEnd |-> atEnd]");
        Line();

        foreach (var s in states)
        {
            Line("(***************************************************************************)");
            Box($"{s.State} ({s.Figure})");
            Line("(***************************************************************************)");
            Line($"{PageOp(s.State)} ==");
            var groups = s.Transitions.GroupBy(t => t.On, StringComparer.Ordinal).ToList();
            for (var g = 0; g < groups.Count; g++)
            {
                Line($"    {(g == 0 ? "   " : "@@ ")}({Lit(groups[g].Key)} :> <<");
                var rows = groups[g].ToList();
                for (var i = 0; i < rows.Count; i++)
                {
                    var t = rows[i];
                    Line($"        [id |-> {Lit(t.Id)}, next |-> {Lit(t.Next)},");
                    Line($"         guard |-> {Guard(t.Guard)},");
                    Line($"         loops |-> {Loops(t.Id, t.Actions.Count, t.Loops)},");
                    Line($"         actions |-> {Actions(t.Actions, "                     ")}]{(i + 1 < rows.Count ? "," : "")}");
                }
                Line("    >>)");
            }
            if (groups.Count == 0) Line("    [ev \\in {} |-> << >>]");
            Line();
        }

        Line("\\* Every state page: Pages[state][event] is the sequence of that page's");
        Line("\\* transitions on that event, in file order.");
        Line("Pages ==");
        for (var i = 0; i < states.Count; i++)
            Line($"    {(i == 0 ? "   " : "@@ ")}({Lit(states[i].State)} :> {PageOp(states[i].State)})");
        Line();

        Line("\\* Saves[state] is the sequence of events that page saves (the figure's Save");
        Line("\\* symbol, \"Requeue\"), in page order. A saved event is held in the input");
        Line("\\* queue until a state that does not save it is entered (ITU-T Z.100). Data");
        Line("\\* only: the checkers do not consume it yet (packet-net/ax25sdl#97).");
        Line("Saves ==");
        for (var i = 0; i < states.Count; i++)
        {
            var saved = states[i].Saves.Count == 0 ? "<< >>" : "<< " + string.Join(", ", states[i].Saves.Select(Lit)) + " >>";
            Line($"    {(i == 0 ? "   " : "@@ ")}({Lit(states[i].State)} :> {saved})");
        }
        Line();

        Line("(***************************************************************************)");
        Box($"Subroutines");
        Line("(***************************************************************************)");
        Line("\\* Subroutines[name] is the sequence of that subroutine's guarded paths.");
        Line("Subroutines ==");
        for (var i = 0; i < subs.Count; i++)
        {
            var sub = subs[i];
            Line($"    {(i == 0 ? "   " : "@@ ")}({Lit(sub.Name)} :> << \\* {sub.Figure}");
            for (var j = 0; j < sub.Paths.Count; j++)
            {
                var p = sub.Paths[j];
                Line($"        [id |-> {Lit(p.Id)},");
                Line($"         guard |-> {Guard(p.Guard)},");
                Line($"         loops |-> {Loops(sub.Name + " " + p.Id, p.Actions.Count, p.Loops)},");
                Line($"         actions |-> {Actions(p.Actions, "                     ")}]{(j + 1 < sub.Paths.Count ? "," : "")}");
            }
            Line("    >>)");
        }
        if (subs.Count == 0) Line("    [name \\in {} |-> << >>]");
        Line();
        Line(new string('=', 77));
        return sb.ToString();
    }

    private static string PageOp(string state) => "Page_" + Ident(state);

    private static string Actions(IReadOnlyList<Action> actions, string indent)
    {
        if (actions.Count == 0) return "<< >>";
        var sb = new StringBuilder("<<");
        for (var i = 0; i < actions.Count; i++)
        {
            sb.Append(i == 0 ? " " : ",\n" + indent + "   ");
            sb.Append("Box(").Append(Lit(actions[i].Kind)).Append(", ").Append(Lit(actions[i].Verb)).Append(')');
        }
        return sb.Append(" >>").ToString();
    }

    /// <summary>Loop regions, converted to 1-based starts. A region that runs past the chain is refused, not clipped.</summary>
    private static string Loops(string owner, int actionCount, IReadOnlyList<Loop> loops)
    {
        if (loops.Count == 0) return "<< >>";
        foreach (var l in loops)
        {
            if (l.Start < 0 || l.Length < 0 || l.Start + l.Length > actionCount)
                throw new InvalidDataException($"{owner}: loop over actions[{l.Start}..{l.Start + l.Length - 1}] does not fit the {actionCount}-action chain");
        }
        return "<< " + string.Join(", ", loops.Select(l =>
            $"Loop({(l.Start + 1).ToString(CultureInfo.InvariantCulture)}, {l.Length.ToString(CultureInfo.InvariantCulture)}, {Term(l.Predicate)}, {(l.TestAtEnd ? "TRUE" : "FALSE")})")) + " >>";
    }

    private static string Term(GuardTermIR t) => $"{(t.Negate ? "Not" : "Is")}({Lit(t.Atom)})";

    private static string Guard(IReadOnlyList<GuardTermIR> terms) =>
        terms.Count == 0 ? "<< >>" : "<< " + string.Join(", ", terms.Select(Term)) + " >>";

    /// <summary>A TLA+ string literal. Table text is plain ASCII; anything else (and a backtick, which SANY rejects inside a string) is refused rather than guessed at.</summary>
    private static string Lit(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var ch in s)
        {
            if (ch is < ' ' or > '~' or '`')
                throw new InvalidDataException($"table string `{s}` contains a character outside printable ASCII, or a backtick, which a TLA+ string literal cannot carry");
            if (ch is '"' or '\\') sb.Append('\\');
            sb.Append(ch);
        }
        return sb.Append('"').ToString();
    }

    /// <summary>A TLA+ identifier fragment from a table name: letters, digits and underscores pass, anything else becomes an underscore.</summary>
    private static string Ident(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) sb.Append(char.IsAsciiLetterOrDigit(ch) || ch == '_' ? ch : '_');
        return sb.ToString();
    }
}
