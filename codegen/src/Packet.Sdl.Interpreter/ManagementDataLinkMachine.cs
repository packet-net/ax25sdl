using System.Globalization;
using System.Text;
using Packet.Sdl.IR;

namespace Packet.Sdl.Interpreter;

/// <summary>
/// The Optional Functions parameter field of an XID frame, as values: in a
/// command, what the sender offers (its modulus capability and the one reject
/// mode it offers, its highest: 4.3.3.7 encodes the reject mode as one two-bit
/// code, ax25sdl#165); in a response, the one selection the responder made.
/// <see cref="Present"/> false is an absent field.
/// </summary>
/// <param name="Present">The frame carries the field.</param>
/// <param name="Mod128">Modulo 128 (extended) offered or selected.</param>
/// <param name="SrejRej">The third reject mode, "selective reject-reject" (figc5.4, ax25spec#157), offered or selected.</param>
/// <param name="Srej">Selective reject offered or selected.</param>
public readonly record struct OfField(bool Present, bool Mod128, bool SrejRej, bool Srej)
{
    public string Render() => !Present ? "-" : (Mod128 ? "m128" : "m8") + (SrejRej ? "+srej/rej" : "") + (Srej ? "+srej" : "");
}

/// <summary>
/// The parameter fields of an XID frame, as values, not bytes (docs/mdl-lm-policies.md).
/// A notification value is a small number on one scale (<see cref="MdlValues"/>);
/// 0 is an absent field, as an empty string is for Classes of Procedures.
/// </summary>
public sealed record XidFields(string Cop, OfField Of, int N1, int K, int N2, int T1)
{
    /// <summary>A frame with no parameter field.</summary>
    public static readonly XidFields None = new("", default, 0, 0, 0, 0);

    public string Render()
    {
        var parts = new List<string>();
        if (Cop.Length > 0) parts.Add("cop=" + Cop);
        if (Of.Present) parts.Add("of=" + Of.Render());
        if (N1 > 0) parts.Add("n1=" + N1.ToString(CultureInfo.InvariantCulture));
        if (K > 0) parts.Add("k=" + K.ToString(CultureInfo.InvariantCulture));
        if (N2 > 0) parts.Add("n2=" + N2.ToString(CultureInfo.InvariantCulture));
        if (T1 > 0) parts.Add("t1=" + T1.ToString(CultureInfo.InvariantCulture));
        return parts.Count == 0 ? "no fields" : string.Join(' ', parts);
    }
}

/// <summary>A frame of the MDL pair on the air: an XID command or response, or (injected only) an FRMR.</summary>
/// <param name="Type">"XID" or "FRMR".</param>
/// <param name="Command">True for a command (carries P), false for a response (carries F).</param>
/// <param name="Pf">The P or F bit.</param>
/// <param name="Fields">The XID parameter fields.</param>
/// <param name="Rejected">An FRMR that rejects an XID (figc5.2's "XID rejected?"); false otherwise.</param>
public sealed record XidFrame(string Type, bool Command, bool Pf, XidFields Fields, bool Rejected = false)
{
    public string Render() =>
        Type + (Command ? " cmd P=" : " rsp F=") + (Pf ? "1" : "0")
        + (Type == "XID" ? " [" + Fields.Render() + "]" : Rejected ? " (XID rejected)" : " (not an XID reject)");
}

/// <summary>An XID frame handed to the lower layer.</summary>
/// <param name="Retransmission">Sent by "Retransmit XID Command" (the harness counts these against NM201).</param>
public sealed record XidFrameEffect(XidFrame Frame, bool Retransmission) : Effect
{
    public override string Render() => "frame " + Frame.Render() + (Retransmission ? " (retransmission)" : "");
}

