using System.Text.Json;
using Packet.Sdl.Explorer;
using Packet.Sdl.Interpreter;
using Xunit.Abstractions;

namespace Packet.Sdl.Explorer.Tests;

/// <summary>
/// The Link Multiplexer between each station's Data Link and an abstract
/// physical layer (ax25sdl#158 PR 4): every LM row of the cross-check (the
/// <c>lm-*</c> rows of codegen/src/Packet.Sdl.TlaCheck/Scenarios.cs), row for
/// row, with its expected verdict; the equivalence check on a sample of the
/// Data Link rows (the full check over every row is TlaCheck --lm-equiv); and
/// the static half of ax25spec#123.
/// </summary>
public class LmCalibrationTests(ITestOutputHelper output)
{
    private static readonly LmCoupling L = new();
    private static readonly LmCoupling Move = L with { Phy = PhyKind.Move };

    private static string Dir(string fixture) => fixture.Length == 0 ? Fixtures.CurrentDir : Fixtures.TlaCheckFixture(fixture);

    private static ExplorerOptions Lm(ExplorerOptions o, LmCoupling? l = null) => o with { FramesAb = 1, K = 2, Lm = l ?? new LmCoupling() };

    private static ExplorerOptions Pending(ExplorerOptions o) => Lm(o, Move) with { FramesAb = 2, FramesBa = 1, Budget = 1, Faults = FaultKinds.Drop | FaultKinds.Duplicate };

    /// <summary>Name, fixture ("" for spec/json), options, expected kind, station, steps (violations) and states (clean rows).</summary>
    private static readonly (string Name, string Fixture, Func<ExplorerOptions, ExplorerOptions> With, string Kind, Station? At, int? Steps, int? States)[] Rows =
    [
        ("lm-base", "", o => Lm(o), "clean", null, null, 22),
        ("lm-both", "", o => Lm(o) with { FramesBa = 1 }, "clean", null, null, 178),
        ("lm-cold", "", o => Lm(o) with { Seed = SeedKind.Disconnected, Modulo128A = true, FramesAb = 0 }, "clean", null, null, 28),
        ("lm-loss", "", o => Lm(o) with { Budget = 1, Faults = FaultKinds.Drop }, "clean", null, null, 133),
        ("lm-move", "", o => Lm(o, Move), "clean", null, null, 29),
        ("lm-move-both", "", o => Lm(o, Move) with { FramesBa = 1 }, "clean", null, null, 361),
        ("lm-busy", "", o => Lm(o, Move with { BusyAt = "A" }), "clean", null, null, 87),
        ("lm-123-figures", "", o => Lm(o), "clean", null, null, 22),
        ("lm-123-prose", "", o => Lm(o, L with { DlRelease = false }), "clean", null, null, 45),
        ("lm-note-as-drawn", "", o => Lm(o, L with { Readings = LmReadings.Pinned with { ServeQueues = false } }), "LmFifo", Station.A, 1, null),
        ("lm-192-as-drawn", "", o => Lm(o, Move with { Readings = LmReadings.Pinned with { HaltOnReplace = false } }), "LmLivelock", Station.A, 1, null),
        ("lm-122-as-drawn", "", o => Lm(o, L with { Readings = LmReadings.Pinned with { SeizedStays = false } }), "LmHeld", Station.A, 2, null),
        ("lm-122-as-drawn-stranded", "", o => Lm(o, L with { Readings = LmReadings.Pinned with { SeizedStays = false }, Checks = LmChecks.Default & ~LmChecks.Held }), "LmFifo", Station.B, 3, null),
        ("lm-release-pending", "", Pending, "clean", null, null, 9789),
        ("lm-seeded-unseized", "tables-lm-data-unseized", o => Lm(o), "LmUnseized", Station.A, 1, null),
        ("lm-seeded-twice", "tables-lm-data-twice", o => Lm(o), "LmFifo", Station.A, 1, null),
        ("lm-seeded-replace-drops", "tables-lm-replace-drops", o => Lm(o, Move), "LmFifo", Station.A, 1, null),
        ("lm-seeded-no-confirm", "tables-lm-no-confirm", o => Lm(o, Move), "Deadlock", null, 13, null),
        ("lm-seeded-no-release", "tables-lm-no-release", o => Lm(o), "LmHeld", Station.A, 2, null),
        ("lm-seeded-no-release-rest", "tables-lm-no-release", o => Lm(o, L with { Checks = LmChecks.Default & ~LmChecks.Held }), "Deadlock", null, 5, null),
        ("lm-seeded-seized-pending", "tables-lm-seized-other-pending", o => Lm(o), "MachineError", Station.A, 2, null),
        ("lm-seeded-data-after-ask", "tables-lm-data-after-ask", o => Lm(o), "LmUnseized", Station.A, 1, null),
        ("lm-seeded-late-confirm-kept", "tables-lm-late-confirm-kept", Pending, "LmHeld", Station.A, 12, null),
        ("lm-seeded-release-noop", "tables-lm-release-noop", o => Lm(o), "LmHeld", Station.A, 2, null),
        ("lm-seeded-busy-unsuspended", "tables-lm-busy-unsuspended", o => Lm(o, Move with { BusyAt = "A" }), "LmTiming", Station.A, 2, null),
    ];

