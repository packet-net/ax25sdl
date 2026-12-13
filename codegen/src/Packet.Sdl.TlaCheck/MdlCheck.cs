using System.Globalization;
using System.Text;
using Packet.Sdl.Explorer;
using Packet.Sdl.Interpreter;

namespace Packet.Sdl.TlaCheck;

/// <summary>Which JSON tables an MDL row runs against: <c>spec/json</c>, or a seeded copy with one MDL arm broken (fixtures/README.md).</summary>
public enum MdlTables
{
    Current,
    /// <summary>fixtures/tables-mdl-agree-broken: Complete N1 Notification's accepting path sets the default instead.</summary>
    AgreeBroken,
    /// <summary>fixtures/tables-mdl-retry-unbounded: the TM201 arm that retransmits no longer counts.</summary>
    RetryUnbounded,
    /// <summary>fixtures/tables-mdl-xid-arm-deleted: Ready has no XID command arm.</summary>
    XidArmDeleted,
    /// <summary>fixtures/tables-mdl-spurious-error: Ready's answering arm also reports MDL-ERROR (A).</summary>
    SpuriousError,
    /// <summary>fixtures/tables-mdl-unasked-change: OF Negotiation Response's no-field path sets modulo 128.</summary>
    UnaskedChange,
    /// <summary>fixtures/tables-mdl-timer-unstarted: MDL-NEGOTIATE Request in Ready does not start TM201.</summary>
    TimerUnstarted,
    /// <summary>fixtures/tables-mdl-retry-livelock: past NM201 the TM201 arm restarts TM201 and stays in Negotiating.</summary>
    RetryLivelock,
    /// <summary>fixtures/tables-mdl-refusal-kept: N1 Notification Response's refusal path keeps the current value.</summary>
    RefusalKept,
    /// <summary>fixtures/tables-mdl-refusal-accepts: Window Notification Response's refusal path accepts the stated k.</summary>
    RefusalAccepts,
    /// <summary>fixtures/tables-mdl-confirm-removed: a completed negotiation is never confirmed.</summary>
    ConfirmRemoved,
    /// <summary>fixtures/tables-mdl-frmr-other-error: an FRMR that does not reject the XID reports MDL-ERROR (E).</summary>
    FrmrOtherError,
    /// <summary>fixtures/tables-mdl-lesser: OF Negotiation Response settles on implicit reject where both stations can do selective reject (ax25sdl#165).</summary>
    Lesser,
    /// <summary>fixtures/tables-mdl-lesser-mod: OF Negotiation Response sets modulo 8 where both stations can do modulo 128.</summary>
    LesserMod,
    /// <summary>fixtures/tables-mdl-lesser-dup: COP Negotiation Response sets half duplex where both stations can do full duplex.</summary>
    LesserDup,
}

/// <summary>One MDL cross-check row: a named scenario, the issue or rule it shows, and its expected verdict.</summary>
public sealed record MdlScenario(string Name, string Defect, MdlTables Tables, MdlOptions Options, Expectation Expect);

/// <summary>
/// The MDL against MDL calibration rows (ax25sdl#158 PR 2), mirrored in
/// codegen/tests/Packet.Sdl.Explorer.Tests/MdlCalibrationTests.cs, and the
/// TLC side of each: the configuration for MdlTwoStation.tla and the
/// comparison with the explorer.
/// </summary>
public static class MdlCheck
{
    /// <summary>The machine these rows check, as coverage keys and unfired.txt name it.</summary>
    public const string Machine = "management_data_link";

    public const string Harness = "MdlTwoStation.tla";

    private static Expectation Clean(long? states = null, string? note = null) => new("clean", States: states, Note: note);
    private static Expectation Fails(string kind, Station? at = null, int? steps = null, string? note = null) => new(kind, at, steps, Note: note);

    /// <summary>The fixture directory name of a seeded table set.</summary>
    public static string FixtureName(MdlTables t) => t switch
    {
        MdlTables.AgreeBroken => "tables-mdl-agree-broken",
        MdlTables.RetryUnbounded => "tables-mdl-retry-unbounded",
        MdlTables.XidArmDeleted => "tables-mdl-xid-arm-deleted",
        MdlTables.SpuriousError => "tables-mdl-spurious-error",
        MdlTables.UnaskedChange => "tables-mdl-unasked-change",
        MdlTables.TimerUnstarted => "tables-mdl-timer-unstarted",
        MdlTables.RetryLivelock => "tables-mdl-retry-livelock",
        MdlTables.RefusalKept => "tables-mdl-refusal-kept",
        MdlTables.RefusalAccepts => "tables-mdl-refusal-accepts",
        MdlTables.ConfirmRemoved => "tables-mdl-confirm-removed",
        MdlTables.FrmrOtherError => "tables-mdl-frmr-other-error",
        MdlTables.Lesser => "tables-mdl-lesser",
        MdlTables.LesserMod => "tables-mdl-lesser-mod",
        MdlTables.LesserDup => "tables-mdl-lesser-dup",
        _ => "",
    };

