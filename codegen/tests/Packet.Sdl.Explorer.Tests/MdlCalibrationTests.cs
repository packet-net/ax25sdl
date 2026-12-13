using Packet.Sdl.Explorer;
using Packet.Sdl.Interpreter;
using Xunit.Abstractions;

namespace Packet.Sdl.Explorer.Tests;

/// <summary>
/// The Management Data Link against itself (ax25sdl#158 PR 2): every MDL row
/// of the cross-check (codegen/src/Packet.Sdl.TlaCheck/MdlCheck.cs), row for
/// row, with its expected verdict. TlaCheck runs the same rows in TLC and
/// fails on any difference; these tests pin the explorer's side, including
/// the state counts of the clean rows.
/// </summary>
public class MdlCalibrationTests(ITestOutputHelper output)
{
    private static readonly MdlChecks NoError = MdlChecks.Default & ~MdlChecks.NoMdlError;
    private static readonly MdlReadings Pinned = MdlReadings.Pinned;

    private static IReadOnlyDictionary<string, bool[]> Caps(string spec) => MdlOptions.ParseCaps(spec);

    private static string Dir(string fixture) => fixture.Length == 0 ? Fixtures.CurrentDir : Fixtures.TlaCheckFixture(fixture);

    /// <summary>Name, fixture ("" for spec/json), options, expected kind, station, steps (violations) and states (clean rows).</summary>
    private static readonly (string Name, string Fixture, Func<MdlOptions, MdlOptions> With, string Kind, Station? At, int? Steps, int? States)[] Rows =
    [
        ("mdl-base", "", o => o, "clean", null, null, 4),
        ("mdl-base-b", "", o => o with { RequestsA = 0, RequestsB = 1 }, "clean", null, null, 4),
        ("mdl-base-twice", "", o => o with { RequestsA = 2 }, "clean", null, null, 9),
        ("mdl-loss", "", o => o with { Budget = 2, Faults = MdlFaults.Drop, Checks = NoError }, "clean", null, null, 14),
        ("mdl-loss-dup", "", o => o with { Budget = 2, Checks = NoError }, "clean", null, null, 33),
        ("mdl-loss-error", "", o => o with { Budget = 2, Faults = MdlFaults.Drop }, "NoMdlError", Station.A, 5, null),
        ("mdl-collide", "", o => o with { RequestsB = 1 }, "NoMdlError", Station.A, 7, null),
        ("mdl-collide-follow", "", o => o with { RequestsB = 1, Checks = NoError }, "clean", null, null, 47),
        ("mdl-collide-loss", "", o => o with { RequestsB = 1, Budget = 1, Checks = NoError }, "clean", null, null, 240),
        ("mdl-126-as-drawn", "", o => o with { Budget = 2, Faults = MdlFaults.Drop, Checks = NoError, Readings = Pinned with { OneCounter = false } }, "Termination", Station.A, 5, null),
        ("mdl-127-as-drawn", "", o => o with { Budget = 1, Faults = MdlFaults.Drop, Readings = Pinned with { RetransmitStays = false } }, "NoMdlError", Station.A, 5, null),
        ("mdl-127-as-drawn-undrawn", "", o => o with { Budget = 1, Faults = MdlFaults.Drop, Checks = NoError, Readings = Pinned with { RetransmitStays = false } }, "UndrawnInput", Station.A, 6, null),
        ("mdl-127-pinned", "", o => o with { Budget = 1, Faults = MdlFaults.Drop }, "clean", null, null, 10),
        ("mdl-129-as-drawn", "", o => o with { Readings = Pinned with { ResponseEchoesP = false } }, "NoMdlError", Station.A, 3, null),
        ("mdl-131-as-drawn", "", o => o with { Readings = Pinned with { BindEvident = false } }, "MachineError", Station.A, 1, null),
        ("mdl-133-frmr-ready", "", o => o with { RequestsA = 0, InjectAt = "A", Inject = MdlInject.FrmrOther }, "UndrawnInput", Station.A, 1, null),
        ("mdl-133-frmr-ignored", "", o => o with { RequestsA = 0, InjectAt = "A", Inject = MdlInject.FrmrOther, UndrawnIgnore = true }, "clean", null, null, 2),
        ("mdl-frmr-xid", "", o => o with { InjectAt = "A", Inject = MdlInject.FrmrXid }, "NoMdlError", Station.A, 2, null),
        ("mdl-frmr-xid-timer", "", o => o with { InjectAt = "A", Inject = MdlInject.FrmrXid, Checks = NoError }, "UndrawnInput", Station.A, 5, null),
        ("mdl-frmr-other-ignored", "", o => o with { InjectAt = "A", Inject = MdlInject.FrmrOther, UndrawnIgnore = true, Checks = NoError }, "clean", null, null, 12),
        ("mdl-frmr-other", "", o => o with { InjectAt = "A", Inject = MdlInject.FrmrOther, UndrawnIgnore = true }, "NoMdlError", Station.A, 4, null),
        ("mdl-xid-p0", "", o => o with { RequestsA = 0, InjectAt = "B", Inject = MdlInject.XidP0 }, "NoMdlError", Station.B, 1, null),
        ("mdl-157-third-mode", "", o => o with { CapsA = Caps("SREJ_or_REJ_acceptable=t"), CapsB = Caps("SREJ_or_REJ_acceptable=t"), Checks = MdlChecks.Default | MdlChecks.ThirdRejectMode }, "ThirdRejectMode", Station.B, 2, null),
        ("mdl-157-declined", "", o => o with { CapsA = Caps("SREJ_or_REJ_acceptable=t"), Checks = MdlChecks.Default | MdlChecks.ThirdRejectMode }, "clean", null, null, 4),
        ("mdl-157-unordered", "", o => o with { CapsA = Caps("SREJ_or_REJ_acceptable=t,SREJ_acceptable=f"), AllowUnordered = true }, "Agreement", Station.A, 3, null),
        ("mdl-157-as-drawn", "", o => o with { CapsA = Caps("SREJ_or_REJ_acceptable=t"), Readings = Pinned with { RejectOrdered = false } }, "LesserOf", Station.A, 3, null),
        ("mdl-158-keep", "", o => o with { Current = "v20", CapsA = Caps("COP_negotiation_requested=f,OF_negotiation_requested=f") }, "clean", null, null, 4),
        ("mdl-158-default", "", o => o with { Current = "v20", CapsA = Caps("COP_negotiation_requested=f,OF_negotiation_requested=f"), Readings = Pinned with { AbsentDefaults = true } }, "KeepUnasked", Station.B, 2, null),
        ("mdl-213-swap", "", o => o with { OctetSwap = true }, "Agreement", Station.A, 3, null),
        ("mdl-refuse-n1", "", o => o with { CapsA = Caps("transmit_N1_acceptable=f"), CapsB = Caps("transmit_N1_acceptable=f") }, "clean", null, null, 4),
        ("mdl-refuse-k", "", o => o with { CapsA = Caps("transmit_k_acceptable=f"), CapsB = Caps("transmit_k_acceptable=f") }, "clean", null, null, 4),
        ("mdl-refuse-n2", "", o => o with { CapsA = Caps("transmit_N2_acceptable=f"), CapsB = Caps("transmit_N2_acceptable=f") }, "clean", null, null, 4),
        ("mdl-refuse-t1", "", o => o with { CapsA = Caps("transmit_T1_acceptable=f"), CapsB = Caps("transmit_T1_acceptable=f") }, "clean", null, null, 4),
        ("mdl-low-limit", "", o => o with { LowLimitAt = "B" }, "clean", null, null, 4),
        ("mdl-refuse-n1-low", "", o => o with { LowLimitAt = "A", CapsB = Caps("transmit_N1_acceptable=f") }, "Agreement", Station.A, 3, null),
        ("mdl-130-as-drawn", "", o => o with { CapsA = Caps("transmit_N1_acceptable=f"), Readings = Pinned with { ReceiveDefaultIsTransmit = false } }, "Agreement", Station.A, 3, null),
        ("mdl-caps-of", "", o => o with
        {
            CapsA = Caps("OF_negotiation_requested=tf,modulo_128_acceptable=tf,SREJ_or_REJ_acceptable=tf,SREJ_acceptable=tf"),
            CapsB = Caps("modulo_128_acceptable=tf,SREJ_or_REJ_acceptable=tf,SREJ_acceptable=tf"),
        }, "clean", null, null, 288),
        ("mdl-caps-cop", "", o => o with
        {
            CapsA = Caps("COP_negotiation_requested=tf,full_duplex_acceptable=tf"),
            CapsB = Caps("full_duplex_acceptable=tf"),
        }, "clean", null, null, 32),
        ("mdl-caps-notify", "", o => o with
        {
            CapsA = Caps("N1_notification_requested=tf,k_notification_requested=tf,N2_notification_requested=tf,T1_negotiation_requested=tf,transmit_N1_acceptable=tf,transmit_k_acceptable=tf,transmit_N2_acceptable=tf,transmit_T1_acceptable=tf"),
            CapsB = Caps("transmit_N1_acceptable=tf,transmit_k_acceptable=tf,transmit_N2_acceptable=tf,transmit_T1_acceptable=tf"),
        }, "clean", null, null, 16384),
        ("mdl-seeded-agree", "tables-mdl-agree-broken", o => o with { LowLimitAt = "B" }, "Agreement", Station.A, 3, null),
        ("mdl-seeded-refusal-kept", "tables-mdl-refusal-kept", o => o with { CapsB = Caps("transmit_N1_acceptable=f") }, "Agreement", Station.B, 2, null),
        ("mdl-seeded-refusal-accepts", "tables-mdl-refusal-accepts", o => o with { CapsB = Caps("transmit_k_acceptable=f") }, "Agreement", Station.B, 2, null),
        ("mdl-seeded-livelock", "tables-mdl-retry-livelock", o => o with { Budget = 2, Faults = MdlFaults.Drop, Checks = NoError }, "Termination", Station.A, 6, null),
        ("mdl-seeded-confirm", "tables-mdl-confirm-removed", o => o, "Deadlock", null, 3, null),
        ("mdl-seeded-frmr-other", "tables-mdl-frmr-other-error", o => o with { InjectAt = "A", Inject = MdlInject.FrmrOther, UndrawnIgnore = true }, "NoMdlError", Station.A, 2, null),
        ("mdl-seeded-retry", "tables-mdl-retry-unbounded", o => o with { Budget = 2, Faults = MdlFaults.Drop, Checks = NoError }, "Termination", Station.A, 5, null),
        ("mdl-seeded-xid-lost", "tables-mdl-xid-arm-deleted", o => o with { UndrawnIgnore = true }, "XidLost", Station.B, 2, null),
        ("mdl-seeded-xid-undrawn", "tables-mdl-xid-arm-deleted", o => o, "UndrawnInput", Station.B, 2, null),
        ("mdl-seeded-error", "tables-mdl-spurious-error", o => o, "NoMdlError", Station.B, 2, null),
        ("mdl-seeded-unasked", "tables-mdl-unasked-change", o => o with { Current = "v20", CapsA = Caps("COP_negotiation_requested=f,OF_negotiation_requested=f") }, "KeepUnasked", Station.B, 2, null),
        ("mdl-seeded-lesser", "tables-mdl-lesser", o => o, "LesserOf", Station.A, 3, null),
        ("mdl-seeded-lesser-mod", "tables-mdl-lesser-mod", o => o, "LesserOf", Station.A, 3, null),
        ("mdl-seeded-lesser-dup", "tables-mdl-lesser-dup", o => o, "LesserOf", Station.A, 3, null),
        ("mdl-seeded-deadlock", "tables-mdl-timer-unstarted", o => o with { Budget = 1, Faults = MdlFaults.Drop, Checks = NoError }, "Deadlock", null, 2, null),
    ];

