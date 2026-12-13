namespace Packet.Sdl.Explorer;

/// <summary>
/// Two links at station A (<see cref="LmCoupling.Link2"/>, packet-net/ax25sdl#158
/// PR 5, docs/mdl-lm-policies.md "Two clients"): station A's two Data Links,
/// each linked to its own single-Data-Link peer (B, and C), arbitrated by A's
/// one Link Multiplexer over its one physical layer. The state is the first
/// link's <see cref="SystemState"/>, which holds A's LM, with the second
/// link's in <see cref="SystemState.Link2"/>; each link's moves are its own
/// stepper's on a view of it with A's LM in place, and what A's LM gave the
/// other link's Data Link (frames, a confirm) is handed to that link after the
/// step. TwoStation.tla composes the two links the same way, move for move.
/// </summary>
public sealed partial class Stepper
{
    private static void ValidateLink2(ExplorerOptions o)
    {
        if (o.Lm?.Link2 is not { } l2) return;
        if (l2.FramesAc < 0 || l2.FramesCa < 0) throw new ArgumentException("the second link's frame counts must be non-negative", nameof(o));
        if (o.Peer != PeerKind.Tables || o.Mdl is not null || o.Seed == SeedKind.AwaitingV22Connection || o.DataAfterConfirm
            || o.AcceptGiveUp || o.FrameErrors != FrameErrors.None || o.Inject != FlowControlAt.None || o.UnitData != FlowControlAt.None
            || o.LocalBusy != FlowControlAt.None || o.FlowControl != FlowControlAt.None || o.Reconnect != ReconnectBy.None
            || o.Abandon != ReleaseBy.None || o.Release != ReleaseBy.None || o.T3 || o.Lm.BusyAt.Contains('B', StringComparison.Ordinal))
            throw new ArgumentException("a second link is for the table-driven peer on the connected or disconnected seed, with data, faults, k and the LM's own options only", nameof(o));
        if (o.Seed == SeedKind.Disconnected && l2.FramesCa > 0)
            throw new ArgumentException("the Disconnected seed supports A-to-C data only on the second link", nameof(o));
    }

    /// <summary>The second link as its own stepper sees it: its record with station A's LM and the shared fault budget put in.</summary>
    private static SystemState View2(SystemState s) => s.Link2! with { LmA = s.LmA, Budget = s.Budget, LmLink = LinkMultiplexer.Dl2 };

    /// <summary>After a step of the first link: what A's LM gave the second link's Data Link goes to it.</summary>
    private static SystemState AfterFirst(SystemState next)
    {
        if (next.SpillFrames.Count == 0 && !next.SpillOwed) return next;
        var l2 = next.Link2!;
        return next with
        {
            Link2 = l2 with { ToB = l2.ToB.Concat(next.SpillFrames).ToList(), SeizeOwedA = l2.SeizeOwedA || next.SpillOwed },
            SpillFrames = Array.Empty<Frame>(),
            SpillOwed = false,
        };
    }

    /// <summary>After a step of the second link (on <see cref="View2"/>): A's LM and the budget back into the first link's record, what A's LM gave the first link's Data Link to it, the rest stored as the second link.</summary>
    private static SystemState AfterSecond(SystemState s, SystemState v)
    {
        var toB = v.SpillFrames.Count == 0 ? s.ToB : s.ToB.Concat(v.SpillFrames).ToList();
        return s with
        {
            LmA = v.LmA,
            Budget = v.Budget,
            ToB = toB,
            SeizeOwedA = s.SeizeOwedA || v.SpillOwed,
            Link2 = v with { LmA = null, Budget = 0, SpillFrames = Array.Empty<Frame>(), SpillOwed = false },
        };
    }

    /// <summary>Both links' seeds: the first link's, then the second's on A's LM as the first left it, and whatever A's LM gave the first link during the second's seed back to it.</summary>
    private SystemState SeedBoth()
    {
        var first = SeedLink();
        var second = _l2!.SeedLink(first.LmA);
        return AfterSecond(first with { Link2 = second with { LmA = null } }, second with { Budget = first.Budget });
    }

    /// <summary>The first link's moves (with A's LM and physical layer moves), then the second link's; a timer fires only when both links are quiet.</summary>
    private List<Move> BothMoves(SystemState s)
    {
        var v2 = View2(s);
        var moves = LinkMoves(s, lmAtA: true, otherQuiet: _l2!.QuietLink(v2));
        moves.AddRange(_l2.LinkMoves(v2, lmAtA: false, otherQuiet: QuietLink(s)).Select(m => m with { Link = 2 }));
        return moves;
    }

    private StepOutcome ApplyBoth(SystemState s, Move move, int number)
    {
        if (move.Link == 1)
        {
            var o = ApplyLink(s, move, number);
            return o with { Next = AfterFirst(o.Next) };
        }
        var o2 = _l2!.ApplyLink(View2(s), move with { Link = 1 }, number);
        var record = o2.Record with
        {
            Actor = o2.Record.Actor == "A" ? "A2" : "C",
            Action = o2.Record.Actor == "A" && o2.Record.Action.EndsWith(" from B", StringComparison.Ordinal) ? o2.Record.Action[..^1] + "C" : o2.Record.Action,
        };
        // A violation at the second link's peer is reported at C.
        var violation = o2.Violation is { Station: Station.B } v ? v with { Station = Station.C } : o2.Violation;
        return new StepOutcome(AfterSecond(s, o2.Next), record, violation);
    }

    /// <summary>
    /// The link is quiet, as the quiescent-timeout abstraction has it
    /// (<see cref="LinkMoves"/>): nothing in flight or owed, nothing to pop or
    /// submit, no LM work waiting on a move.
    /// </summary>
    private bool QuietLink(SystemState s) =>
        s.ToA.Count == 0 && s.ToB.Count == 0 && !s.SeizeOwedA && !s.SeizeOwedB
        && !PopChangesState(s, Station.A) && !SubmitReady(s, Station.A)
        && (s.StubPeer is not null || (!PopChangesState(s, Station.B) && !SubmitReady(s, Station.B)))
        && LmQuiet(s);

    /// <summary>The state the move's station is in before it (for the fired set): station A's second Data Link and C for a move of the second link.</summary>
    public static string StateBefore(SystemState s, Move move)
    {
        ArgumentNullException.ThrowIfNull(s);
        return (move.Link == 2 ? s.Link2! : s).Machine(move.Station).State;
    }
}
