using System.Text.Json;
using Packet.Sdl.Render;

namespace Packet.Sdl.Render.Tests;

// The goldens are this tool's own output for the pinned ax25spec submodule.
// They began as the output of ax25spec tools/render/render_model.py, which the
// C# port reproduced byte for byte; the C# tool is now the reference.
//
// After a submodule pin bump that changes the transcriptions, regenerate them
// from the repo root (a full run replaces both folders, stale pages removed):
//
//   dotnet run --project codegen/src/Packet.Sdl.Render -- -o codegen/tests/Packet.Sdl.Render.Tests/Golden/svg --layout-json codegen/tests/Packet.Sdl.Render.Tests/Golden/layout
//
// then review the change as an SVG diff and commit it with the bump.

/// <summary>Every figure renders to exactly its golden pages and layout, and passes the checks.</summary>
public sealed class GoldenTests
{
    internal static readonly Lazy<string> RepoRoot = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "ax25spec", "spec-sdl")) && Directory.Exists(Path.Combine(d.FullName, "codegen")))
                return d.FullName;
        throw new DirectoryNotFoundException("repo root not found above the test binaries");
    });

    internal static string SpecSdl => Path.Combine(RepoRoot.Value, "ax25spec", "spec-sdl");

    private static string GoldenDir => Path.Combine(RepoRoot.Value, "codegen", "tests", "Packet.Sdl.Render.Tests", "Golden");

    internal static readonly Lazy<Palette> Pal = new(() => new Palette(Path.Combine(SpecSdl, Renderer.PaletteFile)));

    private static readonly Dictionary<string, Figure> Cache = [];

    internal static Figure Render(string stem)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(stem, out var f))
                Cache[stem] = f = Renderer.RenderState(Renderer.YamlPath(SpecSdl, stem), Pal.Value);
            return f;
        }
    }

    private static List<string> StemList() => Renderer.Stems(SpecSdl);

    public static TheoryData<string> Stems() => [.. StemList()];

    [Fact]
    public void Symbol_definitions_match_golden()
    {
        var (svg, _) = Legend.Render(Pal.Value);
        svg.Should().Be(File.ReadAllText(Path.Combine(GoldenDir, "svg", Legend.Fig + ".svg")));
    }

    [Fact]
    public void Every_figure_has_a_golden()
    {
        StemList().Select(Renderer.LayoutName).Should().BeEquivalentTo(
            Directory.GetFiles(Path.Combine(GoldenDir, "layout"), "*.layout.json").Select(Path.GetFileName));
    }

    [Theory]
    [MemberData(nameof(Stems))]
    public void Layout_matches_the_golden(string stem)
    {
        var f = Render(stem);
        using var want = JsonDocument.Parse(File.ReadAllText(Path.Combine(GoldenDir, "layout", Renderer.LayoutName(stem))));
        using var got = JsonDocument.Parse(f.LayoutJson);
        var diffs = new List<string>();
        Compare(want.RootElement, got.RootElement, "$", diffs);
        diffs.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Stems))]
    public void Svg_pages_are_byte_identical_to_the_golden(string stem)
    {
        var f = Render(stem);
        var mine = new System.Text.RegularExpressions.Regex(
            "^" + System.Text.RegularExpressions.Regex.Escape(f.Fig) + "[a-z]*\\.svg$");
        var golden = Directory.GetFiles(Path.Combine(GoldenDir, "svg"), "*.svg")
            .Select(p => Path.GetFileName(p)).Where(n => mine.IsMatch(n)).Order(StringComparer.Ordinal).ToList();
        f.Pages.Select(p => p.Name).Should().Equal(golden);
        foreach (var (name, svg) in f.Pages)
        {
            string want = File.ReadAllText(Path.Combine(GoldenDir, "svg", name));
            if (svg != want)
            {
                int at = 0;
                while (at < svg.Length && at < want.Length && svg[at] == want[at]) at++;
                int line = want[..at].Count(c => c == '\n') + 1;
                Assert.Fail($"{name} differs from line {line}:\n want: {Around(want, at)}\n  got: {Around(svg, at)}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Stems))]
    public void Checks_pass(string stem)
    {
        Render(stem).Errors.Should().BeEmpty();
    }

    private static string Around(string s, int at)
    {
        int a = Math.Max(0, at - 60), b = Math.Min(s.Length, at + 60);
        return s[a..b].Replace("\n", "\\n", StringComparison.Ordinal);
    }

    private static void Compare(JsonElement want, JsonElement got, string path, List<string> diffs)
    {
        if (diffs.Count > 20) return;
        if (want.ValueKind == JsonValueKind.Number && got.ValueKind == JsonValueKind.Number)
        {
            if (Math.Abs(want.GetDouble() - got.GetDouble()) > 0.01)
                diffs.Add($"{path}: want {want.GetDouble()}, got {got.GetDouble()}");
            return;
        }
        if (want.ValueKind != got.ValueKind)
        {
            diffs.Add($"{path}: want {want.ValueKind}, got {got.ValueKind}");
            return;
        }
        switch (want.ValueKind)
        {
            case JsonValueKind.Object:
                var wk = want.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
                var gk = got.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
                if (!wk.SequenceEqual(gk))
                {
                    diffs.Add($"{path}: keys [{string.Join(",", wk)}] vs [{string.Join(",", gk)}]");
                    return;
                }
                foreach (var k in wk) Compare(want.GetProperty(k), got.GetProperty(k), $"{path}.{k}", diffs);
                break;
            case JsonValueKind.Array:
                if (want.GetArrayLength() != got.GetArrayLength())
                {
                    diffs.Add($"{path}: length {want.GetArrayLength()} vs {got.GetArrayLength()}");
                    return;
                }
                int i = 0;
                foreach (var (w, g) in want.EnumerateArray().Zip(got.EnumerateArray()))
                    Compare(w, g, $"{path}[{i++}]", diffs);
                break;
            case JsonValueKind.String:
                if (want.GetString() != got.GetString())
                    diffs.Add($"{path}: want \"{want.GetString()}\", got \"{got.GetString()}\"");
                break;
            default: // true, false, null
                break;
        }
    }
}
