using System.Globalization;
using System.Text;
using Packet.Sdl.Interpreter;

namespace Packet.Sdl.Explorer;

/// <summary>A move of the MDL pair, in the order both checkers try them.</summary>
public enum MdlMoveKind
{
    /// <summary>Deliver the head frame of the channel into the station.</summary>
    Deliver,
    /// <summary>Drop the head frame of the channel into the station.</summary>
    Drop,
    /// <summary>Deliver the head frame and leave a copy at the head.</summary>
    Duplicate,
    /// <summary>The station's layer 3 issues MDL-NEGOTIATE Request.</summary>
    Request,
    /// <summary>The harness hands the station its injected frame.</summary>
    Inject,
    /// <summary>TM201 expires at the station (only once nothing is in flight: the quiescent-timeout rule).</summary>
    Tm201,
}

public readonly record struct MdlMove(MdlMoveKind Kind, Station Station)
{
    public override string ToString() => $"{Kind} {Station}";

    /// <summary>The move's name as MdlTwoStation.tla records it in <c>last.move</c>.</summary>
    public string Name => Kind switch
    {
        MdlMoveKind.Deliver => "deliver",
        MdlMoveKind.Drop => "drop",
        MdlMoveKind.Duplicate => "duplicate",
        MdlMoveKind.Request => "request",
        MdlMoveKind.Inject => "inject",
        _ => "TM201-expiry",
    };
}

/// <summary>A check that fired: its kind (an <see cref="MdlChecks"/> name, MachineError or UndrawnInput), where, and why.</summary>
public sealed record MdlViolation(string Kind, Station? Station, string Message);

/// <summary>One step of an MDL counterexample.</summary>
/// <param name="Transition">What the step's own input did: a transition id, "save", "undrawn" (or "undrawn-ignored"), or null for a drop.</param>
public sealed record MdlStepRecord(int Number, MdlMove Move, string? Input, string? Transition, IReadOnlyList<string> Effects, string SummaryA, string SummaryB)
{
    public string Render()
    {
        var sb = new StringBuilder();
        sb.Append(Number.ToString(CultureInfo.InvariantCulture).PadLeft(3)).Append(". [").Append(Move.Station).Append("] ").Append(Move.Name);
        if (Input is not null) sb.Append(' ').Append(Input);
        if (Transition is not null) sb.Append("\n       transition: ").Append(Transition);
        if (Effects.Count > 0) sb.Append("\n       effects: ").Append(string.Join("; ", Effects));
        sb.Append("\n       A: ").Append(SummaryA).Append("\n       B: ").Append(SummaryB);
        return sb.ToString();
    }
}

/// <summary>The result of one MDL exploration.</summary>
/// <param name="Kind">"clean", "bound" (the state cap was hit), or the violation's kind.</param>
public sealed record MdlResult(string Kind, MdlViolation? Violation, IReadOnlyList<MdlStepRecord> Trace, int States, bool StateBoundHit, IReadOnlySet<string> Fired)
{
    public string Render()
    {
        var sb = new StringBuilder();
        sb.Append(Kind switch
        {
            "clean" => "NO VIOLATION: the bounded space was explored exhaustively",
            "bound" => "BOUND HIT: the visited-state cap was reached",
            _ => "VIOLATION: " + Kind + (Violation?.Station is { } s ? " at station " + s : "") + "\n" + Violation?.Message,
        });
        sb.Append("\nstates explored: ").Append(States.ToString(CultureInfo.InvariantCulture));
        if (Trace.Count > 0)
        {
            sb.Append("\ncounterexample (").Append(Trace.Count.ToString(CultureInfo.InvariantCulture)).Append(" steps):");
            foreach (var t in Trace) sb.Append('\n').Append(t.Render());
        }
        return sb.ToString();
    }
}

