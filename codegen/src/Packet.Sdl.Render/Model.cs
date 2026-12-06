using System.Text;
using System.Text.RegularExpressions;
using Packet.Sdl.IR;

namespace Packet.Sdl.Render;

/// <summary>One step of a path, as the renderer needs it.</summary>
public sealed class PathStep
{
    public string? Action { get; init; }
    public string? Kind { get; init; }
    public string? Decision { get; init; }
    public string? Branch { get; init; }
    public string? LoopWhile { get; init; }
    public string? Test { get; init; }
    public List<PathStep>? Body { get; init; }

    /// <summary>A structural spelling of the step, standing in for Python's
    /// <c>repr()</c> of the step: equal steps spell the same.</summary>
    public string Repr()
    {
        var sb = new StringBuilder("{");
        void Add(string k, string? v)
        {
            if (v is not null) sb.Append(k).Append('\u001f').Append(v).Append('\u001e');
        }
        Add("action", Action);
        Add("kind", Kind);
        Add("decision", Decision);
        Add("branch", Branch);
        Add("loop_while", LoopWhile);
        Add("test", Test);
        if (Body is not null) sb.Append("body\u001f").Append(ReprList(Body));
        return sb.Append('}').ToString();
    }

    public static string ReprList(List<PathStep> steps) => "[" + string.Join("\u001d", steps.Select(s => s.Repr())) + "]";
}

public sealed record Decision(string Id, string Question, string Predicate);

public sealed class Transition
{
    public string Id { get; init; } = "";
    public string On { get; init; } = "";
    public string OnLabel { get; init; } = "";
    /// <summary>The trigger's shape class: signal_upper, signal_lower,
    /// internal_in, or subroutine for a subroutine's start.</summary>
    public string OnKind { get; init; } = "";
    /// <summary>The trigger column under the state symbol (the id's two
    /// digits); 0 on a subroutine page.</summary>
    public int Column { get; init; }
    public List<PathStep> Path { get; init; } = [];
    /// <summary>The next state, or null for a subroutine's return.</summary>
    public string? Next { get; init; }
    /// <summary>The terminal state symbol's text as drawn; null for a return.</summary>
    public string? NextLabel { get; init; }
}

/// <summary>A save column as drawn: its trigger, then the Save symbol with its
/// label, then the page's own state when the figure draws an arrow back to it.</summary>
public sealed record SaveColumn(int Column, string On, string OnLabel, string OnKind,
    string Label, string? Next, string? NextLabel);

/// <summary>Input the renderer cannot draw. The message is one line, for the user.</summary>
public sealed class RenderException(string message) : Exception(message);

/// <summary>A page's transcription, read through Packet.Sdl.IR.</summary>
public sealed class Model
{
    /// <summary>The figure id from source.figure, e.g. figc4.5.</summary>
    public string Figure { get; init; } = "";
    public string Machine { get; init; } = "";
    public string State { get; init; } = "";
    /// <summary>The page's state symbol text as drawn; empty on a subroutine page.</summary>
    public string StateLabel { get; init; } = "";
    public bool Subroutines { get; init; }
    public List<SaveColumn> SaveColumns { get; } = [];
    public Dictionary<string, Decision> Decisions { get; } = [];
    public List<Transition> Transitions { get; } = [];

    private static PathStep Conv(SdlPathStep s) => new()
    {
        Action = s.Action,
        Kind = s.Kind,
        Decision = s.Decision,
        Branch = s.Branch,
        LoopWhile = s.LoopWhile,
        Test = s.Test,
        Body = s.Body?.Select(Conv).ToList(),
    };

    private static string Need(string path, string? value, string field)
        => string.IsNullOrEmpty(value)
            ? throw new RenderException($"{path}: no {field}; regenerate it with Packet.Sdl.Transcribe")
            : value;

    private static string Kind(string path, string where, string kind)
        => Names.HeadShapes.ContainsKey(kind) ? kind
            : throw new RenderException($"{path}: {where}: unknown on_kind '{kind}'");

