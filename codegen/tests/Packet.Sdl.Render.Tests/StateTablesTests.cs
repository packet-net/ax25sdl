using System.Text;
using Packet.Sdl.Render;

namespace Packet.Sdl.Render.Tests;

/// <summary>The informative state tables written into marked regions of a document.</summary>
public sealed class StateTablesTests : IDisposable
{
    private readonly string tmp = Directory.CreateTempSubdirectory("state-tables-tests-").FullName;

    public void Dispose() => Directory.Delete(tmp, recursive: true);

    private static readonly Lazy<List<Model>> All = new(() =>
        [.. Renderer.Stems(GoldenTests.SpecSdl).Select(s => Model.Load(Renderer.YamlPath(GoldenTests.SpecSdl, s)))]);

    private static string GoldenDir => Path.Combine(GoldenTests.RepoRoot.Value, "codegen", "tests", "Packet.Sdl.Render.Tests", "Golden", "state-tables");

    // The goldens are each machine's region content as the generator writes
    // it, with LF endings and the pinned draft's captions. After a change to
    // the generator or a submodule pin bump that changes the transcriptions,
    // refresh them from the repo root and review the diff:
    //
    //   UPDATE_STATE_TABLE_GOLDENS=1 dotnet test codegen/tests/Packet.Sdl.Render.Tests --filter "FullyQualifiedName~StateTablesTests.Tables_match_golden"
    private static readonly Lazy<string> Draft = new(() =>
        File.ReadAllText(Path.Combine(GoldenTests.SpecSdl, "..", "doc", "ax.25.2.3-draft.md")));

    private static List<string> MachineList()
        => [.. All.Value.Select(m => m.Machine).Distinct().Order(StringComparer.Ordinal)];

    public static TheoryData<string> Machines() => [.. MachineList()];