/// <summary>The composed state of the MDL pair (MdlTwoStation.tla's <c>sys</c>).</summary>
public sealed class MdlState
{
    public required ManagementDataLinkMachine A { get; init; }
    public required ManagementDataLinkMachine B { get; init; }
    /// <summary>Frames in flight to A, head first.</summary>
    public required List<XidFrame> ToA { get; init; }
    /// <summary>Frames in flight to B, head first.</summary>
    public required List<XidFrame> ToB { get; init; }
    public int Budget { get; set; }
    public int ReqA { get; set; }
    public int ReqB { get; set; }
    public bool InjA { get; set; }
    public bool InjB { get; set; }
    /// <summary>Retransmissions A has sent in its current Negotiating episode.</summary>
    public int TriesA { get; set; }
    public int TriesB { get; set; }
    /// <summary>TM201 expiries A has consumed in its current Negotiating episode.</summary>
    public int ExpA { get; set; }
    public int ExpB { get; set; }
    /// <summary>A's layer 3 has a consumed MDL-NEGOTIATE Request not yet answered by a Confirm or an MDL-ERROR.</summary>
    public bool PendA { get; set; }
    public bool PendB { get; set; }

    public ManagementDataLinkMachine M(Station s) => s == Station.A ? A : B;
    public List<XidFrame> To(Station s) => s == Station.A ? ToA : ToB;
    public int Req(Station s) => s == Station.A ? ReqA : ReqB;
    public bool Inj(Station s) => s == Station.A ? InjA : InjB;
    public int Tries(Station s) => s == Station.A ? TriesA : TriesB;
    public int Exp(Station s) => s == Station.A ? ExpA : ExpB;

    public MdlState Clone() => new()
    {
        A = A.Clone(), B = B.Clone(), ToA = new List<XidFrame>(ToA), ToB = new List<XidFrame>(ToB),
        Budget = Budget, ReqA = ReqA, ReqB = ReqB, InjA = InjA, InjB = InjB, TriesA = TriesA, TriesB = TriesB,
        ExpA = ExpA, ExpB = ExpB, PendA = PendA, PendB = PendB,
    };

    public string Fingerprint()
    {
        var sb = new StringBuilder();
        sb.Append(A.Fingerprint()).Append('#').Append(B.Fingerprint()).Append('#');
        foreach (var f in ToA) sb.Append(f.Render()).Append(';');
        sb.Append('#');
        foreach (var f in ToB) sb.Append(f.Render()).Append(';');
        sb.Append(CultureInfo.InvariantCulture, $"#{Budget},{ReqA},{ReqB},{InjA},{InjB},{TriesA},{TriesB},{ExpA},{ExpB},{PendA},{PendB}");
        return sb.ToString();
    }

    /// <summary>At rest: both Ready, nothing in flight, nothing held, and every consumed request answered (a Confirm or an MDL-ERROR).</summary>
    public bool AtRest => A.State == "Ready" && B.State == "Ready" && ToA.Count == 0 && ToB.Count == 0 && A.HeldInputs.Count == 0 && B.HeldInputs.Count == 0
        && !PendA && !PendB;

    public string Summary(Station s)
    {
        var m = M(s);
        return $"{m.State} pend={(s == Station.A ? PendA : PendB)} rc={m.Rc.ToString(CultureInfo.InvariantCulture)} av={m.Av.ToString(CultureInfo.InvariantCulture)} ac={m.Ac.ToString(CultureInfo.InvariantCulture)} tm201={m.Tm201} [{m.Views.Render()}] held={m.HeldInputs.Count.ToString(CultureInfo.InvariantCulture)} in-flight-to={To(s).Count.ToString(CultureInfo.InvariantCulture)}";
    }
}

/// <summary>
/// Breadth-first exploration of the MDL pair (docs/explorer.md, "Management
/// Data Link against itself"). Every check is per step except Deadlock, which
/// is read off the explored graph once the search is complete.
/// MdlTwoStation.tla reproduces it move for move.
/// </summary>
public static class MdlExplorer
{
    private const string Ready = "Ready";

