using System.Globalization;
using Packet.Sdl.Interpreter;

namespace Packet.Sdl.Explorer;

/// <summary>
/// The Management Data Link coupled to each table-driven station's Data Link
/// (<see cref="ExplorerOptions.Mdl"/>, packet-net/ax25sdl#158 PR 3,
/// docs/mdl-lm-policies.md "Coupled to the Data Link"). TwoStation.tla
/// reproduces every step of it.
/// </summary>
public sealed partial class Stepper
{
    /// <summary>The prefix the coupled MDL's table rows carry in <see cref="StepRecord.MdlArms"/> and in the fired set (TwoStation.tla's last.arms).</summary>
    public const string MdlArmPrefix = "mdl>";

    /// <summary>figc5.2's FRMR arm that rejects an XID: Set Segmentor Off, Set Version 2.0 Defaults, MDL-ERROR (E).</summary>
    private const string FrmrLegId = "t05_frmr_response_received_yes";

    private static void ValidateMdl(ExplorerOptions o)
    {
        if (o.Mdl is not { } mc) return;
        if (mc.Timing == MdlTiming.BeforeSabme && o.Seed != SeedKind.Disconnected)
            throw new ArgumentException("negotiating before SABME is for the Disconnected seed (A's layer 3 negotiates, then connects)", nameof(o));
        if (mc.Timing != MdlTiming.Idle && mc.PeerXid == PeerXid.Mdl && o.Peer != PeerKind.Tables)
            throw new ArgumentException("the v2.0 stub has no MDL: choose how it answers XID (frmr, ignore or dm)", nameof(o));
        if (mc.Routing == XidRouting.AsDrawn && mc.PeerXid != PeerXid.Mdl)
            throw new ArgumentException("as-drawn routing hands B's XID frames to B's Data Link: not with another answer for B", nameof(o));
        if (mc.Nm201 < 0) throw new ArgumentException("NM201 must be non-negative", nameof(o));
        _ = mc.Caps(Station.A);
        _ = mc.Caps(Station.B);
    }

    /// <summary>Each table-driven station's MDL, Ready, its views taken from its Data Link.</summary>
    private SystemState WithMdl(SystemState s)
    {
        if (_o.Mdl is not { } mc) return s;
        ManagementDataLinkMachine New(Station st)
        {
            var m = new ManagementDataLinkMachine(_mdlTables!, MdlValues.Own(st.ToString(), mc.LowLimitAt.Contains(st.ToString(), StringComparison.Ordinal)),
                mc.Caps(st), MdlViews.Version22, mc.Nm201, MdlReadings.Pinned);
            var dl = s.Machine(st);
            m.SetLinkValues(dl.Modulo, dl.SrejEnabled);
            return m;
        }
        return s with { MdlA = New(Station.A), MdlB = s.StubPeer is null ? New(Station.B) : null };
    }

    private bool MdlOn(MdlChecks c) => _o.Mdl is { } mc && mc.Checks.HasFlag(c);

    /// <summary>The window and retry limit a Data Link runs for its MDL's transmit view: a stated low limit gives 1, anything else the configured value.</summary>
    private int KOf(int v) => v == MdlValues.Low ? 1 : _o.K;

    private int N2Of(int v) => v == MdlValues.Low ? 1 : _o.N2;

    /// <summary>What SettingsFixed compares: the modulus, reject mode, k and N2 a Data Link runs.</summary>
    private static string Settings(DataLinkMachine m) =>
        string.Create(CultureInfo.InvariantCulture, $"m{m.Modulo} {(m.SrejEnabled ? "srej" : "implicit")} k{m.K} n2 {m.N2}");

    /// <summary>The MDL is at rest: Ready, nothing held, every request answered, and no connect waiting on it.</summary>
    private static bool MdlRest(SystemState s) =>
        (s.MdlA is null || (s.MdlA.State == "Ready" && s.MdlA.HeldInputs.Count == 0 && !s.MdlPendA))
        && (s.MdlB is null || (s.MdlB.State == "Ready" && s.MdlB.HeldInputs.Count == 0 && !s.MdlPendB))
        && !s.ConnectWaitA;

    private static bool Tm201Ready(SystemState s, Station st) => s.Mdl(st) is { Tm201: TimerStatus.Running };

