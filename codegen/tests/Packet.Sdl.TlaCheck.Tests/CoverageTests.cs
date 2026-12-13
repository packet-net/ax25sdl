namespace Packet.Sdl.TlaCheck.Tests;

/// <summary>
/// Coverage keys carry the machine (packet-net/ax25sdl#158 PR 1), so rows of
/// different machines with the same state name cannot collide, and the
/// committed unfired.txt stays machine-checked: a listed row that fires, or
/// an unfired row that is not listed, still fails the accounting.
/// </summary>
public class CoverageTests
{
    private static readonly Lazy<string> RepoRoot = new(() =>
    {
        var d = new DirectoryInfo(Path.GetDirectoryName(typeof(CoverageTests).Assembly.Location)!);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "spec-sdl"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("no spec-sdl/ in any ancestor of the test assembly");
    });

    private static string CurrentDir => Path.Combine(RepoRoot.Value, "spec", "json");

    private static string UnfiredList => Path.Combine(RepoRoot.Value, "codegen", "src", "Packet.Sdl.TlaCheck", "unfired.txt");

    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    /// <summary>Every coverage key of <paramref name="machine"/> (with no runs, every row is never fired).</summary>
    private static IReadOnlyList<string> AllKeys(string machine) => Coverage.NeverFired(CurrentDir, machine, []);

    /// <summary>The rows unfired.txt lists, as written, of every machine.</summary>
    private static List<string> AllListedRows() =>
        File.ReadAllLines(UnfiredList).Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#') && !l.StartsWith("group ", StringComparison.Ordinal)).ToList();

    /// <summary>The Data Link rows unfired.txt lists, as written.</summary>
    private static List<string> ListedRows() => AllListedRows().Where(r => r.StartsWith("data_link:", StringComparison.Ordinal)).ToList();

    /// <summary>A run that fires every Data Link row except <paramref name="unfired"/>, keyed as the tools record them (no machine).</summary>
    private static (IReadOnlySet<string>, IReadOnlySet<string>) RunFiringAllBut(IEnumerable<string> unfired)
    {
        var skip = unfired.ToHashSet(StringComparer.Ordinal);
        var fired = AllKeys(Coverage.DataLink).Where(k => !skip.Contains(k))
            .Select(k => k[(Coverage.DataLink.Length + 1)..]).ToHashSet(StringComparer.Ordinal);
        return (fired, None);
    }

    [Fact]
    public void Keys_carry_the_machine()
    {
        AllKeys(Coverage.DataLink).Should().OnlyContain(k => k.StartsWith("data_link:", StringComparison.Ordinal));
        AllKeys(Coverage.DataLink).Should().Contain("data_link:Connected/t02_dl_data_request")
            .And.Contain("data_link:Set_Version_2_0:t01_set_version_2_0");
        Coverage.RowCount(CurrentDir, Coverage.DataLink).Should().Be(AllKeys(Coverage.DataLink).Count);
    }

    [Fact]
    public void States_named_alike_in_different_machines_do_not_collide()
    {
        var mdl = AllKeys("management_data_link");
        var reassembler = AllKeys("reassembler");
        mdl.Should().Contain(k => k.StartsWith("management_data_link:Ready/", StringComparison.Ordinal));
        reassembler.Should().NotBeEmpty();
        mdl.Intersect(reassembler).Should().BeEmpty();
        mdl.Intersect(AllKeys(Coverage.DataLink)).Should().BeEmpty();
        // A Data Link run's fired keys count only for the Data Link.
        var mdlReady = mdl.First(k => k.StartsWith("management_data_link:Ready/", StringComparison.Ordinal));
        var asRecorded = mdlReady["management_data_link:".Length..];
        Coverage.NeverFired(CurrentDir, "management_data_link", [(new HashSet<string> { asRecorded }, None)]).Should().NotContain(mdlReady);
        Coverage.NeverFired(CurrentDir, Coverage.DataLink, [(new HashSet<string> { asRecorded }, None)]).Should().HaveCount(AllKeys(Coverage.DataLink).Count);
    }

    [Fact]
    public void The_MDL_accounting_holds_when_every_MDL_row_fires_and_fails_when_one_does_not()
    {
        // packet-net/ax25sdl#158 PR 2: every MDL row fires, so unfired.txt lists none.
        const string mdl = MdlCheck.Machine;
        var all = AllKeys(mdl);
        all.Should().HaveCount(66);
        IReadOnlySet<string> Recorded(IEnumerable<string> keys) => keys.Select(k => k[(mdl.Length + 1)..]).ToHashSet(StringComparer.Ordinal);
        var everything = Coverage.NeverFired(CurrentDir, mdl, [(Recorded(all), None)]);
        everything.Should().BeEmpty();
        Coverage.CheckExpectedUnfired(CurrentDir, mdl, UnfiredList, everything).Ok.Should().BeTrue();
        var allBut = Coverage.NeverFired(CurrentDir, mdl, [(Recorded(all.Skip(1)), None)]);
        var (ok, text) = Coverage.CheckExpectedUnfired(CurrentDir, mdl, UnfiredList, allBut);
        ok.Should().BeFalse();
        text.Should().Contain("never fired and not listed: " + all[0]);
    }

    [Fact]
    public void Committed_list_names_data_link_and_link_mux_rows_of_the_current_tables()
    {
        var all = AllListedRows();
        all.Should().OnlyContain(r => r.StartsWith("data_link:", StringComparison.Ordinal) || r.StartsWith("link_mux:", StringComparison.Ordinal));
        var rows = ListedRows();
        rows.Should().HaveCount(42);
        AllKeys(Coverage.DataLink).Should().Contain(rows);
        var lm = all.Where(r => r.StartsWith("link_mux:", StringComparison.Ordinal)).ToList();
        lm.Should().HaveCount(10);
        AllKeys("link_mux").Should().Contain(lm);
    }

