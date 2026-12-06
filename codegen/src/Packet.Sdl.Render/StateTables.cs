using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Packet.Sdl.Render;

/// <summary>Informative state tables in a markdown document, generated from
/// the transcriptions. A region is a pair of marker lines naming a machine:
/// <c>&lt;!-- BEGIN GENERATED state-tables data_link --&gt;</c> ...
/// <c>&lt;!-- END GENERATED state-tables data_link --&gt;</c>. Everything
/// between the two is replaced by one table per figure of that machine, in
/// figure order. Labels are written as the figures draw them (primitives in
/// dot notation, whitespace collapsed); nothing else is changed.</summary>
public static partial class StateTables
{
    public const string Tag = "GENERATED state-tables";

    public const string Note =
        "*Informative. Generated from the SDL transcription; where a table and its figure differ, the figure governs. " +
        "[upper] and [lower] mark signals from or to that layer, [internal] internal signals, [subroutine] subroutine calls.*";

    public static string Begin(string machine) => $"<!-- BEGIN {Tag} {machine} -->";

    public static string End(string machine) => $"<!-- END {Tag} {machine} -->";

    [GeneratedRegex(@"^<!-- (BEGIN|END) GENERATED state-tables ([a-z0-9_]+) -->$")]
    private static partial Regex MarkerRe();

    /// <summary>Anything that looks like a marker line, in any case or spacing.</summary>
    [GeneratedRegex(@"^<!--.*\bgenerated\s+state-tables\b.*-->$", RegexOptions.IgnoreCase)]
    private static partial Regex LooseMarkerRe();

    [GeneratedRegex(@"^ {0,3}(`{3,}|~{3,})")]
    private static partial Regex FenceRe();

    private static readonly Dictionary<string, string> KindTag = new()
    {
        ["signal_upper"] = "upper",
        ["signal_lower"] = "lower",
        ["internal_in"] = "internal",
        ["internal_out"] = "internal",
        ["subroutine"] = "subroutine",
    };

    /// <summary>A marked region: the line indices of its two markers.</summary>
    public sealed record Region(string Machine, int BeginLine, int EndLine);