    public static MdlResult Run(MdlOptions o, TableSet? tables = null)
    {
        ArgumentNullException.ThrowIfNull(o);
        tables ??= TableLoader.Load(o.TablesDir, "management_data_link");
        var seeds = Seeds(o, tables);
        if (seeds.Count == 0)
            throw new ArgumentException("no initial state: under ax25spec#157's ordering (reading 8) a station that can do selective reject-reject must be able to do selective reject; allow it with AllowUnordered (--allow-unordered) or read #157 as drawn");
        var parent = new List<(int Parent, MdlMove Move)>();
        var terminal = new List<bool>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var frontier = new Queue<(int Index, MdlState State)>();
        var fired = new HashSet<string>(StringComparer.Ordinal);
        var stateBound = false;
        foreach (var seed in seeds)
        {
            if (index.ContainsKey(seed.Fingerprint())) continue;
            index[seed.Fingerprint()] = parent.Count;
            frontier.Enqueue((parent.Count, seed));
            parent.Add((-1, default));
            terminal.Add(false);
        }

        while (frontier.Count > 0 && !stateBound)
        {
            var (idx, state) = frontier.Dequeue();
            var moves = EnabledMoves(o, state);
            terminal[idx] = moves.Count == 0 && !state.AtRest;
            foreach (var move in moves)
            {
                var (next, _, violation, arms) = Apply(o, state, move);
                fired.UnionWith(arms);
                if (violation is not null)
                {
                    return new MdlResult(violation.Kind, violation, Replay(o, seeds, parent, idx, move, index), parent.Count, false, fired);
                }
                var fp = next.Fingerprint();
                if (index.ContainsKey(fp)) continue;
                index[fp] = parent.Count;
                parent.Add((idx, move));
                terminal.Add(false);
                frontier.Enqueue((parent.Count - 1, next));
                if (parent.Count >= o.MaxStates)
                {
                    stateBound = true;
                    break;
                }
            }
        }

        if (o.Checks.HasFlag(MdlChecks.Deadlock))
        {
            for (var i = 0; i < terminal.Count; i++)
            {
                if (!terminal[i]) continue;
                var trace = ReplayTo(o, seeds, parent, i, index);
                return new MdlResult("Deadlock", new MdlViolation("Deadlock", null, "deadlock: no move is enabled and the pair is not at rest (both Ready, nothing in flight, nothing held, every request answered)"), trace, parent.Count, stateBound, fired);
            }
        }
        return new MdlResult(stateBound ? "bound" : "clean", null, Array.Empty<MdlStepRecord>(), parent.Count, stateBound, fired);
    }

    // ─── Seeds ────────────────────────────────────────────────────────

    /// <summary>
    /// Every initial state: each station's capabilities over their domains, A's
    /// varying slowest. Under ax25spec#157's ordering (<see cref="MdlReadings.RejectOrdered"/>)
    /// a station that can do selective reject-reject can do selective reject, so
    /// capabilities that say otherwise are not seeded.
    /// </summary>
    public static List<MdlState> Seeds(MdlOptions o, TableSet tables)
    {
        var current = o.Current == "v20" ? MdlViews.Version20 : MdlViews.Version22;
        var seeds = new List<MdlState>();
        bool Ordered(IReadOnlyDictionary<string, bool> c) => !o.Readings.RejectOrdered || o.AllowUnordered || !c["SREJ_or_REJ_acceptable"] || c["SREJ_acceptable"];
        foreach (var capsA in CapCombos(o, Station.A).Where(Ordered))
            foreach (var capsB in CapCombos(o, Station.B).Where(Ordered))
                seeds.Add(new MdlState
                {
                    A = new ManagementDataLinkMachine(tables, MdlValues.Own("A", o.LowLimitAt.Contains('A')), capsA, current, o.Nm201, o.Readings),
                    B = new ManagementDataLinkMachine(tables, MdlValues.Own("B", o.LowLimitAt.Contains('B')), capsB, current, o.Nm201, o.Readings),
                    ToA = new List<XidFrame>(),
                    ToB = new List<XidFrame>(),
                    Budget = o.Budget,
                    ReqA = o.RequestsA,
                    ReqB = o.RequestsB,
                });
        return seeds;
    }