    public static IReadOnlyList<MdlScenario> Calibration(Func<MdlTables, string> dir)
    {
        var list = new List<MdlScenario>();
        void Add(string name, string defect, MdlTables t, Func<MdlOptions, MdlOptions> with, Expectation expect) =>
            list.Add(new MdlScenario(name, defect, t, with(new MdlOptions { TablesDir = dir(t) }), expect));
        static IReadOnlyDictionary<string, bool[]> Caps(string spec) => MdlOptions.ParseCaps(spec);
        var noError = MdlChecks.Default & ~MdlChecks.NoMdlError;
        var pinned = MdlReadings.Pinned;

        // The pinned baseline: one initiator, then the other, then a second request saved while negotiating.
        Add("mdl-base", "baseline", MdlTables.Current, o => o, Clean(4));
        Add("mdl-base-b", "baseline", MdlTables.Current, o => o with { RequestsA = 0, RequestsB = 1 }, Clean(4));
        Add("mdl-base-twice", "baseline", MdlTables.Current, o => o with { RequestsA = 2 }, Clean(9));
        // Termination with loss: NM201 + 1 losses end in MDL-ERROR (C), which property 4 reports.
        Add("mdl-loss", "property 2", MdlTables.Current, o => o with { Budget = 2, Faults = MdlFaults.Drop, Checks = noError }, Clean(14));
        Add("mdl-loss-dup", "property 2", MdlTables.Current, o => o with { Budget = 2, Checks = noError }, Clean(33));
        Add("mdl-loss-error", "property 4", MdlTables.Current, o => o with { Budget = 2, Faults = MdlFaults.Drop }, Fails("NoMdlError", Station.A, 5));
        // ax25spec#132, as drawn: colliding commands are saved; each initiator times out (MDL-ERROR C).
        Add("mdl-collide", "#132", MdlTables.Current, o => o with { RequestsB = 1 }, Fails("NoMdlError", Station.A, 7));
        Add("mdl-collide-follow", "#132", MdlTables.Current, o => o with { RequestsB = 1, Checks = noError }, Clean(47));
        Add("mdl-collide-loss", "#132", MdlTables.Current, o => o with { RequestsB = 1, Budget = 1, Checks = noError }, Clean(240));

        // The slips as drawn, each against its pinned reading above.
        Add("mdl-126-as-drawn", "#126", MdlTables.Current, o => o with { Budget = 2, Faults = MdlFaults.Drop, Checks = noError, Readings = pinned with { OneCounter = false } },
            Fails("Termination", Station.A, 5));
        Add("mdl-127-as-drawn", "#127", MdlTables.Current, o => o with { Budget = 1, Faults = MdlFaults.Drop, Readings = pinned with { RetransmitStays = false } },
            Fails("NoMdlError", Station.A, 5));
        Add("mdl-127-as-drawn-undrawn", "#127, #133", MdlTables.Current, o => o with { Budget = 1, Faults = MdlFaults.Drop, Checks = noError, Readings = pinned with { RetransmitStays = false } },
            Fails("UndrawnInput", Station.A, 6));
        Add("mdl-127-pinned", "#127", MdlTables.Current, o => o with { Budget = 1, Faults = MdlFaults.Drop }, Clean(10));
        Add("mdl-129-as-drawn", "#129", MdlTables.Current, o => o with { Readings = pinned with { ResponseEchoesP = false } }, Fails("NoMdlError", Station.A, 3));
        Add("mdl-131-as-drawn", "#131", MdlTables.Current, o => o with { Readings = pinned with { BindEvident = false } }, Fails("MachineError", Station.A, 1));

        // ax25spec#133: undrawn inputs, and the "ignore and stay" option.
        Add("mdl-133-frmr-ready", "#133", MdlTables.Current, o => o with { RequestsA = 0, InjectAt = "A", Inject = MdlInject.FrmrOther }, Fails("UndrawnInput", Station.A, 1));
        Add("mdl-133-frmr-ignored", "#133", MdlTables.Current, o => o with { RequestsA = 0, InjectAt = "A", Inject = MdlInject.FrmrOther, UndrawnIgnore = true }, Clean(2));
        Add("mdl-frmr-xid", "C5.2 FRMR leg", MdlTables.Current, o => o with { InjectAt = "A", Inject = MdlInject.FrmrXid }, Fails("NoMdlError", Station.A, 2));
        Add("mdl-frmr-xid-timer", "#128 point 2", MdlTables.Current, o => o with { InjectAt = "A", Inject = MdlInject.FrmrXid, Checks = noError }, Fails("UndrawnInput", Station.A, 5));
        Add("mdl-frmr-other-ignored", "#133", MdlTables.Current, o => o with { InjectAt = "A", Inject = MdlInject.FrmrOther, UndrawnIgnore = true, Checks = noError }, Clean(12));
        // NoMdlError on the FRMR arm that does not reject the XID: the first error is the unexpected answer (B), not the FRMR arm.
        Add("mdl-frmr-other", "NoMdlError", MdlTables.Current, o => o with { InjectAt = "A", Inject = MdlInject.FrmrOther, UndrawnIgnore = true }, Fails("NoMdlError", Station.A, 4));
        Add("mdl-xid-p0", "error A", MdlTables.Current, o => o with { RequestsA = 0, InjectAt = "B", Inject = MdlInject.XidP0 }, Fails("NoMdlError", Station.B, 1));

        // ax25spec#157: the third reject mode.
        Add("mdl-157-third-mode", "#157", MdlTables.Current, o => o with { CapsA = Caps("SREJ_or_REJ_acceptable=t"), CapsB = Caps("SREJ_or_REJ_acceptable=t"), Checks = MdlChecks.Default | MdlChecks.ThirdRejectMode },
            Fails("ThirdRejectMode", Station.B, 2));
        // A offers only its highest mode (ax25sdl#165); pinned, B (selective reject only) accepts the lower mode it admits.
        Add("mdl-157-declined", "#157", MdlTables.Current, o => o with { CapsA = Caps("SREJ_or_REJ_acceptable=t"), Checks = MdlChecks.Default | MdlChecks.ThirdRejectMode }, Clean(4));
        // As drawn (2017 and 2025: two modes), B reads the selective reject bit alone and the link settles on implicit reject.
        // The ordering's other half, opted out of: A can do selective reject-reject but not selective reject, offers it, B picks the selective reject it admits, A cannot run it.
        Add("mdl-157-unordered", "#157", MdlTables.Current, o => o with { CapsA = Caps("SREJ_or_REJ_acceptable=t,SREJ_acceptable=f"), AllowUnordered = true }, Fails("Agreement", Station.A, 3));
        Add("mdl-157-as-drawn", "#157", MdlTables.Current, o => o with { CapsA = Caps("SREJ_or_REJ_acceptable=t"), Readings = pinned with { RejectOrdered = false } }, Fails("LesserOf", Station.A, 3));

        // ax25spec#158: an absent field keeps the current value (the figures), or selects the default (6.3.2).
        Add("mdl-158-keep", "#158", MdlTables.Current, o => o with { Current = "v20", CapsA = Caps("COP_negotiation_requested=f,OF_negotiation_requested=f") }, Clean(4));
        Add("mdl-158-default", "#158", MdlTables.Current, o => o with { Current = "v20", CapsA = Caps("COP_negotiation_requested=f,OF_negotiation_requested=f"), Readings = pinned with { AbsentDefaults = true } },
            Fails("KeepUnasked", Station.B, 2));

        // ax25spec#213: the two ends read the bit fields in different octet orders.
        Add("mdl-213-swap", "#213", MdlTables.Current, o => o with { OctetSwap = true }, Fails("Agreement", Station.A, 3));

        // Refusals at both ends, one parameter at a time: each falls back to the default, within the stated limits.
        foreach (var p in new[] { "N1", "k", "N2", "T1" })
            Add("mdl-refuse-" + p.ToLowerInvariant(), "#130, property 1", MdlTables.Current, o => o with { CapsA = Caps($"transmit_{p}_acceptable=f"), CapsB = Caps($"transmit_{p}_acceptable=f") }, Clean(4));
        // A station that states a limit below the default: a refusal's default then exceeds it.
        Add("mdl-low-limit", "property 1", MdlTables.Current, o => o with { LowLimitAt = "B" }, Clean(4));
        Add("mdl-refuse-n1-low", "property 1", MdlTables.Current, o => o with { LowLimitAt = "A", CapsB = Caps("transmit_N1_acceptable=f") }, Fails("Agreement", Station.A, 3));
        // ax25spec#130 as drawn: the initiator's "Set Receive N1 to Default" sets its receive view.
        Add("mdl-130-as-drawn", "#130", MdlTables.Current, o => o with { CapsA = Caps("transmit_N1_acceptable=f"), Readings = pinned with { ReceiveDefaultIsTransmit = false } }, Fails("Agreement", Station.A, 3));

        // Capability domains: every path of the subroutines, and agreement over them.
        Add("mdl-caps-of", "property 1", MdlTables.Current, o => o with
        {
            CapsA = Caps("OF_negotiation_requested=tf,modulo_128_acceptable=tf,SREJ_or_REJ_acceptable=tf,SREJ_acceptable=tf"),
            CapsB = Caps("modulo_128_acceptable=tf,SREJ_or_REJ_acceptable=tf,SREJ_acceptable=tf"),
        }, Clean(288));
        Add("mdl-caps-cop", "property 1", MdlTables.Current, o => o with
        {
            CapsA = Caps("COP_negotiation_requested=tf,full_duplex_acceptable=tf"),
            CapsB = Caps("full_duplex_acceptable=tf"),
        }, Clean(32));
        Add("mdl-caps-notify", "property 1", MdlTables.Current, o => o with
        {
            CapsA = Caps("N1_notification_requested=tf,k_notification_requested=tf,N2_notification_requested=tf,T1_negotiation_requested=tf,transmit_N1_acceptable=tf,transmit_k_acceptable=tf,transmit_N2_acceptable=tf,transmit_T1_acceptable=tf"),
            CapsB = Caps("transmit_N1_acceptable=tf,transmit_k_acceptable=tf,transmit_N2_acceptable=tf,transmit_T1_acceptable=tf"),
        }, Clean(16384));

        // Seeded broken tables: each new clean rule caught in both tools.
        Add("mdl-seeded-agree", "seeded", MdlTables.AgreeBroken, o => o with { LowLimitAt = "B" }, Fails("Agreement", Station.A, 3));
        Add("mdl-seeded-refusal-kept", "seeded", MdlTables.RefusalKept, o => o with { CapsB = Caps("transmit_N1_acceptable=f") }, Fails("Agreement", Station.B, 2));
        Add("mdl-seeded-refusal-accepts", "seeded", MdlTables.RefusalAccepts, o => o with { CapsB = Caps("transmit_k_acceptable=f") }, Fails("Agreement", Station.B, 2));
        Add("mdl-seeded-livelock", "seeded", MdlTables.RetryLivelock, o => o with { Budget = 2, Faults = MdlFaults.Drop, Checks = noError }, Fails("Termination", Station.A, 6));
        Add("mdl-seeded-confirm", "seeded", MdlTables.ConfirmRemoved, o => o, Fails("Deadlock", null, 3));
        Add("mdl-seeded-frmr-other", "seeded", MdlTables.FrmrOtherError, o => o with { InjectAt = "A", Inject = MdlInject.FrmrOther, UndrawnIgnore = true }, Fails("NoMdlError", Station.A, 2));
        Add("mdl-seeded-retry", "seeded", MdlTables.RetryUnbounded, o => o with { Budget = 2, Faults = MdlFaults.Drop, Checks = noError }, Fails("Termination", Station.A, 5));
        Add("mdl-seeded-xid-lost", "seeded", MdlTables.XidArmDeleted, o => o with { UndrawnIgnore = true }, Fails("XidLost", Station.B, 2));
        Add("mdl-seeded-xid-undrawn", "seeded", MdlTables.XidArmDeleted, o => o, Fails("UndrawnInput", Station.B, 2));
        Add("mdl-seeded-error", "seeded", MdlTables.SpuriousError, o => o, Fails("NoMdlError", Station.B, 2));
        Add("mdl-seeded-unasked", "seeded", MdlTables.UnaskedChange, o => o with { Current = "v20", CapsA = Caps("COP_negotiation_requested=f,OF_negotiation_requested=f") }, Fails("KeepUnasked", Station.B, 2));
        Add("mdl-seeded-lesser", "seeded", MdlTables.Lesser, o => o, Fails("LesserOf", Station.A, 3));
        Add("mdl-seeded-lesser-mod", "seeded", MdlTables.LesserMod, o => o, Fails("LesserOf", Station.A, 3));
        Add("mdl-seeded-lesser-dup", "seeded", MdlTables.LesserDup, o => o, Fails("LesserOf", Station.A, 3));
        Add("mdl-seeded-deadlock", "seeded", MdlTables.TimerUnstarted, o => o with { Budget = 1, Faults = MdlFaults.Drop, Checks = noError }, Fails("Deadlock", null, 2));
        return list;
    }