    /// <summary>The step's MDL work, accumulated on clones (one station).</summary>
    private sealed class MdlCtx
    {
        public required ManagementDataLinkMachine M { get; init; }
        public required DataLinkMachine Dl { get; init; }
        public required List<Frame> Out { get; init; }
        public int Tries { get; set; }
        public int Exp { get; set; }
        public bool Pend { get; set; }
        public string? Agreed { get; set; }
        public bool Answered { get; set; }
        public List<string> Effects { get; } = new();
        public List<string> Arms { get; } = new();
        /// <summary>With a Link Multiplexer: the MDL's XID frames, as LM-DATA Requests of its client (packet-net/ax25sdl#158 PR 5).</summary>
        public List<LmPrim> LmIn { get; } = new();
    }

    /// <summary>
    /// One input at station <paramref name="st"/>'s MDL, and the held inputs
    /// released after it: the next state, the step's record parts and the
    /// first check that fired. Under <see cref="MdlTiming.BeforeSabme"/>, an
    /// answer to A's request then hands A's DL-CONNECT Request to its Data Link.
    /// </summary>
    private StepOutcome MdlStep(SystemState s, Station st, MdlInput input, string action, IReadOnlyList<Frame> newIncoming, int newBudget, int number)
    {
        var c = new MdlCtx
        {
            M = s.Mdl(st)!.Clone(),
            Dl = s.Machine(st).Clone(),
            Out = new List<Frame>(s.Outgoing(st)),
            Tries = s.MdlTries(st),
            Exp = s.MdlExp(st),
            Pend = s.MdlPend(st),
            Agreed = s.Agreed(st),
        };
        var (tid, violation) = MdlProcess(c, s, st, input);
        var moved = tid is not null && tid != TableMachine<MdlInput>.SaveTransitionId && !tid.StartsWith("undrawn", StringComparison.Ordinal);
        while (moved && violation is null && c.M.TakeReleasable() is { } released)
            violation = MdlProcess(c, s, st, released).Violation;

        // With a Link Multiplexer the MDL is one of its clients: its XID
        // frames go to it as LM-DATA Requests, in order, after the MDL's own
        // work; the LM's check comes after the MDL's.
        var lm = s.Lm(st);
        var owed = s.SeizeOwed(st);
        IReadOnlyList<string> lmArms = Array.Empty<string>();
        if (lm is not null && c.LmIn.Count > 0)
        {
            var (lmNext, run, lmViolation) = LmRun(lm, st, c.LmIn);
            lm = lmNext;
            c.Out.AddRange(OwnOut(s, st, run));
            owed = owed || run.OwedTo(DlClient(s, st));
            violation ??= lmViolation;
            violation ??= MdlConfirmed(c.M, st, run);
            lmArms = LmArmsOf(run);
        }

        var next = (st == Station.A
            ? s with { A = c.Dl, MdlA = c.M, MdlTriesA = c.Tries, MdlExpA = c.Exp, MdlPendA = c.Pend, AgreedA = c.Agreed, ToA = newIncoming, ToB = c.Out, LmA = lm, SeizeOwedA = owed }
            : s with { B = c.Dl, MdlB = c.M, MdlTriesB = c.Tries, MdlExpB = c.Exp, MdlPendB = c.Pend, AgreedB = c.Agreed, ToB = newIncoming, ToA = c.Out, LmB = lm, SeizeOwedB = owed })
            with { Budget = newBudget };
        var record = new StepRecord(number, st.ToString(), action, tid is null ? null : MdlArmPrefix + tid, c.Effects, SummaryOf(next, Station.A), SummaryOf(next, Station.B))
        {
            MdlArms = c.Arms,
            LmArms = lmArms,
        };
        // The Data Link the MDL wrote must still be sane (a window that shrinks
        // below what is outstanding, a modulus below V(s)): the state invariant
        // TwoStation.tla checks on every state, after the step's own checks.
        if (violation is null && On(Invariants.SequenceSanity))
            violation = SequenceSanityCheck(st, c.Dl);
        var outcome = new StepOutcome(next, record, violation);

        // Negotiation before SABME: once A's MDL has answered its layer 3, the
        // DL-CONNECT Request it held back reaches the Data Link.
        if (violation is null && st == Station.A && next.ConnectWaitA && c.Answered)
        {
            var waited = next with { ConnectWaitA = false };
            var connect = Inject(waited, Station.A, new EventInput(UpperEvent(waited.A, "DL_CONNECT_request")), action, waited.ToA, waited.Budget, clearOwed: false, number);
            outcome = Merge(outcome, connect, connect.Record.Transition is { } t && t != DataLinkMachine.SaveTransitionId ? waited.A.State + "/" + t : null);
        }
        return outcome;
    }