    private static IEnumerable<IReadOnlyDictionary<string, bool>> CapCombos(MdlOptions o, Station s)
    {
        IEnumerable<Dictionary<string, bool>> acc = [new Dictionary<string, bool>(StringComparer.Ordinal)];
        foreach (var atom in ManagementDataLinkMachine.CapabilityAtoms)
        {
            var dom = o.Domain(s, atom);
            acc = acc.SelectMany(d => dom.Select(v => new Dictionary<string, bool>(d, StringComparer.Ordinal) { [atom] = v })).ToList();
        }
        return acc;
    }

    // ─── Moves ────────────────────────────────────────────────────────

    public static List<MdlMove> EnabledMoves(MdlOptions o, MdlState s)
    {
        var moves = new List<MdlMove>();
        foreach (var st in new[] { Station.A, Station.B })
        {
            var ch = s.To(st);
            if (ch.Count > 0)
            {
                moves.Add(new MdlMove(MdlMoveKind.Deliver, st));
                if (s.Budget > 0 && o.Faults.HasFlag(MdlFaults.Drop)) moves.Add(new MdlMove(MdlMoveKind.Drop, st));
                if (s.Budget > 0 && o.Faults.HasFlag(MdlFaults.Duplicate)) moves.Add(new MdlMove(MdlMoveKind.Duplicate, st));
            }
            if (s.Req(st) > 0) moves.Add(new MdlMove(MdlMoveKind.Request, st));
            // An FRMR that rejects an XID answers an XID command, so it reaches only a station that is negotiating.
            if (o.Inject != MdlInject.None && o.InjectAt == st.ToString() && !s.Inj(st) && (o.Inject != MdlInject.FrmrXid || s.M(st).State == "Negotiating"))
                moves.Add(new MdlMove(MdlMoveKind.Inject, st));
        }
        // The quiescent-timeout rule (docs/explorer.md): a timer expires only once nothing is in flight.
        if (s.ToA.Count == 0 && s.ToB.Count == 0)
            foreach (var st in new[] { Station.A, Station.B })
                if (s.M(st).Tm201 == TimerStatus.Running) moves.Add(new MdlMove(MdlMoveKind.Tm201, st));
        return moves;
    }

    /// <summary>The input a delivered frame raises, with the bit fields swapped when the two ends' octet orders differ (ax25spec#213).</summary>
    public static MdlInput FrameInput(MdlOptions o, XidFrame f)
    {
        var input = MdlInput.FromFrame(f);
        if (!o.OctetSwap || input.Fields is null) return input;
        var fl = input.Fields;
        var cop = fl.Cop switch { "full" => "half", "half" => "full", _ => "" };
        var of = fl.Of.Present ? fl.Of with { Mod128 = !fl.Of.Mod128 } : fl.Of;
        return input with { Fields = fl with { Cop = cop, Of = of } };
    }

    public static MdlInput InjectedInput(MdlInject form) => form switch
    {
        MdlInject.FrmrXid => new MdlInput("FRMR_response_received", false, XidFields.None, true),
        MdlInject.FrmrOther => new MdlInput("FRMR_response_received", false, XidFields.None, false),
        MdlInject.XidP0 => new MdlInput("XID_command_received", false, XidFields.None),
        _ => new MdlInput("XID_response_received", true, XidFields.None),
    };

