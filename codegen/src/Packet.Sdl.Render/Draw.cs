namespace Packet.Sdl.Render;

using static Layout;
using static Svg;
using Pt = (double X, double Y);

/// <summary>One rendered page. Oy0 is where pieces start below the page origin
/// (piece y = Oy0 + Py); Header holds the boxes of the title, state symbol
/// and bus lines in page coordinates, for the checks. ViewBox is set on a
/// whole-state page.</summary>
public sealed record PageResult(string Svg, double MinSize, bool Overflow, double W, double H,
    double Oy0, List<(double X, double Y, double W, double H)> Header,
    (double X, double Y, double W, double H)? ViewBox = null);

/// <summary>What a whole-state drawing adds to a page: an anchor round each
/// event head, links on terminals and subroutine calls, and ids prefixed
/// with the figure id. Placed collects each anchor's box as drawn.</summary>
public sealed class WholeDraw
{
    public required string Fig { get; init; }
    public required Dictionary<N, string> Anchors { get; init; }
    public required Func<N, (string Href, string Title)?> Link { get; init; }
    public List<(N Head, string Id, double X, double Y, double W, double H)> Placed { get; } = [];
}

public static class Draw
{
    public const double CircleR = 16.0;

    private static double Cx(N n) => n.X + n.W / 2;

    public static void DrawSymbol(List<string> @out, Palette pal, N n, double ox, double oy, List<double> sizes)
    {
        var lines = Wrapped(n);
        double inner = n.W * InnerShare(n);
        double th = lines.Count * Line;
        var node = new Node
        {
            X = n.X + ox,
            Y = n.Y + oy,
            W = n.W,
            H = n.H,
            RefId = n.Shape is not null ? pal.RefId.GetValueOrDefault(n.Shape) : null,
            Shape = n.Shape is not null ? pal.Shape.GetValueOrDefault(n.Shape) : null,
            Labels =
            [
                new Label
                {
                    Text = string.Join("\n", lines),
                    X = (n.W - inner) / 2,
                    Y = (n.H - th) / 2 - Text * 0.2,
                    W = inner + 4,
                    Size = Text,
                },
            ],
        };
        sizes.AddRange(DrawNode(@out, node, pal.Resources));
    }

    /// <summary>In-page connector: a small circle with the continuation's letter.</summary>
    internal static void Circle(List<string> @out, double cxv, double top, string? label, List<double> sizes)
    {
        double cy = top + CircleR;
        @out.Add($"<circle cx=\"{Fnum(cxv)}\" cy=\"{Fnum(cy)}\" r=\"{Fnum(CircleR)}\" fill=\"#FFFFFF\" stroke=\"#000000\"/>");
        @out.Add($"<text x=\"{Fnum(cxv)}\" y=\"{Fnum(cy + Text * 0.35)}\" font-size=\"{Fnum(Text)}\" " +
                 $"text-anchor=\"middle\">{Esc(Py(label))}</text>");
        sizes.Add(Text);
    }

    /// <summary>Python's str() of an optional string.</summary>
    public static string Py(string? s) => s ?? "None";

    internal static void Connector(List<string> @out, double cxv, double top, List<string> lines, List<double> sizes)
    {
        double w = ConnW, h = ConnH;
        double x0 = cxv - w / 2, x1 = cxv + w / 2, yb = top + h * 0.62;
        @out.Add($"<polygon points=\"{Fnum(x0)},{Fnum(top)} {Fnum(x1)},{Fnum(top)} " +
                 $"{Fnum(x1)},{Fnum(yb)} {Fnum(cxv)},{Fnum(top + h)} {Fnum(x0)},{Fnum(yb)}\" " +
                 "fill=\"#FFFFFF\" stroke=\"#000000\"/>");
        for (int i = 0; i < lines.Count; i++)
        {
            @out.Add($"<text x=\"{Fnum(cxv)}\" y=\"{Fnum(top + 16 + i * Line)}\" font-size=\"{Fnum(Text)}\" " +
                     $"text-anchor=\"middle\">{Esc(lines[i])}</text>");
            sizes.Add(Text);
        }
    }

