using System.Globalization;
using System.Text;
using Packet.Sdl.Interpreter;

namespace Packet.Sdl.Explorer;

/// <summary>
/// One input to a Link Multiplexer: a primitive from one of its clients
/// (LM_DATA_request with the frame, LM_SEIZE_request, LM_RELEASE_request), or
/// one from the physical layer or the LM itself (PH_SEIZE_confirm,
/// PH_DATA_indication with the frame received, PH_BUSY_indication,
/// PH_QUIET_indication, current_queue_empty). <paramref name="Client"/> is
/// the client a primitive comes from (<see cref="LinkMultiplexer.Dl1"/>,
/// <see cref="LinkMultiplexer.Dl2"/>, <see cref="LinkMultiplexer.Mdl"/>), 0
/// for the others.
/// </summary>
public sealed record LmPrim(string Kind, Frame? Frame = null, int Client = 0)
{
    public bool FromDataLink => Kind.StartsWith("LM_", StringComparison.Ordinal);

    public string Render() => (Frame is null ? Kind : Kind + " " + Frame.Render()) + (Client == 0 ? "" : "@" + Client.ToString(CultureInfo.InvariantCulture));
}

/// <summary>A frame the LM handed to the physical layer, with the client it came from.</summary>
public sealed record LmOut(int Client, Frame Frame);

/// <summary>What one run of a Link Multiplexer did.</summary>
/// <param name="Out">Frames handed to the physical layer, in order, each with its client (they go on the air, to that client's peer).</param>
/// <param name="Owed">The clients it sent LM-SEIZE Confirm to, as a bit set (bit c for client c).</param>
/// <param name="Rx">It sent LM-DATA Indication for the received frame (Frame Received, Note 1).</param>
/// <param name="Arms">Its table rows, in order, "State/id" and "Subroutine:id".</param>
/// <param name="Violation">The first LM check that fired, if any.</param>
/// <param name="Error">An interpreter error (a MachineError), if any.</param>
public sealed record LmRunResult(IReadOnlyList<LmOut> Out, int Owed, bool Rx, IReadOnlyList<string> Arms,
    (Invariants Kind, string Message)? Violation, string? Error)
{
    /// <summary>It sent LM-SEIZE Confirm to <paramref name="client"/>.</summary>
    public bool OwedTo(int client) => (Owed & (1 << client)) != 0;
}

/// <summary>
/// A station's Link Multiplexer (Annex C3: figc3.1 Idle, figc3.2 Seize
/// Pending, figc3.3 Seized, figc3.4 subroutines) over the emitted tables, with
/// its clients (one or two Data Links, and the coupled MDL), and the abstract
/// physical layer under it. What each verb and
/// atom means, and the pinned readings, are docs/mdl-lm-policies.md, "The Link
/// Multiplexer"; TwoStation.tla's section of the same name is a port of this
/// class. A run takes a sequence of inputs and works until nothing is left that
/// the LM does without another move: every input, then the head of the queue
/// its state serves, then Idle's Queue Empty. Seized's Current Queue Empty and
/// the physical layer's answers are moves of their own.
/// </summary>
public sealed class LinkMultiplexer : TableMachine<LmPrim>
{
    /// <summary>The machine id of the LM tables.</summary>
    public const string Machine = "link_mux";

    /// <summary>The most dispatches one run may take before it is a livelock.</summary>
    public const int MaxDispatches = 16;

    /// <summary>The clients (packet-net/ax25sdl#158 PR 5): the station's Data Link of the first link, of the second link (station A of a two-link row only), and its coupled MDL.</summary>
    public const int Dl1 = 1, Dl2 = 2, Mdl = 3;

    /// <summary>One more than the largest client number: the size of the per-client arrays.</summary>
    public const int Clients = 4;

    private const string AllOther = "all_other_primitives__from_upper_layer";

    private readonly LmReadings _readings;
    private readonly bool _immediate;
    private readonly LmChecks _checks;
    private readonly int _clients;

