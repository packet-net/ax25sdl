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

public static partial class Renderer
{
    public const string PaletteFile = "ax25-sdl-all-shapes.graphml";

    public static string YamlDir(string specSdl) => Path.Combine(specSdl, "v2.2-errata", "data-link", "yaml");

    [GeneratedRegex(@"figure:\s*(\S+)")]
    private static partial Regex FigureRe();

    public static Figure RenderState(string yamlPath, Palette pal)
    {
        var model = Model.Load(yamlPath);
        var (events, pieces, roots) = Layout.BuildState(model);
        var pages = Layout.Paginate(pieces, roots);
        var results = new List<PageResult>();
        for (int i = 1; i <= pages.Count; i++) results.Add(Draw.RenderPage(pal, model, pages, i, roots));
        var (errors, notes) = Checks.Check(model, events, pieces, pages, results);
        string json = LayoutDump.ToJson(LayoutDump.Build(model, pages, roots));
        var m = FigureRe().Match(File.ReadAllText(yamlPath));
        string fig = m.Success ? m.Groups[1].Value : System.IO.Path.GetFileNameWithoutExtension(yamlPath);
        var written = results.Select((r, i) => ($"{fig}{(char)('a' + i)}.svg", r.Svg)).ToList();
        return new Figure(fig, model, written, json, errors, notes);
    }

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
        foreach (var old in Directory.GetFiles(outDir, f.Fig + "?.svg").Order(StringComparer.Ordinal))
            if (!names.Contains(Path.GetFileName(old))) File.Delete(old);
    }

    /// <summary>Rewrite one figure's entries in a markdown document: the run of
    /// image-plus-caption entries for, e.g., Figure C4.5 becomes one entry per
    /// generated page. Line endings are kept.</summary>
    public static void UpdateDoc(string doc, Figure f, string outDir, string repo)
    {
        string raw = Encoding.UTF8.GetString(File.ReadAllBytes(doc));
        string nl = raw.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string num = Regex.Escape(f.Fig.Replace("figc", "C", StringComparison.Ordinal));
        string entry = $@"!\[Figure {num}[a-z]?[ .][^\]]*\]\([^)]*\){nl}{nl}" +
                       $@"\*\*Figure {num}[a-z]?[ .][^*]*\*\*(?:{nl}{nl})?";
        var m = Regex.Match(raw, $"(?:{entry})+");
        if (!m.Success) throw new InvalidDataException($"{doc}: no entries for Figure {f.Fig}");
        string docDir = Path.GetDirectoryName(Path.GetFullPath(doc))!;
        string fromRepo = Path.GetRelativePath(Path.GetFullPath(repo), docDir);
        string outRel = Path.GetRelativePath(Path.GetFullPath(repo), Path.GetFullPath(outDir));
        if (fromRepo.StartsWith("..", StringComparison.Ordinal) || outRel.StartsWith("..", StringComparison.Ordinal))
            throw new InvalidDataException($"{doc}: document and output must be inside {repo}");
        int depth = fromRepo == "." ? 0 : fromRepo.Split(Path.DirectorySeparatorChar).Length;
        string rel = string.Join("/", Enumerable.Repeat("..", depth).Append(outRel.Replace(Path.DirectorySeparatorChar, '/')));
        string label = f.Fig.Replace("figc", "C", StringComparison.Ordinal);
        var sb = new StringBuilder();
        for (int i = 0; i < f.Pages.Count; i++)
        {
            string page = f.Pages[i].Name;
            string cap = $"Figure {label}{page[^5]} {Names.FigureTitle(f.Model)}.";
            string alt = cap[..^1];
            if (i > 0)
            {
                cap += " (Continued)";
                alt += " (Continued)";
            }
            sb.Append(CultureInfo.InvariantCulture, $"![{alt}]({rel}/{page}){nl}{nl}**{cap}**{nl}{nl}");
        }
        string updated = raw[..m.Index] + sb + raw[(m.Index + m.Length)..];
        if (updated != raw) File.WriteAllBytes(doc, Encoding.UTF8.GetBytes(updated));
    }
}
