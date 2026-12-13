using Packet.Sdl.Interpreter;

namespace Packet.Sdl.Explorer;

/// <summary>
/// Each table-driven station's Link Multiplexer between its Data Link and an
/// abstract physical layer (<see cref="ExplorerOptions.Lm"/>,
/// packet-net/ax25sdl#158 PR 4, docs/mdl-lm-policies.md "The Link
/// Multiplexer"), in place of the seize stub (pinned semantic 2). Every frame
/// the Data Link sends is an LM-DATA Request to its LM, its LM-SEIZE and
/// LM-RELEASE Requests go there too, the LM's LM-SEIZE Confirm is what the
/// station is owed, and every frame received reaches the Data Link through the
/// LM's Frame Received. TwoStation.tla reproduces every step of it.
/// </summary>
public sealed partial class Stepper
{
    /// <summary>The prefix the LM's table rows carry in <see cref="StepRecord.LmArms"/>, in the fired set and in TwoStation.tla's last.arms.</summary>
    public const string LmArmPrefix = "lm>";

    private static void ValidateLm(ExplorerOptions o)
    {
        if (o.Lm is not { } lc) return;
        if (lc.BusyAt.Any(c => c is not ('A' or 'B')))
            throw new ArgumentException("the physical layer's busy stations are A, B or AB", nameof(o));
        if (lc.BusyAt.Contains('B', StringComparison.Ordinal) && o.Peer != PeerKind.Tables)
            throw new ArgumentException("the v2.0 stub peer has no link multiplexer: a busy channel only at A", nameof(o));
    }

    /// <summary>Each table-driven station's LM, Idle, the channel free, with its clients: one Data Link (two at A in a two-link row) and the coupled MDL.</summary>
    private SystemState WithLm(SystemState s)
    {
        if (_o.Lm is not { } lc) return s;
        var mdl = _o.Mdl is null ? 0 : 1;
        LinkMultiplexer New(int dls) => new(_lmTables!, lc.Readings, lc.Phy == PhyKind.Immediate, lc.Checks, dls + mdl);
        return s with { LmA = New(lc.Link2 is null ? 1 : 2), LmB = s.StubPeer is null ? New(1) : null };
    }

    /// <summary>Every LM at rest (<see cref="LinkMultiplexer.AtRest"/>).</summary>
    private static bool LmRest(SystemState s) => (s.LmA is null || s.LmA.AtRest) && (s.LmB is null || s.LmB.AtRest);

    /// <summary>The quiescent-timeout rule's share: no LM has work waiting on a move (Seize Pending, Seized, a grant owed).</summary>
    private static bool LmQuiet(SystemState s) =>
        (s.LmA is null || (s.LmA.State == "Idle" && !s.LmA.PhAsked)) && (s.LmB is null || (s.LmB.State == "Idle" && !s.LmB.PhAsked));

    /// <summary>The station's link layer timing is suspended (PH-BUSY Indication): no timer of its expires.</summary>
    private static bool LmSuspends(SystemState s, Station st) => s.Lm(st) is { Suspended: true };

    /// <summary>The LM moves enabled at the station, in move order.</summary>
    private void LmMoves(SystemState s, Station st, List<Move> moves)
    {
        if (s.Lm(st) is not { } lm) return;
        if (lm.State == "Seized" && lm.Current.Count == 0) moves.Add(new Move(MoveKind.LmRelease, st));
        if (lm.PhAsked && lm.Busy != 1) moves.Add(new Move(MoveKind.PhGrant, st));
        if (_o.Lm!.Busy(st) && lm.Busy == 0) moves.Add(new Move(MoveKind.PhBusy, st));
        if (lm.Busy == 1) moves.Add(new Move(MoveKind.PhQuiet, st));
    }

    /// <summary>
    /// Hand <paramref name="inputs"/> (the Data Link's primitives, in order) to a
    /// clone of the station's LM and run it: the frames it puts on the air, the
    /// confirm it owes, its rows, and its check or error as a violation.
    /// </summary>
    private static (LinkMultiplexer Lm, LmRunResult Run, Violation? Violation) LmRun(LinkMultiplexer lm0, Station st, IReadOnlyList<LmPrim> inputs, Action<LinkMultiplexer>? before = null)
    {
        var lm = lm0.Clone();
        before?.Invoke(lm);
        foreach (var p in inputs)
        {
            if (p.Kind == "LM_DATA_request") lm.Fifo[p.Client].Add(p.Frame!);
            if (p.Kind == "LM_SEIZE_request") lm.Asked |= 1 << p.Client;
        }
        var run = lm.Run(inputs);
        Violation? v = run.Error is { } err
            ? new Violation(Invariants.MachineError, st, $"Link Multiplexer at station {st}: {err}")
            : run.Violation is { } lv ? new Violation(lv.Kind, st, lv.Message) : null;
        return (lm, run, v);
    }