    // ─── State that persists between steps ────────────────────────────

    public List<LmPrim> Current { get; }
    public List<LmPrim> Awaiting { get; }
    public List<LmPrim> ServedQueue { get; }
    /// <summary>Current DL: the client whose turn it is, 0 for Null.</summary>
    public int CurrentDl { get; private set; }
    /// <summary>The Served DL List, as a bit set of clients.</summary>
    public int ServedList { get; private set; }
    /// <summary>Seize Pending halted processing of the Current Queue until a new state is reached.</summary>
    public bool Halted { get; private set; }
    /// <summary>The physical layer owes a PH-SEIZE Confirm (move physical layer only).</summary>
    public bool PhAsked { get; set; }
    /// <summary>The physical layer has granted the channel and not been released.</summary>
    public bool PhHeld { get; set; }
    /// <summary>Link layer timing suspended (PH-BUSY Indication, until PH-QUIET Indication).</summary>
    public bool Suspended { get; private set; }
    /// <summary>The physical layer's busy period: 0 not yet, 1 busy, 2 over.</summary>
    public int Busy { get; set; }
    /// <summary>The clients that have issued LM-SEIZE Request and had no LM-SEIZE Confirm since, as a bit set.</summary>
    public int Asked { get; set; }
    /// <summary>Per client, the frames it handed in and the physical layer has not yet been given, in order.</summary>
    public List<Frame>[] Fifo { get; }
    /// <summary>Per client, the turns other clients have started while it had work waiting (no starvation, <see cref="LmChecks.Starved"/>).</summary>
    public int[] Waits { get; }

    // ─── One run ──────────────────────────────────────────────────────

    private Queue<LmPrim> _ext = new();
    private LmPrim? _x;
    private bool _fromQueue;
    private string _from = "Idle";
    private List<LmOut> _out = new();
    private List<string> _arms = new();
    private int _owed;
    private bool _rx;
    private (Invariants, string)? _violation;

    /// <param name="clients">How many clients the station has (Data Links and MDL): the no-starvation bound is one turn of each of the others.</param>
    public LinkMultiplexer(TableSet tables, LmReadings readings, bool immediate, LmChecks checks, int clients = 1)
        : base(tables, "Idle")
    {
        _readings = readings;
        _immediate = immediate;
        _checks = checks;
        _clients = clients;
        Current = new List<LmPrim>();
        Awaiting = new List<LmPrim>();
        ServedQueue = new List<LmPrim>();
        Fifo = new List<Frame>[Clients];
        for (var c = 0; c < Clients; c++) Fifo[c] = new List<Frame>();
        Waits = new int[Clients];
    }

    private LinkMultiplexer(LinkMultiplexer other)
        : base(other)
    {
        _readings = other._readings;
        _immediate = other._immediate;
        _checks = other._checks;
        _clients = other._clients;
        Current = new List<LmPrim>(other.Current);
        Awaiting = new List<LmPrim>(other.Awaiting);
        ServedQueue = new List<LmPrim>(other.ServedQueue);
        CurrentDl = other.CurrentDl;
        ServedList = other.ServedList;
        Halted = other.Halted;
        PhAsked = other.PhAsked;
        PhHeld = other.PhHeld;
        Suspended = other.Suspended;
        Busy = other.Busy;
        Asked = other.Asked;
        Fifo = other.Fifo.Select(f => new List<Frame>(f)).ToArray();
        Waits = (int[])other.Waits.Clone();
    }

    public LinkMultiplexer Clone() => new(this);

    /// <summary>At rest: Idle, every queue empty, no Current DL and nobody on the Served List, the channel released and nothing owed by or to the physical layer, every client's seize answered, every frame any client handed in sent, no busy period running.</summary>
    public bool AtRest =>
        State == "Idle" && Current.Count == 0 && Awaiting.Count == 0 && ServedQueue.Count == 0 && CurrentDl == 0 && ServedList == 0
        && !PhAsked && !PhHeld && Asked == 0 && Fifo.All(f => f.Count == 0) && Busy != 1 && !Suspended;