    [Theory]
    [MemberData(nameof(Machines))]
    public void Tables_match_golden(string machine)
    {
        string got = StateTables.Tables(All.Value.Where(m => m.Machine == machine), Draft.Value, "\n");
        string path = Path.Combine(GoldenDir, machine + ".md");
        if (Environment.GetEnvironmentVariable("UPDATE_STATE_TABLE_GOLDENS") == "1")
        {
            Directory.CreateDirectory(GoldenDir);
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes(got));
        }
        got.Should().Be(Encoding.UTF8.GetString(File.ReadAllBytes(path)));
    }

    [Fact]
    public void Every_machine_has_a_golden_and_no_golden_is_stale()
        => MachineList().Select(m => m + ".md").Should().BeEquivalentTo(
            Directory.GetFiles(GoldenDir, "*.md").Select(Path.GetFileName));

    [Fact]
    public void Each_table_has_a_row_per_arm_and_save_column()
    {
        foreach (var m in All.Value)
            StateTables.Rows(m).Count.Should().Be(2 + m.Transitions.Count + m.SaveColumns.Count, m.Figure);
    }

    private static Model Load(string stem) => Model.Load(Renderer.YamlPath(GoldenTests.SpecSdl, stem));

    private static string Region(string machine, string inside, string nl = "\n")
        => StateTables.Begin(machine) + nl + inside + StateTables.End(machine) + nl;

    private static string Fill(string raw) => StateTables.Fill(raw, All.Value, "doc.md", out _);

    private static void FailsWith(string raw, string message)
    {
        var act = () => Fill(raw);
        act.Should().Throw<RenderException>().Which.Message.Should().Contain(message).And.NotContain("\n");
    }

    [Fact]
    public void A_document_without_markers_is_left_alone()
    {
        string doc = Path.Combine(tmp, "plain.md");
        File.WriteAllText(doc, "# Title\r\n\r\nNo tables here.\r\n");
        var before = File.GetLastWriteTimeUtc(doc);
        File.SetLastWriteTimeUtc(doc, before.AddDays(-1));
        StateTables.UpdateDoc(doc, All.Value).Should().BeEmpty();
        File.ReadAllText(doc).Should().Be("# Title\r\n\r\nNo tables here.\r\n");
        File.GetLastWriteTimeUtc(doc).Should().Be(before.AddDays(-1));
    }

    [Fact]
    public void Only_the_region_is_replaced_and_line_endings_are_kept()
    {
        string raw = "Before\r\n\r\n" + Region("data_link", "hand edit\r\n", "\r\n") + "\r\nAfter\r\n";
        string filled = Fill(raw);
        filled.Should().StartWith("Before\r\n\r\n" + StateTables.Begin("data_link") + "\r\n\r\n" + StateTables.Note + "\r\n");
        filled.Should().EndWith("\r\n\r\n" + StateTables.End("data_link") + "\r\n\r\nAfter\r\n");
        filled.Should().NotContain("hand edit");
        filled.Replace("\r\n", "", StringComparison.Ordinal).Should().NotContain("\n");
    }

    [Fact]
    public void Filling_twice_changes_nothing()
    {
        string once = Fill("x\n" + Region("data_link", "") + "y\n" + Region("segmenter", "old\nold\n"));
        Fill(once).Should().Be(once);
    }

    [Fact]
    public void Output_is_plain_ascii()
    {
        foreach (var machine in All.Value.Select(m => m.Machine).Distinct())
            Fill(Region(machine, "")).Should().MatchRegex(@"^[\x20-\x7e\n]*$", machine);
    }

    [Fact]
    public void Every_row_of_every_machine_has_four_cells()
    {
        foreach (var m in All.Value)
            foreach (var row in StateTables.Rows(m))
            {
                string bare = row.Replace("\\\\", "", StringComparison.Ordinal).Replace("\\|", "", StringComparison.Ordinal);
                bare.Count(c => c == '|').Should().Be(5, row);
            }
    }

    [Fact]
    public void Tables_follow_figure_order_with_a_heading_each()
    {
        string doc = "**Figure C4.7a Data Link Subroutines.**\n";
        string t = StateTables.Tables(All.Value.Where(m => m.Machine == "data_link"), doc, "\n");
        var headings = t.Split('\n').Where(l => l.StartsWith("### ", StringComparison.Ordinal)).ToList();
        headings.Should().Equal(
            "### State 0 Disconnected (Figure C4.1)",
            "### State 1 Awaiting Connection (Figure C4.2)",
            "### State 2 Awaiting Release (Figure C4.3)",
            "### State 3 Connected (Figure C4.4)",
            "### State 4 Timer Recovery (Figure C4.5)",
            "### State 5 Awaiting V2.2 Connection (Figure C4.6)",
            "### Data Link Subroutines (Figure C4.7)");
    }

    [Fact]
    public void A_subroutine_heading_uses_the_documents_caption()
    {
        var m = Load("management-data-link/optional_functions_subroutines");
        StateTables.Heading(m, "**Figure C5.4 MDL Optional Functions Subroutines.**\n")
            .Should().Be("MDL Optional Functions Subroutines (Figure C5.4)");
        StateTables.Heading(m, "").Should().Be("Management Data Link Subroutines (Figure C5.4)");
    }

    [Fact]
    public void Rows_carry_the_transcribed_labels_branches_and_next_states()
    {
        var rows = StateTables.Rows(Load("data-link/awaiting_release"));
        rows[0].Should().Be("| Event | Conditions | Actions | Next state |");
        rows.Should().Contain("| DL-DISCONNECT.Request \\[upper\\] |  | Expedited DM \\[lower\\] | 2 Awaiting Release (unchanged) |");
        rows.Should().Contain("| Timer T1 Expiry \\[lower\\] | RC == N2? Yes | DL-ERROR.Indication (G) \\[upper\\]<br>DL-DISCONNECT.Indication \\[upper\\] | 0 Disconnected |");
        rows.Should().Contain("| Timer T1 Expiry \\[lower\\] | RC == N2? No | RC := RC + 1<br>DISC (P = 1) \\[lower\\]<br>Select T1 Value \\[subroutine\\]<br>Start T1 | 2 Awaiting Release (unchanged) |");
        rows.Should().Contain("| All Other Primitives \\[lower\\] |  |  | 2 Awaiting Release (unchanged) |");
    }

    [Fact]
    public void Identical_arms_keep_a_row_each()
    {
        var m = new Model { Figure = "figc9.9", Machine = "data_link", State = "S", StateLabel = "0 S" };
        for (int i = 0; i < 2; i++)
            m.Transitions.Add(new Transition
            {
                Id = "t01_x",
                On = "X",
                OnLabel = "X",
                OnKind = "signal_lower",
                Column = 1,
                Path = [new PathStep { Action = "A", Kind = "processing" }],
                Next = "S",
                NextLabel = "0 S",
            });
        StateTables.Rows(m).Should().Equal(
            "| Event | Conditions | Actions | Next state |",
            "|---|---|---|---|",
            "| X \\[lower\\] |  | A | 0 S (unchanged) |",
            "| X \\[lower\\] |  | A | 0 S (unchanged) |");
    }

    [Fact]
    public void A_save_column_is_a_row_in_its_column()
    {
        var rows = StateTables.Rows(Load("data-link/awaiting_connection"));
        rows[2].Should().Be("| DL-DISCONNECT.Request \\[upper\\] |  | Save: Requeue Request | 1 Awaiting Connection (unchanged) |");
    }

    [Fact]
    public void A_save_column_without_a_next_state_leaves_it_empty()
    {
        var m = Load("data-link/awaiting_v22_connection");
        m.SaveColumns.Should().Contain(c => c.Next == null);
        StateTables.Rows(m).Should().Contain(r => r.StartsWith("| DL-DISCONNECT.Request \\[upper\\] |  | Save: Requeue Request |  |", StringComparison.Ordinal));
    }

    [Fact]
    public void Loops_show_their_test_branch_and_body()
    {
        var rows = StateTables.Rows(Load("data-link/subroutines"));
        rows[0].Should().Be("| Subroutine | Conditions | Actions | Ends |");
        rows.Should().Contain("| Invoke Retransmission |  | Backtrack<br>X := V(s)<br>V(s) := N(r)<br>" +
            "Repeat while V(s) == X? No, tested after each pass:<br>" +
            "&nbsp;&nbsp;&nbsp;&nbsp;Push Old I Frame onto Queue \\[internal\\]<br>" +
            "&nbsp;&nbsp;&nbsp;&nbsp;V(s) := V(s) + 1<br>End repeat | Return |");
        StateTables.Rows(Load("data-link/connected")).Should().Contain(r =>
            r.Contains("Repeat while V(r) I Frame Stored? Yes, tested before each pass:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("a | b", "a \\| b")]
    [InlineData("T1V := 2 * SRT", "T1V := 2 \\* SRT")]
    [InlineData("x <= y > z", "x \\<= y \\> z")]
    [InlineData("a_b [c] `d` ~e~ & #f !g $h \\i", "a\\_b \\[c\\] \\`d\\` \\~e\\~ \\& \\#f \\!g \\$h \\\\i")]
    [InlineData("V(r) := V(r) + 1", "V(r) := V(r) + 1")]
    public void Markdown_is_escaped(string text, string want) => StateTables.Escape(text).Should().Be(want);

    [Fact]
    public void Figures_sort_in_reading_order()
    {
        string[] figs = ["figc4.10", "figc2b.1", "figc2a.s", "figc4.2", "figc2a.7", "figc10.1", "figc2a.1"];
        figs.Order(StateTables.FigureOrder.Instance).Should().Equal(
            "figc2a.1", "figc2a.7", "figc2a.s", "figc2b.1", "figc4.2", "figc4.10", "figc10.1");
    }

    [Fact]
    public void An_unknown_machine_fails() => FailsWith(Region("data_lnk", ""), "unknown machine 'data_lnk'");

    [Fact]
    public void A_machine_with_no_transcriptions_fails()
    {
        var act = () => StateTables.Fill(Region("segmenter", ""), [Load("data-link/awaiting_release")], "doc.md", out _);
        act.Should().Throw<RenderException>().WithMessage("*no transcriptions for machine 'segmenter'*");
    }

    [Fact]
    public void A_begin_without_an_end_fails() => FailsWith("x\n" + StateTables.Begin("data_link") + "\n", "doc.md:2: state-tables data_link has no end");

    [Fact]
    public void An_end_without_a_begin_fails() => FailsWith(StateTables.End("data_link") + "\n", "ends without a begin");

    [Fact]
    public void A_mismatched_end_fails()
        => FailsWith(StateTables.Begin("data_link") + "\n" + StateTables.End("segmenter") + "\n", "segmenter ends, but data_link");

    [Fact]
    public void A_nested_region_fails()
        => FailsWith(StateTables.Begin("data_link") + "\n" + Region("segmenter", "") + StateTables.End("data_link") + "\n", "begins inside data_link");

    [Fact]
    public void A_second_region_for_a_machine_fails()
        => FailsWith(Region("data_link", "") + Region("data_link", ""), "second state-tables region for data_link");

    [Theory]
    [InlineData("<!-- BEGIN GENERATED state-tables data_link-->")]
    [InlineData("<!-- begin generated state-tables data_link -->")]
    [InlineData("<!-- BEGIN Generated State-Tables data_link -->")]
    [InlineData("<!--BEGIN GENERATED state-tables data_link -->")]
    [InlineData("<!-- BEGIN GENERATED state-tables Data_Link -->")]
    public void A_malformed_or_case_variant_marker_fails(string line)
        => FailsWith("x\n" + line + "\n", "doc.md:2: malformed state-tables marker");

    [Fact]
    public void A_marker_is_a_whole_line_and_may_be_indented()
    {
        string prose = "The markers read " + StateTables.Begin("data_link") + " and so on.\n";
        Fill(prose).Should().Be(prose);
        Fill("  " + StateTables.Begin("data_link") + "  \n" + StateTables.End("data_link") + "\n")
            .Should().Contain(StateTables.Note);
    }

    [Theory]
    [InlineData("```", "```")]
    [InlineData("~~~~ md", "~~~~")]
    [InlineData("```", "````")]
    public void Markers_inside_a_code_fence_are_ignored(string open, string close)
    {
        string doc = "Example:\n\n" + open + "\n" + StateTables.Begin("data_link") + "\n" + StateTables.End("data_lnk") + "\n" + close + "\n";
        Fill(doc).Should().Be(doc);
        Fill(doc + Region("data_link", "")).Should().StartWith(doc).And.Contain(StateTables.Note);
    }

    [Fact]
    public void A_shorter_fence_does_not_close_a_longer_one()
    {
        string doc = "````\n```\n" + StateTables.Begin("data_link") + "\n````\n";
        Fill(doc).Should().Be(doc);
    }

    [Theory]
    [InlineData("a\r\nb\n", 2)]
    [InlineData("a\nb\r\nc\n", 2)]
    public void Mixed_line_endings_fail_at_the_first_odd_line(string head, int line)
        => FailsWith(head + Region("data_link", ""), $"doc.md:{line}: mixed line endings");

    [Fact]
    public void Mixed_line_endings_without_markers_are_left_alone()
        => Fill("a\r\nb\nc\n").Should().Be("a\r\nb\nc\n");

    [Fact]
    public void A_full_run_fills_the_region()
    {
        string doc = Path.Combine(tmp, "draft.md");
        var src = File.ReadAllText(Path.Combine(GoldenTests.SpecSdl, "..", "doc", "ax.25.2.3-draft.md"));
        string nl = src.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string marked = src + nl + Region("segmenter", "hand edit inside the region" + nl, nl);
        File.WriteAllBytes(doc, Encoding.UTF8.GetBytes(marked));
        var o = new StringWriter();
        var e = new StringWriter();
        int rc = Cli.Run(["--spec-sdl", GoldenTests.SpecSdl, "-o", Path.Combine(tmp, "out"), "--doc", doc], o, e);
        rc.Should().Be(0, e.ToString());
        o.ToString().Should().Contain("state tables: segmenter");
        string after = File.ReadAllText(doc);
        after.Should().NotContain("hand edit inside the region").And.Contain("### State 0 Ready (Figure C6.1)");
    }
}
