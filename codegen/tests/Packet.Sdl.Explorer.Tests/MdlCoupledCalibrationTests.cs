using System.Text.Json;
using Packet.Sdl.Explorer;
using Packet.Sdl.Interpreter;
using Xunit.Abstractions;

namespace Packet.Sdl.Explorer.Tests;

/// <summary>
/// The Management Data Link coupled to the Data Link (ax25sdl#158 PR 3):
/// every coupled row of the cross-check (the <c>mdl-dl-*</c> rows of
/// codegen/src/Packet.Sdl.TlaCheck/Scenarios.cs), row for row, with its
/// expected verdict; and property 7 on a sample of the Data Link rows (the
/// full check over every row is TlaCheck --mdl-idle).
/// </summary>
public class MdlCoupledCalibrationTests(ITestOutputHelper output)
{
    private static readonly MdlChecks NoError = MdlChecks.CoupledDefault & ~MdlChecks.NoMdlError;
    private static readonly MdlCoupling C = new();

    private static string Dir(string fixture) => fixture.Length == 0 ? Fixtures.CurrentDir : Fixtures.TlaCheckFixture(fixture);

    private static ExplorerOptions AfterUa(ExplorerOptions o, MdlCoupling? m = null) =>
        o with { Seed = SeedKind.AwaitingV22Connection, FramesAb = 0, K = 2, Mdl = m ?? new MdlCoupling() };

    private static ExplorerOptions BeforeSabme(ExplorerOptions o, MdlCoupling? m = null) =>
        o with { Seed = SeedKind.Disconnected, Modulo128A = true, FramesAb = 0, K = 2, Mdl = (m ?? new MdlCoupling()) with { Timing = MdlTiming.BeforeSabme } };