    /// <summary>The client has work waiting: a seize not yet answered, or a frame handed in and not sent.</summary>
    private bool Pending(int c) => (Asked & (1 << c)) != 0 || Fifo[c].Count > 0;

    /// <summary>The queue the current state serves (the 1998 notes): the Awaiting Queue in Idle, the Current Queue otherwise.</summary>
    private List<LmPrim> Served => State == "Idle" ? Awaiting : Current;

    /// <summary>
    /// Hand the LM <paramref name="inputs"/>, in order, and run until it waits
    /// on a move: each input (a Data Link primitive as "All Other Primitives"
    /// under the pinned reading, else its own column), then the head of the
    /// queue its state serves unless halted, then Idle's Queue Empty when the
    /// Awaiting Queue is empty and the Served Queue or Served List is not.
    /// </summary>
    public LmRunResult Run(IEnumerable<LmPrim> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        _ext = new Queue<LmPrim>(inputs);
        _out = new List<LmOut>();
        _arms = new List<string>();
        _owed = 0;
        _rx = false;
        _violation = null;
        string? error = null;
        try
        {
            for (var n = 0; ; n++)
            {
                string ev;
                LmPrim? x = null;
                var fromQueue = false;
                if (_ext.Count > 0)
                {
                    x = _ext.Peek();
                    ev = x.FromDataLink && _readings.ServeQueues ? AllOther : x.Kind;
                }
                else if (_readings.ServeQueues && !Halted && Served.Count > 0)
                {
                    x = Served[0];
                    ev = x.Kind;
                    fromQueue = true;
                }
                else if (State == "Idle" && Awaiting.Count == 0 && (ServedQueue.Count > 0 || ServedList != 0))
                {
                    ev = "queue_empty";
                }
                else
                {
                    break;
                }
                if (n == MaxDispatches)
                {
                    _violation ??= (Invariants.LmLivelock, $"the Link Multiplexer took {MaxDispatches} dispatches in one step without settling ({State}, next {ev})");
                    break;
                }
                if (fromQueue) Served.RemoveAt(0);
                else if (x is not null) _ext.Dequeue();
                Dispatch(ev, x, fromQueue);
            }
            // No starvation's bookkeeping: a client with nothing waiting starts afresh.
            for (var c = 1; c < Clients; c++)
                if (!Pending(c)) Waits[c] = 0;
            for (var c = 1; c < Clients && _violation is null && _checks.HasFlag(LmChecks.Fifo); c++)
                if (Fifo[c].Count > QueuedFrames(c))
                    _violation = (Invariants.LmFifo, $"the Link Multiplexer lost a frame of client {c}: {Fifo[c].Count} handed in and not sent, {QueuedFrames(c)} on a queue it serves ({Summary()})");
            for (var c = 1; c < Clients && _violation is null && _checks.HasFlag(LmChecks.Starved); c++)
                if (Waits[c] > _clients - 1)
                    _violation = (Invariants.LmStarved, $"client {c} has waited {Waits[c]} turns of other clients, more than one of each ({Summary()})");
            if (_violation is null && _checks.HasFlag(LmChecks.Held) && State == "Idle" && PhHeld)
                _violation = (Invariants.LmHeld, $"the Link Multiplexer is back in Idle but still holds the channel ({Summary()})");
            if (_violation is null && _checks.HasFlag(LmChecks.Timing) && (Busy == 1) != Suspended)
                _violation = (Invariants.LmTiming, Suspended
                    ? $"link layer timing is suspended while the channel is not busy ({Summary()})"
                    : $"the channel is busy but link layer timing runs ({Summary()})");
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
        }
        return new LmRunResult(_out, _owed, _rx, _arms, _violation, error);
    }