/// <summary>One input to a Management Data Link machine: an event, and the fields of the frame that raised it.</summary>
/// <param name="Event">MDL_NEGOTIATE_request, XID_command_received, XID_response_received, FRMR_response_received or TM201_expiry.</param>
/// <param name="Pf">The received frame's P (command) or F (response) bit.</param>
/// <param name="Fields">The received XID frame's parameter fields.</param>
/// <param name="Rejected">For an FRMR: it rejects an XID.</param>
public sealed record MdlInput(string Event, bool? Pf = null, XidFields? Fields = null, bool? Rejected = null)
{
    /// <summary>The input a received frame raises.</summary>
    public static MdlInput FromFrame(XidFrame f) => f.Type == "FRMR"
        ? new MdlInput("FRMR_response_received", f.Pf, XidFields.None, f.Rejected)
        : new MdlInput(f.Command ? "XID_command_received" : "XID_response_received", f.Pf, f.Fields);

    public string Render() => Event + (Pf is { } pf ? " pf=" + (pf ? "1" : "0") : "") + (Fields is { } fl ? " [" + fl.Render() + "]" : "") + (Rejected is { } r ? (r ? " xid-rejected" : " not-xid-rejected") : "");
}

/// <summary>
/// The scale of N1, k, N2 and T1 values (docs/mdl-lm-policies.md, "Values"):
/// only their order matters. A station states its own value as the limit it
/// can take; a refusal falls back to the default; before any exchange every
/// view holds the current value, which is not the default, so a fall back to
/// the default is a change both tools can see (ax25sdl#160 review).
/// </summary>
public static class MdlValues
{
    /// <summary>A station given a low limit (<c>LowLimitAt</c>) states this, below the default.</summary>
    public const int Low = 1;
    public const int Default = 2;
    public const int Current = 3;
    /// <summary>What station B states, unless low.</summary>
    public const int OwnB = 4;
    /// <summary>What station A states, unless low.</summary>
    public const int OwnA = 5;

    public static int Own(string station, bool low) => low ? Low : station == "A" ? OwnA : OwnB;
}

/// <summary>
/// One station's view of the negotiated values (docs/mdl-lm-policies.md,
/// "Values"). Duplex, modulus and reject mode are one value per link; each
/// notification or negotiation parameter has a transmit view (what this
/// station uses towards its peer) and a receive view (what it last told its
/// peer it can take).
/// </summary>
public sealed record MdlViews(
    string Duplex, int Modulo, string Reject,
    int TxN1, int RxN1, int TxK, int RxK, int TxN2, int RxN2, int TxT1, int RxT1)
{
    private const int C = MdlValues.Current;

    /// <summary>The values a link has after Set Version 2.2 (figc4.7b; modulo 128, selective reject, half duplex), every parameter at its current value.</summary>
    public static readonly MdlViews Version22 = new("half", 128, "srej", C, C, C, C, C, C, C, C);

    /// <summary>The values after Set Version 2.0 (modulo 8, implicit reject, half duplex), every parameter at its current value.</summary>
    public static readonly MdlViews Version20 = new("half", 8, "implicit", C, C, C, C, C, C, C, C);

    private const int D = MdlValues.Default;

    /// <summary>What "Set Version 2.0 Defaults" (figc5.2) sets: the Set Version 2.0 values, every parameter at its default.</summary>
    public static readonly MdlViews Defaults20 = new("half", 8, "implicit", D, D, D, D, D, D, D, D);

    /// <summary>A parameter's transmit view.</summary>
    public int Tx(string p) => p switch { "N1" => TxN1, "k" => TxK, "N2" => TxN2, _ => TxT1 };

    /// <summary>A parameter's receive view.</summary>
    public int Rx(string p) => p switch { "N1" => RxN1, "k" => RxK, "N2" => RxN2, _ => RxT1 };

    public string Render() =>
        $"{Duplex} m{Modulo.ToString(CultureInfo.InvariantCulture)} {Reject} n1 {TxN1}/{RxN1} k {TxK}/{RxK} n2 {TxN2}/{RxN2} t1 {TxT1}/{RxT1}";
}

