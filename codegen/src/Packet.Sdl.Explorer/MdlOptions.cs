using System.Globalization;
using System.Text;
using Packet.Sdl.Interpreter;

namespace Packet.Sdl.Explorer;

/// <summary>The checks of the MDL pair (docs/explorer.md, "Management Data Link against itself"). MachineError and UndrawnInput are always on.</summary>
[Flags]
public enum MdlChecks
{
    None = 0,
    /// <summary>Property 1: when an initiator reports MDL-NEGOTIATE Confirm, its views and its peer's agree (duplex, modulus and reject mode equal; each end's N1, k, N2 and T1 within the limit the other stated), and a refusal path leaves the parameter at its default.</summary>
    Agreement = 1,
    /// <summary>Property 2: a Negotiating episode sends at most NM201 retransmissions and consumes at most NM201 + 1 TM201 expiries (so it returns to Ready), and a terminal state is at rest (Deadlock).</summary>
    Termination = 2,
    /// <summary>Property 3: an XID frame delivered is consumed by an MDL arm or saved, never dropped as an undrawn input (only reachable with <see cref="MdlOptions.UndrawnIgnore"/>).</summary>
    XidLost = 4,
    /// <summary>Property 4: no MDL-ERROR Indicate (A to E).</summary>
    NoMdlError = 8,
    /// <summary>A received XID frame without a parameter field changes no value that field governs (the figures' "keep current" reading, ax25spec#158).</summary>
    KeepUnasked = 16,
    /// <summary>ax25spec#157: the negotiated reject mode is one the Data Link can run (implicit or selective reject), never figc5.4's "Selective Reject/Reject". Off by default.</summary>
    ThirdRejectMode = 32,
    /// <summary>A terminal state that is not at rest (both Ready, nothing in flight, nothing held, every consumed request answered by a Confirm or an MDL-ERROR).</summary>
    Deadlock = 64,
    /// <summary>Coupled to the Data Link (property 5): a station's Data Link modulus never changes while it stays in Connected or Timer Recovery, except when a SABM or SABME re-establishes the link.</summary>
    ModulusFixed = 128,
    /// <summary>Coupled to the Data Link (property 6, informational): from the MDL-NEGOTIATE Confirm (the initiator) or the XID response (the responder) until the link ends, the Data Link runs the modulus, reject mode, k and N2 that exchange left it with. Off by default.</summary>
    SettingsFixed = 256,
    /// <summary>6.3.2's "lesser of" (ax25sdl#165): when an initiator reports MDL-NEGOTIATE Confirm, each field it asked about (Classes of Procedures, Optional Functions) settled on the best both stations can do: full duplex only if both can, modulo 128 only if both can, and the highest reject mode both can do. The MDL pair only.</summary>
    LesserOf = 512,

    Default = Agreement | Termination | XidLost | NoMdlError | KeepUnasked | Deadlock | LesserOf,

    /// <summary>The checks of a coupled row unless it says otherwise (<see cref="MdlCoupling"/>): the MDL pair's, less Deadlock (the Data Link's deadlock check covers the coupled system), with property 5.</summary>
    CoupledDefault = Agreement | Termination | XidLost | NoMdlError | KeepUnasked | ModulusFixed,
}

/// <summary>Channel faults of the MDL pair, each costing one unit of <see cref="MdlOptions.Budget"/>.</summary>
[Flags]
public enum MdlFaults
{
    None = 0,
    Drop = 1,
    Duplicate = 2,
}

/// <summary>A frame the harness hands straight to a station once, as if received (<see cref="MdlOptions.InjectAt"/>).</summary>
public enum MdlInject
{
    None,
    /// <summary>An FRMR that rejects an XID (figc5.2 "XID rejected?" yes); it answers an XID command, so only a negotiating station receives it.</summary>
    FrmrXid,
    /// <summary>An FRMR for something else ("XID rejected?" no).</summary>
    FrmrOther,
    /// <summary>An XID command with P = 0 and no fields.</summary>
    XidP0,
    /// <summary>An XID response with F = 1 and no fields (a stray response).</summary>
    XidResponse,
}

/// <summary>
/// One MDL against MDL scenario: two stations, each a Management Data Link
/// machine over the emitted tables, over an XID channel. Every option has a
/// constant of the same meaning in MdlTwoStation.tla.
/// </summary>
public sealed record MdlOptions
{
    public string TablesDir { get; init; } = "spec/json";

    /// <summary>MDL-NEGOTIATE Requests A's layer 3 issues, at any time (0 to 2).</summary>
    public int RequestsA { get; init; } = 1;

    /// <summary>MDL-NEGOTIATE Requests B's layer 3 issues; with both non-zero the two may collide.</summary>
    public int RequestsB { get; init; }

    public int Budget { get; init; }
    public MdlFaults Faults { get; init; } = MdlFaults.Drop | MdlFaults.Duplicate;

