namespace Packet.Sdl.TlaCheck.Tests;

/// <summary>
/// The accounting of a cross-check split by --shard K/N (packet-net/ax25sdl#168):
/// a row fired in any shard counts, a missing or repeated shard fails, every
/// calibration row must run exactly once, and the unfired.txt check is the
/// whole run's.
/// </summary>
public sealed class ShardCoverageTests : IDisposable
{
    private static readonly Lazy<string> RepoRoot = new(() =>
    {
        var d = new DirectoryInfo(Path.GetDirectoryName(typeof(ShardCoverageTests).Assembly.Location)!);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "spec-sdl"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("no spec-sdl/ in any ancestor of the test assembly");
    });

    private static string CurrentDir => Path.Combine(RepoRoot.Value, "spec", "json");

    private static string UnfiredList => Path.Combine(RepoRoot.Value, "codegen", "src", "Packet.Sdl.TlaCheck", "unfired.txt");

    private readonly string dir = Path.Combine(Path.GetTempPath(), "shard-coverage-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    private static readonly string[] Rows = ["r0", "r1", "r2", "r3", "r4"];
    private static readonly string[] MdlRows = ["m0", "m1", "m2"];

    private static HashSet<string> Listed() =>
        File.ReadAllLines(UnfiredList).Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#') && !l.StartsWith("group ", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);

    /// <summary>Every row of <paramref name="machine"/> that unfired.txt does not list, as the tools record it (no machine prefix).</summary>
    private static List<string> Firing(string machine, IEnumerable<string>? alsoUnfired = null)
    {
        var skip = Listed();
        if (alsoUnfired is not null) skip.UnionWith(alsoUnfired);
        return Coverage.NeverFired(CurrentDir, machine, []).Where(k => !skip.Contains(k)).Select(k => k[(machine.Length + 1)..]).ToList();
    }

    /// <summary>Shard <paramref name="k"/> of <paramref name="n"/>: rows by position, and every <paramref name="k"/>-th of each machine's fired rows, so only the union fires them all.</summary>
    private void WriteShard(int k, int n, Func<string, List<string>> fired, string[]? rows = null, (string Machine, string Row)? extra = null)
    {
        var byMachine = ShardCoverage.Machines.ToDictionary(m => m.Machine,
            m => new ShardCoverage.MachineFired([.. fired(m.Machine).Where((_, i) => i % n == k), .. extra is { } e && e.Machine == m.Machine ? [e.Row] : Array.Empty<string>()], []), StringComparer.Ordinal);
        ShardCoverage.Write(Path.Combine(dir, $"shard-{k}", "fired.json"), new ShardCoverage.ShardFired(k, n,
            (rows ?? Rows).Where((_, i) => i % n == k).ToList(), MdlRows.Where((_, i) => i % n == k).ToList(), byMachine));
    }

    private (bool Ok, string Text) Check() => ShardCoverage.Check(dir, Rows, MdlRows, CurrentDir, UnfiredList);

    [Fact]
    public void Rows_fired_in_any_shard_count_and_the_whole_accounting_holds()
    {
        for (var k = 0; k < 3; k++) WriteShard(k, 3, m => Firing(m));
        var (ok, text) = Check();
        ok.Should().BeTrue(text);
        text.Should().Contain("Shards: 3 of 3");
        text.Should().Contain("Data Link, all shards: Accounting:").And.Contain("Link Multiplexer, all shards: Accounting:").And.Contain("Management Data Link, all shards: Accounting:");
    }

    [Fact]
    public void A_missing_shard_fails()
    {
        WriteShard(0, 3, m => Firing(m));
        WriteShard(2, 3, m => Firing(m));
        var (ok, text) = Check();
        ok.Should().BeFalse();
        text.Should().Contain("shard(s) missing: 1/3");
    }

    [Fact]
    public void No_shard_files_fail()
    {
        Check().Ok.Should().BeFalse();
    }

    [Fact]
    public void A_repeated_shard_or_row_fails()
    {
        for (var k = 0; k < 2; k++) WriteShard(k, 2, m => Firing(m));
        ShardCoverage.Write(Path.Combine(dir, "again.json"), new ShardCoverage.ShardFired(1, 2, ["r1"], [], []));
        var (ok, text) = Check();
        ok.Should().BeFalse();
        text.Should().Contain("shard(s) given more than once: 1/2");
        text.Should().Contain("Data Link calibration row(s) run by more than one shard: r1");
    }

    [Fact]
    public void A_row_no_shard_ran_fails()
    {
        for (var k = 0; k < 2; k++) WriteShard(k, 2, m => Firing(m), rows: ["r0", "r1", "r2", "r3"]);
        var (ok, text) = Check();
        ok.Should().BeFalse();
        text.Should().Contain("Data Link calibration row(s) no shard ran: r4");
    }

    [Fact]
    public void An_unlisted_row_no_shard_fired_fails()
    {
        var dropped = Coverage.NeverFired(CurrentDir, Coverage.DataLink, []).First(k => !Listed().Contains(k));
        for (var k = 0; k < 3; k++) WriteShard(k, 3, m => Firing(m, [dropped]));
        var (ok, text) = Check();
        ok.Should().BeFalse();
        text.Should().Contain("never fired and not listed: " + dropped);
    }

    [Fact]
    public void A_listed_row_one_shard_fired_fails()
    {
        var listed = Listed().First(r => r.StartsWith("link_mux:", StringComparison.Ordinal));
        for (var k = 0; k < 3; k++) WriteShard(k, 3, m => Firing(m), extra: k == 2 ? ("link_mux", listed["link_mux:".Length..]) : null);
        var (ok, text) = Check();
        ok.Should().BeFalse();
        text.Should().Contain("listed as not fired but fired: " + listed);
    }
}