    /// <summary>Name, fixture ("" for spec/json), options, expected kind, station, steps (violations) and states (clean rows).</summary>
    private static readonly (string Name, string Fixture, Func<ExplorerOptions, ExplorerOptions> With, string Kind, Station? At, int? Steps, int? States)[] Rows =
    [
        ("mdl-dl-after-ua", "", o => AfterUa(o), "clean", null, null, 5),
        ("mdl-dl-after-ua-loss", "", o => AfterUa(o, C with { Checks = NoError }) with { Budget = 1 }, "clean", null, null, 37),
        ("mdl-dl-after-ua-loss-error", "", o => AfterUa(o) with { Budget = 1 }, "NoMdlError", Station.A, 5, null),
        ("mdl-dl-after-ua-cold", "", o => AfterUa(o) with { Seed = SeedKind.Disconnected, Modulo128A = true }, "clean", null, null, 3),
        ("mdl-dl-after-ua-v20", "", o => AfterUa(o, C with { PeerXid = PeerXid.Frmr }) with { Peer = PeerKind.V20Frmr }, "clean", null, null, 8),
        ("mdl-dl-after-ua-srej-refused", "", o => AfterUa(o, C with { CapsB = "SREJ_acceptable=f", Checks = MdlChecks.CoupledDefault | MdlChecks.SettingsFixed }), "clean", null, null, 5),
        ("mdl-dl-low-k", "", o => AfterUa(o, C with { LowLimitAt = "B" }), "clean", null, null, 5),
        ("mdl-dl-one-sided", "", o => AfterUa(o, C with { CapsB = "SREJ_acceptable=f", Checks = NoError }) with { Srej = true, Budget = 2, Faults = FaultKinds.Drop }, "Agreement", Station.A, 7, null),
        ("mdl-dl-one-sided-modulus", "", o => AfterUa(o, C with { CapsB = "modulo_128_acceptable=f", Checks = NoError & ~MdlChecks.ModulusFixed }) with { Srej = true, Budget = 2, Faults = FaultKinds.Drop }, "Agreement", Station.A, 7, null),
        ("mdl-dl-data-low-k", "", o => AfterUa(o, C with { LowLimitAt = "B" }) with { FramesAb = 2, DataAfterConfirm = true }, "SequenceSanity", Station.A, 8, null),
        ("mdl-dl-data-modulus-8", "", o => AfterUa(o, C with { CapsB = "modulo_128_acceptable=f" }) with { FramesAb = 2, DataAfterConfirm = true }, "ModulusFixed", Station.B, 3, null),
        ("mdl-dl-t3-low-k", "", o => AfterUa(o, C with { LowLimitAt = "B" }) with { T3 = true }, "clean", null, null, 12),
        ("mdl-dl-modulus-8", "", o => AfterUa(o, C with { CapsB = "modulo_128_acceptable=f" }), "ModulusFixed", Station.B, 3, null),
        ("mdl-dl-160-as-drawn", "", o => AfterUa(o, C with { Routing = XidRouting.AsDrawn }), "XidLost", Station.B, 3, null),
        ("mdl-dl-160-as-drawn-follow", "", o => AfterUa(o, C with { Routing = XidRouting.AsDrawn, Checks = MdlChecks.CoupledDefault & ~MdlChecks.XidLost }), "MachineError", Station.B, 3, null),
        ("mdl-dl-160-before-sabme", "", o => BeforeSabme(o, C with { Routing = XidRouting.AsDrawn, Checks = NoError & ~MdlChecks.XidLost }), "clean", null, null, 9),
        ("mdl-dl-frmr-mod128", "", o => AfterUa(o, C with { PeerXid = PeerXid.Frmr, Checks = NoError }), "ModulusFixed", Station.A, 4, null),
        ("mdl-dl-frmr-mod128-error", "", o => AfterUa(o, C with { PeerXid = PeerXid.Frmr }), "NoMdlError", Station.A, 4, null),
        ("mdl-dl-frmr-timer", "", o => AfterUa(o, C with { PeerXid = PeerXid.Frmr, Checks = NoError & ~MdlChecks.ModulusFixed }), "UndrawnInput", Station.A, 5, null),
        ("mdl-dl-159-segmentor", "", o => AfterUa(o, C with { PeerXid = PeerXid.Frmr, Checks = NoError & ~MdlChecks.ModulusFixed, UndrawnIgnore = true }), "clean", null, null, 6),
        ("mdl-dl-before-sabme", "", o => BeforeSabme(o), "clean", null, null, 5),
        ("mdl-dl-before-sabme-data", "", o => BeforeSabme(o) with { FramesAb = 1, DataAfterConfirm = true }, "clean", null, null, 10),
        ("mdl-dl-before-sabme-loss", "", o => BeforeSabme(o, C with { Checks = NoError }) with { Budget = 1 }, "Agreement", Station.A, 6, null),
        ("mdl-dl-113", "", o => BeforeSabme(o, C with { CapsB = "SREJ_acceptable=f" }), "Agreement", Station.A, 4, null),
        ("mdl-dl-113-settings", "", o => BeforeSabme(o, C with { CapsB = "SREJ_acceptable=f", Checks = MdlChecks.CoupledDefault | MdlChecks.SettingsFixed }), "SettingsFixed", Station.B, 3, null),
        ("mdl-dl-before-sabme-v20-frmr", "", o => BeforeSabme(o, C with { PeerXid = PeerXid.Frmr, Checks = NoError }) with { Peer = PeerKind.V20Frmr }, "UndrawnInput", Station.A, 5, null),
        ("mdl-dl-before-sabme-v20-frmr-ignored", "", o => BeforeSabme(o, C with { PeerXid = PeerXid.Frmr, Checks = NoError, UndrawnIgnore = true }) with { Peer = PeerKind.V20Frmr }, "clean", null, null, 6),
        ("mdl-dl-before-sabme-v20-ignore", "", o => BeforeSabme(o, C with { PeerXid = PeerXid.Ignore, Checks = NoError }) with { Peer = PeerKind.V20Frmr }, "clean", null, null, 10),
        ("mdl-dl-before-sabme-v20-ignore-error", "", o => BeforeSabme(o, C with { PeerXid = PeerXid.Ignore }) with { Peer = PeerKind.V20Frmr }, "NoMdlError", Station.A, 4, null),
        ("mdl-dl-before-sabme-v20-dm", "", o => BeforeSabme(o, C with { PeerXid = PeerXid.Dm, Checks = NoError }) with { Peer = PeerKind.V20Dm }, "Deadlock", null, 8, null),
        ("mdl-dl-seeded-link-agree", "tables-mdl-dl-srej-dropped", o => BeforeSabme(o) with { FramesAb = 1, DataAfterConfirm = true }, "Agreement", Station.B, 7, null),
        ("mdl-dl-seeded-settings", "tables-mdl-dl-k-reset", o => BeforeSabme(o, C with { Checks = (MdlChecks.CoupledDefault & ~MdlChecks.Agreement) | MdlChecks.SettingsFixed }) with { FramesAb = 1, DataAfterConfirm = true }, "SettingsFixed", Station.B, 7, null),
        ("mdl-dl-seeded-t3-k8", "tables-mdl-dl-t3-k8", o => AfterUa(o, C with { LowLimitAt = "B" }) with { T3 = true }, "Agreement", Station.A, 5, null),
        ("mdl-dl-seeded-modulus", "tables-mdl-dl-responder-normal", o => AfterUa(o), "ModulusFixed", Station.B, 3, null),
        ("mdl-dl-seeded-xid-lost", "tables-mdl-xid-arm-deleted", o => AfterUa(o, C with { UndrawnIgnore = true }), "XidLost", Station.B, 3, null),
        ("mdl-dl-seeded-xid-undrawn", "tables-mdl-xid-arm-deleted", o => AfterUa(o), "UndrawnInput", Station.B, 3, null),
        ("mdl-dl-seeded-confirm", "tables-mdl-confirm-removed", o => AfterUa(o), "Deadlock", null, 4, null),
        ("mdl-dl-seeded-retry", "tables-mdl-retry-unbounded", o => BeforeSabme(o, C with { PeerXid = PeerXid.Ignore, Checks = NoError }) with { Peer = PeerKind.V20Frmr }, "Termination", Station.A, 4, null),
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
        names.Should().HaveCount(38);
    }