/// <summary>
/// How the incoherent parts of the drawn MDL are read (docs/mdl-lm-policies.md).
/// Each pinned reading is on by default; off is the figure as drawn.
/// </summary>
/// <param name="OneCounter">ax25spec#126: the retry counter cleared as AV, incremented as RC and tested as AC is one counter. Off: three counters.</param>
/// <param name="RetransmitStays">ax25spec#127: the TM201 expiry arm that retransmits stays in Negotiating. Off: it goes to Ready, as figc5.2 draws it.</param>
/// <param name="ResponseEchoesP">ax25spec#129: the XID response carries F = the command's P. Off: the responder sets P := 1 and the response carries the pending F, 0.</param>
/// <param name="BindEvident">ax25spec#131: the 15 call names that name no subroutine bind to the evident one. Off: only the three T1 calls bind (their names are their subroutines' with spaces for underscores).</param>
/// <param name="ReceiveDefaultIsTransmit">ax25spec#130: the initiator's "Set Receive p to Default" sets the value it transmits with, the one its "Accept Receive p from XID Response" sets. Off: it sets its receive view, as the words say.</param>
/// <param name="RejectOrdered">ax25spec#157 (the 1998 ordering, 6.3.2 "lesser of"): the reject modes are one ordered selection, selective reject-reject above selective reject above implicit reject, so an offer or selection of selective reject-reject also admits selective reject, and a station that can do selective reject-reject can do selective reject (the explorer seeds no other). Off (the 2017 and 2025 text, which defines two modes): "SREJ Acceptable?" reads the selective reject bit alone.</param>
/// <param name="AbsentDefaults">ax25spec#158 (6.3.2's reading): an absent Classes of Procedures or Optional Functions field selects the default (half duplex; modulo 128 and selective reject). Off (the figures' reading): the current value is kept.</param>
public sealed record MdlReadings(
    bool OneCounter = true,
    bool RetransmitStays = true,
    bool ResponseEchoesP = true,
    bool BindEvident = true,
    bool AbsentDefaults = false,
    bool ReceiveDefaultIsTransmit = true,
    bool RejectOrdered = true)
{
    public static readonly MdlReadings Pinned = new();
}

/// <summary>The outcome of one MDL dispatch (no saved input is released here: the harness does that, one at a time).</summary>
/// <param name="TransitionId">The transition that fired, or <see cref="TableMachine{TInput}.SaveTransitionId"/>.</param>
/// <param name="FromState">The state the input arrived in.</param>
/// <param name="Effects">Frames and signals, in order.</param>
/// <param name="Paths">The subroutine paths run, as "Subroutine:path", for coverage.</param>
/// <param name="Refused">The parameters (N1, k, N2, T1) a refusal path ran for: a path whose guard tests its transmit_*_acceptable atom false.</param>
public sealed record MdlStep(string TransitionId, string FromState, string NextState, IReadOnlyList<Effect> Effects, IReadOnlyList<string> Paths, IReadOnlyList<string> Refused);

/// <summary>
/// Reference interpreter for one Management Data Link machine (figc5.1 to
/// figc5.8) over the JSON tables. The verbs and atoms mean what
/// docs/mdl-lm-policies.md says; the table running (selection, action chains,
/// loops, saves) is the shared <see cref="TableMachine{TInput}"/>.
/// </summary>
public sealed class ManagementDataLinkMachine : TableMachine<MdlInput>
{
    /// <summary>The environment-chosen capabilities a station has, by table atom (docs/mdl-lm-policies.md, "Capabilities").</summary>
    public static readonly IReadOnlyList<string> CapabilityAtoms =
    [
        "COP_negotiation_requested", "OF_negotiation_requested", "N1_notification_requested",
        "k_notification_requested", "N2_notification_requested", "T1_negotiation_requested",
        "full_duplex_acceptable", "modulo_128_acceptable", "SREJ_or_REJ_acceptable", "SREJ_acceptable",
        "transmit_N1_acceptable", "transmit_k_acceptable", "transmit_N2_acceptable", "transmit_T1_acceptable",
    ];