    /// <summary>Apply one move: the next state, the step record, the first check that fired (or null) and the table rows run.</summary>
    public static (MdlState Next, MdlStepRecord Record, MdlViolation? Violation, IReadOnlyList<string> Arms) Apply(MdlOptions o, MdlState s0, MdlMove move, int number = 0)
    {
        var s = s0.Clone();
        var st = move.Station;
        MdlInput? input = null;
        switch (move.Kind)
        {
            case MdlMoveKind.Deliver:
                input = FrameInput(o, s.To(st)[0]);
                s.To(st).RemoveAt(0);
                break;
            case MdlMoveKind.Drop:
                s.To(st).RemoveAt(0);
                s.Budget--;
                break;
            case MdlMoveKind.Duplicate:
                input = FrameInput(o, s.To(st)[0]);
                s.Budget--;
                break;
            case MdlMoveKind.Request:
                if (st == Station.A) s.ReqA--; else s.ReqB--;
                input = new MdlInput("MDL_NEGOTIATE_request");
                break;
            case MdlMoveKind.Inject:
                if (st == Station.A) s.InjA = true; else s.InjB = true;
                input = InjectedInput(o.Inject);
                break;
            default:
                input = new MdlInput("TM201_expiry");
                break;
        }

        var effects = new List<string>();
        var arms = new List<string>();
        string? tid = null;
        MdlViolation? violation = null;
        if (input is not null)
        {
            (tid, violation) = Process(o, s, st, input, effects, arms);
            // After a transition, each held input the new state does not save is consumed
            // next, as a fresh one, until the state saves every input still held.
            var moved = tid is not null && tid != TableMachine<MdlInput>.SaveTransitionId && !tid.StartsWith("undrawn", StringComparison.Ordinal);
            while (moved && violation is null && s.M(st).TakeReleasable() is { } released)
                violation = Process(o, s, st, released, effects, arms).Violation;
        }
        var record = new MdlStepRecord(number, move, input?.Render(), tid, effects, s.Summary(Station.A), s.Summary(Station.B));
        return (s, record, violation, arms);
    }