    [Fact]
    public void The_LM_accounting_holds_when_exactly_the_listed_rows_are_unfired()
    {
        // packet-net/ax25sdl#158 PR 4 and PR 5: the Link Multiplexer's rows are accounted like the Data Link's.
        const string lm = "link_mux";
        var all = AllKeys(lm);
        all.Should().HaveCount(40);
        var listed = AllListedRows().Where(r => r.StartsWith(lm + ":", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        IReadOnlySet<string> Recorded(IEnumerable<string> keys) => keys.Select(k => k[(lm.Length + 1)..]).ToHashSet(StringComparer.Ordinal);
        var exact = Coverage.NeverFired(CurrentDir, lm, [(Recorded(all.Where(k => !listed.Contains(k))), None)]);
        var (ok, text) = Coverage.CheckExpectedUnfired(CurrentDir, lm, UnfiredList, exact);
        ok.Should().BeTrue(text);
        text.Should().StartWith("Accounting: 30 of 40 rows fired, 10 not fired");
        var everything = Coverage.NeverFired(CurrentDir, lm, [(Recorded(all), None)]);
        (ok, text) = Coverage.CheckExpectedUnfired(CurrentDir, lm, UnfiredList, everything);
        ok.Should().BeFalse();
        text.Should().Contain("listed as not fired but fired: ");
    }

    [Fact]
    public void The_committed_accounting_holds_when_exactly_the_listed_rows_are_unfired()
    {
        var listed = ListedRows();
        var runs = new[] { RunFiringAllBut(listed) };
        var (ok, text) = Coverage.CheckExpectedUnfired(CurrentDir, Coverage.DataLink, UnfiredList, Coverage.NeverFired(CurrentDir, Coverage.DataLink, runs));
        ok.Should().BeTrue(text);
        text.Should().StartWith($"Accounting: {AllKeys(Coverage.DataLink).Count - 42} of {AllKeys(Coverage.DataLink).Count} rows fired, 42 not fired");
        text.Should().Contain("; 0 unaccounted.");
    }

    [Fact]
    public void A_listed_row_that_fires_fails_the_accounting()
    {
        var listed = ListedRows();
        var runs = new[] { RunFiringAllBut(listed.Skip(1)) };
        var (ok, text) = Coverage.CheckExpectedUnfired(CurrentDir, Coverage.DataLink, UnfiredList, Coverage.NeverFired(CurrentDir, Coverage.DataLink, runs));
        ok.Should().BeFalse();
        text.Should().Contain("listed as not fired but fired: " + listed[0]);
    }

    [Fact]
    public void An_unlisted_row_that_does_not_fire_fails_the_accounting()
    {
        var listed = ListedRows();
        var extra = AllKeys(Coverage.DataLink).First(k => !listed.Contains(k));
        var runs = new[] { RunFiringAllBut(listed.Append(extra)) };
        var (ok, text) = Coverage.CheckExpectedUnfired(CurrentDir, Coverage.DataLink, UnfiredList, Coverage.NeverFired(CurrentDir, Coverage.DataLink, runs));
        ok.Should().BeFalse();
        text.Should().Contain("never fired and not listed: " + extra);
    }

    [Fact]
    public void A_row_without_a_machine_is_refused()
    {
        var path = Path.Combine(Path.GetTempPath(), $"unfired-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(path, "group g: spec: reason\nConnected/t02_dl_data_request\n");
            var act = () => Coverage.CheckExpectedUnfired(CurrentDir, Coverage.DataLink, path, []);
            act.Should().Throw<InvalidOperationException>().WithMessage("*does not start with a machine*");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>The accounting with the committed list plus <paramref name="extra"/> appended under a group of its own, when exactly the committed rows are unfired.</summary>
    private static (bool Ok, string Text) CheckWithExtraRow(string extra)
    {
        var path = Path.Combine(Path.GetTempPath(), $"unfired-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(path, File.ReadAllText(UnfiredList) + "\ngroup other: not-yet: another machine\n" + extra + "\n");
            var runs = new[] { RunFiringAllBut(ListedRows()) };
            return Coverage.CheckExpectedUnfired(CurrentDir, Coverage.DataLink, path, Coverage.NeverFired(CurrentDir, Coverage.DataLink, runs));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("management_data_link:NoSuchState/t99_bogus")]
    [InlineData("reassembler:NoSuchState/t99_bogus")]
    [InlineData("link_mux:Idle/t99_bogus")]
    [InlineData("link_mux:")]
    public void A_bogus_row_of_another_machine_fails_the_accounting(string bogus)
    {
        var (ok, text) = CheckWithExtraRow(bogus);
        ok.Should().BeFalse();
        text.Should().Contain("listed but not a row of the current tables: " + bogus);
    }

    [Fact]
    public void A_real_row_of_another_machine_is_accepted_but_not_coverage_checked()
    {
        // An MDL row no Data Link run can fire: accepted, and neither counted
        // as fired nor as unfired for the Data Link.
        var mdlRow = AllKeys("management_data_link")[0];
        var (ok, text) = CheckWithExtraRow(mdlRow);
        ok.Should().BeTrue(text);
        text.Should().StartWith($"Accounting: {AllKeys(Coverage.DataLink).Count - 42} of {AllKeys(Coverage.DataLink).Count} rows fired, 42 not fired and each accounted for with a reason in 12 groups");
        text.Should().NotContain(mdlRow);
    }
}