    /// <summary>The client's frames on a queue the LM will still serve: the Awaiting and Served Queues, and the Current Queue outside Idle.</summary>
    private int QueuedFrames(int c) =>
        Awaiting.Count(p => p.Frame is not null && p.Client == c) + ServedQueue.Count(p => p.Frame is not null && p.Client == c)
        + (State == "Idle" ? 0 : Current.Count(p => p.Frame is not null && p.Client == c));

    private void Dispatch(string ev, LmPrim? x, bool fromQueue)
    {
        var from = State;
        var t = SelectTransition(ev);
        _x = x;
        _fromQueue = fromQueue;
        _from = from;
        // The channel is held from the PH-SEIZE Confirm the LM takes.
        if (x?.Kind == "PH_SEIZE_confirm") PhHeld = true;
        _arms.Add(from + "/" + t.Id);
        ExecuteActions(t.Actions, t.Loops, 0);
        var next = t.Next;
        // Reading 3 (ax25spec#122): the 2017 slip to Idle is read as Seized; any other
        // next state is neither edition's and is refused.
        if (_readings.SeizedStays && from == "Seized" && ev == AllOther && next != "Seized")
            next = next == "Idle" ? "Seized" : throw new InvalidOperationException($"Seized's All Other Primitives goes to {next}: neither the 2017 figure (Idle) nor 1998 (Seized)");
        Enter(next, t.Id);
        if (next != from) Halted = false;
    }

    protected override void OnSubroutinePath(string name, SubroutinePathRow path) => _arms.Add(name + ":" + path.Id);

    // ─── Atoms ────────────────────────────────────────────────────────

    protected override bool EvaluateAtom(string atom) => atom switch
    {
        // The requestor is the client the event came from (none for the physical layer's).
        "requestor_eq_current_DL" => _x is { Client: > 0 } x && x.Client == CurrentDl,
        "requestor_on_served_list" => _x is { Client: > 0 } y && (ServedList & (1 << y.Client)) != 0,
        // The frame arrives intact and addressed to this station; nothing is digipeated.
        "FCS_OK" => true,
        "digipeat_enabled" => false,
        "am_I_to_digipeat_frame" => false,
        "addressed_to_me" => true,
        _ => throw new InvalidOperationException($"LM atom `{atom}` has no meaning in this harness"),
    };

    /// <summary>The client of the event the transition took: Requesting DL.</summary>
    private int Requestor() => _x is { Client: > 0 } x ? x.Client : throw new InvalidOperationException($"no requesting client for `{_x?.Kind ?? "no event"}`");

    // ─── Verbs ────────────────────────────────────────────────────────

    protected override void ApplySignalUpper(string verb)
    {
        switch (verb)
        {
            case "LM-SIEZE Confirm":
            {
                // To the client that asked (Seized's LM-SEIZE Request arm),
                // else to Current DL (Seize Pending's PH-SEIZE Confirm arm).
                var to = _x is { Client: > 0 } x ? x.Client : CurrentDl;
                if (to == 0) throw new InvalidOperationException("LM-SIEZE Confirm with no Current DL to send it to");
                _owed |= 1 << to;
                Asked &= ~(1 << to);
                return;
            }
            case "LM-DATA Indication (Note 1)":
                _rx = true;
                return;
            default:
                throw new InvalidOperationException($"LM signal to the Data Link `{verb}` has no meaning in this harness");
        }
    }

