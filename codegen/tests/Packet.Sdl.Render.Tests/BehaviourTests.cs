using Packet.Sdl.Render;

namespace Packet.Sdl.Render.Tests;

public sealed class BehaviourTests : IDisposable
{
    private readonly string tmp = Directory.CreateTempSubdirectory("render-tests-").FullName;

    public void Dispose() => Directory.Delete(tmp, recursive: true);

    private static (int Rc, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        int rc = Cli.Run(args, o, e);
        return (rc, o.ToString(), e.ToString());
    }

    private static void OneLine(string err)
    {
        err.TrimEnd('\n').Should().NotContain("\n");
        err.Should().NotContain("   at ");
    }

    [Fact]
    public void Output_folder_is_required()
    {
        var (rc, _, err) = Run("disconnected");
        rc.Should().Be(2);
        err.Should().StartWith("-o is required.");
        OneLine(err);
    }

    [Theory]
    [InlineData(0, "a")]
    [InlineData(25, "z")]
    [InlineData(26, "aa")]
    [InlineData(51, "az")]
    [InlineData(52, "ba")]
    [InlineData(701, "zz")]
    [InlineData(702, "aaa")]
    public void Names_are_bijective_base_26(int n, string want)
    {
        Names.Bijective(n, 'a').Should().Be(want);
        Names.Bijective(n, 'A').Should().Be(want.ToUpperInvariant());
    }

    [Fact]
    public void Names_match_the_old_scheme_for_the_first_52()
    {
        for (int i = 0; i < 52; i++)
        {
            string old = i < 26 ? ((char)('A' + i)).ToString() : "A" + (char)('A' + i - 26);
            Names.Bijective(i, 'A').Should().Be(old);
        }
    }

    [Fact]
    public void Doc_image_paths_are_relative_to_the_doc_folder()
    {
        var f = GoldenTests.Render("awaiting_release");
        string docDir = Path.Combine(tmp, "book", "chapter");
        Directory.CreateDirectory(docDir);
        string doc = Path.Combine(docDir, "c4.md");
        File.WriteAllText(doc, "Intro\r\n\r\n![Figure C4.3 old](x.png)\r\n\r\n**Figure C4.3 old.**\r\n\r\nEnd\r\n");
        Renderer.UpdateDoc(doc, f, Path.Combine(tmp, "out", "pages"));
        File.ReadAllText(doc).Should().Be(
            "Intro\r\n\r\n" +
            "![Figure C4.3a Data Link Awaiting Release State](../../out/pages/figc4.3a.svg)\r\n\r\n" +
            "**Figure C4.3a Data Link Awaiting Release State.**\r\n\r\nEnd\r\n");
    }

    [Fact]
    public void Doc_without_the_figure_is_a_one_line_error()
    {
        string doc = Path.Combine(tmp, "empty.md");
        File.WriteAllText(doc, "nothing here\n");
        var (rc, _, err) = Run("-o", Path.Combine(tmp, "out"), "--doc", doc, "awaiting_release");
        rc.Should().Be(1);
        err.Should().Contain("no entries for Figure C4.3");
        OneLine(err);
    }

