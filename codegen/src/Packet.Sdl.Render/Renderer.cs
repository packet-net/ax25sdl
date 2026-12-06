using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Packet.Sdl.Render;

/// <summary>One figure, rendered in memory.</summary>
public sealed record Figure(
    string Fig,
    Model Model,
    List<(string Name, string Svg)> Pages,
    string LayoutJson,
    List<string> Errors,
    List<string> Notes);

/// <summary>Everything a render decided, before checking: for the checks and tests.</summary>
public sealed record Rendering(
    Model Model,
    List<(string On, N Head)> Events,
    List<Piece> Pieces,
    Dictionary<N, Piece> Roots,
    List<List<Piece>> Pages,
    List<PageResult> Results);

/// <summary>One figure as a single canvas, for a web viewer. Unlinked holds
/// subroutine calls whose text matches no subroutine's label.</summary>
public sealed record Whole(string Fig, string Svg, string Json, List<string> Errors, List<string> Unlinked);

/// <summary>Where links from a whole-state drawing go: each (machine, state)
/// to its figure, and each machine's subroutines by drawn label.</summary>
public sealed class LinkIndex
{
    private readonly Dictionary<(string Machine, string State), (string Fig, string Title)> states = [];
    private readonly Dictionary<string, List<(string Fig, string Name, string Label)>> subs = [];

    public static LinkIndex Build(IEnumerable<Model> models)
    {
        var ix = new LinkIndex();
        foreach (var m in models)
        {
            if (!m.Subroutines)
            {
                ix.states.TryAdd((m.Machine, m.State), (m.Figure, Names.FigureTitle(m)));
                continue;
            }
            if (!ix.subs.TryGetValue(m.Machine, out var l)) ix.subs[m.Machine] = l = [];
            foreach (var t in m.Transitions)
                if (!l.Any(x => x.Fig == m.Figure && x.Name == t.On))
                    l.Add((m.Figure, t.On, Names.Display(t.OnLabel)));
        }
        return ix;
    }

    public (string Fig, string Title)? State(string machine, string state)
        => states.TryGetValue((machine, state), out var v) ? v : null;

    /// <summary>The subroutine a call's text names: equal to its drawn label
    /// once whitespace is collapsed and case ignored, else null.</summary>
    public (string Fig, string Name, string Label)? Subroutine(string machine, string call)
    {
        if (!subs.TryGetValue(machine, out var l)) return null;
        string want = Fold(call);
        foreach (var x in l)
            if (Fold(x.Label) == want) return x;
        return null;
    }

    private static string Fold(string s)
        => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}

public static class Renderer
{
    public const string PaletteFile = "ax25-sdl-all-shapes.graphml";

    public static string ErrataDir(string specSdl) => Path.Combine(specSdl, "v2.2-errata");

    /// <summary>The transcription of a stem such as data-link/timer_recovery.</summary>
    public static string YamlPath(string specSdl, string stem)
    {
        var parts = stem.Split('/');
        if (parts.Length != 2 || parts.Any(p => p.Length == 0 || p is "." or ".."))
            throw new RenderException($"{stem}: name a transcription as machine/stem, e.g. data-link/timer_recovery");
        return Path.Combine(ErrataDir(specSdl), parts[0], "yaml", $"{parts[1]}.sdl.yaml");
    }

    /// <summary>Every transcription's stem (machine-dir/stem), in order.</summary>
    public static List<string> Stems(string specSdl)
        => [.. Directory.GetDirectories(ErrataDir(specSdl))
            .Where(d => Directory.Exists(Path.Combine(d, "yaml")))
            .SelectMany(d => Directory.GetFiles(Path.Combine(d, "yaml"), "*.sdl.yaml")
                .Select(f => $"{Path.GetFileName(d)}/{Path.GetFileName(f)[..^9]}"))
            .Order(StringComparer.Ordinal)];

    /// <summary>The layout dump's file name for a stem: data-link.timer_recovery.layout.json.</summary>
    public static string LayoutName(string stem) => stem.Replace('/', '.') + ".layout.json";

    /// <summary>A figure's page file names: figc4.3.svg for one page, else figc4.5a.svg, figc4.5b.svg, ...</summary>
    public static List<string> PageNames(string fig, int count)
        => [.. Enumerable.Range(0, count).Select(i => count == 1 ? $"{fig}.svg" : $"{fig}{Names.Bijective(i, 'a')}.svg")];

    public static Rendering Lay(string yamlPath, Palette pal)
    {
        var model = Model.Load(yamlPath);
        var (events, pieces, roots) = Layout.BuildState(model);
        var pages = Layout.Paginate(pieces, roots);
        var results = new List<PageResult>();
        for (int i = 1; i <= pages.Count; i++) results.Add(Draw.RenderPage(pal, model, pages, i, roots));
        return new Rendering(model, events, pieces, roots, pages, results);
    }

