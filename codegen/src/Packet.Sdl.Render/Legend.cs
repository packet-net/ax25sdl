namespace Packet.Sdl.Render;

using static Layout;
using static Svg;

/// <summary>Figure C1.1, the SDL symbol definitions: every symbol the pages
/// use, drawn by the same code at the same size, with an example taken
/// from the Data Link figures and the name Appendix C1.2 gives it.</summary>
public static class Legend
{
    public const string Fig = "figc1.1";

    private sealed record Entry(string Kind, string Shape, string[] Lines, string Name, double W, double H);

    private static readonly Entry[][] Columns =
    [
        [
            new("term", "State", ["0 Disconnected"], "State", BoxW, 48),
            new("head", "Signal reception from upper layer", ["DL-CONNECT.Request"],
                "Signal Reception from Upper Layer", BoxW, BoxH),
            new("head", "Signal reception from lower layer", ["SABM"],
                "Signal Reception from Lower Layer", BoxW, BoxH),
            new("box", "Signal generation to upper layer", ["DL-UNIT-DATA.Indication"],
                "Signal Generation to Upper Layer", BoxW, BoxH),
            new("box", "Signal generation to lower layer", ["DISC (P = 1)"],
                "Signal Generation to Lower Layer", BoxW, BoxH),
            new("box", "Internal Signal Generation", ["Push on I Frame Queue"],
                "Internal Signal Generation", BoxW, BoxH),
            new("head", "Internal Signal Reception", ["I Frame Pops Off I Frame Queue"],
                "Internal Signal Reception", BoxW, BoxH),
            new("head", "Signal reception from upper layer", ["Timer T1 Expiry"], "Timer Expiry", BoxW, BoxH),
        ],
        [
            new("box", "Save a signal until a new state is reached", [],
                "Save a Signal Until a New State Is Reached", BoxW, BoxH),
            new("box", "Processing description", ["Stop T3", "Start T1"], "Processing Description", BoxW, BoxH),
            new("decision", "Test or decision", ["Peer Receiver Busy?"], "Test or Decision", DecW, DecH),
            new("box", "Subroutine call", ["Establish Data Link"], "Subroutine Call", BoxW, BoxH),
            new("head", "Subroutine start", ["Establish Data Link"], "Subroutine Start", BoxW, BoxH),
            new("ret", "", [], "Return from Subroutine", 52, 52),
            new("circle", "", ["A"], "Connector Within a Page", 2 * Draw.CircleR, 2 * Draw.CircleR),
            new("conn", "", ["Page 2", "A"], "Connector to Another Page", ConnW, ConnH),
        ],
    ];

    private static readonly string[] Footer =
    [
        "Upper layer on the left, lower layer on the right.",
        "A signal generated points outwards; a signal received points inwards.",
    ];

    private const double SymbolSlot = 150.0; // the widest symbol, decisions, plus room
    private const double NameGap = 24.0;
    private const double ColumnPitch = 520.0;
    private const double RowGap = 26.0;

    /// <summary>The figure as one SVG page, and the smallest text on it.</summary>
    public static (string Svg, double MinSize) Render(Palette pal)
    {
        var @out = new List<string>();
        var sizes = new List<double>();
        int rows = Columns.Max(c => c.Length);
        double y = 0.0;
        for (int r = 0; r < rows; r++)
        {
            double rowH = Columns.Where(c => r < c.Length).Max(c => c[r].H);
            for (int col = 0; col < Columns.Length; col++)
            {
                if (r >= Columns[col].Length) continue;
                var e = Columns[col][r];
                double x0 = col * ColumnPitch;
                double cx = x0 + SymbolSlot / 2;
                double top = y + (rowH - e.H) / 2;
                switch (e.Kind)
                {
                    case "circle":
                        Draw.Circle(@out, cx, top, e.Lines[0], sizes);
                        break;
                    case "conn":
                        Draw.Connector(@out, cx, top, [.. e.Lines], sizes);
                        break;
                    default:
                        var n = new N(e.Kind, e.Lines, e.Shape) { X = cx - e.W / 2, Y = top, W = e.W, H = e.H };
                        Draw.DrawSymbol(@out, pal, n, 0, 0, sizes);
                        break;
                }
                double ty = y + rowH / 2 + Text * 0.35;
                @out.Add($"<text x=\"{Fnum(x0 + SymbolSlot + NameGap)}\" y=\"{Fnum(ty)}\" " +
                         $"font-size=\"{Fnum(Text)}\">{Esc(e.Name)}</text>");
                sizes.Add(Text);
            }
            y += rowH + RowGap;
        }
        y += 10;
        foreach (var line in Footer)
        {
            @out.Add($"<text x=\"0\" y=\"{Fnum(y + Text)}\" font-size=\"{Fnum(Text)}\">{Esc(line)}</text>");
            sizes.Add(Text);
            y += Line;
        }

        // Same scale and A4 width as the state pages; height trimmed to content.
        const double margin = PageMarginMm / MmPerUnit;
        const double vbW = PageWMm / MmPerUnit;
        double vbH = y + 2 * margin;
        // Centred in the page width: the columns are narrower than A4.
        double contentW = (Columns.Length - 1) * ColumnPitch + SymbolSlot + NameGap +
                          Columns[^1].Max(e => EstWidth(e.Name, Text));
        double vbX = -(vbW - contentW) / 2, vbY = -margin;
        var svg = new List<string>
        {
            $"<svg xmlns=\"{SvgNs}\" width=\"{Fnum(PageWMm)}mm\" height=\"{Fnum(vbH * MmPerUnit)}mm\" " +
            $"viewBox=\"{Fnum(vbX)} {Fnum(vbY)} {Fnum(vbW)} {Fnum(vbH)}\" font-family=\"{FontFamily}\">",
            ArrowDefs,
            $"<rect x=\"{Fnum(vbX)}\" y=\"{Fnum(vbY)}\" width=\"{Fnum(vbW)}\" height=\"{Fnum(vbH)}\" fill=\"#FFFFFF\"/>",
        };
        svg.AddRange(@out);
        svg.Add("</svg>");
        return (string.Join("\n", svg) + "\n", sizes.Min());
    }
}