    [Fact]
    public void A_full_run_removes_stale_pages()
    {
        string outDir = Path.Combine(tmp, "out");
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "figc9.9a.svg"), "stale");
        File.WriteAllText(Path.Combine(outDir, "figc4.3b.svg"), "stale");
        File.WriteAllText(Path.Combine(outDir, "keep.txt"), "not a page");
        File.WriteAllText(Path.Combine(outDir, "fig_cover.svg"), "another image in a media folder");
        var (rc, _, _) = Run("-o", outDir);
        rc.Should().Be(0);
        File.Exists(Path.Combine(outDir, "figc9.9a.svg")).Should().BeFalse();
        File.Exists(Path.Combine(outDir, "figc4.3b.svg")).Should().BeFalse();
        File.Exists(Path.Combine(outDir, "keep.txt")).Should().BeTrue();
        File.Exists(Path.Combine(outDir, "fig_cover.svg")).Should().BeTrue();
        Directory.GetFiles(outDir, "figc*.svg").Should().HaveCount(23); // 22 pages + Figure C1.1
    }

    // -- bad input --

    private string SpecWith(string yaml)
    {
        string spec = Path.Combine(tmp, "spec-sdl");
        string ydir = Renderer.YamlDir(spec);
        Directory.CreateDirectory(ydir);
        File.Copy(Path.Combine(GoldenTests.SpecSdl, Renderer.PaletteFile), Path.Combine(spec, Renderer.PaletteFile), overwrite: true);
        File.WriteAllText(Path.Combine(ydir, "bad.sdl.yaml"), yaml);
        return spec;
    }

    private static string Page(string transitions) =>
        "machine: data_link\nstate: Disconnected\nsource:\n  spec: test\n  figure: figc9.9\ntransitions:\n" + transitions;

    private static string OneTransition(string step, string label = "DL-FOO Request") =>
        Page($"  - id: t01\n    on: DL_FOO_request\n    on_label: {label}\n    path:\n      - {step}\n    next: Disconnected\n");

    [Theory]
    [InlineData("missing-stem")]
    [InlineData("missing-spec")]
    [InlineData("no-transitions")]
    [InlineData("unknown-kind")]
    [InlineData("cannot-cut")]
    public void Bad_input_is_a_one_line_error(string what)
    {
        string outDir = Path.Combine(tmp, "out");
        string[] args = what switch
        {
            "missing-stem" => ["-o", outDir, "--spec-sdl", SpecWith(OneTransition("{ action: Foo, kind: processing }")), "nosuch"],
            "missing-spec" => ["-o", outDir, "--spec-sdl", Path.Combine(tmp, "nowhere")],
            "no-transitions" => ["-o", outDir, "--spec-sdl", SpecWith(Page("  []\n")), "bad"],
            "unknown-kind" => ["-o", outDir, "--spec-sdl", SpecWith(OneTransition("{ action: Foo, kind: bogus }")), "bad"],
            // A head label too tall for a page, with nothing below it to cut.
            _ => ["-o", outDir, "--spec-sdl",
                  SpecWith(OneTransition("{ action: Foo, kind: signal_lower }", string.Join(" ", Enumerable.Repeat("Abcdefghijk", 200)))), "bad"],
        };
        var (rc, _, err) = Run(args);
        rc.Should().Be(1);
        err.Should().NotBeEmpty();
        OneLine(err);
        string want = what switch
        {
            "missing-stem" => "no transcription",
            "missing-spec" => "not a spec-sdl folder",
            "no-transitions" => "no transitions",
            "unknown-kind" => "unknown step kind 'bogus'",
            _ => "cut",
        };
        err.Should().Contain(want);
    }

    // -- the checks catch a broken layout --

    private static Rendering Fresh(string stem)
        => Renderer.Lay(Path.Combine(Renderer.YamlDir(GoldenTests.SpecSdl), $"{stem}.sdl.yaml"), GoldenTests.Pal.Value);

    [Fact]
    public void Checks_catch_a_missing_edge()
    {
        var r = Fresh("awaiting_release");
        Checks.Check(r).Errors.Should().BeEmpty();
        r.Pages[0][0].Edges.RemoveAt(0);
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("is not drawn", StringComparison.Ordinal));
    }

    [Fact]
    public void Checks_catch_a_connector_with_no_letter()
    {
        var r = Fresh("connected");
        r.Pieces.First(p => p.Cont).Letter = null;
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("no page or letter", StringComparison.Ordinal));
    }

    [Fact]
    public void Checks_catch_overlapping_pieces()
    {
        var r = Fresh("disconnected");
        var page = r.Pages[0];
        page[1].Px = page[0].Px;
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("pieces overlap", StringComparison.Ordinal));
    }

    [Fact]
    public void Checks_catch_a_piece_over_the_header()
    {
        var r = Fresh("disconnected");
        r.Pages[0][0].Py = -100;
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("overlaps the header", StringComparison.Ordinal));
    }

    [Fact]
    public void Path_counts_are_multiset_differences()
    {
        Checks.Excess(["a", "a", "b"], ["a", "b"]).Should().Be(1);
        Checks.Excess(["a", "b"], ["a", "a", "b"]).Should().Be(0);
        Checks.Excess(["a", "a"], ["b"]).Should().Be(2);
    }
}