    public static Figure RenderState(string yamlPath, Palette pal)
    {
        var r = Lay(yamlPath, pal);
        var (errors, notes) = Checks.Check(r);
        string json = LayoutDump.ToJson(LayoutDump.Build(r.Model, r.Pages, r.Roots));
        string fig = r.Model.Figure;
        var names = PageNames(fig, r.Results.Count);
        var written = r.Results.Select((p, i) => (names[i], p.Svg)).ToList();
        return new Figure(fig, r.Model, written, json, errors, notes);
    }

    /// <summary>An id fragment from a name: anything outside [A-Za-z0-9_-] becomes '_'.</summary>
    public static string IdPart(string s)
        => new([.. s.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_')]);

    private static string OneLine(IEnumerable<string> lines)
        => string.Join(" ", string.Join(" ", lines).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Lay a figure out as one canvas: no height cuts, every event
    /// column in one row under one bus, continuations (unroutable joins) on
    /// the same canvas. Checked as the pages are.</summary>
    public static Whole RenderWhole(string yamlPath, Palette pal, LinkIndex links)
    {
        var model = Model.Load(yamlPath);
        var (events, pieces, roots) = Layout.BuildState(model, double.PositiveInfinity);
        var pages = Layout.Paginate(pieces, roots, double.PositiveInfinity, double.PositiveInfinity);
        string fig = model.Figure;
        var anchors = new Dictionary<N, string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (on, head) in events)
        {
            string id = $"{fig}-{(model.Subroutines ? "sub" : "ev")}-{IdPart(on)}";
            for (int k = 2; !used.Add(id); k++) id = $"{fig}-{(model.Subroutines ? "sub" : "ev")}-{IdPart(on)}-{k}";
            anchors[head] = id;
        }
        var unlinked = new List<string>();
        string subShape = Flow.ActionShape["subroutine"];
        (string, string)? Link(N n)
        {
            if (n.Kind == "term" && n.NextState is not null)
                return links.State(model.Machine, n.NextState) is { } st ? ($"#sdl-{st.Fig}", st.Title) : null;
            if (n.Kind == "box" && n.Shape == subShape)
            {
                string call = OneLine(n.Lines);
                if (links.Subroutine(model.Machine, call) is { } sub)
                    return ($"#sdl-{sub.Fig}-sub-{IdPart(sub.Name)}", sub.Label);
                if (!unlinked.Contains(call)) unlinked.Add(call);
            }
            return null;
        }
        var whole = new WholeDraw { Fig = fig, Anchors = anchors, Link = Link };
        var page = Draw.RenderPage(pal, model, pages, 1, roots, whole);
        var r = new Rendering(model, events, pieces, roots, pages, [page]);
        var (errors, _) = Checks.Check(r);
        if (pages.Count != 1) errors.Add($"{pages.Count} pages, not one");
        errors = [.. errors.Select(e => "whole: " + (e.StartsWith("page 1: ", StringComparison.Ordinal) ? e[8..] : e))];

        var order = events.Select((e, i) => (e.Head, i)).ToDictionary(x => x.Head, x => x.i);
        var placed = whole.Placed.OrderBy(a => order[a.Head]).ToList();
        string title = Names.FigureTitle(model);
        var ci = CultureInfo.InvariantCulture;
        static string Num(double v) => Svg.Round2(v + 0.0).ToString("R", CultureInfo.InvariantCulture);
        // Hand-written JSON: fixed key order, one anchor per line.
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append(ci, $"  \"figure\": {Json(fig)},\n");
        sb.Append(ci, $"  \"title\": {Json(title)},\n");
        var vb = page.ViewBox!.Value;
        sb.Append(ci, $"  \"viewBox\": [{Num(vb.X)}, {Num(vb.Y)}, {Num(vb.W)}, {Num(vb.H)}],\n");
        sb.Append("  \"anchors\": [");
        for (int i = 0; i < placed.Count; i++)
        {
            var a = placed[i];
            sb.Append(i == 0 ? "\n" : ",\n");
            sb.Append(ci, $"    {{\"id\": {Json(a.Id)}, \"label\": {Json(OneLine(a.Head.Lines))}, " +
                          $"\"x\": {Num(a.X)}, \"y\": {Num(a.Y)}, \"w\": {Num(a.W)}, \"h\": {Num(a.H)}}}");
        }
        sb.Append(placed.Count > 0 ? "\n  ]\n}\n" : "]\n}\n");
        return new Whole(fig, page.Svg, sb.ToString(), errors, unlinked);
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonText = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string Json(string s) => System.Text.Json.JsonSerializer.Serialize(s, JsonText);

    /// <summary>Write a figure's pages, removing pages left over from a longer
    /// earlier run of the same figure.</summary>
    public static void WritePages(Figure f, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var names = new HashSet<string>();
        foreach (var (name, svg) in f.Pages)
        {
            File.WriteAllText(Path.Combine(outDir, name), svg, new UTF8Encoding(false));
            names.Add(name);
        }
        var mine = new Regex("^" + Regex.Escape(f.Fig) + "[a-z]*\\.svg$");
        foreach (var old in Directory.GetFiles(outDir, "*.svg").Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(old);
            if (mine.IsMatch(name) && !names.Contains(name)) File.Delete(old);
        }
    }

    /// <summary>Delete files in <paramref name="dir"/> matching <paramref name="pattern"/>
    /// that are not in <paramref name="keep"/>: after a full run, the folder
    /// holds exactly that run's output.</summary>
    public static void Prune(string dir, string pattern, IReadOnlySet<string> keep, Regex? only = null)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.GetFiles(dir, pattern))
        {
            string name = Path.GetFileName(f);
            if (!keep.Contains(name) && (only is null || only.IsMatch(name))) File.Delete(f);
        }
    }

    /// <summary>The names this tool gives figure pages (figc4.5a.svg, figc1.1.svg):
    /// a full run removes only stale files of this form, so the output folder
    /// can be a document's media folder holding other images.</summary>
    public static readonly Regex FigurePage = new(@"^figc[0-9]+[a-z]?\.([0-9]+|[a-z])[a-z]*\.svg$");

    /// <summary>Point a single-image figure's entry (e.g. Figure C1.1) in a
    /// markdown document at <paramref name="image"/>, keeping its alt text
    /// and caption. Image paths are relative to the document's folder.</summary>
    public static void UpdateDocImage(string doc, string label, string image)
    {
        string raw = Encoding.UTF8.GetString(File.ReadAllBytes(doc));
        var m = Regex.Match(raw, $@"(!\[Figure {Regex.Escape(label)} [^\]]*\]\()([^)]*)(\))");
        if (!m.Success) throw new RenderException($"{doc}: no entry for Figure {label}");
        string docDir = Path.GetDirectoryName(Path.GetFullPath(doc))!;
        string href = Path.GetRelativePath(docDir, Path.GetFullPath(image)).Replace(Path.DirectorySeparatorChar, '/');
        string updated = raw[..m.Groups[2].Index] + href + raw[(m.Groups[2].Index + m.Groups[2].Length)..];
        if (updated != raw) File.WriteAllBytes(doc, Encoding.UTF8.GetBytes(updated));
    }

    /// <summary>A figure number as a pattern that also matches the "C-6.1" spelling.</summary>
    private static string NumberPattern(string label) => "C-?" + Regex.Escape(label[1..]);

    /// <summary>Rewrite one figure's entries in a markdown document: the run of
    /// image-plus-caption entries for, e.g., Figure C4.5 becomes one entry per
    /// generated page. The caption wording is the document's own, from the
    /// figure's first entry; the number is written canonically (C6.1), with a
    /// page letter when there are several pages. Image paths are relative to
    /// the document's folder. Line endings are kept.</summary>
    public static void UpdateDoc(string doc, Figure f, string outDir)
    {
        string raw = Encoding.UTF8.GetString(File.ReadAllBytes(doc));
        string nl = raw.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string label = f.Fig.Replace("figc", "C", StringComparison.Ordinal);
        string num = NumberPattern(label);
        string entry = $@"!\[Figure {num}[a-z]*[ .][^\]]*\]\([^)]*\){nl}{nl}" +
                       $@"\*\*Figure {num}[a-z]*[ .]([^*]*)\*\*(?:{nl}{nl})?";
        var m = Regex.Match(raw, $"(?:{entry})+");
        if (!m.Success) throw new RenderException($"{doc}: no entries for Figure {label}");
        string text = DocCaption(Regex.Match(m.Value, entry).Groups[1].Value);
        if (text.Length == 0) text = Names.FigureTitle(f.Model);
        string docDir = Path.GetDirectoryName(Path.GetFullPath(doc))!;
        string rel = Path.GetRelativePath(docDir, Path.GetFullPath(outDir)).Replace(Path.DirectorySeparatorChar, '/');
        var sb = new StringBuilder();
        for (int i = 0; i < f.Pages.Count; i++)
        {
            string page = f.Pages[i].Name;
            string suffix = page[f.Fig.Length..^4];
            string cap = $"Figure {label}{suffix} {text}.";
            string alt = cap[..^1];
            if (i > 0)
            {
                cap += " (Continued)";
                alt += " (Continued)";
            }
            string href = rel == "." ? page : $"{rel}/{page}";
            sb.Append(CultureInfo.InvariantCulture, $"![{alt}]({href}){nl}{nl}**{cap}**{nl}{nl}");
        }
        string updated = raw[..m.Index] + sb + raw[(m.Index + m.Length)..];
        if (updated != raw) File.WriteAllBytes(doc, Encoding.UTF8.GetBytes(updated));
    }

    /// <summary>A caption's own wording: what follows the figure number, without
    /// a leading ". ", a trailing " (Continued)" or a trailing ".".</summary>
    public static string DocCaption(string rest)
    {
        string t = rest.Trim();
        if (t.StartsWith('.')) t = t[1..].TrimStart();
        bool again = true;
        while (again)
        {
            again = false;
            if (t.EndsWith("(Continued)", StringComparison.Ordinal))
            {
                t = t[..^"(Continued)".Length].TrimEnd();
                again = true;
            }
            if (t.EndsWith('.'))
            {
                t = t[..^1].TrimEnd();
                again = true;
            }
        }
        return t;
    }
}