    /// <summary>A station's capabilities unless a scenario says otherwise: every field requested and every value acceptable, except the third reject mode (ax25spec#157), which the 2017 text no longer defines.</summary>
    public static bool DefaultCapability(string atom) => atom != "SREJ_or_REJ_acceptable";

    /// <summary>
    /// ax25spec#131: the call names figc5.1 and figc5.2 draw that name no
    /// subroutine, bound to the subroutine they evidently mean (the 1998 figure's
    /// names match its subroutines).
    /// </summary>
    private static readonly Dictionary<string, string> EvidentBindings = new(StringComparer.Ordinal)
    {
        ["Initiate Classes of Procedures Negotiation"] = "Initiate_COP_Negotiation",
        ["Initiate Optional Functions Negotiation"] = "Initiate_OF_Negotiation",
        ["Initiate N1 Negotiation"] = "Initiate_N1_Notification",
        ["Initiate Window Negotiation"] = "Initiate_Window_Notification",
        ["Initiate Retry Negotiation"] = "Initiate_Retry_Notification",
        ["Classes of Procedures Negotiation Response"] = "COP_Negotiation_Response",
        ["Optional Functions Negotiation Response"] = "OF_Negotiation_Response",
        ["N1 Negotiation Response"] = "N1_Notification_Response",
        ["Window Negotiation Response"] = "Window_Notification_Response",
        ["Retry Negotiation Response"] = "Retry_Notification_Response",
        ["Complete Classes of Procedures Negotiation"] = "Complete_COP_Negotiation",
        ["Complete Optional Functions Negotiation"] = "Complete_OF_Negotiation",
        ["Complete N1 Negotiation"] = "Complete_N1_Notification",
        ["Complete Window Negotiation"] = "Complete_Window_Notification",
        ["Complete Retry Negotiation"] = "Complete_Retry_Notification",
    };

    /// <summary>
    /// The call names that bind as drawn: the three T1 calls, whose names are
    /// their subroutines' with spaces for underscores (the typographic
    /// difference every call site in the JSON has). Any other name binds only
    /// to a subroutine of exactly that name.
    /// </summary>
    private static readonly Dictionary<string, string> AsDrawnBindings = new(StringComparer.Ordinal)
    {
        ["Initiate T1 Negotiation"] = "Initiate_T1_Negotiation",
        ["T1 Negotiation Response"] = "T1_Negotiation_Response",
        ["Complete T1 Negotiation"] = "Complete_T1_Negotiation",
    };

    private readonly MdlReadings _readings;
    private readonly int _nm201;

    /// <summary>The value the station states in an N1, k, N2 or T1 field: the limit it can take (<see cref="MdlValues"/>).</summary>
    public int Own { get; }

    /// <summary>The station's capabilities, by atom (<see cref="CapabilityAtoms"/>).</summary>
    public IReadOnlyDictionary<string, bool> Caps { get; }

    /// <summary>The retry counter (RC; with <see cref="MdlReadings.OneCounter"/> also AV and AC).</summary>
    public int Rc { get; private set; }

    /// <summary>AV as drawn (figc5.1 "AV := 0"); always 0 with <see cref="MdlReadings.OneCounter"/>.</summary>
    public int Av { get; private set; }

    /// <summary>AC as drawn (figc5.2 "AC &gt; NM201?"); always 0 with <see cref="MdlReadings.OneCounter"/>.</summary>
    public int Ac { get; private set; }

    public TimerStatus Tm201 { get; private set; } = TimerStatus.Stopped;

    /// <summary>This station's view of the negotiated values.</summary>
    public MdlViews Views { get; private set; }

    /// <summary>The last XID command sent, which "Retransmit XID Command" sends again; null before any.</summary>
    public XidFrame? LastCommand { get; private set; }