    private static void ConnectorRight(List<string> @out, double left, double cy, string label, List<double> sizes)
    {
        double w = ConnH, h = ConnW;
        double xb = left + w * 0.62;
        double y0 = cy - h / 2, y1 = cy + h / 2;
        @out.Add($"<polygon points=\"{Fnum(left)},{Fnum(y0)} {Fnum(xb)},{Fnum(y0)} " +
                 $"{Fnum(left + w)},{Fnum(cy)} {Fnum(xb)},{Fnum(y1)} {Fnum(left)},{Fnum(y1)}\" " +
                 "fill=\"#FFFFFF\" stroke=\"#000000\"/>");
        double tx = left + w * 0.4;
        @out.Add($"<text x=\"{Fnum(tx)}\" y=\"{Fnum(cy)}\" font-size=\"{Fnum(Text)}\" text-anchor=\"middle\" " +
                 $"dominant-baseline=\"central\" transform=\"rotate(-90 {Fnum(tx)} {Fnum(cy)})\">" +
                 $"{Esc(label)}</text>");
        sizes.Add(Text);
    }

    private static void Path(List<string> @out, IEnumerable<Pt> pts, bool arrow = true)
    {
        string d = "M " + string.Join(" L ", pts.Select(p => $"{Fnum(p.X)} {Fnum(p.Y)}"));
        @out.Add($"<path d=\"{d}\" fill=\"none\" stroke=\"#000000\" stroke-width=\"1\"" +
                 (arrow ? " marker-end=\"url(#arrow)\"" : "") + "/>");
    }

    private static void BranchLabel(List<string> @out, List<Pt> pts, string? lb, List<double> sizes,
        List<(double X, double Y0, double Y1)> verticals)
    {
        if (string.IsNullOrEmpty(lb)) return;
        var (x0, y0) = pts[0];
        var (x1, y1) = pts[1];
        double x, y;
        string anchor = "start";
        if (Math.Abs(y1 - y0) > Math.Abs(x1 - x0)) // leaves downwards
        {
            x = x0 + 5;
            y = y0 + 13;
        }
        else
        {
            // Beside the symbol's point, on the side the line leaves, and
            // past any line running down through it if the stub is long enough.
            int dir = x1 < x0 ? -1 : 1;
            anchor = dir < 0 ? "end" : "start";
            double w = Svg.EstWidth(lb, Text);
            x = x0 + 6 * dir;
            y = y0 - 5;
            for (bool moved = true; moved;)
            {
                moved = false;
                double lo = Math.Min(x, x + dir * w) - 2, hi = Math.Max(x, x + dir * w) + 2;
                foreach (var (vx, vy0, vy1) in verticals)
                {
                    if (vx <= lo || vx >= hi || vy1 <= y - Text || vy0 >= y + 2) continue;
                    double nx = vx + 5 * dir;
                    if (Math.Abs(nx + dir * w - x0) + 4 > Math.Abs(x1 - x0)) continue; // would leave its stub
                    x = nx;
                    moved = true;
                }
            }
        }
        @out.Add($"<text x=\"{Fnum(x)}\" y=\"{Fnum(y)}\" font-size=\"{Fnum(Text)}\" text-anchor=\"{anchor}\" " +
                 $"stroke=\"#FFFFFF\" stroke-width=\"3\" paint-order=\"stroke\">{Esc(lb)}</text>");
        sizes.Add(Text);
    }