    protected override void ApplySignalLower(string verb)
    {
        switch (verb)
        {
            case "PH-SIEZE Request":
                if (_immediate)
                {
                    _ext.Enqueue(new LmPrim("PH_SEIZE_confirm"));
                }
                else
                {
                    PhAsked = true;
                }
                return;
            case "PH-RELEASE Request":
                PhHeld = false;
                return;
            case "PH-DATA Request":
            case "PH-EXPEDITED-DATA Request":
            {
                var f = _x?.Frame ?? throw new InvalidOperationException($"`{verb}` with no frame to send (input {_x?.Kind ?? "none"})");
                var c = _x.Client;
                // Only in Seized, holding the channel (LmUnseized), and only the
                // frames of the client whose turn it is (LmExclusive).
                if (_violation is null && _checks.HasFlag(LmChecks.Unseized) && (!PhHeld || _from != "Seized"))
                    _violation = (Invariants.LmUnseized, $"the Link Multiplexer gave the physical layer {f.Render()} ({verb}) in {_from}{(PhHeld ? "" : " without holding the channel")}");
                if (_violation is null && _checks.HasFlag(LmChecks.Exclusive) && c != CurrentDl)
                    _violation = (Invariants.LmExclusive, $"the Link Multiplexer gave the physical layer client {c}'s {f.Render()} in {(CurrentDl == 0 ? "nobody's turn" : $"client {CurrentDl}'s turn")}");
                var fifo = Fifo[c];
                if (fifo.Count > 0 && fifo[0] == f) fifo.RemoveAt(0);
                else if (_violation is null && _checks.HasFlag(LmChecks.Fifo))
                    _violation = (Invariants.LmFifo, $"the Link Multiplexer sent client {c}'s {f.Render()} out of order or twice: its oldest frame waiting is {(fifo.Count > 0 ? fifo[0].Render() : "none")}");
                _out.Add(new LmOut(c, f));
                return;
            }
            default:
                throw new InvalidOperationException($"LM signal to the physical layer `{verb}` has no meaning in this harness");
        }
    }

    protected override void ApplyInternalOut(string verb)
    {
        var x = _x;
        switch (verb)
        {
            case "Move all events submitted by current DL to Current Queue":
            {
                // The current DL's events, in order, from the Awaiting and
                // Served Queues; the event this transition took off a queue
                // is put back first. The other clients' stay where they are.
                var cur = CurrentDl;
                var moved = new List<LmPrim>();
                if (_fromQueue && x is not null) moved.Add(x);
                moved.AddRange(Current);
                moved.AddRange(Awaiting.Where(p => p.Client == cur));
                moved.AddRange(ServedQueue.Where(p => p.Client == cur));
                Current.Clear();
                Current.AddRange(moved);
                Awaiting.RemoveAll(p => p.Client == cur);
                ServedQueue.RemoveAll(p => p.Client == cur);
                return;
            }
            case "Replace on Current Queue":
                Current.Insert(0, Need(x, verb));
                if (_readings.HaltOnReplace) Halted = true;
                return;
            case "Push On Current Queue":
                Current.Add(Need(x, verb));
                return;
            case "Push on Served Queue":
                ServedQueue.Add(Need(x, verb));
                return;
            case "Push on Awaiting Queue":
                Awaiting.Add(Need(x, verb));
                return;
            case "Move all events in Served Queue to Awaiting Queue":
                Awaiting.AddRange(ServedQueue);
                ServedQueue.Clear();
                return;
            case "Pop All Frames off Current Queue and onto Served Queue":
                ServedQueue.AddRange(Current);
                Current.Clear();
                return;
            default:
                throw new InvalidOperationException($"LM internal signal `{verb}` has no meaning in this harness");
        }
    }

    private static LmPrim Need(LmPrim? x, string verb) =>
        x ?? throw new InvalidOperationException($"`{verb}` with no event to queue");