    private static string KnownMachine(string path, string machine)
        => Names.MachineNames.ContainsKey(machine) ? machine
            : throw new RenderException($"{path}: unknown machine '{machine}'");

    public static Model Load(string path)
    {
        if (!File.Exists(path)) throw new RenderException($"{path}: no such transcription");
        Model m;
        try
        {
            m = Read(path);
        }
        catch (YamlDotNet.Core.YamlException ex)
        {
            throw new RenderException($"{path}: unreadable yaml at line {ex.Start.Line}");
        }
        if (m.Transitions.Count == 0) throw new RenderException($"{path}: no transitions");
        foreach (var t in m.Transitions) Validate(path, t.Id, t.Path, m.Decisions);
        return m;
    }

    private static void Validate(string path, string id, List<PathStep> steps, Dictionary<string, Decision> decisions)
    {
        foreach (var s in steps)
        {
            if (s.Action is not null)
            {
                if (s.Kind is null || !Flow.ActionShape.ContainsKey(s.Kind))
                    throw new RenderException($"{path}: {id}: unknown step kind '{s.Kind}'");
            }
            else if (s.Decision is not null)
            {
                if (!decisions.ContainsKey(s.Decision)) throw new RenderException($"{path}: {id}: unknown decision '{s.Decision}'");
            }
            else if (s.LoopWhile is not null)
            {
                if (!decisions.ContainsKey(s.LoopWhile)) throw new RenderException($"{path}: {id}: unknown decision '{s.LoopWhile}'");
                if (s.Body is not { Count: > 0 }) throw new RenderException($"{path}: {id}: loop with no body");
                if (s.Body.Any(b => b.Action is null))
                    throw new RenderException($"{path}: {id}: only actions are supported in a loop body");
                Validate(path, id, s.Body, decisions);
            }
            else
            {
                throw new RenderException($"{path}: {id}: step with no action, decision or loop");
            }
        }
    }

    private static Model Read(string path)
    {
        if (Loader.IsSubroutinePage(path))
        {
            var sp = Loader.LoadSubroutinePage(path);
            var m = new Model
            {
                Figure = Need(path, sp.Source?.Figure, "source.figure"),
                Machine = KnownMachine(path, sp.Machine),
                Subroutines = true,
            };
            foreach (var sub in sp.Subroutines)
            {
                // A subroutine reads as an event of its own: its paths become
                // transitions that end in a return (next: null).
                string label = Need(path, sub.Label, $"label for subroutine {sub.Name}");
                foreach (var d in sub.Decisions) m.Decisions[d.Id] = new Decision(d.Id, d.Question, d.Predicate);
                foreach (var p in sub.Paths)
                {
                    m.Transitions.Add(new Transition
                    {
                        Id = p.Id,
                        On = sub.Name,
                        OnLabel = label,
                        OnKind = "subroutine",
                        Path = p.Path.Select(Conv).ToList(),
                        Next = null,
                    });
                }
            }
            return m;
        }
        var page = Loader.LoadPage(path);
        var model = new Model
        {
            Figure = Need(path, page.Source?.Figure, "source.figure"),
            Machine = KnownMachine(path, page.Machine),
            State = page.State,
            StateLabel = Need(path, page.StateLabel, "state_label"),
        };
        foreach (var d in page.Decisions) model.Decisions[d.Id] = new Decision(d.Id, d.Question, d.Predicate);
        foreach (var t in page.Transitions)
        {
            if (t.Id.Length < 4 || t.Id[0] != 't' || !char.IsAsciiDigit(t.Id[1]) || !char.IsAsciiDigit(t.Id[2]) || t.Id[3] != '_')
                throw new RenderException($"{path}: {t.Id}: id does not start with its column (tNN_)");
            model.Transitions.Add(new Transition
            {
                Id = t.Id,
                On = t.On,
                OnLabel = Need(path, t.OnLabel, $"on_label in {t.Id}"),
                OnKind = Kind(path, t.Id, Need(path, t.OnKind, $"on_kind in {t.Id}")),
                Column = (t.Id[1] - '0') * 10 + (t.Id[2] - '0'),
                Path = t.Path.Select(Conv).ToList(),
                Next = t.Next,
                NextLabel = Need(path, t.NextLabel, $"next_label in {t.Id}"),
            });
        }
        if (page.Save is { Count: > 0 } && page.SaveColumns is null)
            throw new RenderException($"{path}: no save_columns; regenerate it with Packet.Sdl.Transcribe");
        foreach (var c in page.SaveColumns ?? [])
        {
            string where = $"save column {c.Column}";
            if (c.Label is null)
                throw new RenderException($"{path}: {where} has no label; regenerate it with Packet.Sdl.Transcribe");
            if ((c.Next is null) != (c.NextLabel is null))
                throw new RenderException($"{path}: {where} needs both next and next_label, or neither");
            model.SaveColumns.Add(new SaveColumn(c.Column, Need(path, c.On, $"on in {where}"),
                Need(path, c.OnLabel, $"on_label in {where}"), Kind(path, where, Need(path, c.OnKind, $"on_kind in {where}")),
                Need(path, c.Label, $"label in {where}"), c.Next, c.NextLabel));
        }
        return model;
    }
}