    // ─── Per-dispatch scratch ─────────────────────────────────────────
    private MdlInput _event = new("");
    private List<Effect> _effects = new();
    private List<string> _paths = new();
    private int _pendingP;
    private int _pendingF;
    private XidFields _out = XidFields.None;
    private OfField? _offer;
    private string? _copOffer;
    private List<string> _refused = new();

    public ManagementDataLinkMachine(TableSet tables, int own, IReadOnlyDictionary<string, bool> caps, MdlViews current, int nm201, MdlReadings readings, string initialState = "Ready")
        : base(tables, initialState)
    {
        Own = own;
        Caps = caps;
        Views = current;
        _nm201 = nm201;
        _readings = readings;
        foreach (var atom in CapabilityAtoms)
            if (!caps.ContainsKey(atom)) throw new ArgumentException($"capability `{atom}` missing", nameof(caps));
    }

    private ManagementDataLinkMachine(ManagementDataLinkMachine other)
        : base(other)
    {
        _readings = other._readings;
        _nm201 = other._nm201;
        Own = other.Own;
        Caps = other.Caps;
        Rc = other.Rc;
        Av = other.Av;
        Ac = other.Ac;
        Tm201 = other.Tm201;
        Views = other.Views;
        LastCommand = other.LastCommand;
    }

    /// <summary>Deep copy of the persistent state; the scratch is reset by every dispatch.</summary>
    public ManagementDataLinkMachine Clone() => new(this);

    /// <summary>The persistent state as one canonical string (the explorer's visited-set key, with the held inputs).</summary>
    public string Fingerprint()
    {
        var sb = new StringBuilder();
        sb.Append(State).Append('|').Append(Rc.ToString(CultureInfo.InvariantCulture)).Append(',').Append(Av.ToString(CultureInfo.InvariantCulture))
          .Append(',').Append(Ac.ToString(CultureInfo.InvariantCulture)).Append('|').Append(Tm201).Append('|').Append(Views.Render())
          .Append('|').Append(LastCommand?.Render() ?? "-").Append('|');
        foreach (var atom in CapabilityAtoms) sb.Append(Caps[atom] ? '1' : '0');
        sb.Append('|');
        foreach (var h in Held) sb.Append(h.Render()).Append(';');
        return sb.ToString();
    }

    /// <summary>
    /// Dispatch one input: hold it if the current state saves it, else run
    /// the one transition whose guard holds. A held input is not released
    /// here; the harness takes each with <see cref="TakeReleasable"/> and
    /// dispatches it as a fresh one.
    /// </summary>
    /// <exception cref="InvalidOperationException">No arm, no guard or several, an unbound call, or a verb or atom with no meaning here.</exception>
    public MdlStep Dispatch(MdlInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var from = State;
        if (IsSavedHere(input.Event))
        {
            Held.Add(input);
            return new MdlStep(SaveTransitionId, from, State, Array.Empty<Effect>(), Array.Empty<string>(), Array.Empty<string>());
        }

        _event = input;
        _effects = new List<Effect>();
        _paths = new List<string>();
        _pendingP = 0;
        _pendingF = 0;
        _out = XidFields.None;
        _offer = null;
        _copOffer = null;
        _refused = new List<string>();

        ApplyTimerExpiry(input.Event);
        var transition = SelectTransition(input.Event);
        ExecuteActions(transition.Actions, transition.Loops, depth: 0);
        // ax25spec#127: the arm that retransmits the XID command is still negotiating.
        var next = _readings.RetransmitStays && transition.Actions.Any(a => a.Verb == "Retransmit XID Command") ? "Negotiating" : transition.Next;
        Enter(next, transition.Id);
        return new MdlStep(transition.Id, from, State, _effects, _paths, _refused);
    }

    /// <summary>
    /// An input the current state neither inputs nor saves (ax25spec#133),
    /// read as "ignore and stay": nothing happens, except that a TM201 expiry
    /// still leaves the timer expired.
    /// </summary>
    public void Ignore(MdlInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ApplyTimerExpiry(input.Event);
    }

