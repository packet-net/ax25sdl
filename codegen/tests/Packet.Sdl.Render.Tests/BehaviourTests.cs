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
        var (rc, _, err) = Run("data-link/disconnected");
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
        var f = GoldenTests.Render("data-link/awaiting_release");
        string docDir = Path.Combine(tmp, "book", "chapter");
        Directory.CreateDirectory(docDir);
        string doc = Path.Combine(docDir, "c4.md");
        File.WriteAllText(doc, "Intro\r\n\r\n![Figure C4.3 Awaiting Release](x.png)\r\n\r\n**Figure C4.3 Awaiting Release.**\r\n\r\nEnd\r\n");
        Renderer.UpdateDoc(doc, f, Path.Combine(tmp, "out", "pages"));
        File.ReadAllText(doc).Should().Be(
            "Intro\r\n\r\n" +
            "![Figure C4.3 Awaiting Release](../../out/pages/figc4.3.svg)\r\n\r\n" +
            "**Figure C4.3 Awaiting Release.**\r\n\r\nEnd\r\n");
    }

    [Fact]
    public void Doc_keeps_its_caption_wording_and_writes_the_number_canonically()
    {
        var f = GoldenTests.Render("segmenter/ready");
        string doc = Path.Combine(tmp, "c6.md");
        File.WriteAllText(doc, "![Figure C-6.1 Segmenter Ready State](media/figc6.1.png)\n\n**Figure C-6.1 Segmenter Ready State.**\n\n");
        Renderer.UpdateDoc(doc, f, Path.Combine(tmp, "media"));
        File.ReadAllText(doc).Should().Be(
            "![Figure C6.1 Segmenter Ready State](media/figc6.1.svg)\n\n**Figure C6.1 Segmenter Ready State.**\n\n");
    }

    [Fact]
    public void Doc_entries_for_several_pages_are_lettered_and_continued()
    {
        var f = GoldenTests.Render("data-link/disconnected");
        string doc = Path.Combine(tmp, "c4.md");
        File.WriteAllText(doc,
            "![Figure C4.1a Our Wording](m/figc4.1a.jpeg)\n\n**Figure C4.1a Our Wording.**\n\n" +
            "![Figure C4.1b Our Wording (Continued)](m/figc4.1b.jpeg)\n\n**Figure C4.1b Our Wording. (Continued)**\n\nAfter\n");
        Renderer.UpdateDoc(doc, f, Path.Combine(tmp, "m"));
        File.ReadAllText(doc).Should().Be(
            "![Figure C4.1a Our Wording](m/figc4.1a.svg)\n\n**Figure C4.1a Our Wording.**\n\n" +
            "![Figure C4.1b Our Wording (Continued)](m/figc4.1b.svg)\n\n**Figure C4.1b Our Wording. (Continued)**\n\nAfter\n");
    }

    [Theory]
    [InlineData("figc2a.1.svg", true)]
    [InlineData("figc2a.s.svg", true)]
    [InlineData("figc4.5a.svg", true)]
    [InlineData("figc6.4.svg", true)]
    [InlineData("figc1.1.svg", true)]
    [InlineData("figc4.7ab.svg", true)]
    [InlineData("figure.svg", false)]
    [InlineData("figc4.svg", false)]
    [InlineData("logo.svg", false)]
    [InlineData("figc4.5a.png", false)]
    public void Pruning_matches_only_figure_pages(string name, bool match)
        => Renderer.FigurePage.IsMatch(name).Should().Be(match);

    [Fact]
    public void A_single_page_figure_has_no_letter()
    {
        Renderer.PageNames("figc4.3", 1).Should().Equal("figc4.3.svg");
        Renderer.PageNames("figc4.5", 3).Should().Equal("figc4.5a.svg", "figc4.5b.svg", "figc4.5c.svg");
    }

    [Fact]
    public void Doc_without_the_figure_is_a_one_line_error()
    {
        string doc = Path.Combine(tmp, "empty.md");
        File.WriteAllText(doc, "nothing here\n");
        var (rc, _, err) = Run("-o", Path.Combine(tmp, "out"), "--doc", doc, "data-link/awaiting_release");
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
        string wholeDir = Path.Combine(tmp, "whole");
        Directory.CreateDirectory(wholeDir);
        File.WriteAllText(Path.Combine(wholeDir, "figc9.9.svg"), "stale");
        File.WriteAllText(Path.Combine(wholeDir, "figc9.9.json"), "stale");
        File.WriteAllText(Path.Combine(wholeDir, "index.html"), "the viewer");
        var (rc, _, _) = Run("-o", outDir, "--whole", wholeDir);
        rc.Should().Be(0);
        File.Exists(Path.Combine(outDir, "figc9.9a.svg")).Should().BeFalse();
        File.Exists(Path.Combine(outDir, "figc4.3b.svg")).Should().BeFalse();
        File.Exists(Path.Combine(outDir, "keep.txt")).Should().BeTrue();
        File.Exists(Path.Combine(outDir, "fig_cover.svg")).Should().BeTrue();
        Directory.GetFiles(outDir, "figc*.svg").Should().HaveCount(52); // 51 pages over 36 figures, and Figure C1.1
        File.Exists(Path.Combine(wholeDir, "figc9.9.svg")).Should().BeFalse();
        File.Exists(Path.Combine(wholeDir, "figc9.9.json")).Should().BeFalse();
        File.Exists(Path.Combine(wholeDir, "index.html")).Should().BeTrue();
        Directory.GetFiles(wholeDir, "figc*.svg").Should().HaveCount(36);
        Directory.GetFiles(wholeDir, "figc*.json").Should().HaveCount(36);
        File.Exists(Path.Combine(wholeDir, "figc1.1.svg")).Should().BeFalse();
    }

    // -- bad input --

    private string SpecWith(string yaml)
    {
        string spec = Path.Combine(tmp, "spec-sdl");
        string ydir = Path.Combine(Renderer.ErrataDir(spec), "data-link", "yaml");
        Directory.CreateDirectory(ydir);
        File.Copy(Path.Combine(GoldenTests.SpecSdl, Renderer.PaletteFile), Path.Combine(spec, Renderer.PaletteFile), overwrite: true);
        File.WriteAllText(Path.Combine(ydir, "bad.sdl.yaml"), yaml);
        return spec;
    }

    private static string Page(string transitions) =>
        "machine: data_link\nstate: Disconnected\nstate_label: 0 Disconnected\nsource:\n  spec: test\n  figure: figc9.9\ntransitions:\n" + transitions;

    private static string OneTransition(string step, string label = "DL-FOO Request") =>
        Page($"  - id: t01_foo\n    on: DL_FOO_request\n    on_label: {label}\n    on_kind: signal_upper\n    path:\n      - {step}\n    next: Disconnected\n    next_label: 0 Disconnected\n");

    [Theory]
    [InlineData("missing-stem")]
    [InlineData("missing-spec")]
    [InlineData("no-transitions")]
    [InlineData("unknown-kind")]
    [InlineData("cannot-cut")]
    [InlineData("no-state-label")]
    [InlineData("unknown-on-kind")]
    [InlineData("save-no-label")]
    public void Bad_input_is_a_one_line_error(string what)
    {
        string outDir = Path.Combine(tmp, "out");
        string[] args = what switch
        {
            "missing-stem" => ["-o", outDir, "--spec-sdl", SpecWith(OneTransition("{ action: Foo, kind: processing }")), "data-link/nosuch"],
            "missing-spec" => ["-o", outDir, "--spec-sdl", Path.Combine(tmp, "nowhere")],
            "no-transitions" => ["-o", outDir, "--spec-sdl", SpecWith(Page("  []\n")), "data-link/bad"],
            "unknown-kind" => ["-o", outDir, "--spec-sdl", SpecWith(OneTransition("{ action: Foo, kind: bogus }")), "data-link/bad"],
            "no-state-label" => ["-o", outDir, "--spec-sdl",
                SpecWith(OneTransition("{ action: Foo, kind: processing }").Replace("state_label: 0 Disconnected\n", "", StringComparison.Ordinal)), "data-link/bad"],
            "unknown-on-kind" => ["-o", outDir, "--spec-sdl",
                SpecWith(OneTransition("{ action: Foo, kind: processing }").Replace("on_kind: signal_upper", "on_kind: sideways", StringComparison.Ordinal)), "data-link/bad"],
            "save-no-label" => ["-o", outDir, "--spec-sdl",
                SpecWith(OneTransition("{ action: Foo, kind: processing }").Replace("transitions:\n",
                    "save:\n  - DL_BAR_request\nsave_columns:\n  - { column: 2, on: DL_BAR_request, on_label: DL-BAR Request, on_kind: signal_upper }\ntransitions:\n",
                    StringComparison.Ordinal)), "data-link/bad"],
            // A head label too tall for a page, with nothing below it to cut.
            _ => ["-o", outDir, "--spec-sdl",
                  SpecWith(OneTransition("{ action: Foo, kind: signal_lower }", string.Join(" ", Enumerable.Repeat("Abcdefghijk", 200)))), "data-link/bad"],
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
            "no-state-label" => "no state_label; regenerate it with Packet.Sdl.Transcribe",
            "unknown-on-kind" => "unknown on_kind 'sideways'",
            "save-no-label" => "save column 2 has no label; regenerate it with Packet.Sdl.Transcribe",
            _ => "cut",
        };
        err.Should().Contain(want);
    }

    // -- the checks catch a broken layout --

    private static Rendering Fresh(string stem)
        => Renderer.Lay(Renderer.YamlPath(GoldenTests.SpecSdl, stem), GoldenTests.Pal.Value);

    [Fact]
    public void Checks_catch_a_missing_edge()
    {
        var r = Fresh("data-link/awaiting_release");
        Checks.Check(r).Errors.Should().BeEmpty();
        r.Pages[0][0].Edges.RemoveAt(0);
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("is not drawn", StringComparison.Ordinal));
    }

    [Fact]
    public void Checks_catch_a_connector_with_no_letter()
    {
        var r = Fresh("data-link/connected");
        r.Pieces.First(p => p.Cont).Letter = null;
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("no page or letter", StringComparison.Ordinal));
    }

    [Fact]
    public void Checks_catch_overlapping_pieces()
    {
        var r = Fresh("data-link/disconnected");
        var page = r.Pages[0];
        page[1].Px = page[0].Px;
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("pieces overlap", StringComparison.Ordinal));
    }

    [Fact]
    public void Checks_catch_a_piece_over_the_header()
    {
        var r = Fresh("data-link/disconnected");
        r.Pages[0][0].Py = -100;
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("overlaps the header", StringComparison.Ordinal));
    }

    [Fact]
    public void Checks_catch_a_save_column_not_drawn()
    {
        var r = Fresh("data-link/awaiting_connection");
        var head = r.Events.Single(e => e.On.StartsWith("save:", StringComparison.Ordinal)).Head;
        head.PKids = [];
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("1 missing", StringComparison.Ordinal));
    }

    [Fact]
    public void Checks_catch_a_save_label_not_drawn()
    {
        var r = Fresh("data-link/awaiting_connection");
        var save = r.Events.Single(e => e.On.StartsWith("save:", StringComparison.Ordinal)).Head.Kids.Single().C;
        save.Lines[0] = "Something Else";
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("1 missing", StringComparison.Ordinal));
    }

    [Fact]
    public void A_save_column_draws_its_label_and_the_state_it_leads_back_to()
    {
        var r = Fresh("data-link/awaiting_connection");
        var save = r.Events.Single(e => e.On.StartsWith("save:", StringComparison.Ordinal)).Head.Kids.Single().C;
        save.Lines.Should().Equal("Requeue Request");
        var term = save.Kids.Single().C;
        term.Kind.Should().Be("term");
        term.Lines.Should().Equal("1 Awaiting Connection");
    }

    [Fact]
    public void Checks_catch_lines_to_different_symbols_sharing_a_track()
    {
        var r = Fresh("link-multiplexer/subroutines");
        Checks.Check(r).Errors.Should().BeEmpty();
        var pc = r.Pieces.First(p => p.Event == "Frame_Received");
        var a = pc.Edges.First(e => e.Lb == "No" && e.S.Lines[0].StartsWith("FCS", StringComparison.Ordinal));
        var b = pc.Edges.First(e => e.Lb == "No" && e.S.Lines[0].StartsWith("Digipeat", StringComparison.Ordinal));
        double bx = b.Pts[1].X;
        for (int i = 0; i < b.Pts.Count; i++)
            if (b.Pts[i].X == bx) b.Pts[i] = (a.Pts[1].X, b.Pts[i].Y);
        Checks.Check(r).Errors.Should().Contain(e => e.Contains("share a track", StringComparison.Ordinal));
    }

    // Frame Received (figure C3.4): "FCS OK? No" goes to the end and "Digipeat
    // Enabled? No" to "Addressed to Me?". Each gets its own track, the one from
    // higher up outside the other, and nothing crosses.
    [Fact]
    public void Bypasses_to_different_targets_take_separate_nested_tracks()
    {
        var pc = Fresh("link-multiplexer/subroutines").Pieces.First(p => p.Event == "Frame_Received");
        var fcs = pc.Edges.First(e => e.Lb == "No" && e.S.Lines[0].StartsWith("FCS", StringComparison.Ordinal));
        var dig = pc.Edges.First(e => e.Lb == "No" && e.S.Lines[0].StartsWith("Digipeat", StringComparison.Ordinal));
        fcs.T.Should().NotBe(dig.T);
        double fx = fcs.Pts[1].X, dx = dig.Pts[1].X;
        Math.Abs(fx - dx).Should().BeGreaterThanOrEqualTo(Layout.TrackGap);
        // Both leave on the same side; the outer one is further from the column.
        (Math.Sign(fx - fcs.Pts[0].X) == Math.Sign(dx - dig.Pts[0].X)).Should().BeTrue();
        Math.Abs(fx - fcs.Pts[0].X).Should().BeGreaterThan(Math.Abs(dx - dig.Pts[0].X));
        for (int i = 0; i < pc.Edges.Count; i++)
            for (int j = i + 1; j < pc.Edges.Count; j++)
                if (pc.Edges[i].T != pc.Edges[j].T)
                    Layout.Crossings(pc.Edges[i].Pts, pc.Edges[j].Pts).Should().Be(0);
    }

    [Fact]
    public void Crossings_count_lines_through_lines_but_not_joins()
    {
        List<(double X, double Y)> h = [(0, 10), (100, 10)];
        Layout.Crossings(h, [(50, 0), (50, 20)]).Should().Be(1);
        Layout.Crossings(h, [(50, 10), (50, 20)]).Should().Be(0); // meets it end on
        Layout.Crossings(h, [(100, 0), (100, 20)]).Should().Be(0); // at its end
        Layout.Crossings(h, [(20, 10), (80, 10)]).Should().Be(0); // runs along it
        Layout.Crossings([(0, 0), (0, 30), (60, 30)], [(30, 0), (30, 40)]).Should().Be(1);
    }

    [Fact]
    public void Path_counts_are_multiset_differences()
    {
        Checks.Excess(["a", "a", "b"], ["a", "b"]).Should().Be(1);
        Checks.Excess(["a", "b"], ["a", "a", "b"]).Should().Be(0);
        Checks.Excess(["a", "a"], ["b"]).Should().Be(2);
    }
}
