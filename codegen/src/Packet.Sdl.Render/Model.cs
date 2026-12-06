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
    public string? OnLabel { get; init; }
    public List<PathStep> Path { get; init; } = [];
    /// <summary>The next state, or null for a subroutine's return.</summary>
    public string? Next { get; init; }
}

/// <summary>Input the renderer cannot draw. The message is one line, for the user.</summary>
public sealed class RenderException(string message) : Exception(message);

/// <summary>A page's transcription, read through Packet.Sdl.IR.</summary>
public sealed class Model
{
    /// <summary>The figure id from source.figure, e.g. figc4.5.</summary>
    public string Figure { get; init; } = "";
    public string Machine { get; init; } = "";
    public string State { get; init; } = "";
    public bool Subroutines { get; init; }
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

    private static string FigureOf(SdlSourceYaml? src, string path)
        => string.IsNullOrEmpty(src?.Figure) ? System.IO.Path.GetFileNameWithoutExtension(path) : src.Figure;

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
            var m = new Model { Figure = FigureOf(sp.Source, path), Machine = sp.Machine, Subroutines = true };
            foreach (var sub in sp.Subroutines)
            {
                // A subroutine reads as an event of its own: its paths become
                // transitions that end in a return (next: null).
                foreach (var d in sub.Decisions) m.Decisions[d.Id] = new Decision(d.Id, d.Question, d.Predicate);
                foreach (var p in sub.Paths)
                {
                    m.Transitions.Add(new Transition
                    {
                        Id = p.Id,
                        On = sub.Name,
                        OnLabel = Names.SubroutineLabel(sub.Name),
                        Path = p.Path.Select(Conv).ToList(),
                        Next = null,
                    });
                }
            }
            return m;
        }
        var page = Loader.LoadPage(path);
        var model = new Model { Figure = FigureOf(page.Source, path), Machine = page.Machine, State = page.State };
        foreach (var d in page.Decisions) model.Decisions[d.Id] = new Decision(d.Id, d.Question, d.Predicate);
        foreach (var t in page.Transitions)
        {
            model.Transitions.Add(new Transition
            {
                Id = t.Id,
                On = t.On,
                OnLabel = t.OnLabel,
                Path = t.Path.Select(Conv).ToList(),
                Next = t.Next,
            });
        }
        return model;
    }
}

/// <summary>Display names the figures print that the model does not yet carry.</summary>
public static partial class Names
{
    // Data Link state numbers and names, as the figures print them. The model
    // should carry these; until it does they live here.
    public static readonly Dictionary<string, (int Num, string Name)> StateNames = new()
    {
        ["Disconnected"] = (0, "Disconnected"),
        ["AwaitingConnection"] = (1, "Awaiting Connection"),
        ["AwaitingRelease"] = (2, "Awaiting Release"),
        ["Connected"] = (3, "Connected"),
        ["TimerRecovery"] = (4, "Timer Recovery"),
        ["AwaitingV22Connection"] = (5, "Awaiting V2.2 Connection"),
    };

    public static readonly Dictionary<string, string> MachineNames = new() { ["data_link"] = "Data Link" };

    [GeneratedRegex(@"\b(DL|LM|PH|MDL)[-_]([A-Z0-9][A-Z0-9-]*) (Request|Indication|Confirm)\b")]
    private static partial Regex PrimitiveRe();

    [GeneratedRegex(@"(\d)_(\d)")]
    private static partial Regex DigitUnderscoreRe();

    [GeneratedRegex(@"(?<![A-Za-z])([A-Z])_([a-z])_")]
    private static partial Regex ParenVarRe();

    [GeneratedRegex(@"^T\d+_expiry\z")]
    private static partial Regex TimerExpiryRe();

    [GeneratedRegex(@"(?<!^)(?=[A-Z])")]
    private static partial Regex CamelRe();

    /// <summary>Label text as the v2.3 draft writes it: primitives in SDL dot
    /// notation ("DL-DATA.Request"), and the transcription's v2.2 misspellings
    /// ("LM_RELEASE", "SIEZE") normalised.</summary>
    public static string Display(string text)
    {
        text = text.Replace("SIEZE", "SEIZE");
        return PrimitiveRe().Replace(text, m => $"{m.Groups[1].Value}-{m.Groups[2].Value}.{m.Groups[3].Value}");
    }

    /// <summary>Display name of a subroutine from its identifier, as the figures
    /// and the calls to it print it: N_r_Error_Recovery -> "N(r) Error Recovery",
    /// Set_Version_2_2 -> "Set Version 2.2". The model should carry this.</summary>
    public static string SubroutineLabel(string name)
    {
        name = DigitUnderscoreRe().Replace(name, "$1.$2");
        name = ParenVarRe().Replace(name, "$1($2) ");
        return name.Replace("_", " ");
    }

    /// <summary>The n-th name (from 0) in bijective base 26 from
    /// <paramref name="first"/>: a..z, aa, ab, ... az, ba, ...</summary>
    public static string Bijective(int n, char first)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        var s = new StringBuilder();
        for (n++; n > 0; n = (n - 1) / 26) s.Insert(0, (char)(first + (n - 1) % 26));
        return s.ToString();
    }

    public static string FigureTitle(Model model)
    {
        string machine = MachineNames.GetValueOrDefault(model.Machine, model.Machine);
        if (model.Subroutines) return $"{machine} Subroutines";
        string name = StateNames.TryGetValue(model.State, out var sn) ? sn.Name : model.State;
        return $"{machine} {name} State";
    }

    /// <summary>Input symbol per Appendix C1.2: notch left for higher layers and
    /// timer expiry, notch right for the lower layer, internal reception for
    /// a queue pop.</summary>
    public static string HeadShape(string on)
    {
        if (on == "I_frame_pops_off_queue") return "Internal Signal Reception";
        if (on.StartsWith("DL_", StringComparison.Ordinal) || on.EndsWith("from_upper_layer", StringComparison.Ordinal)
            || TimerExpiryRe().IsMatch(on))
            return "Signal reception from upper layer";
        return "Signal reception from lower layer";
    }

    public static string StateLabel(string state)
    {
        if (StateNames.TryGetValue(state, out var sn)) return $"{sn.Num} {sn.Name}";
        return CamelRe().Replace(state, " ");
    }
}
