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

    // PR 5: station A's two Data Links on its one LM, each to its own peer (B, and C), k = 1.
    private static readonly LmCoupling L2 = L with { Link2 = new Link2Options(1, 0) };
    private static readonly LmCoupling Move2 = L2 with { Phy = PhyKind.Move };
    private static readonly LmReadings NoteOff = LmReadings.Pinned with { ServeQueues = false };

    private static ExplorerOptions Two(ExplorerOptions o, LmCoupling l) => o with { FramesAb = 1, K = 1, Lm = l };

    // PR 5: the MDL as a client of each station's LM, beside its Data Link.
    private static ExplorerOptions AfterUa(ExplorerOptions o, LmCoupling? l = null, MdlCoupling? m = null) =>
        o with { Seed = SeedKind.AwaitingV22Connection, FramesAb = 0, K = 2, Mdl = m ?? new MdlCoupling(), Lm = l ?? L };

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
        ("lm2-base", "", o => Two(o, L2), "clean", null, null, 841),
        ("lm2-back", "", o => Two(o, L2 with { Link2 = new Link2Options(0, 1) }) with { FramesAb = 0, FramesBa = 1 }, "clean", null, null, 619),
        ("lm2-move", "", o => Two(o, Move2), "clean", null, null, 1481),
        ("lm2-two", "", o => Two(o, L2) with { FramesAb = 2 }, "clean", null, null, 1881),
        ("lm2-loss", "", o => Two(o, L2) with { Budget = 1, Faults = FaultKinds.Drop }, "clean", null, null, 1740),
        ("lm2-cold", "", o => Two(o, L2 with { Link2 = new Link2Options(0, 0) }) with { Seed = SeedKind.Disconnected, FramesAb = 0 }, "clean", null, null, 448),
        ("lm2-busy", "", o => Two(o, Move2 with { BusyAt = "A" }), "clean", null, null, 4443),
        ("lm2-note-as-drawn", "", o => Two(o, L2 with { Readings = NoteOff, Checks = LmChecks.Default & ~LmChecks.Fifo }), "LmExclusive", Station.A, 2, null),
        ("lm2-note-as-drawn-starved", "", o => Two(o, L2 with { Readings = NoteOff, Checks = LmChecks.Default & ~(LmChecks.Fifo | LmChecks.Exclusive) }), "LmStarved", Station.A, 5, null),
        ("lm2-122-as-drawn", "", o => Two(o, L2 with { Readings = LmReadings.Pinned with { SeizedStays = false }, Checks = LmChecks.Default & ~LmChecks.Held }), "LmExclusive", Station.A, 2, null),
        ("lm2-seeded-pushes-other", "tables-lm-seized-pushes-other", o => Two(o, L2), "LmExclusive", Station.A, 2, null),
        ("lm2-seeded-pending-pushes-other", "tables-lm-pending-pushes-other", o => Two(o, Move2), "LmExclusive", Station.A, 3, null),
        ("lm2-seeded-current-to-awaiting", "tables-lm-current-to-awaiting", o => Two(o, L2 with { Link2 = new Link2Options(0, 1) }) with { FramesAb = 0, FramesBa = 1 }, "clean", null, null, 1857),
        ("lm2-seeded-pending-drops", "tables-lm-pending-drops", o => Two(o, Move2), "LmFifo", Station.A, 2, null),
        ("lm2-seeded-pending-starved", "tables-lm-pending-drops", o => Two(o, Move2 with { Checks = LmChecks.Default & ~LmChecks.Fifo }) with { FramesAb = 2 }, "LmStarved", Station.A, 18, null),
        ("lm2-seeded-pending-rest", "tables-lm-pending-drops", o => Two(o, Move2 with { Checks = LmChecks.Default & ~LmChecks.Fifo }), "Deadlock", null, 25, null),
        ("lm-mdl-after-ua", "", o => AfterUa(o), "clean", null, null, 44),
        ("lm-mdl-move", "", o => AfterUa(o, Move), "clean", null, null, 60),
        ("lm-mdl-data", "", o => AfterUa(o) with { FramesAb = 1, DataAfterConfirm = true }, "clean", null, null, 336),
        ("lm-mdl-loss", "", o => AfterUa(o, m: new MdlCoupling { Checks = MdlChecks.CoupledDefault & ~MdlChecks.NoMdlError }) with { Budget = 1, Faults = FaultKinds.Drop }, "clean", null, null, 268),
        ("lm-mdl-before-sabme", "", o => o with { Seed = SeedKind.Disconnected, Modulo128A = true, FramesAb = 0, K = 2, Mdl = new MdlCoupling { Timing = MdlTiming.BeforeSabme }, Lm = L }, "clean", null, null, 74),
        ("lm-mdl-confirm-as-drawn", "", o => AfterUa(o, L with { Readings = LmReadings.Pinned with { ConfirmToDl = false } }), "UndrawnInput", Station.A, 2, null),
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
        names.Should().HaveCount(47);
    }

    [Fact]
    public void Each_LM_property_has_a_row_that_fails_it()
    {
        foreach (var kind in new[] { "LmUnseized", "LmFifo", "LmLivelock", "LmHeld", "LmTiming", "LmExclusive", "LmStarved", "UndrawnInput", "Deadlock" })
            Rows.Should().Contain(r => r.Kind == kind, $"{kind} needs a failing row");
    }

    [Fact]
    public void The_rows_on_the_current_tables_fire_every_LM_row_but_the_accounted_ten()
    {
        // The explorer's half of TlaCheck's LM accounting (unfired.txt): PR 5's two
        // clients fire Queue Event for a requestor on the Served List, the one row PR 4 left.
        var fired = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Rows.Where(r => r.Fixture.Length == 0))
            fired.UnionWith(Explorer.Run(row.With(new ExplorerOptions { TablesDir = Fixtures.CurrentDir })).FiredTransitions
                .Where(a => a.StartsWith(Stepper.LmArmPrefix, StringComparison.Ordinal)).Select(a => a[Stepper.LmArmPrefix.Length..]));
        fired.Should().Contain("Queue_Event:t02_queue_event_no_yes");
        var rows = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(Fixtures.CurrentDir, "link_mux_*.g.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            if (root.GetProperty("kind").GetString() == "state")
                foreach (var t in root.GetProperty("transitions").EnumerateArray())
                    rows.Add(root.GetProperty("state").GetString() + "/" + t.GetProperty("id").GetString());
            else
                foreach (var sub in root.GetProperty("subroutines").EnumerateArray())
                    foreach (var p in sub.GetProperty("paths").EnumerateArray())
                        rows.Add(sub.GetProperty("name").GetString() + ":" + p.GetProperty("id").GetString());
        }
        rows.Should().HaveCount(40);
        rows.Except(fired).Order(StringComparer.Ordinal).Should().Equal(
            "Frame_Received:t01_frame_received_yes_yes_yes", "Frame_Received:t02_frame_received_yes_yes_no_yes", "Frame_Received:t03_frame_received_yes_yes_no_no",
            "Frame_Received:t05_frame_received_yes_no_no", "Frame_Received:t06_frame_received_no", "Idle/t03_lm_expedited_data_request",
            "Seized/t01_lm_expedited_data_request", "Seized/t07_ph_seize_confirm", "SiezePending/t03_lm_expedited_data_request", "SiezePending/t06_current_queue_empty");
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

    /// <summary>The PR 4 rows on the connected seed (with the disconnected seed a second link would connect too).</summary>
    public static TheoryData<string> OneLinkRows()
    {
        var data = new TheoryData<string>();
        foreach (var r in Rows)
        {
            if (r.Name.StartsWith("lm2-", StringComparison.Ordinal) || r.Name.StartsWith("lm-mdl-", StringComparison.Ordinal) || r.Name == "lm-cold") continue;
            data.Add(r.Name);
        }
        return data;
    }

    /// <summary>
    /// With only one client active (PR 5): every PR 4 row, rerun with a second
    /// link at A that has nothing to send, gives the same verdict, station,
    /// length and state count (TlaCheck --lm2-equiv runs the same with TLC).
    /// </summary>
    [Theory]
    [MemberData(nameof(OneLinkRows))]
    public void An_idle_second_client_changes_nothing(string name)
    {
        var row = Rows.Single(r => r.Name == name);
        var o = row.With(new ExplorerOptions { TablesDir = Dir(row.Fixture) });
        var one = Explorer.Run(o);
        var two = Explorer.Run(o with { Lm = o.Lm! with { Link2 = new Link2Options(0, 0) } });
        output.WriteLine(two.Render());
        KindOf(two).Should().Be(KindOf(one));
        two.Violation?.Station.Should().Be(one.Violation?.Station);
        two.CounterexampleLength.Should().Be(one.CounterexampleLength);
        two.StatesExplored.Should().Be(one.StatesExplored);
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