    /// <summary>
    /// Coupled to a Data Link (ax25sdl#158 PR 3): the link's modulus and reject
    /// mode are one value per link and the Data Link holds them, so before each
    /// dispatch this station's views take them from it. The third reject mode
    /// (ax25spec#157) is kept while the Data Link has selective reject on,
    /// since its one SREJ Enabled flag cannot tell the two apart.
    /// </summary>
    public void SetLinkValues(int modulo, bool srej) =>
        Views = Views with { Modulo = modulo, Reject = !srej ? "implicit" : Views.Reject == "srej/rej" ? "srej/rej" : "srej" };

    /// <summary>The first held input, from the head, the current state does not save, removed; null when it saves them all.</summary>
    public MdlInput? TakeReleasable()
    {
        var page = Tables.States[State];
        var index = Held.FindIndex(h => !page.IsSaved(h.Event));
        if (index < 0) return null;
        var input = Held[index];
        Held.RemoveAt(index);
        return input;
    }

    private void ApplyTimerExpiry(string eventName)
    {
        if (eventName != "TM201_expiry") return;
        if (Tm201 != TimerStatus.Running)
            throw new InvalidOperationException($"TM201_expiry injected but TM201 is {Tm201}: a stopped timer cannot expire");
        Tm201 = TimerStatus.Expired;
    }

    // ─── Atoms ────────────────────────────────────────────────────────

    protected override bool EvaluateAtom(string atom)
    {
        switch (atom)
        {
            case "P_eq_1":
            case "F_eq_1":
                return RequirePf(atom);
            case "AC_gt_NM201":
                // figc5.2 draws "RC := RC + 1" before the decision; the table hoists the decision into
                // the guard, read before the arm runs. As drawn AC is another counter, which the box
                // does not touch; read as one counter (ax25spec#126) the decision sees the
                // incremented value.
                return _readings.OneCounter ? Rc + 1 > _nm201 : Ac > _nm201;
            case "XID_rejected":
                return _event.Rejected ?? throw new InvalidOperationException($"atom `{atom}` consulted, but event {_event.Event} carries no FRMR reason");
            case "COP_parameter_field_present": return Fields(atom).Cop.Length > 0;
            case "OF_parameter_field_present": return Fields(atom).Of.Present;
            case "N1_parameter_field_present": return Fields(atom).N1 > 0;
            case "k_parameter_field_present": return Fields(atom).K > 0;
            case "N2_parameter_field_present": return Fields(atom).N2 > 0;
            case "T1_parameter_field_present": return Fields(atom).T1 > 0;
            // The received field must allow it and the station must be able to.
            case "full_duplex_acceptable": return Caps[atom] && Fields(atom).Cop == "full";
            case "modulo_128_acceptable": return Caps[atom] && Fields(atom).Of.Mod128;
            case "SREJ_or_REJ_acceptable": return Caps[atom] && Fields(atom).Of.SrejRej;
            // ax25sdl#165, ax25spec#157 pinned: an offer of the higher mode admits the lower.
            case "SREJ_acceptable": return Caps[atom] && (Fields(atom).Of.Srej || (_readings.RejectOrdered && Fields(atom).Of.SrejRej));
            default:
                if (Caps.TryGetValue(atom, out var cap)) return cap;
                throw new InvalidOperationException($"guard atom `{atom}` has no binding in the MDL interpreter");
        }
    }

    private bool RequirePf(string atom) =>
        _event.Pf ?? throw new InvalidOperationException($"guard atom `{atom}` consulted, but event {_event.Event} carries no P/F bit");

    private XidFields Fields(string what) =>
        _event.Fields ?? throw new InvalidOperationException($"`{what}` needs the received XID frame's fields, but event {_event.Event} carries none");

    // ─── Boxes ────────────────────────────────────────────────────────

