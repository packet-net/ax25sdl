using System.Globalization;
using System.Text;
using Packet.Sdl.Interpreter;

namespace Packet.Sdl.Explorer;

/// <summary>When a station's Data Link asks its MDL to negotiate (docs/mdl-lm-policies.md, "Coupled to the Data Link").</summary>
public enum MdlTiming
{
    /// <summary>Never: the MDL is present and idle (property 7). figc4.6's MDL-NEGOTIATE Request is ignored.</summary>
    Idle,
    /// <summary>As drawn: figc4.6's three UA arms that go to Connected issue MDL-NEGOTIATE Request (C5.3, C4.6b).</summary>
    AfterUa,
    /// <summary>The 2017 prose reading (4.3.3.7, 6.3.2; ax25spec#113, #187): A's layer 3 negotiates first, and its DL-CONNECT Request reaches the Data Link once the MDL answers (Confirm or MDL-ERROR). figc4.6's MDL-NEGOTIATE Request is then ignored.</summary>
    BeforeSabme,
}

/// <summary>Where a received XID frame goes (ax25spec#160).</summary>
public enum XidRouting
{
    /// <summary>Pinned: an XID frame, and an FRMR that rejects one, go to the station's MDL; every other frame to its Data Link.</summary>
    Demux,
    /// <summary>As drawn: figc3.4 Note 1 sends every received frame to the Data Link, which has no XID column, so an XID frame reaches a catch-all.</summary>
    AsDrawn,
}

/// <summary>What station B does with an XID command when it is not B's MDL that answers.</summary>
public enum PeerXid
{
    /// <summary>B's MDL answers (B must be the table-driven machine).</summary>
    Mdl,
    /// <summary>B answers FRMR rejecting the XID, F = P (a v2.0 station: XID is a control field it does not know).</summary>
    Frmr,
    /// <summary>B ignores it (TAPR 1.1.9, TheNet, per the list).</summary>
    Ignore,
    /// <summary>B answers DM, F = 1 (XRouter when disconnected, per the list).</summary>
    Dm,
}

/// <summary>
/// The Management Data Link coupled to each table-driven station's Data Link
/// (packet-net/ax25sdl#158 PR 3). Every field has a constant of the same
/// meaning in TwoStation.tla. The MDL readings are the pinned ones.
/// </summary>
public sealed record MdlCoupling
{
    public MdlTiming Timing { get; init; } = MdlTiming.AfterUa;
    public XidRouting Routing { get; init; } = XidRouting.Demux;
    public PeerXid PeerXid { get; init; } = PeerXid.Mdl;

    /// <summary>NM201, the retry limit.</summary>
    public int Nm201 { get; init; } = 1;

    /// <summary>The stations that state a limit below the default for N1, k, N2 and T1 ("", "A", "B" or "AB"); their peer's k and N2 become 1.</summary>
    public string LowLimitAt { get; init; } = "";

    /// <summary>Capability atoms station A has other than its default, "atom=t|f,..." (one value each).</summary>
    public string CapsA { get; init; } = "";

    /// <summary>The same for station B.</summary>
    public string CapsB { get; init; } = "";

    public MdlChecks Checks { get; init; } = MdlChecks.CoupledDefault;

    /// <summary>ax25spec#133: an input the MDL's state neither draws nor saves is ignored instead of reported (UndrawnInput).</summary>
    public bool UndrawnIgnore { get; init; }

    /// <summary>The MDL tables; null for the Data Link's own directory (a Data Link fixture may carry none).</summary>
    public string? TablesDir { get; init; }

    /// <summary>Present and never triggered (property 7).</summary>
    public static readonly MdlCoupling Idle = new() { Timing = MdlTiming.Idle };

    /// <summary>Station <paramref name="s"/>'s capabilities: the defaults, with the row's overrides.</summary>
    public IReadOnlyDictionary<string, bool> Caps(Station s)
    {
        var over = MdlOptions.ParseCaps(s == Station.A ? CapsA : CapsB);
        var caps = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var atom in ManagementDataLinkMachine.CapabilityAtoms)
        {
            if (over.TryGetValue(atom, out var d))
            {
                if (d.Length != 1) throw new ArgumentException($"coupled capability `{atom}`: one value (t or f), not both");
                caps[atom] = d[0];
            }
            else caps[atom] = ManagementDataLinkMachine.DefaultCapability(atom);
        }
        return caps;
    }

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"mdl {Timing} {Routing} peer-xid {PeerXid} nm201 {Nm201}");
        if (LowLimitAt.Length > 0) sb.Append(" low ").Append(LowLimitAt);
        if (CapsA.Length > 0) sb.Append(" A:").Append(CapsA);
        if (CapsB.Length > 0) sb.Append(" B:").Append(CapsB);
        if (UndrawnIgnore) sb.Append(" undrawn-ignored");
        sb.Append(" checks ").Append(Checks);
        return sb.ToString();
    }
}

/// <summary>
/// An XID frame on the Data Link's channel carries its parameter fields as one
/// number in the N(r) slot, so a frame keeps the channel's one shape in both
/// tools (TwoStation.tla's XidCode and XidDecode). No Data Link arm reads N(r)
/// from an XID frame: it reaches only catch-alls.
/// </summary>
public static class XidCode
{
    private static int Of(OfField f) => !f.Present ? 0 : 1 + (f.Mod128 ? 1 : 0) + (f.SrejRej ? 2 : 0) + (f.Srej ? 4 : 0);

    public static int Encode(XidFields f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var cop = f.Cop switch { "half" => 1, "full" => 2, _ => 0 };
        return cop + 3 * Of(f.Of) + 27 * f.N1 + 162 * f.K + 972 * f.N2 + 5832 * f.T1;
    }

    public static XidFields Decode(int code)
    {
        var cop = (code % 3) switch { 1 => "half", 2 => "full", _ => "" };
        var of = code / 3 % 9;
        var ofField = of == 0 ? default : new OfField(true, ((of - 1) & 1) != 0, ((of - 1) & 2) != 0, ((of - 1) & 4) != 0);
        return new XidFields(cop, ofField, code / 27 % 6, code / 162 % 6, code / 972 % 6, code / 5832);
    }

    /// <summary>The Data Link frame that carries an MDL frame: an XID with its fields coded, or an FRMR that rejects an XID (data "xid").</summary>
    public static Frame ToFrame(XidFrame x)
    {
        ArgumentNullException.ThrowIfNull(x);
        return x.Type == "FRMR"
            ? new Frame("FRMR", Command: false, Pf: x.Pf, Nr: null, Ns: null, Data: x.Rejected ? RejectData : null)
            : new Frame("XID", x.Command, x.Pf, Nr: Encode(x.Fields), Ns: null, Data: null);
    }

    /// <summary>The data label of an FRMR that rejects an XID.</summary>
    public const string RejectData = "xid";
}