    /// <summary>
    /// A turn the MDL started ends in LM-SEIZE Confirm to Current DL, the MDL.
    /// Pinned (<see cref="LmReadings.ConfirmToDl"/>): the confirm goes only to
    /// a Data Link, so to nobody. As drawn it reaches the MDL, whose figures
    /// have no input for it: an undrawn input (ax25spec#133), or ignored with
    /// <see cref="MdlCoupling.UndrawnIgnore"/>. Null when nothing is wrong.
    /// </summary>
    private Violation? MdlConfirmed(ManagementDataLinkMachine? m, Station st, LmRunResult run)
    {
        if (!run.OwedTo(LinkMultiplexer.Mdl) || _o.Lm!.Readings.ConfirmToDl || m is null) return null;
        if (m.HandlesHere("LM_SEIZE_confirm") || m.IsSavedHere("LM_SEIZE_confirm"))
            return new Violation(Invariants.MachineError, st, $"MDL at station {st}: the harness does not hand LM-SEIZE Confirm to an MDL that has an arm for it");
        return _o.Mdl!.UndrawnIgnore ? null
            : new Violation(Invariants.UndrawnInput, st, $"undrawn input: MDL {m.State} has no arm for LM_SEIZE_confirm and does not save it (a turn the MDL started confirms to it, as drawn; ax25spec#133)");
    }

    /// <summary>The second outcome after the first, in one step: its state, the first's record with the second's effects appended and the second's table rows (<paramref name="dlArm"/>, its own transition as "State/id", and its released ones) recorded, the first violation.</summary>
    private static StepOutcome Merge(StepOutcome first, StepOutcome second, string? dlArm) =>
        new(second.Next,
            first.Record with
            {
                Effects = first.Record.Effects.Concat(second.Record.Effects).ToList(),
                MdlArms = first.Record.MdlArms.Concat(second.Record.MdlArms).ToList(),
                LmArms = first.Record.LmArms.Concat(second.Record.LmArms).ToList(),
                DlArms = first.Record.DlArms.Concat(dlArm is null ? Array.Empty<string>() : new[] { dlArm }).Concat(second.Record.Replayed).Concat(second.Record.DlArms).ToList(),
                SummaryA = second.Record.SummaryA,
                SummaryB = second.Record.SummaryB,
            },
            first.Violation ?? second.Violation);