    // ─── TLC configuration ────────────────────────────────────────────

    private static string Bool(bool b) => b ? "TRUE" : "FALSE";
    private static string Inv(int v) => v.ToString(CultureInfo.InvariantCulture);
    private static string Set(IEnumerable<string> items) => "{" + string.Join(", ", items.Select(i => "\"" + i + "\"")) + "}";

    /// <summary>The TLC configuration for MdlTwoStation.tla in one phase (Safety, Deadlock, Coverage or Lockstep).</summary>
    public static string Config(MdlOptions o, Phase phase)
    {
        var faults = new List<string>();
        if (o.Faults.HasFlag(MdlFaults.Drop)) faults.Add("drop");
        if (o.Faults.HasFlag(MdlFaults.Duplicate)) faults.Add("dup");
        var checks = Enum.GetValues<MdlChecks>().Where(c => c is not (MdlChecks.None or MdlChecks.Default or MdlChecks.CoupledDefault) && o.Checks.HasFlag(c)).Select(c => c.ToString());
        IEnumerable<string> Caps(Station s, bool v) => ManagementDataLinkMachine.CapabilityAtoms.Where(a => o.Domain(s, a).Contains(v));
        var sb = new StringBuilder();
        sb.Append("\\* Generated by Packet.Sdl.TlaCheck from an MDL scenario; phase ").Append(phase).Append('\n');
        sb.Append("CONSTANTS\n");
        void C(string name, string value) => sb.Append("    ").Append(name).Append(" = ").Append(value).Append('\n');
        C("RequestsA", Inv(o.RequestsA));
        C("RequestsB", Inv(o.RequestsB));
        C("Budget", Inv(o.Budget));
        C("Faults", Set(faults));
        C("NM201", Inv(o.Nm201));
        C("OneCounter", Bool(o.Readings.OneCounter));
        C("RetransmitStays", Bool(o.Readings.RetransmitStays));
        C("ResponseEchoesP", Bool(o.Readings.ResponseEchoesP));
        C("BindEvident", Bool(o.Readings.BindEvident));
        C("AbsentDefaults", Bool(o.Readings.AbsentDefaults));
        C("ReceiveDefaultIsTransmit", Bool(o.Readings.ReceiveDefaultIsTransmit));
        C("RejectOrdered", Bool(o.Readings.RejectOrdered));
        C("LowLimitAt", Set(o.LowLimitAt.Select(ch => ch.ToString())));
        C("UndrawnIgnore", Bool(o.UndrawnIgnore));
        C("OctetSwap", Bool(o.OctetSwap));
        C("AllowUnordered", Bool(o.AllowUnordered));
        C("Current", "\"" + o.Current + "\"");
        C("InjectAt", "\"" + o.InjectAt + "\"");
        C("InjectForm", o.Inject switch
        {
            MdlInject.FrmrXid => "\"frmr-xid\"",
            MdlInject.FrmrOther => "\"frmr-other\"",
            MdlInject.XidP0 => "\"xid-p0\"",
            MdlInject.XidResponse => "\"xid-response\"",
            _ => "\"none\"",
        });
        C("CapTrueA", Set(Caps(Station.A, true)));
        C("CapFalseA", Set(Caps(Station.A, false)));
        C("CapTrueB", Set(Caps(Station.B, true)));
        C("CapFalseB", Set(Caps(Station.B, false)));
        C("Checks", Set(checks));
        // The Lockstep phase (MdlLockstep.tla): only the lockstep check; other violations end a path unreported.
        sb.Append(phase == Phase.Lockstep ? "INIT Init\nNEXT Next\nINVARIANT LockstepAgree\nCONSTRAINT LockstepGo\n" : "INIT Init\nNEXT Next\nINVARIANTS NoStepViolation\n");
        if (phase != Phase.Coverage) sb.Append("VIEW View\n");
        return sb.ToString();
    }