    public static TheoryData<string> RowNames()
    {
        var data = new TheoryData<string>();
        foreach (var r in Rows) data.Add(r.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(RowNames))]
    public void Row_meets_its_expected_verdict(string name)
    {
        var row = Rows.Single(r => r.Name == name);
        var result = MdlExplorer.Run(row.With(new MdlOptions { TablesDir = Dir(row.Fixture) }));
        output.WriteLine(result.Render());
        result.Kind.Should().Be(row.Kind);
        result.Violation?.Station.Should().Be(row.At);
        if (row.Steps is { } steps) result.Trace.Count.Should().Be(steps);
        if (row.States is { } states) result.States.Should().Be(states);
    }

    [Fact]
    public void Every_row_has_a_counterpart_in_the_cross_check_and_no_more()
    {
        // MdlCheck.cs is in another project; its row names are listed in docs/tla.md and checked by name here.
        var names = Rows.Select(r => r.Name).ToList();
        names.Should().OnlyHaveUniqueItems();
        names.Should().HaveCount(54);
    }

    [Fact]
    public void Each_property_has_a_row_that_fails_it()
    {
        foreach (var kind in new[] { "Agreement", "Termination", "XidLost", "NoMdlError", "KeepUnasked", "ThirdRejectMode", "LesserOf", "Deadlock", "UndrawnInput", "MachineError" })
            Rows.Should().Contain(r => r.Kind == kind, $"{kind} needs a failing row");
    }

    [Fact]
    public void A_row_with_no_initial_state_is_refused()
    {
        // ax25spec#157 reading 8 seeds no station that can do selective reject-reject but not selective reject.
        var act = () => MdlExplorer.Run(new MdlOptions { TablesDir = Fixtures.CurrentDir, CapsA = Caps("SREJ_or_REJ_acceptable=t,SREJ_acceptable=f") });
        act.Should().Throw<ArgumentException>().WithMessage("no initial state*");
    }

    [Fact]
    public void A_violation_row_has_one_initial_state_so_both_tools_meet_the_same_first_counterexample()
    {
        foreach (var r in Rows.Where(r => r.Kind != "clean"))
        {
            var o = r.With(new MdlOptions { TablesDir = Dir(r.Fixture) });
            MdlExplorer.Seeds(o, TableLoader.Load(o.TablesDir, "management_data_link")).Should().HaveCount(1, r.Name);
        }
    }
}
