using Packet.Sdl.Render;

// Render print pages of an SDL state from its transcription (*.sdl.yaml).
//
// Port of ax25spec tools/render/render_model.py. The transcription is the
// model the code generators use: per event, every path from the event to the
// next state, each step typed (processing, signal up/down, subroutine,
// internal signal, decision branch, loop). This draws that model as printed
// SDL pages, with its own layout; yEd coordinates play no part.
//
// Per state:
//   1. Each event's paths are folded into a decision tree (shared prefixes),
//      identical tails are shared (joins), and runs of processing steps are
//      grouped into one box.
//   2. Each event is laid out as a column: the bigger branch of a decision
//      goes straight down, the other to the right; every line is horizontal
//      or vertical. A join that cannot be routed cleanly, or a column taller
//      than a page, is cut: the cut-off part becomes a continuation with an
//      off-page connector pair.
//   3. Columns are packed onto A4 landscape pages at a fixed scale, so text
//      is never below MinFontPt on paper. Event pages carry the state symbol,
//      title, bus and "Page N" connectors; continuations go on their own
//      pages, as figc4.5d does in the 1998 spec.
//   4. Checks re-read every path from the drawn pages and compare them with
//      the transcription, so a drawing that loses or invents a path fails.
//
// Usage:
//   dotnet run --project codegen/src/Packet.Sdl.Render                 # all data-link states
//   dotnet run --project codegen/src/Packet.Sdl.Render -- timer_recovery

string? specSdl = null, outDir = null, doc = null, layoutJson = null;
var stems = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    string a = args[i];
    string Next()
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine($"{a}: missing value");
            Environment.Exit(2);
        }
        return args[++i];
    }
    switch (a)
    {
        case "--spec-sdl": specSdl = Next(); break;
        case "-o" or "--out": outDir = Next(); break;
        case "--doc": doc = Next(); break;
        case "--layout-json": layoutJson = Next(); break;
        case "-h" or "--help":
            Console.WriteLine("usage: Packet.Sdl.Render [--spec-sdl DIR] [-o DIR] [--doc MD] [--layout-json DIR] [state ...]");
            return 0;
        default:
            if (a.StartsWith('-'))
            {
                Console.Error.WriteLine($"unknown option {a}");
                return 2;
            }
            stems.Add(a);
            break;
    }
}

specSdl ??= DefaultSpecSdl();
string repo = Path.GetDirectoryName(Path.GetFullPath(specSdl).TrimEnd(Path.DirectorySeparatorChar))!;
string ydir = Renderer.YamlDir(specSdl);
outDir ??= Path.Combine(specSdl, "v2.2-errata", "data-link", "svg", "pages");
if (stems.Count == 0)
{
    stems = Directory.GetFiles(ydir, "*.sdl.yaml").Select(p => Path.GetFileName(p)[..^9])
        .Order(StringComparer.Ordinal).ToList();
}
var pal = new Palette(Path.Combine(specSdl, Renderer.PaletteFile));
int rc = 0;
foreach (var stem in stems)
{
    var f = Renderer.RenderState(Path.Combine(ydir, $"{stem}.sdl.yaml"), pal);
    if (layoutJson is not null)
    {
        Directory.CreateDirectory(layoutJson);
        File.WriteAllText(Path.Combine(layoutJson, $"{stem}.layout.json"), f.LayoutJson);
    }
    Renderer.WritePages(f, outDir);
    if (doc is not null)
    {
        try
        {
            Renderer.UpdateDoc(doc, f, outDir, repo);
        }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
    Console.WriteLine($"{stem}: {f.Pages.Count} pages ({f.Pages[0].Name}..{f.Pages[^1].Name})");
    foreach (var n in f.Notes) Console.WriteLine($"  note: {n}");
    foreach (var e in f.Errors)
    {
        Console.Error.WriteLine($"  error: {e}");
        rc = 1;
    }
}
return rc;

static string DefaultSpecSdl()
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
    {
        string p = Path.Combine(d.FullName, "ax25spec", "spec-sdl");
        if (Directory.Exists(p)) return p;
    }
    return Path.Combine("ax25spec", "spec-sdl");
}