    public static TheoryData<string> RowNames()
    {
        var data = new TheoryData<string>();
        foreach (var r in Rows) data.Add(r.Name);
        return data;
    }

    private static string KindOf(ExplorationResult r) => r.Outcome switch
    {
        Outcome.NoViolation => "clean",
        Outcome.BoundHit => "bound",
        _ => r.Violation!.Kind.ToString(),
    };

    [Theory]
    [MemberData(nameof(RowNames))]
    public void Row_meets_its_expected_verdict(string name)
    {
        var row = Rows.Single(r => r.Name == name);
        var o = row.With(new ExplorerOptions { TablesDir = Dir(row.Fixture) });
        var result = Explorer.Run(o);
        output.WriteLine(result.Render());
        KindOf(result).Should().Be(row.Kind);
        result.Violation?.Station.Should().Be(row.At);
        if (row.Steps is { } steps) result.CounterexampleLength.Should().Be(steps);
        if (row.States is { } states) result.StatesExplored.Should().Be(states);
    }

    [Fact]
    public void Every_row_has_a_counterpart_in_the_cross_check_and_no_more()
    {
        var names = Rows.Select(r => r.Name).ToList();
        names.Should().OnlyHaveUniqueItems();
        names.Should().HaveCount(25);
    }

    [Fact]
    public void Each_LM_property_has_a_row_that_fails_it()
    {
        foreach (var kind in new[] { "LmUnseized", "LmFifo", "LmLivelock", "LmHeld", "LmTiming", "Deadlock" })
            Rows.Should().Contain(r => r.Kind == kind, $"{kind} needs a failing row");
    }

    [Fact]
    public void The_Data_Link_answers_within_the_seize_and_releases_it()
    {
        // lm-123-figures: B's acknowledgement goes out in the seize B's own LM-SEIZE Request
        // asked for, and B's LM-RELEASE Request ends that turn (Seized's LM-RELEASE arm).
        var o = Lm(new ExplorerOptions { TablesDir = Fixtures.CurrentDir });
        var fired = Explorer.Run(o).FiredTransitions;
        fired.Should().Contain(Stepper.LmArmPrefix + "Seized/t04_lm_release_request");
        fired.Should().Contain(Stepper.LmArmPrefix + "Seized/t06_all_other_primitives__from_upper_layer");
        // With 5.4's direction the Data Link's releases go nowhere: every turn ends by Current Queue Empty.
        var prose = Explorer.Run(o with { Lm = L with { DlRelease = false } }).FiredTransitions;
        prose.Should().NotContain(a => a.StartsWith(Stepper.LmArmPrefix, StringComparison.Ordinal) && a.Contains("lm_release_request", StringComparison.Ordinal));
    }