    /// <summary>
    /// One input at station <paramref name="st"/>: saved, undrawn, or one
    /// transition, with that transition's checks in a fixed order (the first
    /// that fires is the step's violation).
    /// </summary>
    private static (string? Tid, MdlViolation? Violation) Process(MdlOptions o, MdlState s, Station st, MdlInput input, List<string> effects, List<string> arms)
    {
        var m = s.M(st);
        var peer = st == Station.A ? Station.B : Station.A;
        if (m.IsSavedHere(input.Event))
        {
            m.Dispatch(input);
            return (TableMachine<MdlInput>.SaveTransitionId, null);
        }
        if (!m.HandlesHere(input.Event))
        {
            if (!o.UndrawnIgnore)
                return ("undrawn", new MdlViolation("UndrawnInput", st, $"undrawn input: {m.State} has no arm for {input.Event} and does not save it (ax25spec#133)"));
            try { m.Ignore(input); }
            catch (InvalidOperationException ex) { return ("undrawn-ignored", new MdlViolation("MachineError", st, ex.Message)); }
            if (o.Checks.HasFlag(MdlChecks.XidLost) && input.Event is "XID_command_received" or "XID_response_received")
                return ("undrawn-ignored", new MdlViolation("XidLost", st, $"XID frame lost: {m.State} has no arm for {input.Event}, and it was ignored"));
            return ("undrawn-ignored", null);
        }

        var before = m.Views;
        MdlStep step;
        try { step = m.Dispatch(input); }
        catch (InvalidOperationException ex) { return (null, new MdlViolation("MachineError", st, ex.Message)); }
        arms.Add(step.FromState + "/" + step.TransitionId);
        arms.AddRange(step.Paths);
        foreach (var e in step.Effects)
        {
            effects.Add(e.Render());
            if (e is XidFrameEffect x) s.To(peer).Add(x.Frame);
        }

        // Ghost bookkeeping: the episode's retransmissions and TM201 expiries, and whether
        // layer 3's request still waits for its answer.
        var opens = input.Event == "MDL_NEGOTIATE_request";
        var tries = (opens ? 0 : s.Tries(st)) + step.Effects.OfType<XidFrameEffect>().Count(x => x.Retransmission);
        var exp = (opens ? 0 : s.Exp(st)) + (input.Event == "TM201_expiry" ? 1 : 0);
        var answered = step.Effects.OfType<UpperEffect>().Any(u => u.Primitive == "MDL_NEGOTIATE_confirm" || u.Primitive.StartsWith("MDL_ERROR_indicate_", StringComparison.Ordinal));
        var pend = opens || (!answered && (st == Station.A ? s.PendA : s.PendB));
        if (st == Station.A) { s.TriesA = tries; s.ExpA = exp; s.PendA = pend; }
        else { s.TriesB = tries; s.ExpB = exp; s.PendB = pend; }

        if (o.Checks.HasFlag(MdlChecks.NoMdlError) && step.Effects.OfType<UpperEffect>().FirstOrDefault(u => u.Primitive.StartsWith("MDL_ERROR_indicate_", StringComparison.Ordinal)) is { } err)
            return (step.TransitionId, new MdlViolation("NoMdlError", st, $"{err.Primitive} on {input.Event} in {step.FromState}"));

        if (o.Checks.HasFlag(MdlChecks.Termination) && tries > o.Nm201)
            return (step.TransitionId, new MdlViolation("Termination", st, $"{tries.ToString(CultureInfo.InvariantCulture)} retransmissions in one Negotiating episode, more than NM201 = {o.Nm201.ToString(CultureInfo.InvariantCulture)}"));
        if (o.Checks.HasFlag(MdlChecks.Termination) && exp > o.Nm201 + 1)
            return (step.TransitionId, new MdlViolation("Termination", st, $"{exp.ToString(CultureInfo.InvariantCulture)} TM201 expiries in one Negotiating episode, more than NM201 + 1 = {(o.Nm201 + 1).ToString(CultureInfo.InvariantCulture)}: the episode does not return to Ready"));

        if (o.Checks.HasFlag(MdlChecks.Agreement) && step.Refused.FirstOrDefault(p => m.Views.Tx(p) != MdlValues.Default) is { } kept)
            return (step.TransitionId, new MdlViolation("Agreement", st, $"{st} refused the {kept} its peer stated, but its {kept} is {m.Views.Tx(kept).ToString(CultureInfo.InvariantCulture)}, not the default"));
        if (o.Checks.HasFlag(MdlChecks.Agreement) && step.Effects.OfType<UpperEffect>().Any(u => u.Primitive == "MDL_NEGOTIATE_confirm")
            && Disagreement(m.Views, s.M(peer).Views) is { } why)
            return (step.TransitionId, new MdlViolation("Agreement", st, $"MDL-NEGOTIATE Confirm at {st}, but {why} ({st}: {m.Views.Render()}; {peer}: {s.M(peer).Views.Render()})"));

        if (o.Checks.HasFlag(MdlChecks.LesserOf) && step.Effects.OfType<UpperEffect>().Any(u => u.Primitive == "MDL_NEGOTIATE_confirm")
            && NotLesser(m.Caps, s.M(peer).Caps, m.Views) is { } lesser)
            return (step.TransitionId, new MdlViolation("LesserOf", st, $"MDL-NEGOTIATE Confirm at {st}, but {lesser} ({st}: {m.Views.Render()})"));

        if (o.Checks.HasFlag(MdlChecks.KeepUnasked) && input.Fields is { } fl && input.Event is "XID_command_received" or "XID_response_received"
            && Unasked(fl, before, m.Views) is { } changed)
            return (step.TransitionId, new MdlViolation("KeepUnasked", st, $"{changed} changed on {input.Event}, which carries no field for it"));

        if (o.Checks.HasFlag(MdlChecks.ThirdRejectMode) && m.Views.Reject == "srej/rej" && before.Reject != "srej/rej")
            return (step.TransitionId, new MdlViolation("ThirdRejectMode", st, "selective reject-reject selected (figc5.4); the Data Link has no such mode (ax25spec#157)"));

        return (step.TransitionId, null);
    }

    /// <summary>
    /// Where two stations' views fail to agree; null when they agree. Duplex,
    /// modulus and reject mode must be equal; for N1, k, N2 and T1 each end's
    /// transmit value must be within the limit the other end stated (6.3.2's
    /// notification rule; docs/mdl-lm-policies.md).
    /// </summary>
    public static string? Disagreement(MdlViews x, MdlViews y)
    {
        if (x.Duplex != y.Duplex) return "duplex differs";
        if (x.Modulo != y.Modulo) return "modulus differs";
        if (x.Reject != y.Reject) return "reject mode differs";
        foreach (var p in new[] { "N1", "k", "N2", "T1" })
            if (x.Tx(p) > y.Rx(p) || y.Tx(p) > x.Rx(p)) return p + " exceeds the limit the other end stated";
        return null;
    }