    protected override void ApplySignalUpper(string verb) => _effects.Add(new UpperEffect(verb));

    protected override void ApplySignalLower(string verb)
    {
        switch (verb)
        {
            case "XID Command":
            {
                var f = new XidFrame("XID", Command: true, Pf: _pendingP == 1, _out);
                LastCommand = f;
                _effects.Add(new XidFrameEffect(f, Retransmission: false));
                return;
            }
            case "Retransmit XID Command":
                _effects.Add(new XidFrameEffect(LastCommand ?? throw new InvalidOperationException("Retransmit XID Command, but no XID command was ever sent"), Retransmission: true));
                return;
            case "XID Response":
            {
                // ax25spec#129: the response answers the command's poll; as drawn, the responder's
                // P := 1 stages a P that a response does not carry, and its F is the pending F, 0.
                var pf = _readings.ResponseEchoesP ? RequirePf(verb) : _pendingF == 1;
                _effects.Add(new XidFrameEffect(new XidFrame("XID", Command: false, Pf: pf, _out), Retransmission: false));
                return;
            }
            default:
                throw new InvalidOperationException($"signal_lower verb `{verb}` has no meaning in the MDL interpreter");
        }
    }

    protected override void ApplyInternalOut(string verb) =>
        throw new InvalidOperationException($"internal_out verb `{verb}` has no meaning in the MDL interpreter");

    protected override void InvokeSubroutine(string verb, int depth)
    {
        var name = _readings.BindEvident && EvidentBindings.TryGetValue(verb, out var evident) ? evident
            : AsDrawnBindings.TryGetValue(verb, out var drawn) ? drawn : verb;
        RunSubroutine(verb, name, depth);
    }

    protected override void OnSubroutinePath(string name, SubroutinePathRow path) => _paths.Add(name + ":" + path.Id);

    protected override void AfterSubroutinePath(string name, SubroutinePathRow path)
    {
        foreach (var p in new[] { "N1", "k", "N2", "T1" })
            if (path.Guard.Any(t => t.Negate && t.Atom == $"transmit_{p}_acceptable")) _refused.Add(p);
        // ax25spec#158, 6.3.2's reading: an absent Classes of Procedures or Optional Functions
        // field selects the default; the figures' No arm does nothing (the current value is kept).
        if (!_readings.AbsentDefaults) return;
        if (path.Guard.Any(t => t.Negate && t.Atom == "COP_parameter_field_present")) Views = Views with { Duplex = "half" };
        if (path.Guard.Any(t => t.Negate && t.Atom == "OF_parameter_field_present")) Views = Views with { Modulo = 128, Reject = "srej" };
    }