    // ─── One row ──────────────────────────────────────────────────────

    /// <summary>
    /// Run one row in both tools and compare: the same verdict; for a
    /// violation the same station, length and transition sequence; for a
    /// clean run the same number of distinct states and the same table rows fired.
    /// </summary>
    internal static Row Compare(MdlScenario s, Tlc tlc, string work)
    {
        var o = s.Options;
        var dir = Path.Combine(work, s.Name);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var run = MdlExplorer.Run(o);
        var exSeconds = clock.Elapsed.TotalSeconds;
        var exKind = run.Kind;
        var exStation = run.Violation?.Station?.ToString() ?? "";
        var exTids = run.Trace.Select(t => t.Transition ?? "").ToList();
        var exFired = run.Fired.ToHashSet(StringComparer.Ordinal);
        var exText = exKind switch
        {
            "clean" => $"clean, {run.States} states",
            "bound" => $"state cap hit, {run.States} states",
            _ => $"{exKind}{(exStation.Length > 0 ? " at " + exStation : "")}, {run.Trace.Count} steps",
        };

        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        tlc.Prepare(dir, o.TablesDir);
        var elapsed = TimeSpan.Zero;
        TlcResult Pass(Phase phase)
        {
            var r = tlc.RunConfig(dir, Config(o, phase), phase);
            elapsed += r.Elapsed;
            return r;
        }

        var safety = Pass(Phase.Safety);
        var (kind, station, steps, tids, note) = Verdict(safety);
        var states = safety.Distinct;
        var safetyClean = kind == "clean";
        if (kind == "clean" && o.Checks.HasFlag(MdlChecks.Deadlock))
            (kind, station, steps, tids, note) = Verdict(Pass(Phase.Deadlock));
        var cov = Pass(Phase.Coverage);
        var tlcArms = (cov.Arms ?? new HashSet<string>()).ToHashSet(StringComparer.Ordinal);

        var secs = elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
        var tlcText = kind switch
        {
            "clean" => $"clean, {states} states ({secs} s)",
            "error" or "timeout" => $"{kind}: {note}",
            _ => $"{kind}{(station.Length > 0 ? " at " + station : "")}, {steps} steps ({secs} s)",
        };

        var why = new List<string>();
        if (kind != exKind) why.Add($"verdict {exKind} vs {kind}");
        else if (kind == "clean")
        {
            if (states != run.States) why.Add($"states {run.States} vs {states}");
            if (!tlcArms.SetEquals(exFired))
                why.Add($"rows fired: {exFired.Count} by the explorer, {tlcArms.Count} by TLC, {exFired.Except(tlcArms).Union(tlcArms.Except(exFired)).Count()} differ");
        }
        else
        {
            if (safetyClean && states != run.States) why.Add($"states {run.States} vs {states}");
            if (exStation != station) why.Add($"station '{exStation}' vs '{station}'");
            if (steps != run.Trace.Count) why.Add($"length {run.Trace.Count} vs {steps}");
            else
            {
                var first = Enumerable.Range(0, steps).FirstOrDefault(j => exTids[j] != tids[j], -1);
                if (first >= 0) why.Add($"step {first + 1}: transition {exTids[first]} vs {tids[first]}");
            }
        }
        var unexpected = s.Expect.Mismatch(exKind, exStation, run.Trace.Count, run.States);
        if (unexpected is null && kind != exKind) unexpected = s.Expect.Mismatch(kind, station, steps, states);
        return new Row(exText, tlcText, why.Count == 0, string.Join("; ", why), exFired, tlcArms, unexpected,
            exKind, kind, run.States, states, exSeconds, elapsed.TotalSeconds);
    }

    private static (string Kind, string Station, int Steps, List<string> Tids, string Note) Verdict(TlcResult r)
    {
        var steps = Math.Max(0, r.Trace.Count - 1);
        var tids = r.Trace.Skip(1).Select(t => t.Field("tid")).ToList();
        var lastStep = r.Trace.Count > 0 ? r.Trace[^1] : null;
        return r.Kind switch
        {
            "clean" => ("clean", "", 0, tids, ""),
            "invariant" => (lastStep!.Field("viol"), lastStep.Field("violAt"), steps, tids, ""),
            "deadlock" => ("Deadlock", "", steps, tids, ""),
            _ => (r.Kind, "", 0, tids, r.Message),
        };
    }
}