    /// <summary>
    /// 6.3.2's "lesser of" at the initiator's Confirm (ax25sdl#165): for each
    /// field the initiator <paramref name="a"/> asked about, the value it settled
    /// on is the best both stations can do, by the ordering selective
    /// reject-reject, selective reject, implicit reject; null when it is.
    /// </summary>
    public static string? NotLesser(IReadOnlyDictionary<string, bool> a, IReadOnlyDictionary<string, bool> b, MdlViews v)
    {
        bool Both(string atom) => a[atom] && b[atom];
        if (a["COP_negotiation_requested"] && v.Duplex != (Both("full_duplex_acceptable") ? "full" : "half")) return "the duplex is not the lesser of the two stations' capabilities";
        if (a["OF_negotiation_requested"] && v.Modulo != (Both("modulo_128_acceptable") ? 128 : 8)) return "the modulus is not the lesser of the two stations' capabilities";
        var best = Both("SREJ_or_REJ_acceptable") ? "srej/rej" : Both("SREJ_acceptable") ? "srej" : "implicit";
        if (a["OF_negotiation_requested"] && v.Reject != best) return $"the reject mode is {v.Reject}, where both stations can do {best}";
        return null;
    }

    /// <summary>A value whose field <paramref name="f"/> lacks that changed from <paramref name="b"/> to <paramref name="a"/>; null when none did.</summary>
    public static string? Unasked(XidFields f, MdlViews b, MdlViews a)
    {
        if (f.Cop.Length == 0 && a.Duplex != b.Duplex) return "duplex";
        if (!f.Of.Present && (a.Modulo != b.Modulo || a.Reject != b.Reject)) return "modulus or reject mode";
        if (f.N1 == 0 && (a.TxN1 != b.TxN1 || a.RxN1 != b.RxN1)) return "N1";
        if (f.K == 0 && (a.TxK != b.TxK || a.RxK != b.RxK)) return "k";
        if (f.N2 == 0 && (a.TxN2 != b.TxN2 || a.RxN2 != b.RxN2)) return "N2";
        if (f.T1 == 0 && (a.TxT1 != b.TxT1 || a.RxT1 != b.RxT1)) return "T1";
        return null;
    }

    // ─── Traces ───────────────────────────────────────────────────────

    private static List<MdlMove> PathTo(List<(int Parent, MdlMove Move)> parent, int idx)
    {
        var path = new List<MdlMove>();
        for (var i = idx; parent[i].Parent >= 0; i = parent[i].Parent) path.Add(parent[i].Move);
        path.Reverse();
        return path;
    }

    private static int Root(List<(int Parent, MdlMove Move)> parent, int idx)
    {
        var i = idx;
        while (parent[i].Parent >= 0) i = parent[i].Parent;
        return i;
    }

    private static List<MdlStepRecord> ReplayTo(MdlOptions o, List<MdlState> seeds, List<(int Parent, MdlMove Move)> parent, int idx, Dictionary<string, int> index)
    {
        var root = Root(parent, idx);
        var state = seeds.First(sd => index[sd.Fingerprint()] == root);
        var trace = new List<MdlStepRecord>();
        var n = 1;
        foreach (var move in PathTo(parent, idx))
        {
            var (next, record, _, _) = Apply(o, state, move, n++);
            trace.Add(record);
            state = next;
        }
        return trace;
    }

    private static List<MdlStepRecord> Replay(MdlOptions o, List<MdlState> seeds, List<(int Parent, MdlMove Move)> parent, int idx, MdlMove last, Dictionary<string, int> index)
    {
        var trace = ReplayTo(o, seeds, parent, idx, index);
        var root = Root(parent, idx);
        var state = seeds.First(sd => index[sd.Fingerprint()] == root);
        foreach (var move in PathTo(parent, idx)) state = Apply(o, state, move).Next;
        trace.Add(Apply(o, state, last, trace.Count + 1).Record);
        return trace;
    }
}