    public static PageResult RenderPage(Palette pal, Model model, List<List<Piece>> pages, int idx, Dictionary<N, Piece> roots,
        WholeDraw? whole = null)
    {
        var page = pages[idx - 1];
        var @out = new List<string>();
        var sizes = new List<double>();
        string title = Names.FigureTitle(model);
        bool subs = model.Subroutines;
        // Subroutines have no state symbol or bus: each starts on its own.
        bool eventsPage = page.Any(pc => !pc.Cont) && !subs;

        double oy0 = eventsPage ? HeaderH : 70.0;
        double right = page.Max(pc => pc.Px + pc.Width);

        foreach (var pc in page)
        {
            double ox = pc.Px, oyp = oy0 + pc.Py;
            var verticals = new List<(double X, double Y0, double Y1)>();
            foreach (var e in pc.Edges)
                for (int i = 0; i + 1 < e.Pts.Count; i++)
                    if (e.Pts[i].X == e.Pts[i + 1].X)
                        verticals.Add((e.Pts[i].X + ox, Math.Min(e.Pts[i].Y, e.Pts[i + 1].Y) + oyp,
                                       Math.Max(e.Pts[i].Y, e.Pts[i + 1].Y) + oyp));
            foreach (var e in pc.Edges)
            {
                var q = e.Pts.Select(p => (p.X + ox, p.Y + oyp)).ToList();
                Path(@out, q);
                if (e.S.Kind is "decision" or "loop" or "loopt") BranchLabel(@out, q, e.Lb, sizes, verticals);
            }
            foreach (var n in pc.Nodes)
            {
                if (n.Kind == "conn_out")
                {
                    var tgt = roots[n.Ref!];
                    if (tgt.Page == idx)
                        Circle(@out, Cx(n) + ox, n.Y + oyp, tgt.Letter, sizes);
                    else
                        Connector(@out, Cx(n) + ox, n.Y + oyp, [$"Page {tgt.Page}", Py(tgt.Letter)], sizes);
                }
                else if (whole is not null)
                {
                    WholeSymbol(@out, pal, n, ox, oyp, sizes, whole);
                }
                else
                {
                    DrawSymbol(@out, pal, n, ox, oyp, sizes);
                }
            }
            if (pc.Cont)
            {
                var r = pc.Root;
                if (pc.SrcPages.Count == 1 && pc.SrcPages.Contains(idx))
                {
                    Circle(@out, Cx(r) + ox, oyp, pc.Letter, sizes);
                    Path(@out, [(Cx(r) + ox, oyp + 2 * CircleR), (Cx(r) + ox, r.Y + oyp)]);
                }
                else
                {
                    Connector(@out, Cx(r) + ox, oyp, [$"Page {idx}", Py(pc.Letter)], sizes);
                    Path(@out, [(Cx(r) + ox, oyp + ConnH), (Cx(r) + ox, r.Y + oyp)]);
                }
            }
        }

        double oy = oy0;
        var header = new List<(double X, double Y, double W, double H)>();
        // A line as a zero-width or zero-height box.
        void HLine(double x0, double x1, double y) => header.Add((Math.Min(x0, x1), y, Math.Abs(x1 - x0), 0));
        void VLine(double x, double y0, double y1) => header.Add((x, Math.Min(y0, y1), 0, Math.Abs(y1 - y0)));
        double headTop;
        double titleX, titleY;
        if (eventsPage)
        {
            double busY = oy - 28.0;
            var bands = new Dictionary<double, List<double>>();
            foreach (var pc in page)
            {
                if (pc.Cont) continue;
                if (!bands.TryGetValue(pc.Py, out var l)) bands[pc.Py] = l = [];
                l.AddRange(pc.Heads.Select(h => Cx(h) + pc.Px));
            }
            var bandTops = bands.Keys.Order().ToList();
            var heads = bands[bandTops[0]].Order().ToList();
            double first = heads[0];

            bool HasEvents(int i) => pages[i - 1].Any(pc => !pc.Cont);

            int? prevEv = null;
            for (int i = idx - 1; i > 0; i--)
                if (HasEvents(i)) { prevEv = i; break; }
            int? nextEv = null;
            for (int i = idx + 1; i <= pages.Count; i++)
                if (HasEvents(i)) { nextEv = i; break; }
            double symY = busY - 30 - 48;
            double symCy;
            if (prevEv is null)
            {
                var st = new N("term", [model.StateLabel], "State")
                {
                    W = BoxW,
                    H = 48.0,
                    X = first - BoxW / 2,
                    Y = symY,
                };
                DrawSymbol(@out, pal, st, 0, 0, sizes);
                header.Add((st.X, st.Y, st.W, st.H));
                Path(@out, [(first, symY + 48), (first, busY)], arrow: false);
                symCy = symY + 24;
            }
            else
            {
                Connector(@out, first, symY - 8, [$"Page {idx}"], sizes);
                header.Add((first - ConnW / 2, symY - 8, ConnW, ConnH));
                Path(@out, [(first, symY - 8 + ConnH), (first, busY)], arrow: false);
                symCy = symY + 20;
            }
            foreach (var bt in bandTops)
            {
                double by = busY + bt;
                foreach (var hx in bands[bt])
                {
                    Path(@out, [(hx, by), (hx, oy + bt)]);
                    VLine(hx, by, oy + bt);
                }
            }
            double leftX = page.Min(pc => pc.Px);
            double tw = EstWidth(title, TitleSize);
            if (first - ConnW / 2 - leftX > tw + 40)
                // Continuations on the left leave room above them.
                titleX = leftX + tw / 2;
            else
                titleX = Math.Max((leftX + right) / 2, first + BoxW / 2 + 30 + tw / 2);
            double end = Math.Max(right + 20, titleX + tw / 2 + 20);
            if (bandTops.Count > 1)
            {
                // Further rows hang off a trunk down the right-hand side.
                Path(@out, [(first, busY), (end, busY), (end, busY + bandTops[^1])], arrow: false);
                HLine(first, end, busY);
                VLine(end, busY, busY + bandTops[^1]);
                foreach (var bt in bandTops.Skip(1))
                {
                    Path(@out, [(end, busY + bt), (bands[bt].Min(), busY + bt)], arrow: false);
                    HLine(end, bands[bt].Min(), busY + bt);
                }
            }
            if (nextEv is not null)
            {
                Path(@out, [(first, busY), (end, busY), (end, symCy), (end + 24, symCy)]);
                HLine(first, end, busY);
                ConnectorRight(@out, end + 24, symCy, $"Page {nextEv}", sizes);
                header.Add((end + 24, symCy - ConnW / 2, ConnH, ConnW));
                right = end + 24 + ConnH;
            }
            else if (bandTops.Count > 1)
            {
                right = end;
            }
            else
            {
                Path(@out, [(first, busY), (heads[^1], busY)], arrow: false);
                HLine(first, heads[^1], busY);
            }
            headTop = symCy - TitleSize;
            titleY = symCy + TitleSize * 0.35;
        }
        else
        {
            titleX = Math.Max(right / 2, EstWidth(title, TitleSize) / 2);
            titleY = 30.0;
            headTop = 0.0;
        }
        @out.Add($"<text x=\"{Fnum(titleX)}\" y=\"{Fnum(titleY)}\" font-size=\"{Fnum(TitleSize)}\" " +
                 $"text-anchor=\"middle\">{Esc(title)}</text>");
        sizes.Add(TitleSize);
        double titleW = EstWidth(title, TitleSize);
        header.Add((titleX - titleW / 2, titleY - TitleSize * 0.8, titleW, TitleSize));
        right = Math.Max(right, titleX + EstWidth(title, TitleSize) / 2);

        double bottom = page.Max(pc => pc.Py + pc.Height) + oy;
        double minX = -PieceGap, minY = headTop - 20;
        double w = Math.Max(right + PieceGap - minX, 1.0);
        double h = bottom + 20 - minY;
        // Fixed scale and the full A4 width, so text is the same size in every
        // figure however it is displayed; the height is trimmed to the content.
        const double margin = PageMarginMm / MmPerUnit;
        const double vbW = PageWMm / MmPerUnit;
        double vbH = h + 2 * margin;
        double vbX = minX - margin, vbY = minY - margin;
        if (whole is not null) return WholePage(@out, sizes, whole, minX, minY, w, h, oy0, header);
        bool overflow = w > AreaW + 1 || h > AreaH + 1;
        var svg = new List<string>
        {
            $"<svg xmlns=\"{SvgNs}\" width=\"{Fnum(PageWMm)}mm\" height=\"{Fnum(vbH * MmPerUnit)}mm\" " +
            $"viewBox=\"{Fnum(vbX)} {Fnum(vbY)} {Fnum(vbW)} {Fnum(vbH)}\" " +
            $"font-family=\"{FontFamily}\">",
            ArrowDefs,
            $"<rect x=\"{Fnum(vbX)}\" y=\"{Fnum(vbY)}\" width=\"{Fnum(vbW)}\" " +
            $"height=\"{Fnum(vbH)}\" fill=\"#FFFFFF\"/>",
        };
        svg.AddRange(@out);
        svg.Add("</svg>");
        return new PageResult(string.Join("\n", svg) + "\n", sizes.Min(), overflow, w, h, oy0, header);
    }

