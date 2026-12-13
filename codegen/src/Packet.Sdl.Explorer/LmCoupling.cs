using System.Globalization;
using System.Text;

namespace Packet.Sdl.Explorer;

/// <summary>
/// Station A's second link (<see cref="LmCoupling.Link2"/>): its frames each
/// way. The link is otherwise set up as the first (seed, k, SREJ, N2), its
/// peer C a table-driven station with its own Link Multiplexer.
/// </summary>
/// <param name="FramesAc">I frames A's second Data Link submits for C (labels p0, p1, ...).</param>
/// <param name="FramesCa">I frames C submits for A's second Data Link (labels q0, q1, ...).</param>
public sealed record Link2Options(int FramesAc = 1, int FramesCa = 0);

/// <summary>How the abstract physical layer answers a PH-SEIZE Request (docs/mdl-lm-policies.md, "The Link Multiplexer").</summary>
public enum PhyKind
{
    /// <summary>At once, in the same step: the channel is always free. The equivalence check's physical layer.</summary>
    Immediate,
    /// <summary>By a move of its own (PH-SEIZE Confirm), after any number of other moves: every finite delay.</summary>
    Move,
}

/// <summary>The Link Multiplexer checks a row runs (docs/mdl-lm-policies.md, "Checks").</summary>
[Flags]
public enum LmChecks
{
    None = 0,
    /// <summary>Property 1: no frame reaches the physical layer unless the station holds the channel.</summary>
    Unseized = 1,
    /// <summary>Property 3: every frame the Data Link hands its LM reaches the physical layer once, in order.</summary>
    Fifo = 2,
    /// <summary>Property 2's channel half: an LM back in Idle no longer holds the physical channel.</summary>
    Held = 4,
    /// <summary>Link layer timing is suspended exactly while the physical layer reports the channel busy (PH-BUSY to PH-QUIET Indication).</summary>
    Timing = 8,
    /// <summary>Mutual exclusion (packet-net/ax25sdl#158 PR 5): only the client whose turn it is (Current DL) has frames reach the physical layer, and the turn passes only with the channel released.</summary>
    Exclusive = 16,
    /// <summary>No starvation (PR 5): a client with work waiting sees at most one turn of each other client before its own.</summary>
    Starved = 32,
    Default = Unseized | Fifo | Held | Timing | Exclusive | Starved,
}

/// <summary>
/// The pinned readings of the Link Multiplexer figures (docs/mdl-lm-policies.md);
/// each off is the figure as drawn, with a calibration row.
/// </summary>
/// <param name="ServeQueues">The 1998 Idle note ("only the awaiting queue is served in this state"; Seize Pending and Seized serve the Current Queue): a primitive from the Data Link is "All Other Primitives" and goes through Queue Event, and the named LM columns take the head of the queue the state serves (ax25spec#118 item 4, #119, #124).</param>
/// <param name="HaltOnReplace">The 1998 box "halt processing of the current queue until a new state is reached" after "Replace on Current Queue" in Seize Pending (ax25spec#192 item 4).</param>
/// <param name="SeizedStays">Seized's "All Other Primitives" ends in Seized, as 1998 draws it (ax25spec#122, #192 item 1).</param>
/// <param name="ConfirmToDl">LM-SEIZE Confirm goes only to a Data Link: a turn the MDL started confirms to nobody (5.4 and C3.1 define the confirm for the Data-link State Machine; the MDL figures, Annex C5, have no input for it; packet-net/ax25sdl#158 PR 5).</param>
public sealed record LmReadings(bool ServeQueues = true, bool HaltOnReplace = true, bool SeizedStays = true, bool ConfirmToDl = true)
{
    public static readonly LmReadings Pinned = new();

    public override string ToString()
    {
        var off = new List<string>();
        if (!ServeQueues) off.Add("note");
        if (!HaltOnReplace) off.Add("halt");
        if (!SeizedStays) off.Add("122");
        if (!ConfirmToDl) off.Add("mdl");
        return off.Count == 0 ? "pinned" : "as drawn: " + string.Join(',', off);
    }
}

/// <summary>
/// Each table-driven station's Link Multiplexer between its Data Link and an
/// abstract physical layer (packet-net/ax25sdl#158 PR 4,
/// docs/mdl-lm-policies.md). Null in <see cref="ExplorerOptions.Lm"/> is the
/// seize stub (pinned semantic 2), every row before PR 4. Every field has a
/// constant of the same meaning in TwoStation.tla.
/// </summary>
public sealed record LmCoupling
{
    public PhyKind Phy { get; init; } = PhyKind.Immediate;

    public LmReadings Readings { get; init; } = LmReadings.Pinned;

    /// <summary>The stations whose physical layer reports one busy period, PH-BUSY then PH-QUIET Indication ("", "A", "B" or "AB").</summary>
    public string BusyAt { get; init; } = "";

    public LmChecks Checks { get; init; } = LmChecks.Default;

    /// <summary>
    /// ax25spec#123: the Data Link's LM-RELEASE Request reaches its LM, as the
    /// figures and C3.1 draw it (the default). False is 5.4 and C4.2's
    /// direction, in which the LM sends it and the Data Link's boxes have no
    /// receiver: they are not handed to the LM, which then ends every turn by
    /// Current Queue Empty.
    /// </summary>
    public bool DlRelease { get; init; } = true;

    /// <summary>
    /// A second link at station A (packet-net/ax25sdl#158 PR 5): A's second
    /// Data Link, linked to its own single-Data-Link peer C, on A's one Link
    /// Multiplexer and physical layer; null for one link.
    /// </summary>
    public Link2Options? Link2 { get; init; }

    /// <summary>The LM tables; null for the Data Link's own directory.</summary>
    public string? TablesDir { get; init; }

    /// <summary>The equivalence check's Link Multiplexer: pinned readings, a physical layer that always grants at once.</summary>
    public static readonly LmCoupling Equivalence = new();

    public bool Busy(Station s) => BusyAt.Contains(s.ToString(), StringComparison.Ordinal);

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"lm {Phy} {Readings}");
        if (BusyAt.Length > 0) sb.Append(" busy ").Append(BusyAt);
        if (!DlRelease) sb.Append(" no-dl-release");
        if (Link2 is { } l2) sb.Append(CultureInfo.InvariantCulture, $" link2 {l2.FramesAc}+{l2.FramesCa}");
        sb.Append(" checks ").Append(Checks);
        return sb.ToString();
    }
}