    [Fact]
    public void Each_coupled_property_has_a_row_that_fails_it()
    {
        foreach (var kind in new[] { "Agreement", "Termination", "XidLost", "NoMdlError", "ModulusFixed", "SettingsFixed", "UndrawnInput", "MachineError", "Deadlock" })
            Rows.Should().Contain(r => r.Kind == kind, $"{kind} needs a failing row");
    }

    [Fact]
    public void Every_after_UA_row_on_the_table_driven_peer_asks_the_MDL()
    {
        // With MDL-NEGOTIATE Request removed from figc4.6's UA arms every after-UA row would
        // still be clean; this pins that negotiation happens (TlaCheck checks TLC's side).
        foreach (var r in Rows)
        {
            var o = r.With(new ExplorerOptions { TablesDir = Dir(r.Fixture) });
            if (o.Mdl is not { Timing: MdlTiming.AfterUa } || o.Seed != SeedKind.AwaitingV22Connection || o.Peer != PeerKind.Tables) continue;
            Explorer.Run(o).FiredTransitions.Should().Contain(Stepper.MdlArmPrefix + "Ready/t01_mdl_negotiate_request", r.Name);
        }
    }

    [Fact]
    public void Negotiation_feeds_the_window_the_Data_Link_runs()
    {
        // B states a limit below the default, so A's Data Link window drops from 2 to 1 once A completes.
        var o = AfterUa(new ExplorerOptions { TablesDir = Fixtures.CurrentDir }, C with { LowLimitAt = "B" });
        var stepper = new Stepper(o, TableLoader.Load(o.TablesDir));
        var s = stepper.Seed();
        s.A.K.Should().Be(2);
        for (var guard = 0; guard < 10; guard++)
        {
            var moves = stepper.EnabledMoves(s);
            if (moves.Count == 0) break;
            var outcome = stepper.Apply(s, moves[0], guard + 1);
            outcome.Violation.Should().BeNull();
            s = outcome.Next;
        }
        s.A.State.Should().Be("Connected");
        s.MdlA!.State.Should().Be("Ready");
        s.A.K.Should().Be(1);
        s.B.K.Should().Be(2);
    }

    [Fact]
    public void Set_Segmentor_Off_is_written_and_never_read()
    {
        // ax25spec#159: the one box that writes the segmenter flag is figc5.2's FRMR leg, and
        // nothing in either machine's tables reads it (no guard atom, no other verb names it).
        var writes = 0;
        var reads = 0;
        foreach (var file in Directory.GetFiles(Fixtures.CurrentDir, "*.g.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            var machine = root.GetProperty("machine").GetString();
            if (machine is not ("data_link" or "management_data_link")) continue;
            IEnumerable<JsonElement> rows = root.GetProperty("kind").GetString() == "state"
                ? root.GetProperty("transitions").EnumerateArray()
                : root.GetProperty("subroutines").EnumerateArray().SelectMany(s => s.GetProperty("paths").EnumerateArray());
            foreach (var row in rows)
            {
                foreach (var a in row.GetProperty("actions").EnumerateArray())
                {
                    var verb = a.GetProperty("verb").GetString()!;
                    if (verb == "Set Segmentor Off") writes++;
                    else if (verb.Contains("egment", StringComparison.OrdinalIgnoreCase)) reads++;
                }
                if (row.TryGetProperty("guard", out var g) && g.ToString().Contains("egment", StringComparison.OrdinalIgnoreCase)) reads++;
            }
        }
        writes.Should().Be(1);
        reads.Should().Be(0);
    }

    /// <summary>A sample of Data Link rows for property 7 (the full check is TlaCheck --mdl-idle).</summary>
    public static TheoryData<string> IdleSample() => new() { "connected", "disconnected", "awaiting-v22", "v20" };

    [Theory]
    [MemberData(nameof(IdleSample))]
    public void An_idle_MDL_changes_nothing(string seed)
    {
        var o = seed switch
        {
            "connected" => new ExplorerOptions { TablesDir = Fixtures.CurrentDir, FramesAb = 2, K = 2, Budget = 1 },
            "disconnected" => new ExplorerOptions { TablesDir = Fixtures.CurrentDir, Seed = SeedKind.Disconnected, FramesAb = 1, Budget = 1 },
            "awaiting-v22" => new ExplorerOptions { TablesDir = Fixtures.CurrentDir, Seed = SeedKind.AwaitingV22Connection, FramesAb = 0, Budget = 1 },
            _ => new ExplorerOptions { TablesDir = Fixtures.CurrentDir, Seed = SeedKind.AwaitingV22Connection, FramesAb = 0, Peer = PeerKind.V20Frmr },
        };
        var plain = Explorer.Run(o);
        var idle = Explorer.Run(o with { Mdl = MdlCoupling.Idle });
        KindOf(idle).Should().Be(KindOf(plain));
        idle.StatesExplored.Should().Be(plain.StatesExplored);
        idle.CounterexampleLength.Should().Be(plain.CounterexampleLength);
        idle.FiredTransitions.Should().BeEquivalentTo(plain.FiredTransitions);
    }
}