    /// <summary>
    /// One MDL input on the context: saved, undrawn (UndrawnInput, always on
    /// here), or one transition, its values applied to the Data Link, and its
    /// checks in a fixed order (MdlExplorer.Process with the coupling's).
    /// </summary>
    private (string? Tid, Violation? Violation) MdlProcess(MdlCtx c, SystemState s, Station st, MdlInput input)
    {
        var m = c.M;
        if (m.IsSavedHere(input.Event))
        {
            m.Dispatch(input);
            return (TableMachine<MdlInput>.SaveTransitionId, null);
        }
        if (!m.HandlesHere(input.Event))
        {
            if (!_o.Mdl!.UndrawnIgnore)
                return ("undrawn", new Violation(Invariants.UndrawnInput, st, $"undrawn input: MDL {m.State} has no arm for {input.Event} and does not save it (ax25spec#133)"));
            try { m.Ignore(input); }
            catch (InvalidOperationException ex) { return ("undrawn-ignored", new Violation(Invariants.MachineError, st, $"MDL at station {st}: {ex.Message}")); }
            if (MdlOn(MdlChecks.XidLost) && input.Event is "XID_command_received" or "XID_response_received")
                return ("undrawn-ignored", new Violation(Invariants.XidLost, st, $"XID frame lost: MDL {m.State} has no arm for {input.Event}, and it was ignored"));
            return ("undrawn-ignored", null);
        }

        // The link's modulus and reject mode are the Data Link's.
        m.SetLinkValues(c.Dl.Modulo, c.Dl.SrejEnabled);
        var before = m.Views;
        MdlStep step;
        try { step = m.Dispatch(input); }
        catch (InvalidOperationException ex) { return (null, new Violation(Invariants.MachineError, st, $"MDL at station {st}: {ex.Message}")); }
        c.Arms.Add(MdlArmPrefix + step.FromState + "/" + step.TransitionId);
        foreach (var p in step.Paths) c.Arms.Add(MdlArmPrefix + p);
        var sentResponse = false;
        foreach (var e in step.Effects)
        {
            c.Effects.Add("mdl " + e.Render());
            if (e is XidFrameEffect x)
            {
                if (s.Lm(st) is not null) c.LmIn.Add(new LmPrim("LM_DATA_request", XidCode.ToFrame(x.Frame), LinkMultiplexer.Mdl));
                else c.Out.Add(XidCode.ToFrame(x.Frame));
                if (!x.Frame.Command) sentResponse = true;
            }
        }

        // The values the exchange set, into the Data Link (docs/mdl-lm-policies.md, "Coupled").
        var after = m.Views;
        if (after.Modulo != before.Modulo) c.Dl.SetVariable("modulo", after.Modulo.ToString(CultureInfo.InvariantCulture));
        if (after.Reject != before.Reject) c.Dl.SetVariable("srej_enabled", after.Reject != "implicit" ? "true" : "false");
        if (after.TxK != before.TxK) c.Dl.SetVariable("k", KOf(after.TxK).ToString(CultureInfo.InvariantCulture));
        if (after.TxN2 != before.TxN2) c.Dl.SetVariable("n2", N2Of(after.TxN2).ToString(CultureInfo.InvariantCulture));
        if (step.FromState == "Negotiating" && step.TransitionId == FrmrLegId) c.Dl.SetVariable("version_2_2", "false");

        var opens = input.Event == "MDL_NEGOTIATE_request";
        c.Tries = (opens ? 0 : c.Tries) + step.Effects.OfType<XidFrameEffect>().Count(x => x.Retransmission);
        c.Exp = (opens ? 0 : c.Exp) + (input.Event == "TM201_expiry" ? 1 : 0);
        var confirmed = step.Effects.OfType<UpperEffect>().Any(u => u.Primitive == "MDL_NEGOTIATE_confirm");
        var answered = confirmed || step.Effects.OfType<UpperEffect>().Any(u => u.Primitive.StartsWith("MDL_ERROR_indicate_", StringComparison.Ordinal));
        c.Pend = opens || (!answered && c.Pend);
        if (answered) c.Answered = true;
        if (confirmed || sentResponse) c.Agreed = Settings(c.Dl);

        var nm201 = _o.Mdl!.Nm201;
        if (MdlOn(MdlChecks.NoMdlError) && step.Effects.OfType<UpperEffect>().FirstOrDefault(u => u.Primitive.StartsWith("MDL_ERROR_indicate_", StringComparison.Ordinal)) is { } err)
            return (step.TransitionId, new Violation(Invariants.NoMdlError, st, $"{err.Primitive} on {input.Event} in {step.FromState}"));
        if (MdlOn(MdlChecks.Termination) && c.Tries > nm201)
            return (step.TransitionId, new Violation(Invariants.Termination, st, $"{Inv(c.Tries)} retransmissions in one Negotiating episode, more than NM201 = {Inv(nm201)}"));
        if (MdlOn(MdlChecks.Termination) && c.Exp > nm201 + 1)
            return (step.TransitionId, new Violation(Invariants.Termination, st, $"{Inv(c.Exp)} TM201 expiries in one Negotiating episode, more than NM201 + 1"));
        if (MdlOn(MdlChecks.Agreement) && step.Refused.FirstOrDefault(p => m.Views.Tx(p) != MdlValues.Default) is { } kept)
            return (step.TransitionId, new Violation(Invariants.Agreement, st, $"{st} refused the {kept} its peer stated, but its {kept} is not the default"));
        if (MdlOn(MdlChecks.Agreement) && confirmed && CoupledDisagreement(c, s, st) is { } why)
            return (step.TransitionId, new Violation(Invariants.Agreement, st, $"MDL-NEGOTIATE Confirm at {st}, but {why}"));
        if (MdlOn(MdlChecks.KeepUnasked) && input.Fields is { } fl && input.Event is "XID_command_received" or "XID_response_received"
            && MdlExplorer.Unasked(fl, before, m.Views) is { } changed)
            return (step.TransitionId, new Violation(Invariants.KeepUnasked, st, $"{changed} changed on {input.Event}, which carries no field for it"));
        if (MdlOn(MdlChecks.ThirdRejectMode) && m.Views.Reject == "srej/rej" && before.Reject != "srej/rej")
            return (step.TransitionId, new Violation(Invariants.ThirdRejectMode, st, "selective reject-reject selected (figc5.4); the Data Link has no such mode (ax25spec#157)"));
        return (step.TransitionId, null);
    }