    /// <summary>The regions of a document, given as lines without their
    /// endings. A marker is a whole line (surrounding spaces aside) outside
    /// fenced code blocks. Fails on a malformed, unmatched, nested or repeated
    /// marker.</summary>
    public static List<Region> Regions(IReadOnlyList<string> lines, string doc)
    {
        var regions = new List<Region>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? open = null;
        int openAt = -1;
        string? fence = null;
        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            var f = FenceRe().Match(line);
            if (fence is null && f.Success)
            {
                fence = f.Groups[1].Value;
                continue;
            }
            if (fence is not null)
            {
                // A closing fence: the same character, at least as long, nothing after it.
                if (f.Success && f.Groups[1].Value[0] == fence[0] && f.Groups[1].Length >= fence.Length
                    && line.Trim().Trim(fence[0]).Length == 0)
                    fence = null;
                continue;
            }
            string t = line.Trim();
            var m = MarkerRe().Match(t);
            if (!m.Success)
            {
                if (LooseMarkerRe().IsMatch(t))
                    throw new RenderException($"{doc}:{i + 1}: malformed state-tables marker; write {Begin("<machine>")} or {End("<machine>")}");
                continue;
            }
            string machine = m.Groups[2].Value;
            if (m.Groups[1].Value == "BEGIN")
            {
                if (open is not null)
                    throw new RenderException($"{doc}:{i + 1}: state-tables {machine} begins inside {open} (line {openAt + 1})");
                if (!seen.Add(machine))
                    throw new RenderException($"{doc}:{i + 1}: second state-tables region for {machine}");
                open = machine;
                openAt = i;
            }
            else
            {
                if (open is null) throw new RenderException($"{doc}:{i + 1}: state-tables {machine} ends without a begin");
                if (open != machine)
                    throw new RenderException($"{doc}:{i + 1}: state-tables {machine} ends, but {open} (line {openAt + 1}) is open");
                regions.Add(new Region(machine, openAt, i));
                open = null;
            }
        }
        if (open is not null) throw new RenderException($"{doc}:{openAt + 1}: state-tables {open} has no end");
        return regions;
    }

    /// <summary>Fill every state-tables region of <paramref name="doc"/> from
    /// <paramref name="models"/>. A document without markers is left alone.
    /// Line endings are kept. Returns the machines filled.</summary>
    public static List<string> UpdateDoc(string doc, IReadOnlyList<Model> models)
    {
        string raw = Encoding.UTF8.GetString(File.ReadAllBytes(doc));
        string updated = Fill(raw, models, doc, out var machines);
        if (updated != raw) File.WriteAllBytes(doc, Encoding.UTF8.GetBytes(updated));
        return machines;
    }

    /// <summary>The document text with every region filled. A document with
    /// regions must use one line ending throughout.</summary>
    public static string Fill(string raw, IReadOnlyList<Model> models, string doc, out List<string> machines)
    {
        // Split on LF, keeping each line's CR, so line numbers are right
        // whatever the endings.
        var parts = raw.Split('\n');
        var lines = parts.Select(l => l.TrimEnd('\r')).ToList();
        var regions = Regions(lines, doc);
        machines = [.. regions.Select(r => r.Machine)];
        if (regions.Count == 0) return raw;
        bool crlf = parts[0].EndsWith('\r');
        for (int i = 0; i + 1 < parts.Length; i++)
            if (parts[i].EndsWith('\r') != crlf)
                throw new RenderException($"{doc}:{i + 1}: mixed line endings (CRLF and LF); use one throughout");
        string nl = crlf ? "\r\n" : "\n";
        var sb = new StringBuilder();
        int next = 0;
        foreach (var r in regions)
        {
            if (!Names.MachineNames.ContainsKey(r.Machine))
                throw new RenderException($"{doc}:{r.BeginLine + 1}: unknown machine '{r.Machine}'");
            var mine = models.Where(m => m.Machine == r.Machine).ToList();
            if (mine.Count == 0)
                throw new RenderException($"{doc}:{r.BeginLine + 1}: no transcriptions for machine '{r.Machine}'");
            for (int i = next; i <= r.BeginLine; i++) sb.Append(parts[i]).Append('\n');
            sb.Append(nl).Append(Tables(mine, raw, nl)).Append(nl);
            next = r.EndLine;
        }
        for (int i = next; i < parts.Length; i++)
        {
            sb.Append(parts[i]);
            if (i + 1 < parts.Length) sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>A region's content: the note, then a heading and a table per
    /// figure in figure order. Ends with a line ending.</summary>
    public static string Tables(IEnumerable<Model> models, string doc, string nl)
    {
        var sb = new StringBuilder();
        sb.Append(Note).Append(nl);
        foreach (var m in models.OrderBy(m => m.Figure, FigureOrder.Instance))
        {
            sb.Append(nl).Append("### ").Append(Escape(Heading(m, doc))).Append(nl).Append(nl);
            foreach (var row in Rows(m)) sb.Append(row).Append(nl);
        }
        return sb.ToString();
    }

    /// <summary>"Figure C4.3" from figc4.3.</summary>
    public static string FigureLabel(string fig) => "Figure C" + fig["figc".Length..];

    /// <summary>"State 2 Awaiting Release (Figure C4.3)"; for a subroutine
    /// page, the document's own caption for the figure (else the figure
    /// title), then the figure.</summary>
    public static string Heading(Model m, string doc)
    {
        string fig = FigureLabel(m.Figure);
        if (!m.Subroutines) return $"State {Squash(m.StateLabel)} ({fig})";
        string label = m.Figure.Replace("figc", "C", StringComparison.Ordinal);
        var cap = Regex.Match(doc, @"\*\*Figure C-?" + Regex.Escape(label[1..]) + @"[a-z]*[ .]([^*\r\n]*)\*\*");
        string text = cap.Success ? Renderer.DocCaption(cap.Groups[1].Value) : "";
        if (text.Length == 0) text = Names.FigureTitle(m);
        return $"{text} ({fig})";
    }

    /// <summary>The table's lines: header, rule, then one row per transition
    /// arm (and per save column), in column order.</summary>
    public static List<string> Rows(Model m)
    {
        var rows = new List<string>();
        if (m.Subroutines)
        {
            rows.Add("| Subroutine | Conditions | Actions | Ends |");
            rows.Add("|---|---|---|---|");
            foreach (var t in m.Transitions)
                rows.Add(Row(Escape(Names.Display(Squash(t.OnLabel))), Conditions(t, m), Actions(t.Path, m), "Return"));
            return rows;
        }
        rows.Add("| Event | Conditions | Actions | Next state |");
        rows.Add("|---|---|---|---|");
        var arms = new List<(int Column, int Order, string Row)>();
        int order = 0;
        foreach (var t in m.Transitions)
            arms.Add((t.Column, order++, Row(Event(t.OnLabel, t.OnKind), Conditions(t, m), Actions(t.Path, m), Next(t.Next, t.NextLabel, m))));
        foreach (var c in m.SaveColumns)
            arms.Add((c.Column, order++, Row(Event(c.OnLabel, c.OnKind), "",
                "Save: " + Escape(Names.Display(Squash(c.Label))), c.NextLabel is null ? "" : Next(c.Next, c.NextLabel, m))));
        rows.AddRange(arms.OrderBy(a => a.Column).ThenBy(a => a.Order).Select(a => a.Row));
        return rows;
    }

    private static string Row(params string[] cells) => "| " + string.Join(" | ", cells) + " |";

    private static string Event(string label, string kind)
        => $"{Escape(Names.Display(Squash(label)))} {Tagged(kind)}";

    private static string Tagged(string kind) => $"\\[{KindTag[kind]}\\]";

    private static string Next(string? next, string? label, Model m)
    {
        if (label is null) return "";
        string text = Escape(Squash(label));
        return next == m.State ? text + " (unchanged)" : text;
    }

    /// <summary>The decisions of a path, in order, each as its question and
    /// the branch taken.</summary>
    private static string Conditions(Transition t, Model m)
        => string.Join("<br>", t.Path.Where(s => s.Decision is not null)
            .Select(s => $"{Escape(Squash(m.Decisions[s.Decision!].Question))} {Escape(s.Branch ?? "")}".TrimEnd()));

    /// <summary>The actions of a path, in order; a loop as its test and body.</summary>
    private static string Actions(List<PathStep> path, Model m)
    {
        var parts = new List<string>();
        foreach (var s in path)
        {
            if (s.Action is not null)
            {
                parts.Add(Action(s));
            }
            else if (s.LoopWhile is not null)
            {
                string q = Escape(Squash(m.Decisions[s.LoopWhile].Question));
                string when = s.Test == "tail" ? "after" : "before";
                parts.Add($"Repeat while {q} {Escape(s.Branch ?? "Yes")}, tested {when} each pass:");
                foreach (var b in s.Body!) parts.Add("&nbsp;&nbsp;&nbsp;&nbsp;" + Action(b));
                parts.Add("End repeat");
            }
        }
        return string.Join("<br>", parts);
    }

    private static string Action(PathStep s)
    {
        string text = Escape(Names.Display(Squash(s.Action!)));
        return s.Kind == "processing" ? text : $"{text} {Tagged(s.Kind!)}";
    }

    private static string Squash(string s)
        => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Text made safe for a markdown table cell: every character
    /// markdown or HTML could read as markup is backslash-escaped.</summary>
    public static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (c is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '|' or '~' or '&' or '#' or '!' or '$')
                sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Figure ids in reading order: figc2a.1 .. figc2a.7, figc2a.s,
    /// figc2b.1 .. figc4.7, figc4.10, ...</summary>
    public sealed class FigureOrder : IComparer<string>
    {
        public static readonly FigureOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            if (x is null || y is null) return string.CompareOrdinal(x, y);
            var a = Strip(x).Split('.');
            var b = Strip(y).Split('.');
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                int c = Part(a[i], b[i]);
                if (c != 0) return c;
            }
            return a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(x, y);
        }

        private static string Strip(string s) => s.StartsWith("figc", StringComparison.Ordinal) ? s[4..] : s;

        /// <summary>Leading digits by value (none sorts last), then the rest.</summary>
        private static int Part(string a, string b)
        {
            static (long? Num, string Tail) Split(string s)
            {
                int j = 0;
                while (j < s.Length && char.IsAsciiDigit(s[j])) j++;
                return (j > 0 ? long.Parse(s[..j], CultureInfo.InvariantCulture) : null, s[j..]);
            }
            var (na, ta) = Split(a);
            var (nb, tb) = Split(b);
            if (na is null != nb is null) return na is null ? 1 : -1;
            if (na != nb) return na!.Value.CompareTo(nb!.Value);
            return string.CompareOrdinal(ta, tb);
        }
    }
}
