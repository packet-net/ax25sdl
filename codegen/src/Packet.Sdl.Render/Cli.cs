namespace Packet.Sdl.Render;

public static class Cli
{
    public const string Usage =
        "usage: Packet.Sdl.Render -o DIR [--spec-sdl DIR] [--doc MD] [--layout-json DIR] [state ...]";

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        string? specSdl = null, outDir = null, doc = null, layoutJson = null;
        var stems = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a is "-h" or "--help")
            {
                stdout.WriteLine(Usage);
                return 0;
            }
            if (a is "--spec-sdl" or "-o" or "--out" or "--doc" or "--layout-json")
            {
                if (i + 1 >= args.Length)
                {
                    stderr.WriteLine($"{a} needs a value. {Usage}");
                    return 2;
                }
                string v = args[++i];
                switch (a)
                {
                    case "--spec-sdl": specSdl = v; break;
                    case "--doc": doc = v; break;
                    case "--layout-json": layoutJson = v; break;
                    default: outDir = v; break;
                }
            }
            else if (a.StartsWith('-'))
            {
                stderr.WriteLine($"unknown option {a}. {Usage}");
                return 2;
            }
            else
            {
                stems.Add(a);
            }
        }
        if (outDir is null)
        {
            stderr.WriteLine($"-o is required. {Usage}");
            return 2;
        }
        try
        {
            return Render(specSdl ?? DefaultSpecSdl(), outDir, doc, layoutJson, stems, stdout, stderr);
        }
        catch (Exception ex) when (ex is RenderException or IOException or UnauthorizedAccessException
                                       or System.Xml.XmlException)
        {
            stderr.WriteLine(ex is RenderException ? ex.Message : $"error: {ex.Message}");
            return 1;
        }
    }

    private static int Render(string specSdl, string outDir, string? doc, string? layoutJson, List<string> stems,
        TextWriter stdout, TextWriter stderr)
    {
        string ydir = Renderer.YamlDir(specSdl);
        string palette = Path.Combine(specSdl, Renderer.PaletteFile);
        if (!Directory.Exists(ydir) || !File.Exists(palette))
            throw new RenderException($"{specSdl}: not a spec-sdl folder (no data-link yaml or palette)");
        if (doc is not null && !File.Exists(doc)) throw new RenderException($"{doc}: no such document");
        bool full = stems.Count == 0;
        if (full)
        {
            stems = Directory.GetFiles(ydir, "*.sdl.yaml").Select(p => Path.GetFileName(p)[..^9])
                .Order(StringComparer.Ordinal).ToList();
        }
        var pal = new Palette(palette);
        var pagesWritten = new HashSet<string>(StringComparer.Ordinal);
        var layoutsWritten = new HashSet<string>(StringComparer.Ordinal);
        int rc = 0;
        foreach (var stem in stems)
        {
            string yaml = Path.Combine(ydir, $"{stem}.sdl.yaml");
            if (!File.Exists(yaml)) throw new RenderException($"{stem}: no transcription at {yaml}");
            var f = Renderer.RenderState(yaml, pal);
            if (layoutJson is not null)
            {
                Directory.CreateDirectory(layoutJson);
                string name = $"{stem}.layout.json";
                File.WriteAllText(Path.Combine(layoutJson, name), f.LayoutJson);
                layoutsWritten.Add(name);
            }
            Renderer.WritePages(f, outDir);
            foreach (var (name, _) in f.Pages) pagesWritten.Add(name);
            if (doc is not null) Renderer.UpdateDoc(doc, f, outDir);
            stdout.WriteLine($"{stem}: {f.Pages.Count} pages ({f.Pages[0].Name}..{f.Pages[^1].Name})");
            foreach (var n in f.Notes) stdout.WriteLine($"  note: {n}");
            foreach (var e in f.Errors)
            {
                stderr.WriteLine($"  error: {e}");
                rc = 1;
            }
        }
        if (full)
        {
            // Figure C1.1, the symbol definitions, comes with a full run.
            var (legend, minSize) = Legend.Render(pal);
            string legendName = $"{Legend.Fig}.svg";
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, legendName), legend, new System.Text.UTF8Encoding(false));
            pagesWritten.Add(legendName);
            if (doc is not null) Renderer.UpdateDocImage(doc, "C1.1", Path.Combine(outDir, legendName));
            stdout.WriteLine($"symbols: 1 page ({legendName})");
            if (minSize * Layout.MmPerUnit / Layout.PtMm < Layout.MinFontPt - 1e-6)
            {
                stderr.WriteLine("  error: symbol definitions: text below the minimum size");
                rc = 1;
            }
            // A full run removes figure pages it did not write, so pages of a
            // figure that no longer exists go too; other files are left alone.
            Renderer.Prune(outDir, "*.svg", pagesWritten, Renderer.FigurePage);
            if (layoutJson is not null) Renderer.Prune(layoutJson, "*.layout.json", layoutsWritten);
        }
        return rc;
    }

    private static string DefaultSpecSdl()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "ax25spec", "spec-sdl");
            if (Directory.Exists(p)) return p;
        }
        return Path.Combine("ax25spec", "spec-sdl");
    }
}