    private static List<string> LmArmsOf(LmRunResult run) => run.Arms.Select(a => LmArmPrefix + a).ToList();

    private static string LmEffect(LmRunResult run) =>
        "lm " + string.Join(", ", run.Arms) + (run.Owed != 0 ? "; LM-SEIZE Confirm to " + string.Join(", ",
            Enumerable.Range(1, LinkMultiplexer.Clients - 1).Where(run.OwedTo).Select(ClientName)) : "");

    private static string ClientName(int c) => c switch
    {
        LinkMultiplexer.Dl1 => "the Data Link",
        LinkMultiplexer.Dl2 => "the second link's Data Link",
        _ => "the MDL",
    };

    /// <summary>The LM client the station's Data Link is in this view: station A's is its link's (<see cref="SystemState.LmLink"/>), any other station has one.</summary>
    private static int DlClient(SystemState s, Station st) => st == Station.A ? s.LmLink : LinkMultiplexer.Dl1;

    /// <summary>The frames of an LM run that go on this link's channel out of the station: its Data Link's and its MDL's, in order.</summary>
    private static IEnumerable<Frame> OwnOut(SystemState s, Station st, LmRunResult run) =>
        run.Out.Where(o => o.Client == DlClient(s, st) || o.Client == LinkMultiplexer.Mdl).Select(o => o.Frame);

    /// <summary>
    /// Station A of a two-link row: what an LM run gave the other link's Data
    /// Link (its frames, a confirm) goes into the spill, which
    /// <see cref="Compose"/> hands to that link after the step.
    /// </summary>
    private static SystemState WithSpill(SystemState next, Station st, LmRunResult run)
    {
        if (st != Station.A) return next;
        var other = next.LmLink == LinkMultiplexer.Dl1 ? LinkMultiplexer.Dl2 : LinkMultiplexer.Dl1;
        var frames = run.Out.Where(o => o.Client == other).Select(o => o.Frame).ToList();
        var owed = run.OwedTo(other);
        if (frames.Count == 0 && !owed) return next;
        return next with { SpillFrames = next.SpillFrames.Concat(frames).ToList(), SpillOwed = next.SpillOwed || owed };
    }

    /// <summary>One move of the station's LM or physical layer: <paramref name="input"/> to the LM, after <paramref name="before"/>.</summary>
    private StepOutcome LmMove(SystemState s, Station st, LmPrim input, Action<LinkMultiplexer> before, string action, int number)
    {
        var (lm, run, v) = LmRun(s.Lm(st)!, st, new[] { input }, before);
        v ??= MdlConfirmed(s.Mdl(st), st, run);
        var outgoing = new List<Frame>(s.Outgoing(st));
        outgoing.AddRange(OwnOut(s, st, run));
        var owed = s.SeizeOwed(st) || run.OwedTo(DlClient(s, st));
        var next = WithSpill(st == Station.A
            ? s with { LmA = lm, ToB = outgoing, SeizeOwedA = owed }
            : s with { LmB = lm, ToA = outgoing, SeizeOwedB = owed }, st, run);
        var effects = new List<string> { LmEffect(run) };
        effects.AddRange(run.Out.Select(o => "frame " + o.Frame.Render() + (o.Client == DlClient(s, st) || o.Client == LinkMultiplexer.Mdl ? "" : " (the other link)")));
        var record = new StepRecord(number, st.ToString(), action, run.Arms.Count == 0 ? null : LmArmPrefix + run.Arms[0], effects,
            SummaryOf(next, Station.A), SummaryOf(next, Station.B))
        {
            LmArms = LmArmsOf(run),
        };
        return new StepOutcome(next, record, v);
    }

    /// <summary>
    /// A frame reaching a station with an LM goes through it first: PH-DATA
    /// Indication, Frame Received, LM-DATA Indication (Note 1) to the Data Link
    /// (or the MDL, under the XID demux). Null when the station has no LM;
    /// else the state with the LM moved, its rows, and a stop outcome if the
    /// LM failed or passed nothing up.
    /// </summary>
    private static (SystemState Next, IReadOnlyList<string> Arms, Violation? Stop)? LmReceive(SystemState s, Station st, Frame frame)
    {
        if (s.Lm(st) is not { } lm0) return null;
        var (lm, run, v) = LmRun(lm0, st, new[] { new LmPrim("PH_DATA_indication", frame) });
        if (v is null && !run.Rx)
            v = new Violation(Invariants.MachineError, st, $"Link Multiplexer at station {st} passed the received {frame.Render()} to nobody");
        var next = st == Station.A ? s with { LmA = lm } : s with { LmB = lm };
        return (next, LmArmsOf(run), v);
    }
}