    protected override void ApplyProcessing(string verb, int depth)
    {
        switch (verb)
        {
            case "P := 1": _pendingP = 1; return;

            // ax25spec#126: one counter, or AV, RC and AC as drawn.
            case "AV := 0":
                if (_readings.OneCounter) Rc = 0; else Av = 0;
                return;
            case "RC := RC + 1": Rc++; return;

            case "Start TM201": Tm201 = TimerStatus.Running; return;
            case "Stop TM201": Tm201 = TimerStatus.Stopped; return;

            // Classes of procedures (figc5.3).
            // The 1998 figure draws "select requested functions" here: the box chooses what the
            // command offers, as Select Required Functions does for Optional Functions; the
            // duplex itself changes only when the exchange completes.
            case "Set Full or Half Duplex": _copOffer = Caps["full_duplex_acceptable"] ? "full" : "half"; return;
            case "Set Full Duplex": Views = Views with { Duplex = "full" }; return;
            case "Set Half Duplex": Views = Views with { Duplex = "half" }; return;
            case "Add Receive COP Parameter field to XID Command":
                _out = _out with { Cop = _copOffer ?? throw new InvalidOperationException($"`{verb}` before Set Full or Half Duplex") };
                return;
            case "Add Receive COP Parameter field to XID Response":
                _out = _out with { Cop = Views.Duplex };
                return;

            // Optional functions (figc5.4).
            case "Select Required Functions":
                // One reject mode, the highest the station can do (4.3.3.7's two-bit code; ax25sdl#165).
                var srejRej = Caps["SREJ_or_REJ_acceptable"];
                _offer = new OfField(true, Caps["modulo_128_acceptable"], srejRej, !srejRej && Caps["SREJ_acceptable"]);
                return;
            case "Add Receive OF Parameter field to XID Command":
                _out = _out with { Of = _offer ?? throw new InvalidOperationException($"`{verb}` before Select Required Functions") };
                return;
            case "Add Receive OF Parameter field to XID Response":
                _out = _out with { Of = new OfField(true, Views.Modulo == 128, Views.Reject == "srej/rej", Views.Reject == "srej") };
                return;
            case "Set Extended": Views = Views with { Modulo = 128 }; return;
            case "Set Normal": Views = Views with { Modulo = 8 }; return;
            case "Set Selective Reject/Reject": Views = Views with { Reject = "srej/rej" }; return;
            case "Set Selective Reject": Views = Views with { Reject = "srej" }; return;
            case "Set Implicit Reject": Views = Views with { Reject = "implicit" }; return;

            case "Set Version 2.0 Defaults": Views = MdlViews.Defaults20; return;
            case "Set Segmentor Off": return; // the segmenter is out of scope (ax25sdl#158)

            default:
                if (ApplyParameter(verb)) return;
                throw new InvalidOperationException($"processing verb `{verb}` has no meaning in the MDL interpreter");
        }
    }

    /// <summary>The N1, k, N2 and T1 boxes of figc5.5 to figc5.8, which differ only in the parameter's name.</summary>
    private bool ApplyParameter(string verb)
    {
        foreach (var p in new[] { "N1", "k", "N2", "T1" })
        {
            if (verb == $"Add Receive {p} Parameter field to XID Command" || verb == $"Add Receive {p} Parameter field to XID Response")
            {
                _out = WithField(_out, p, Own);
                SetView(p, rx: true, Own);
                return true;
            }
            // The responder's "Accept Transmit p From XID Command" and the initiator's "Accept Receive p
            // from XID Response" both take the peer's Receive field as this station's transmit value.
            if (verb == $"Accept Transmit {p} From XID Command" || verb == $"Accept Receive {p} from XID Response")
            {
                var v = FieldOf(Fields(verb), p);
                if (v == 0) throw new InvalidOperationException($"`{verb}`, but the received frame has no {p} field");
                SetView(p, rx: false, v);
                return true;
            }
            if (verb == $"Set Transmit {p} to Default")
            {
                SetView(p, rx: false, MdlValues.Default);
                return true;
            }
            if (verb == $"Set Receive {p} to Default")
            {
                // ax25spec#130: read as the value this station transmits with.
                SetView(p, rx: !_readings.ReceiveDefaultIsTransmit, MdlValues.Default);
                return true;
            }
        }
        return false;
    }

    private static int FieldOf(XidFields f, string p) => p switch { "N1" => f.N1, "k" => f.K, "N2" => f.N2, _ => f.T1 };

    private static XidFields WithField(XidFields f, string p, int v) => p switch
    {
        "N1" => f with { N1 = v },
        "k" => f with { K = v },
        "N2" => f with { N2 = v },
        _ => f with { T1 = v },
    };

    private void SetView(string p, bool rx, int v) => Views = (p, rx) switch
    {
        ("N1", false) => Views with { TxN1 = v },
        ("N1", true) => Views with { RxN1 = v },
        ("k", false) => Views with { TxK = v },
        ("k", true) => Views with { RxK = v },
        ("N2", false) => Views with { TxN2 = v },
        ("N2", true) => Views with { RxN2 = v },
        (_, false) => Views with { TxT1 = v },
        _ => Views with { RxT1 = v },
    };
}