    /// <summary>
    /// Agreement over what each Data Link runs: the MDL views with each
    /// station's modulus and reject mode taken from its own Data Link
    /// (MdlExplorer.Disagreement), and each Data Link's k and N2 those its
    /// MDL's transmit views give. Null when they agree.
    /// </summary>
    private string? CoupledDisagreement(MdlCtx c, SystemState s, Station st)
    {
        var peer = SystemState.Peer(st);
        if (s.Mdl(peer) is not { } pm) return null;
        var pd = s.Machine(peer);
        MdlViews Run(MdlViews v, DataLinkMachine dl) => v with
        {
            Modulo = dl.Modulo,
            Reject = !dl.SrejEnabled ? "implicit" : v.Reject == "srej/rej" ? "srej/rej" : "srej",
        };
        var x = Run(c.M.Views, c.Dl);
        var y = Run(pm.Views, pd);
        if (MdlExplorer.Disagreement(x, y) is { } why) return why + $" ({st}: {x.Render()}; {peer}: {y.Render()})";
        foreach (var (who, v, dl) in new[] { (st, c.M.Views, c.Dl), (peer, pm.Views, pd) })
        {
            if (dl.K != KOf(v.TxK)) return $"{who}'s Data Link runs k = {Inv(dl.K)}, not the k its MDL agreed";
            if (dl.N2 != N2Of(v.TxN2)) return $"{who}'s Data Link runs N2 = {Inv(dl.N2)}, not the N2 its MDL agreed";
        }
        return null;
    }

    /// <summary>
    /// A frame delivered to station <paramref name="st"/> when the MDL is
    /// coupled: B's own answer to an XID command when <see cref="PeerXid"/>
    /// says so; with demux routing an XID frame, or an FRMR rejecting one, to
    /// the MDL; null for the Data Link (the caller dispatches it there).
    /// </summary>
    private StepOutcome? RouteToMdl(SystemState s, Station st, Frame frame, string action, IReadOnlyList<Frame> newIncoming, int newBudget, int number)
    {
        if (_o.Mdl is not { } mc) return null;
        if (frame.Type == "XID" && st == Station.B && mc.PeerXid != PeerXid.Mdl)
            return PeerAnswer(s, frame, action, newIncoming, newBudget, number);
        if (mc.Routing != XidRouting.Demux || s.Mdl(st) is null) return null;
        if (frame.Type == "XID")
        {
            var fields = XidCode.Decode(frame.Nr ?? 0);
            var input = new MdlInput(frame.Command ? "XID_command_received" : "XID_response_received", frame.Pf, fields);
            return MdlStep(s, st, input, action, newIncoming, newBudget, number);
        }
        if (frame.Type == "FRMR" && frame.Data == XidCode.RejectData)
            return MdlStep(s, st, new MdlInput("FRMR_response_received", frame.Pf, XidFields.None, Rejected: true), action, newIncoming, newBudget, number);
        return null;
    }

    /// <summary>Station B answers an XID frame itself (<see cref="PeerXid"/>): FRMR rejecting it, DM F = 1, or nothing; a response draws nothing.</summary>
    private StepOutcome PeerAnswer(SystemState s, Frame frame, string action, IReadOnlyList<Frame> newIncoming, int newBudget, int number)
    {
        var kind = _o.Mdl!.PeerXid;
        var answer = !frame.Command ? null : kind switch
        {
            PeerXid.Frmr => new Frame("FRMR", Command: false, Pf: frame.Pf, Nr: null, Ns: null, Data: XidCode.RejectData),
            PeerXid.Dm => new Frame("DM", Command: false, Pf: true, Nr: null, Ns: null, Data: null),
            _ => null,
        };
        var outgoing = new List<Frame>(s.ToA);
        if (answer is not null) outgoing.Add(answer);
        var next = s with { ToB = newIncoming, ToA = outgoing, Budget = newBudget };
        var record = new StepRecord(number, "B", action + " (B answers XID itself)", PeerXidRule(frame, kind),
            answer is null ? Array.Empty<string>() : new[] { "frame " + answer.Render() }, SummaryOf(next, Station.A), SummaryOf(next, Station.B));
        return new StepOutcome(next, record, null);
    }

    /// <summary>The rule B's own XID answer reports as its transition (not a table row).</summary>
    public static string PeerXidRule(Frame frame, PeerXid kind) =>
        "peer-xid:" + (!frame.Command ? "response_ignored" : kind switch { PeerXid.Frmr => "frmr", PeerXid.Dm => "dm_f1", _ => "ignored" });