    private static void WholeSymbol(List<string> @out, Palette pal, N n, double ox, double oy, List<double> sizes,
        WholeDraw whole)
    {
        var link = whole.Link(n);
        if (whole.Anchors.TryGetValue(n, out var id))
        {
            @out.Add($"<g id=\"{id}\">");
            whole.Placed.Add((n, id, n.X + ox, n.Y + oy, n.W, n.H));
        }
        if (link is { } l) @out.Add($"<a href=\"{EscAttr(l.Href)}\"><title>{Esc(l.Title)}</title>");
        DrawSymbol(@out, pal, n, ox, oy, sizes);
        if (link is not null) @out.Add("</a>");
        if (id is not null) @out.Add("</g>");
    }

    private static string EscAttr(string s) => Esc(s).Replace("\"", "&quot;");

    /// <summary>A whole-state page: one canvas in layout units, no paper. Every
    /// id it defines and every url(#...) reference carries the figure id, so
    /// several can share one HTML page.</summary>
    private static PageResult WholePage(List<string> @out, List<double> sizes, WholeDraw whole,
        double x, double y, double w, double h, double oy0, List<(double X, double Y, double W, double H)> header)
    {
        string fig = whole.Fig;
        var svg = new List<string>
        {
            $"<svg xmlns=\"{SvgNs}\" width=\"{Fnum(w)}\" height=\"{Fnum(h)}\" " +
            $"viewBox=\"{Fnum(x)} {Fnum(y)} {Fnum(w)} {Fnum(h)}\" " +
            $"font-family=\"{FontFamily}\" data-figure=\"{EscAttr(fig)}\">",
            ArrowDefs,
            $"<rect x=\"{Fnum(x)}\" y=\"{Fnum(y)}\" width=\"{Fnum(w)}\" height=\"{Fnum(h)}\" fill=\"#FFFFFF\"/>",
        };
        svg.AddRange(@out);
        svg.Add("</svg>");
        string text = PrefixIds(string.Join("\n", svg) + "\n", fig);
        return new PageResult(text, sizes.Min(), false, w, h, oy0, header, (x, y, w, h));
    }

    /// <summary>Prefix every id="..." and url(#...) not already carrying
    /// "fig-" with it.</summary>
    public static string PrefixIds(string svg, string fig)
    {
        string p = System.Text.RegularExpressions.Regex.Escape(fig + "-");
        svg = System.Text.RegularExpressions.Regex.Replace(svg, $" id=\"(?!{p})", $" id=\"{fig}-");
        return System.Text.RegularExpressions.Regex.Replace(svg, $@"url\(#(?!{p})", $"url(#{fig}-");
    }
}
