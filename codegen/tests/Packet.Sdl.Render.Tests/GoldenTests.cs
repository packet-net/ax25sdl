using System.Text.Json;
using Packet.Sdl.Render;

namespace Packet.Sdl.Render.Tests;

/// <summary>
/// The port must reproduce ax25spec tools/render/render_model.py exactly. The
/// goldens are that script's output for the pinned submodule:
/// <c>render_model.py -o Golden/svg --layout-json Golden/layout</c>.
/// </summary>
public sealed class GoldenTests
{
    private static readonly Lazy<string> RepoRoot = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "ax25spec", "spec-sdl")) && Directory.Exists(Path.Combine(d.FullName, "codegen")))
                return d.FullName;
        throw new DirectoryNotFoundException("repo root not found above the test binaries");
    });

    private static string SpecSdl => Path.Combine(RepoRoot.Value, "ax25spec", "spec-sdl");

    private static string GoldenDir => Path.Combine(RepoRoot.Value, "codegen", "tests", "Packet.Sdl.Render.Tests", "Golden");

    private static readonly Lazy<Palette> Pal = new(() => new Palette(Path.Combine(SpecSdl, Renderer.PaletteFile)));

    private static readonly Dictionary<string, Figure> Cache = [];

    private static Figure Render(string stem)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(stem, out var f))
                Cache[stem] = f = Renderer.RenderState(Path.Combine(Renderer.YamlDir(SpecSdl), $"{stem}.sdl.yaml"), Pal.Value);
            return f;
        }
    }

    private static List<string> StemList() =>
        [.. Directory.GetFiles(Renderer.YamlDir(SpecSdl), "*.sdl.yaml").Select(p => Path.GetFileName(p)[..^9]).Order(StringComparer.Ordinal)];

    public static TheoryData<string> Stems() => [.. StemList()];

    [Fact]
    public void Every_figure_has_a_golden()
    {
        StemList().Should().BeEquivalentTo(
            Directory.GetFiles(Path.Combine(GoldenDir, "layout"), "*.layout.json").Select(p => Path.GetFileName(p)[..^12]));
    }

    [Theory]
    [MemberData(nameof(Stems))]
    public void Layout_matches_the_golden(string stem)
    {
        var f = Render(stem);
        using var want = JsonDocument.Parse(File.ReadAllText(Path.Combine(GoldenDir, "layout", $"{stem}.layout.json")));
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
        var golden = Directory.GetFiles(Path.Combine(GoldenDir, "svg"), f.Fig + "?.svg")
            .Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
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