    /// <summary>NM201, the retry limit.</summary>
    public int Nm201 { get; init; } = 1;

    public MdlReadings Readings { get; init; } = MdlReadings.Pinned;

    /// <summary>ax25spec#133: read an undrawn input as "ignore and stay" instead of reporting it.</summary>
    public bool UndrawnIgnore { get; init; }

    /// <summary>ax25spec#213: the two ends use different octet orders for the bit-field parameters, so every XID frame delivered has its Classes of Procedures and Optional Functions bits swapped (docs/mdl-lm-policies.md).</summary>
    public bool OctetSwap { get; init; }

    /// <summary>ax25spec#157: seed a station that can do selective reject-reject but not selective reject even under <see cref="MdlReadings.RejectOrdered"/>, which otherwise seeds none (docs/mdl-lm-policies.md, reading 8).</summary>
    public bool AllowUnordered { get; init; }

    /// <summary>The values both stations hold before any exchange: "v22" (after Set Version 2.2) or "v20".</summary>
    public string Current { get; init; } = "v22";

    /// <summary>The stations that state a limit below the default for N1, k, N2 and T1 ("", "A", "B" or "AB").</summary>
    public string LowLimitAt { get; init; } = "";

    /// <summary>The station the harness injects one frame into ("" none).</summary>
    public string InjectAt { get; init; } = "";

    public MdlInject Inject { get; init; } = MdlInject.None;

    /// <summary>Per capability atom, the values station A may start with (an atom not listed has its default only).</summary>
    public IReadOnlyDictionary<string, bool[]> CapsA { get; init; } = new Dictionary<string, bool[]>(StringComparer.Ordinal);

    /// <summary>The same for station B.</summary>
    public IReadOnlyDictionary<string, bool[]> CapsB { get; init; } = new Dictionary<string, bool[]>(StringComparer.Ordinal);

    public MdlChecks Checks { get; init; } = MdlChecks.Default;

    public int MaxStates { get; init; } = 2_000_000;

    /// <summary>The values station <paramref name="s"/> may start with for <paramref name="atom"/>.</summary>
    public bool[] Domain(Station s, string atom) =>
        (s == Station.A ? CapsA : CapsB).TryGetValue(atom, out var d) ? d : [ManagementDataLinkMachine.DefaultCapability(atom)];

    /// <summary>Parse "atom=t|f|tf,..." into a capability domain.</summary>
    public static IReadOnlyDictionary<string, bool[]> ParseCaps(string spec)
    {
        var d = new Dictionary<string, bool[]>(StringComparer.Ordinal);
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            var atom = eq < 0 ? part : part[..eq];
            var v = eq < 0 ? "tf" : part[(eq + 1)..];
            if (!ManagementDataLinkMachine.CapabilityAtoms.Contains(atom))
                throw new ArgumentException($"unknown capability `{atom}`; one of {string.Join(", ", ManagementDataLinkMachine.CapabilityAtoms)}");
            d[atom] = v switch
            {
                "t" => [true],
                "f" => [false],
                "tf" => [true, false],
                _ => throw new ArgumentException($"capability `{atom}`: t, f or tf, not `{v}`"),
            };
        }
        return d;
    }

    /// <summary>A one-line rendering for reports.</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"requests A{RequestsA} B{RequestsB}, nm201 {Nm201}, budget {Budget} ({Faults}), current {Current}");
        var r = Readings;
        if (!r.OneCounter) sb.Append(", #126 as drawn");
        if (!r.RetransmitStays) sb.Append(", #127 as drawn");
        if (!r.ResponseEchoesP) sb.Append(", #129 as drawn");
        if (!r.BindEvident) sb.Append(", #131 as drawn");
        if (r.AbsentDefaults) sb.Append(", absent field = default");
        if (!r.ReceiveDefaultIsTransmit) sb.Append(", #130 as drawn");
        if (!r.RejectOrdered) sb.Append(", #157 as drawn");
        if (LowLimitAt.Length > 0) sb.Append(CultureInfo.InvariantCulture, $", low limit at {LowLimitAt}");
        if (UndrawnIgnore) sb.Append(", undrawn ignored");
        if (OctetSwap) sb.Append(", octet order differs");
        if (AllowUnordered) sb.Append(", unordered reject capabilities allowed");
        if (Inject != MdlInject.None) sb.Append(CultureInfo.InvariantCulture, $", inject {Inject} at {InjectAt}");
        foreach (var (who, caps) in new[] { ("A", CapsA), ("B", CapsB) })
            foreach (var kv in caps.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(CultureInfo.InvariantCulture, $", {who}.{kv.Key}={string.Concat(kv.Value.Select(b => b ? 't' : 'f'))}");
        sb.Append(CultureInfo.InvariantCulture, $", checks {Checks}");
        return sb.ToString();
    }
}