/// <summary>Names and display rules for what the transcription carries.</summary>
public static partial class Names
{
    /// <summary>Display names of the machines, over the schema's closed set.</summary>
    public static readonly Dictionary<string, string> MachineNames = new()
    {
        ["data_link"] = "Data Link",
        ["link_mux"] = "Link Multiplexer",
        ["management_data_link"] = "Management Data Link",
        ["simplex_phy"] = "Simplex Physical",
        ["duplex_phy"] = "Duplex Physical",
        ["segmenter"] = "Segmenter",
        ["reassembler"] = "Reassembler",
    };

    /// <summary>Input symbol per on_kind (Appendix C1.2): notch left for the
    /// upper layer, notch right for the lower layer, internal reception.</summary>
    public static readonly Dictionary<string, string> HeadShapes = new()
    {
        ["signal_upper"] = "Signal reception from upper layer",
        ["signal_lower"] = "Signal reception from lower layer",
        ["internal_in"] = "Internal Signal Reception",
    };

    public const string SaveShape = "Save a signal until a new state is reached";

    [GeneratedRegex(@"\b(DL|LM|PH|MDL)-([A-Z0-9][A-Z0-9-]*) (Request|Indication|Confirm)\b")]
    private static partial Regex PrimitiveRe();

    [GeneratedRegex(@"^[0-9]+ +")]
    private static partial Regex StateNumberRe();

    /// <summary>Label text with primitives in the SDL dot notation the v2.3
    /// draft uses ("DL-DATA.Request"); otherwise verbatim.</summary>
    public static string Display(string text)
        => PrimitiveRe().Replace(text, m => $"{m.Groups[1].Value}-{m.Groups[2].Value}.{m.Groups[3].Value}");

    /// <summary>The n-th name (from 0) in bijective base 26 from
    /// <paramref name="first"/>: a..z, aa, ab, ... az, ba, ...</summary>
    public static string Bijective(int n, char first)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        var s = new StringBuilder();
        for (n++; n > 0; n = (n - 1) / 26) s.Insert(0, (char)(first + (n - 1) % 26));
        return s.ToString();
    }

    /// <summary>"Data Link Timer Recovery State" from the state symbol "4 Timer
    /// Recovery"; "Data Link Subroutines" on a subroutine page.</summary>
    public static string FigureTitle(Model model)
    {
        string machine = MachineNames[model.Machine];
        if (model.Subroutines) return $"{machine} Subroutines";
        return $"{machine} {StateNumberRe().Replace(model.StateLabel, "")} State";
    }
}