    [Fact]
    public void LM_RELEASE_is_sent_by_the_Data_Link_and_read_only_by_the_LM()
    {
        // ax25spec#123: the figures have the Data Link send LM-RELEASE Request (figc4.4 and
        // figc4.5, LM-SEIZE Confirm) and the LM read it (figc3.1 to figc3.3); no Data Link page
        // has an input for it, so 5.4 and C4.2's direction (the LM sends it) has no receiver.
        var sent = 0;
        var lmInputs = 0;
        var dlInputs = 0;
        foreach (var file in Directory.GetFiles(Fixtures.CurrentDir, "*.g.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            var machine = root.GetProperty("machine").GetString();
            if (machine is not ("data_link" or "link_mux")) continue;
            if (root.GetProperty("kind").GetString() == "state")
            {
                foreach (var t in root.GetProperty("transitions").EnumerateArray())
                {
                    var on = t.GetProperty("on").GetString()!;
                    if (on.Contains("RELEASE", StringComparison.OrdinalIgnoreCase) && on.StartsWith("LM", StringComparison.Ordinal))
                    {
                        if (machine == "link_mux") lmInputs++;
                        else dlInputs++;
                    }
                }
            }
            IEnumerable<JsonElement> rows = root.GetProperty("kind").GetString() == "state"
                ? root.GetProperty("transitions").EnumerateArray()
                : root.GetProperty("subroutines").EnumerateArray().SelectMany(s => s.GetProperty("paths").EnumerateArray());
            foreach (var row in rows)
            {
                foreach (var a in row.GetProperty("actions").EnumerateArray())
                    if (machine == "data_link" && a.GetProperty("verb").GetString() == "LM_release_request" && a.GetProperty("kind").GetString() == "signal_lower") sent++;
            }
        }
        sent.Should().Be(4);
        lmInputs.Should().Be(3);
        dlInputs.Should().Be(0);
    }

    /// <summary>A sample of Data Link rows for the equivalence check (the full check is TlaCheck --lm-equiv).</summary>
    public static TheoryData<string> EquivalenceSample() => new() { "connected", "disconnected", "awaiting-v22", "v20", "both-ways" };

    [Theory]
    [MemberData(nameof(EquivalenceSample))]
    public void The_LM_gives_the_stub_s_verdict(string seed)
    {
        var o = seed switch
        {
            "connected" => new ExplorerOptions { TablesDir = Fixtures.CurrentDir, FramesAb = 2, K = 2, Budget = 1 },
            "disconnected" => new ExplorerOptions { TablesDir = Fixtures.CurrentDir, Seed = SeedKind.Disconnected, FramesAb = 1, Budget = 1 },
            "awaiting-v22" => new ExplorerOptions { TablesDir = Fixtures.CurrentDir, Seed = SeedKind.AwaitingV22Connection, FramesAb = 0, Budget = 1 },
            "v20" => new ExplorerOptions { TablesDir = Fixtures.CurrentDir, Seed = SeedKind.AwaitingV22Connection, FramesAb = 0, Peer = PeerKind.V20Frmr },
            _ => new ExplorerOptions { TablesDir = Fixtures.CurrentDir, FramesAb = 1, FramesBa = 1, K = 2, Budget = 1, Faults = FaultKinds.Drop },
        };
        var stub = Explorer.Run(o);
        var withLm = Explorer.Run(o with { Lm = LmCoupling.Equivalence });
        KindOf(withLm).Should().Be(KindOf(stub));
        withLm.Violation?.Station.Should().Be(stub.Violation?.Station);
        // Every Data Link row the stub fires, the LM fires too.
        withLm.FiredTransitions.Should().Contain(stub.FiredTransitions);
    }
}