    protected override void ApplyProcessing(string verb, int depth)
    {
        switch (verb)
        {
            case "Current DL := Requesting DL":
            {
                var r = Requestor();
                // A turn passes from one client to another only with the
                // channel released (LmExclusive; a channel still held with
                // nobody's turn is LmHeld's).
                if (_violation is null && _checks.HasFlag(LmChecks.Exclusive) && PhHeld && CurrentDl != 0 && CurrentDl != r)
                    _violation = (Invariants.LmExclusive, $"the turn passed to client {r} while the channel is held for client {CurrentDl}");
                // No starvation: every other client with work waiting has waited one more turn.
                if (r != CurrentDl)
                    for (var c = 1; c < Clients; c++)
                        if (c != r && Pending(c)) Waits[c]++;
                Waits[r] = 0;
                CurrentDl = r;
                return;
            }
            case "Current DL := Null": CurrentDl = 0; return;
            case "Clear Served DL List": ServedList = 0; return;
            case "Place Current DL on Served List.":
                if (CurrentDl == 0) throw new InvalidOperationException("Place Current DL on Served List with no Current DL");
                ServedList |= 1 << CurrentDl;
                return;
            case "Suspend Link Layer Timing":
            case "Suspend All Link Layer Timing":
                Suspended = true;
                return;
            case "Resume Link Layer Timing":
            case "Resume All Link Layer Timing":
                Suspended = false;
                return;
            // Digipeating is out of scope: the box is never reached.
            case "Set \"Has Been Digipeated\" Flag in Frame": return;
            default:
                throw new InvalidOperationException($"LM processing box `{verb}` has no meaning in this harness");
        }
    }

    /// <summary>A call binds to the subroutine of its name with spaces as underscores ("Frame Received" to Frame_Received).</summary>
    protected override void InvokeSubroutine(string verb, int depth) => RunSubroutine(verb, verb.Replace(' ', '_'), depth);

    // ─── Rendering ────────────────────────────────────────────────────

    public string Summary()
    {
        var sb = new StringBuilder("LM ").Append(State);
        static string Q(List<LmPrim> q) => "[" + string.Join(",", q.Select(p => p.Kind switch
        {
            "LM_DATA_request" => p.Frame!.Type,
            "LM_SEIZE_request" => "seize",
            "LM_RELEASE_request" => "release",
            _ => p.Kind,
        } + (p.Client > 1 ? "@" + p.Client.ToString(CultureInfo.InvariantCulture) : ""))) + "]";
        if (Current.Count > 0) sb.Append(" cur=").Append(Q(Current));
        if (Awaiting.Count > 0) sb.Append(" awt=").Append(Q(Awaiting));
        if (ServedQueue.Count > 0) sb.Append(" srv=").Append(Q(ServedQueue));
        if (CurrentDl != 0) sb.Append(" current=").Append(CurrentDl.ToString(CultureInfo.InvariantCulture));
        if (ServedList != 0) sb.Append(" served=").Append(ServedList.ToString(CultureInfo.InvariantCulture));
        if (Halted) sb.Append(" halted");
        if (PhAsked) sb.Append(" ph-asked");
        if (PhHeld) sb.Append(" ph-held");
        if (Suspended) sb.Append(" suspended");
        if (Busy != 0) sb.Append(" busy=").Append(Busy.ToString(CultureInfo.InvariantCulture));
        if (Asked != 0) sb.Append(" asked=").Append(Asked.ToString(CultureInfo.InvariantCulture));
        var waiting = Fifo.Sum(f => f.Count);
        if (waiting > 0) sb.Append(" waiting=").Append(waiting.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    public string Fingerprint()
    {
        var sb = new StringBuilder(State);
        void Q(List<LmPrim> q)
        {
            sb.Append(';');
            foreach (var p in q) sb.Append(p.Render()).Append(',');
        }
        Q(Current);
        Q(Awaiting);
        Q(ServedQueue);
        sb.Append(';').Append(CurrentDl.ToString(CultureInfo.InvariantCulture)).Append(',').Append(ServedList.ToString(CultureInfo.InvariantCulture))
          .Append(Halted ? '1' : '0').Append(PhAsked ? '1' : '0').Append(PhHeld ? '1' : '0').Append(Suspended ? '1' : '0')
          .Append(Busy.ToString(CultureInfo.InvariantCulture)).Append(',').Append(Asked.ToString(CultureInfo.InvariantCulture));
        for (var c = 1; c < Clients; c++)
        {
            sb.Append(";f").Append(c.ToString(CultureInfo.InvariantCulture)).Append(':');
            foreach (var f in Fifo[c]) sb.Append(f.Render()).Append(',');
            sb.Append('w').Append(Waits[c].ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }
}