    /// <summary>
    /// As drawn (ax25spec#160): an XID frame handed to the Data Link never
    /// reaches the MDL (XidLost, property 3), whatever the Data Link then does
    /// with it (a catch-all, or no arm at all: figc4.4 has neither for XID).
    /// </summary>
    private StepOutcome XidToDataLink(Frame frame, Station st, StepOutcome o) =>
        _o.Mdl is not null && frame.Type == "XID" && MdlOn(MdlChecks.XidLost)
            ? o with { Violation = new Violation(Invariants.XidLost, st, $"XID frame lost: station {st}'s Data Link took it ({o.Record.Transition ?? "no arm"}), so its MDL never sees it (ax25spec#160)") }
            : o;

    /// <summary>
    /// After every step with the MDL coupled: a link that ends forgets what its
    /// last exchange left it running; then ModulusFixed (property 5) and
    /// SettingsFixed (property 6), each at A then B.
    /// </summary>
    private StepOutcome CoupledChecks(SystemState s, Move move, StepOutcome o)
    {
        var next = o.Next;
        var stations = s.StubPeer is null ? new[] { Station.A, Station.B } : new[] { Station.A };
        foreach (var x in stations)
        {
            if (next.Agreed(x) is not null && s.Machine(x).State != "Disconnected" && next.Machine(x).State == "Disconnected")
                next = x == Station.A ? next with { AgreedA = null } : next with { AgreedB = null };
        }
        o = o with { Next = next };
        if (o.Violation is not null) return o;
        if (MdlOn(MdlChecks.ModulusFixed))
        {
            foreach (var x in stations)
            {
                var pre = s.Machine(x);
                var post = next.Machine(x);
                var reestablish = x == move.Station && move.Kind is MoveKind.Deliver or MoveKind.Duplicate && s.Incoming(x)[0].Type is "SABM" or "SABME";
                if (IsDataState(pre.State) && IsDataState(post.State) && pre.Modulo != post.Modulo && !reestablish)
                    return o with { Violation = new Violation(Invariants.ModulusFixed, x, $"station {x}'s modulus went from {Inv(pre.Modulo)} to {Inv(post.Modulo)} while its link stayed up ({pre.State} to {post.State})") };
            }
        }
        // Agreement over the life of the link: once either end has completed an
        // exchange on it and neither MDL is still negotiating, while both are
        // up, their Data Links run the same modulus and reject mode, and each
        // runs a k and N2 within the limit its peer stated.
        if (MdlOn(MdlChecks.Agreement) && LinkDisagreement(next) is { } why)
            return o with { Violation = new Violation(Invariants.Agreement, move.Station, why) };
        if (MdlOn(MdlChecks.SettingsFixed))
        {
            foreach (var x in stations)
            {
                if (next.Agreed(x) is { } agreed && Settings(next.Machine(x)) is var now && now != agreed)
                    return o with { Violation = new Violation(Invariants.SettingsFixed, x, $"station {x}'s Data Link runs {now}, not the {agreed} its last exchange left it with") };
            }
        }
        return o;
    }

    /// <summary>
    /// Agreement over the life of the link (null when it holds or does not
    /// apply): some end has completed an exchange (a one-sided one counts: an
    /// initiator that gave up after its peer answered), both MDLs are at rest
    /// (Ready, nothing held, no request pending), both Data Links are up, and
    /// then they must run the same modulus and reject mode, and each a k and N2
    /// within the limit its peer last stated (the peer's receive view).
    /// </summary>
    private string? LinkDisagreement(SystemState s)
    {
        if (s.MdlA is not { } ma || s.MdlB is not { } mb) return null;
        if (s.AgreedA is null && s.AgreedB is null) return null;
        if (ma.State != "Ready" || mb.State != "Ready" || ma.HeldInputs.Count > 0 || mb.HeldInputs.Count > 0 || s.MdlPendA || s.MdlPendB) return null;
        if (!IsDataState(s.A.State) || !IsDataState(s.B.State)) return null;
        if (s.A.Modulo != s.B.Modulo || s.A.SrejEnabled != s.B.SrejEnabled)
            return $"the link is up after an exchange, but A runs {Settings(s.A)} and B runs {Settings(s.B)}";
        foreach (var (who, dl, peer) in new[] { ("A", s.A, mb), ("B", s.B, ma) })
        {
            if (dl.K > KOf(peer.Views.RxK)) return $"{who} runs k = {Inv(dl.K)}, above the limit its peer stated";
            if (dl.N2 > N2Of(peer.Views.RxN2)) return $"{who} runs N2 = {Inv(dl.N2)}, above the limit its peer stated";
        }
        return null;
    }
}
