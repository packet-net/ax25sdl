namespace Packet.Sdl.Render;

using Pt = (double X, double Y);

public sealed record Edge(N S, N T, string? Lb, List<Pt> Pts);

/// <summary>An event column (or a group of events sharing symbols, each with its
/// own head under the bus), or a continuation cut off one.</summary>
public sealed class Piece
{
    public Piece(List<N> heads, string evt)
    {
        Heads = heads;
        Root = heads[0];
        Event = evt;
        Cont = Root.Kind != "head";
    }

    public Piece(N head, string evt) : this([head], evt) { }

    public List<N> Heads { get; }
    public N Root { get; }
    public string Event { get; }
    public bool Cont { get; }
    public List<N> Nodes { get; set; } = [];
    public List<Edge> Edges { get; set; } = [];
    public int Lanes { get; set; } = 1;
    public double Width { get; set; } = Layout.Pitch;
    public double Height { get; set; }
    public double Px { get; set; } // position on its page
    public double Py { get; set; }
    public string? Letter { get; set; }
    public int? Page { get; set; }
    public Piece? Src { get; set; }
    public HashSet<int> SrcPages { get; set; } = [];
    public double BandTop { get; set; }
}

public static class Layout
{
    // Paper and scale. Text is 12 units; MinFontPt fixes units per mm.
    public const double PageWMm = 297.0, PageHMm = 210.0, PageMarginMm = 10.0;
    public const double MinFontPt = 4.8; // what the 1998 figures print at on A4
    public const double PtMm = 25.4 / 72.0;
    public const double Text = 12.0;
    public const double MmPerUnit = MinFontPt * PtMm / Text;
    public const double AreaW = (PageWMm - 2 * PageMarginMm) / MmPerUnit;
    public const double AreaH = (PageHMm - 2 * PageMarginMm) / MmPerUnit;

    // Layout, in units.
    public const double Pitch = 160.0; // nominal lane width
    public const double LaneGap = 26.0; // between the widest symbols of neighbouring lanes; the gutter
    public const double TermW = 112.0;
    public const double BoxW = 130.0, BoxH = 56.0;
    public const double DecW = 140.0, DecH = 84.0;
    public const double GapY = 30.0;
    public const double ConnW = 70.0, ConnH = 56.0;
    public const double HeaderH = 130.0; // title, state symbol and bus above the event heads
    public const double PieceGap = 24.0;
    public const double TitleSize = 30.0;
    public const double BandGap = 60.0; // above a second row of event heads, for its bus
    public const double Line = Text * Svg.LinePitch;

    // -- sizes and text --

    // Share of a symbol's width that text may use: diamonds and the notched
    // signal symbols lose their points.
    private static readonly Dictionary<string, double> Inner = new()
    {
        ["Test or decision"] = 0.62,
        ["Processing description"] = 0.9,
        ["Subroutine call"] = 0.76,
        ["State"] = 0.82,
        // The internal signal symbols lose a bar on one side and a point on the other.
        ["Internal Signal Generation"] = 0.62,
        ["Internal Signal Reception"] = 0.62,
    };

    public static double InnerShare(N n) => n.Shape is not null && Inner.TryGetValue(n.Shape, out var v) ? v : 0.72;

    private static bool IsDec(N n) => n.Kind is "decision" or "loop" or "loopt";

    /// <summary>Greedy word wrap that may also break after a hyphen, as the printed
    /// figures do ("DL-" / "DISCONNECT").</summary>
    public static List<string> Wrap(string text, double maxW)
    {
        // Keep a parenthesised group such as "(P = 0)" on one line, if it fits.
        var toks = new List<string>();
        int depth = 0;
        foreach (var w in text.Split(' '))
        {
            if (depth > 0 && toks.Count > 0) toks[^1] += " " + w;
            else toks.Add(w);
            depth += w.Count(ch => ch == '(') - w.Count(ch => ch == ')');
        }
        if (toks.Any(t => t.Contains(' ', StringComparison.Ordinal) && Svg.EstWidth(t, Text) > maxW))
            toks = [.. text.Split(' ')];
        // Pieces: (text, glued to the previous piece). A too-wide word splits
        // after its hyphens and dots, then pieces fill lines greedily.
        var pieces = new List<(string, bool)>();
        foreach (var w in toks)
        {
            var parts = Svg.EstWidth(w, Text) > maxW ? SplitAfterHyphens(w) : [w];
            for (int i = 0; i < parts.Count; i++) pieces.Add((parts[i], i > 0));
        }
        var lines = new List<string>();
        string cur = "";
        foreach (var (w, glued) in pieces)
        {
            string cand = cur.Length == 0 ? w : cur + (glued ? "" : " ") + w;
            if (cur.Length > 0 && Svg.EstWidth(cand, Text) > maxW)
            {
                lines.Add(cur);
                cur = w;
            }
            else
            {
                cur = cand;
            }
        }
        if (cur.Length > 0) lines.Add(cur);
        return lines;
    }

    /// <summary><c>re.split(r"(?&lt;=[-.])(?=[A-Z])", w)</c>.</summary>
    private static List<string> SplitAfterHyphens(string w)
    {
        var parts = new List<string>();
        int start = 0;
        for (int i = 1; i < w.Length; i++)
        {
            if (w[i - 1] is '-' or '.' && w[i] is >= 'A' and <= 'Z')
            {
                parts.Add(w[start..i]);
                start = i;
            }
        }
        parts.Add(w[start..]);
        return parts;
    }

    public static List<string> Wrapped(N n)
    {
        double w = n.W != 0 ? n.W : (IsDec(n) ? DecW : BoxW);
        var o = new List<string>();
        foreach (var ln in n.Lines) o.AddRange(Wrap(ln, w * InnerShare(n)));
        return o;
    }

    public static void Size(N n)
    {
        if (n.Kind == "ret")
        {
            n.W = n.H = 52.0;
        }
        else if (IsDec(n))
        {
            n.W = DecW;
            n.H = Math.Max(DecH, Wrapped(n).Count * Line * 1.9);
        }
        else if (n.Kind == "conn_out")
        {
            n.W = ConnW;
            n.H = ConnH;
        }
        else if (n.Kind == "term")
        {
            // Taller when a long state name wraps to a third line.
            n.W = TermW;
            n.H = Math.Max(48.0, Wrapped(n).Count * Line + 16);
        }
        else
        {
            n.W = BoxW;
            n.H = Math.Max(BoxH, Wrapped(n).Count * Line + 16);
        }
    }

    // -- piece layout --

    public static List<(string? Lb, N C)> OrderKidsP(N n, Func<N, int> sz)
    {
        var kids = new List<(string? Lb, N C)>(n.PKids!);
        if (n.Kind == "loop")
        {
            var body = new List<(string? Lb, N C)>();
            if (n.Body is not null) body.Add(("Yes", n.Body));
            body.AddRange(kids);
            return body;
        }
        if (n.Kind != "decision" || kids.Count < 2) return kids;
        return [.. kids.OrderBy(kv => -sz(kv.C)).ThenBy(kv => kv.Lb != "No" ? 1 : 0)];
    }

    private static double Cx(N n) => n.X + n.W / 2;

    private readonly record struct Fp(int La, double A0, double A1);

    /// <summary>Lay out one piece. <paramref name="roots"/> holds every piece root;
    /// an edge into one other than p.Root becomes an off-page connector. Returns
    /// the nodes that must be cut into continuations (unroutable joins), or [].</summary>
    public static List<N> LayoutPiece(Piece p, Dictionary<N, Piece> roots)
    {
        double top0 = p.Cont ? ConnH + GapY : 0.0;
        // Collect this piece's nodes; replace edges into other pieces.
        var nodes = new List<N>();
        var seen = new HashSet<N>();
        var stack = new Stack<N>();
        // Python's stack is list(reversed(heads)) popped from the end: heads[0] first.
        for (int i = p.Heads.Count - 1; i >= 0; i--) stack.Push(p.Heads[i]);
        var outOf = new Dictionary<(N, string?, N), N>();
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (!seen.Add(n)) continue;
            nodes.Add(n);
            var kids = new List<(string? Lb, N C)>();
            foreach (var (lb, c) in n.Kids)
            {
                if (roots.TryGetValue(c, out var owner) && owner != p)
                {
                    if (!outOf.TryGetValue((n, lb, c), out var stub))
                    {
                        stub = new N("conn_out", [], null) { Ref = c };
                        outOf[(n, lb, c)] = stub;
                    }
                    kids.Add((lb, stub));
                }
                else
                {
                    kids.Add((lb, c));
                }
            }
            n.PKids = kids;
            var nxt = kids.Select(k => k.C).ToList();
            if (n.Body is not null) nxt.Add(n.Body);
            for (int i = nxt.Count - 1; i >= 0; i--) stack.Push(nxt[i]);
        }
        foreach (var n in nodes)
        {
            if (n.PKids is null || n.Kind == "conn_out") n.PKids = [];
            Size(n);
        }

        // Subtree sizes for branch order.
        var memo = new Dictionary<N, int>();
        int Sz(N n)
        {
            if (!memo.TryGetValue(n, out int v))
            {
                memo[n] = 1;
                v = 1 + n.PKids!.Sum(kc => Sz(kc.C)) + (n.Body is not null ? Sz(n.Body) : 0);
                memo[n] = v;
            }
            return v;
        }

        // y: below every parent (loop-back edges excluded).
        var parents = nodes.ToDictionary(n => n, _ => new List<N>());
        foreach (var n in nodes)
            foreach (var (_, c) in OrderKidsP(n, Sz))
                parents[c].Add(n);
        var indeg = nodes.ToDictionary(n => n, n => parents[n].Count);
        foreach (var n in nodes) n.Top = 0.0;
        var ready = new List<N>(p.Heads);
        foreach (var h in p.Heads) h.Top = top0;
        while (ready.Count > 0)
        {
            var n = ready[0];
            ready.RemoveAt(0);
            foreach (var (_, c) in OrderKidsP(n, Sz))
            {
                c.Top = Math.Max(c.Top, n.Bottom + GapY);
                indeg[c] -= 1;
                if (indeg[c] == 0) ready.Add(c);
            }
        }

        // x: lanes, by footprint packing. Entries are (lane, y0, y1).
        var claimed = new HashSet<N>();
        var joins = new List<(N S, N C, string? Lb)>();

        static bool Free(List<Fp> entries, List<Fp> add)
        {
            foreach (var a in add)
                foreach (var b in entries)
                    if (a.La == b.La && a.A0 < b.A1 + 6 && b.A0 < a.A1 + 6)
                        return false;
            return true;
        }

        (List<Fp>, List<N>) FootPrint(N n)
        {
            claimed.Add(n);
            n.Rel = 0;
            var entries = new List<Fp> { new(0, n.Top, n.Bottom) };
            var members = new List<N> { n };
            var ok = OrderKidsP(n, Sz);
            for (int idx = 0; idx < ok.Count; idx++)
            {
                var (lb, c) = ok[idx];
                if (claimed.Contains(c))
                {
                    joins.Add((n, c, lb));
                    // A join from the bottom keeps room for its first turn,
                    // so no other line passes just under the symbol.
                    bool sideExit = (n.Kind is "decision" or "loop") && lb is not null && ok[0].C != c;
                    if (!sideExit) entries.Add(new(0, n.Bottom, n.Bottom + 12));
                    continue;
                }
                var (subEntries, subMembers) = FootPrint(c);
                int k;
                List<Fp> edge;
                if (idx == 0)
                {
                    k = 0;
                    edge = [new(0, n.Bottom, c.Top)];
                }
                else
                {
                    double cy = n.Top + n.H / 2;
                    k = 1;
                    while (true)
                    {
                        edge = [];
                        for (int j = 1; j < k; j++) edge.Add(new(j, cy - 2, cy + 2));
                        edge.Add(new(k, cy - 2, c.Top));
                        int kk = k;
                        var shifted = subEntries.Select(e => e with { La = e.La + kk }).ToList();
                        if (Free(entries, [.. shifted, .. edge])) break;
                        k++;
                    }
                }
                foreach (var m in subMembers) m.Rel += k;
                int k2 = k;
                entries.AddRange(subEntries.Select(e => e with { La = e.La + k2 }));
                entries.AddRange(edge);
                members.AddRange(subMembers);
            }
            return (entries, members);
        }

        var (allEntries, allMembers) = FootPrint(p.Heads[0]);
        int last = 0;
        foreach (var h in p.Heads.Skip(1))
        {
            // Further heads of a group go to the right, in order, as close as
            // their symbols allow.
            var (subEntries, subMembers) = FootPrint(h);
            int k = last + 1;
            while (!Free(allEntries, subEntries.Select(e => e with { La = e.La + k }).ToList())) k++;
            foreach (var m in subMembers) m.Rel += k;
            allEntries.AddRange(subEntries.Select(e => e with { La = e.La + k }));
            allMembers.AddRange(subMembers);
            last = k;
        }
        int lo = allMembers.Min(m => m.Rel);
        foreach (var m in nodes) m.Lane = m.Rel - lo;
        p.Lanes = nodes.Max(m => m.Lane) + 1;
        // Each lane is as wide as its widest symbol, so a lane of terminals is
        // narrower than one with a decision in it.
        var laneW = new List<double>();
        for (int la = 0; la < p.Lanes; la++)
        {
            var ws = nodes.Where(m => m.Lane == la).Select(m => m.W).ToList();
            laneW.Add(LaneGap + (ws.Count > 0 ? ws.Max() : BoxW));
        }
        var laneX = new List<double> { 0.0 };
        foreach (var w in laneW) laneX.Add(laneX[^1] + w);
        foreach (var m in nodes)
        {
            m.LaneL = laneX[m.Lane];
            m.LaneR = laneX[m.Lane + 1];
            m.X = m.LaneL + (laneW[m.Lane] - m.W) / 2;
            m.Y = m.Top;
        }
        p.Nodes = nodes;
        p.Width = laneX[^1];
        p.Height = nodes.Max(m => m.Bottom);

        // Edges.
        p.Edges = [];

        bool Clear(List<Pt> pts, N s, N t)
        {
            // No segment crosses a symbol. Only the first segment may touch the
            // source and only the last the target.
            int nseg = pts.Count - 1;
            for (int i = 0; i < nseg; i++)
            {
                var (x0, y0) = pts[i];
                var (x1, y1) = pts[i + 1];
                double sx0 = Math.Min(x0, x1), sx1 = Math.Max(x0, x1);
                double sy0 = Math.Min(y0, y1), sy1 = Math.Max(y0, y1);
                foreach (var m in nodes)
                {
                    if ((m == s && i == 0) || (m == t && i == nseg - 1)) continue;
                    double rx = m.X, ry = m.Y, rw = m.W, rh = m.H;
                    if (sx0 < rx + rw + 3 && rx - 3 < sx1 && sy0 < ry + rh + 3 && ry - 3 < sy1) return false;
                }
            }
            return true;
        }

        var cut = new List<N>();
        var joinSet = joins.Select(j => (j.S, j.C, j.Lb)).ToHashSet();
        foreach (var n in nodes)
        {
            var kids = OrderKidsP(n, Sz);
            for (int idx = 0; idx < kids.Count; idx++)
            {
                var (lb, c) = kids[idx];
                if (joinSet.Contains((n, c, lb))) continue;
                p.Edges.Add(new Edge(n, c, lb, PrimaryRoute(n, c, idx)));
            }
            if (n.Kind == "loopt" && seen.Contains(n.BackTo!))
                p.Edges.Add(new Edge(n, n.BackTo!, n.BackLabel, TailBackRoute(n, n.BackTo!)));
            if (n.LoopBack is { } lbBack && seen.Contains(lbBack))
                p.Edges.Add(new Edge(n, lbBack, null, LoopBackRoute(n, lbBack)));
        }
        // Joins: of the routes that clear every symbol, the one crossing the
        // fewest other lines, else the first. A second pass revisits each
        // choice now that every join has a route.
        var boundaries = laneX.ToHashSet();
        int fixedEdges = p.Edges.Count;
        var pending = new List<(N S, N T, string? Lb, List<List<Pt>> Cands)>();
        foreach (var (s, t, lb) in joins)
        {
            bool side = (s.Kind is "decision" or "loop") && lb is not null
                        && OrderKidsP(s, Sz)[0].C != t;
            bool left = side && s.Kind == "decision" && Cx(t) <= Cx(s) + 0.01;
            var cands = JoinRoutes(s, t, side, left).Where(pts => Clear(pts, s, t)).ToList();
            if (cands.Count == 0) cut.Add(t);
            else pending.Add((s, t, lb, cands));
        }
        var pick = new int[pending.Count];
        for (int pass = 0; pass < 2; pass++)
        {
            for (int j = 0; j < pending.Count; j++)
            {
                var (s, t, lb, cands) = pending[j];
                var others = p.Edges.Take(fixedEdges).ToList();
                for (int o = 0; o < pending.Count; o++)
                    if (o != j && (pass > 0 || o < j))
                        others.Add(new Edge(pending[o].S, pending[o].T, pending[o].Lb, pending[o].Cands[pick[o]]));
                int best = pass > 0 ? pick[j] : 0;
                double bestCost = RouteCost(cands[best], t, others, boundaries);
                for (int c = 0; c < cands.Count; c++)
                {
                    double cost = RouteCost(cands[c], t, others, boundaries);
                    if (cost < bestCost - 1e-9)
                    {
                        best = c;
                        bestCost = cost;
                    }
                }
                pick[j] = best;
            }
        }
        for (int j = 0; j < pending.Count; j++)
            p.Edges.Add(new Edge(pending[j].S, pending[j].T, pending[j].Lb, [.. pending[j].Cands[pick[j]]]));

        p.Width = AssignTracks(p, laneX);
        return cut;
    }

    // -- gutter tracks --

    /// <summary>Space between neighbouring lines in one gutter.</summary>
    public const double TrackGap = 12.0;

    /// <summary>Lines closer than this vertically count as side by side.</summary>
    private const double TrackClear = 12.0;

    /// <summary>The vertical segment of a route that runs down a gutter (a lane
    /// boundary), or -1.</summary>
    private static int GutterSeg(List<Pt> pts, HashSet<double> boundaries)
    {
        for (int i = 0; i + 1 < pts.Count; i++)
            if (pts[i].X == pts[i + 1].X && pts[i].Y != pts[i + 1].Y && boundaries.Contains(pts[i].X))
                return i;
        return -1;
    }

    private static List<Pt> ShiftSeg(List<Pt> pts, int seg, double dx)
    {
        var q = new List<Pt>(pts);
        q[seg] = (q[seg].X + dx, q[seg].Y);
        q[seg + 1] = (q[seg + 1].X + dx, q[seg + 1].Y);
        return q;
    }

    /// <summary>Proper crossings between two routes: a horizontal segment of one
    /// passing through a vertical segment of the other. Lines that meet end to
    /// side (a join) or run along each other do not count.</summary>
    public static int Crossings(List<Pt> a, List<Pt> b)
    {
        const double e = 0.01;
        int n = 0;
        for (int i = 0; i + 1 < a.Count; i++)
        {
            for (int j = 0; j + 1 < b.Count; j++)
            {
                var (a0, a1, b0, b1) = (a[i], a[i + 1], b[j], b[j + 1]);
                bool ah = Math.Abs(a0.Y - a1.Y) < e, av = Math.Abs(a0.X - a1.X) < e;
                bool bh = Math.Abs(b0.Y - b1.Y) < e, bv = Math.Abs(b0.X - b1.X) < e;
                (Pt, Pt, Pt, Pt)? hv = ah && bv ? (a0, a1, b0, b1) : av && bh ? (b0, b1, a0, a1) : null;
                if (hv is not { } q) continue;
                var (h0, h1, v0, v1) = q;
                double x = v0.X, y = h0.Y;
                if (x > Math.Min(h0.X, h1.X) + e && x < Math.Max(h0.X, h1.X) - e
                    && y > Math.Min(v0.Y, v1.Y) + e && y < Math.Max(v0.Y, v1.Y) - e)
                    n++;
            }
        }
        return n;
    }

    /// <summary>How many lines a candidate join route crosses. A route sharing a
    /// gutter with others will get a track of its own, beside them on one side
    /// or the other, so it is scored on whichever side crosses less.</summary>
    private static double RouteCost(List<Pt> pts, N t, List<Edge> others, HashSet<double> boundaries)
    {
        var es = others.Where(e => e.T != t).ToList();
        int Count(List<Pt> r) => es.Sum(e => Crossings(r, e.Pts));
        int g = GutterSeg(pts, boundaries);
        if (g < 0) return Count(pts);
        return Math.Min(Count(ShiftSeg(pts, g, 0.5)), Count(ShiftSeg(pts, g, -0.5)));
    }

    /// <summary>Give every line that runs down a gutter a track of its own, so
    /// lines to different targets never share one. Lines to the same target
    /// that overlap share a track (they join there). Overlapping tracks are
    /// ordered to cross as few lines as possible, so a line from higher up to
    /// a lower target takes the outer track. Gutters are widened to fit their
    /// tracks. Returns the piece's new width.</summary>
    private static double AssignTracks(Piece p, List<double> laneX)
    {
        var boundaries = laneX.ToHashSet();
        var edges = p.Edges;
        // One item per gutter line: edge, segment, gutter, span.
        var items = new List<(int E, int Seg, int B, double Y0, double Y1)>();
        for (int e = 0; e < edges.Count; e++)
        {
            int g = GutterSeg(edges[e].Pts, boundaries);
            if (g < 0) continue;
            // Every route shape runs down at most one gutter.
            if (GutterSeg(edges[e].Pts.Skip(g + 1).ToList(), boundaries) >= 0)
                throw new InvalidOperationException("a route runs down two gutters");
            var (a, b) = (edges[e].Pts[g], edges[e].Pts[g + 1]);
            items.Add((e, g, laneX.IndexOf(a.X), Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y)));
        }
        static bool Overlap(double a0, double a1, double b0, double b1, double m) => a0 < b1 + m && b0 < a1 + m;

        // Groups: items in one gutter, to one target, that overlap.
        var grp = Enumerable.Range(0, items.Count).ToArray();
        int Find(int i) => grp[i] == i ? i : grp[i] = Find(grp[i]);
        for (int i = 0; i < items.Count; i++)
            for (int j = i + 1; j < items.Count; j++)
                if (items[i].B == items[j].B && edges[items[i].E].T == edges[items[j].E].T
                    && Overlap(items[i].Y0, items[i].Y1, items[j].Y0, items[j].Y1, 0))
                    grp[Find(i)] = Find(j);
        var groups = Enumerable.Range(0, items.Count).GroupBy(Find)
            .Select(gr => gr.ToList())
            .Select(m => (B: items[m[0]].B, Y0: m.Min(i => items[i].Y0), Y1: m.Max(i => items[i].Y1), Members: m))
            .ToList();

        var track = new int[groups.Count];
        var compN = new int[groups.Count];
        var gutterN = new int[laneX.Count];
        foreach (var b in groups.Select(g => g.B).Distinct())
        {
            var inB = Enumerable.Range(0, groups.Count).Where(g => groups[g].B == b).ToList();
            var done = new HashSet<int>();
            foreach (var start in inB)
            {
                if (done.Contains(start)) continue;
                // A component: groups linked by overlapping spans.
                var comp = new List<int>();
                var q = new Queue<int>([start]);
                done.Add(start);
                while (q.Count > 0)
                {
                    int g = q.Dequeue();
                    comp.Add(g);
                    foreach (var h in inB)
                        if (!done.Contains(h) && Overlap(groups[g].Y0, groups[g].Y1, groups[h].Y0, groups[h].Y1, TrackClear))
                        {
                            done.Add(h);
                            q.Enqueue(h);
                        }
                }
                comp = [.. comp.OrderBy(g => groups[g].Y0).ThenBy(g => groups[g].Y1).ThenBy(g => g)];
                var order = BestOrder(comp, edges, items, groups.Select(g => (g.Y0, g.Y1, g.Members)).ToList(), laneX[b]);
                var tr = Tracks(order, groups.Select(g => (g.Y0, g.Y1)).ToList());
                int n = tr.Values.Max() + 1;
                foreach (var (g, k) in tr)
                {
                    track[g] = k;
                    compN[g] = n;
                }
                gutterN[b] = Math.Max(gutterN[b], n);
            }
        }

        // Widen each gutter for its tracks and move everything to suit.
        var extra = gutterN.Select(n => Math.Max(0, n - 1) * TrackGap).ToArray();
        double Map(double x)
        {
            double s = 0;
            for (int b = 0; b < laneX.Count; b++)
            {
                if (x > laneX[b] + 1e-9) s += extra[b];
                else if (Math.Abs(x - laneX[b]) <= 1e-9) s += extra[b] / 2;
            }
            return x + s;
        }
        if (extra.Any(x => x > 0))
        {
            foreach (var m in p.Nodes)
            {
                m.X = Map(m.X);
                m.LaneL = Map(m.LaneL);
                m.LaneR = Map(m.LaneR);
            }
            foreach (var e in edges)
                for (int i = 0; i < e.Pts.Count; i++)
                    e.Pts[i] = (Map(e.Pts[i].X), e.Pts[i].Y);
        }
        for (int g = 0; g < groups.Count; g++)
        {
            double x = Map(laneX[groups[g].B]) + (track[g] - (compN[g] - 1) / 2.0) * TrackGap;
            foreach (var i in groups[g].Members)
            {
                var pts = edges[items[i].E].Pts;
                int s = items[i].Seg;
                pts[s] = (x, pts[s].Y);
                pts[s + 1] = (x, pts[s + 1].Y);
            }
        }
        // A branch label left of a decision's left point stays inside the
        // piece, clear of whatever stands to its left.
        double pad = 0;
        foreach (var e in edges)
        {
            if (e.S.Kind is not ("decision" or "loop" or "loopt") || string.IsNullOrEmpty(e.Lb) || e.Pts[1].X >= e.Pts[0].X || e.Pts[1].Y != e.Pts[0].Y) continue;
            pad = Math.Max(pad, 2 - (e.Pts[0].X - 6 - Svg.EstWidth(e.Lb, Text)));
        }
        if (pad > 0)
        {
            foreach (var m in p.Nodes)
            {
                m.X += pad;
                m.LaneL += pad;
                m.LaneR += pad;
            }
            foreach (var e in edges)
                for (int i = 0; i < e.Pts.Count; i++)
                    e.Pts[i] = (e.Pts[i].X + pad, e.Pts[i].Y);
        }
        return laneX[^1] + extra.Sum() + pad;
    }

    /// <summary>Tracks for groups taken left to right in <paramref name="order"/>:
    /// each goes just right of every earlier group it sits beside.</summary>
    private static Dictionary<int, int> Tracks(List<int> order, List<(double Y0, double Y1)> spans)
    {
        var tr = new Dictionary<int, int>();
        foreach (var g in order)
        {
            int k = 0;
            foreach (var (h, kh) in tr)
                if (spans[g].Y0 < spans[h].Y1 + TrackClear && spans[h].Y0 < spans[g].Y1 + TrackClear)
                    k = Math.Max(k, kh + 1);
            tr[g] = k;
        }
        return tr;
    }

    /// <summary>The left-to-right order of a gutter's overlapping groups that
    /// crosses the fewest lines, then uses the fewest tracks; the first such
    /// order wins ties. Every order is tried for up to six groups, else
    /// neighbouring swaps improve the first order.</summary>
    private static List<int> BestOrder(List<int> comp, List<Edge> edges, List<(int E, int Seg, int B, double Y0, double Y1)> items,
        List<(double Y0, double Y1, List<int> Members)> groups, double gx)
    {
        if (comp.Count == 1) return comp;
        var spans = groups.Select(g => (g.Y0, g.Y1)).ToList();
        var mine = comp.SelectMany(g => groups[g].Members.Select(i => items[i].E)).ToHashSet();
        (int, int) Score(List<int> order)
        {
            var tr = Tracks(order, spans);
            var saved = new List<(int E, int Seg, Pt A, Pt B)>();
            foreach (var g in comp)
            {
                foreach (var i in groups[g].Members)
                {
                    var pts = edges[items[i].E].Pts;
                    int s = items[i].Seg;
                    saved.Add((items[i].E, s, pts[s], pts[s + 1]));
                    // Small steps keep every other line where it was relative to the tracks.
                    double x = gx + tr[g] * 0.5;
                    pts[s] = (x, pts[s].Y);
                    pts[s + 1] = (x, pts[s + 1].Y);
                }
            }
            int n = 0;
            foreach (var e in mine)
                for (int f = 0; f < edges.Count; f++)
                    if (f != e && edges[f].T != edges[e].T && (!mine.Contains(f) || f > e))
                        n += Crossings(edges[e].Pts, edges[f].Pts);
            foreach (var (e, s, a, b) in saved)
            {
                edges[e].Pts[s] = a;
                edges[e].Pts[s + 1] = b;
            }
            return (n, tr.Values.Max() + 1);
        }
        var best = comp;
        var bestScore = Score(comp);
        if (comp.Count <= 6)
        {
            foreach (var perm in Permutations(comp))
            {
                var sc = Score(perm);
                if (sc.CompareTo(bestScore) < 0)
                {
                    best = perm;
                    bestScore = sc;
                }
            }
            return best;
        }
        bool better = true;
        while (better)
        {
            better = false;
            for (int i = 0; i + 1 < best.Count; i++)
            {
                var cand = new List<int>(best);
                (cand[i], cand[i + 1]) = (cand[i + 1], cand[i]);
                var sc = Score(cand);
                if (sc.CompareTo(bestScore) < 0)
                {
                    best = cand;
                    bestScore = sc;
                    better = true;
                }
            }
        }
        return best;
    }

    /// <summary>Every ordering of <paramref name="xs"/>, in lexicographic order of positions.</summary>
    private static IEnumerable<List<int>> Permutations(List<int> xs)
    {
        if (xs.Count <= 1)
        {
            yield return [.. xs];
            yield break;
        }
        for (int i = 0; i < xs.Count; i++)
        {
            var rest = new List<int>(xs);
            rest.RemoveAt(i);
            foreach (var tail in Permutations(rest))
                yield return [xs[i], .. tail];
        }
    }

    private static List<Pt> PrimaryRoute(N n, N c, int idx)
    {
        if (idx == 0) return [(Cx(n), n.Bottom), (Cx(n), c.Y)];
        double cy = n.Y + n.H / 2;
        return [(n.X + n.W, cy), (Cx(c), cy), (Cx(c), c.Y)];
    }

    /// <summary>Candidate routes for a join, best first. A side exit runs straight
    /// across and drops onto the target, merging with its incoming line; else
    /// it drops in the gutter. A bottom exit drops to a merge line just above
    /// the target.</summary>
    private static IEnumerable<List<Pt>> JoinRoutes(N s, N t, bool side, bool left)
    {
        double my = t.Y - 14;
        double cy = s.Y + s.H / 2;
        if (side)
        {
            if (Cx(t) > s.X + s.W && t.Y > cy + 10)
                yield return [(s.X + s.W, cy), (Cx(t), cy), (Cx(t), t.Y)];
            double gx = s.LaneR;
            yield return [(s.X + s.W, cy), (gx, cy), (gx, my), (Cx(t), my), (Cx(t), t.Y)];
        }
        else
        {
            yield return [(Cx(s), s.Bottom), (Cx(s), my), (Cx(t), my), (Cx(t), t.Y)];
        }
        // Round the obstacles: out to a gutter beside the target, down it, and
        // in along a merge line just above the target.
        double y0 = side ? cy : s.Bottom + 12;
        List<Pt> start = side ? [(s.X + s.W, y0)] : [(Cx(s), s.Bottom), (Cx(s), y0)];
        double csx = Cx(s);
        foreach (var g in new[] { t.LaneL, t.LaneR }.OrderBy(g => Math.Abs(g - csx)))
            if (!side || g > s.X + s.W)
                yield return [.. start, (g, y0), (g, my), (Cx(t), my), (Cx(t), t.Y)];
        // A decision may also branch from its left point, when the target is
        // not to the right: the same routes, mirrored.
        if (!left) yield break;
        if (Cx(t) < s.X && t.Y > cy + 10)
            yield return [(s.X, cy), (Cx(t), cy), (Cx(t), t.Y)];
        yield return [(s.X, cy), (s.LaneL, cy), (s.LaneL, my), (Cx(t), my), (Cx(t), t.Y)];
        foreach (var g in new[] { t.LaneL, t.LaneR }.OrderBy(g => Math.Abs(g - csx)))
            if (g < s.X)
                yield return [(s.X, cy), (g, cy), (g, my), (Cx(t), my), (Cx(t), t.Y)];
    }

    private static List<Pt> TailBackRoute(N test, N first)
    {
        double cy = test.Y + test.H / 2;
        double gx = test.LaneR;
        return [(test.X + test.W, cy), (gx, cy), (gx, first.Y - 12), (Cx(first), first.Y - 12), (Cx(first), first.Y)];
    }

    private static List<Pt> LoopBackRoute(N last, N loop)
    {
        double gx = loop.LaneL;
        return [(Cx(last), last.Bottom), (Cx(last), last.Bottom + 12), (gx, last.Bottom + 12),
                (gx, loop.Y - 12), (Cx(loop), loop.Y - 12), (Cx(loop), loop.Y)];
    }

    // -- state pagination --

    private static int CompareScore((int, double, double) a, (int, double, double) b)
    {
        int c = a.Item1.CompareTo(b.Item1);
        if (c != 0) return c;
        c = a.Item2.CompareTo(b.Item2);
        return c != 0 ? c : a.Item3.CompareTo(b.Item3);
    }

    /// <summary>Choose one node to move into a continuation so that a too-tall piece
    /// fits. Every candidate is tried by laying the piece out again. A cut that
    /// makes the piece fit wins, the one moving the fewest symbols first, so
    /// the flow stays together; if none fits, the cut that lowers the piece
    /// most, and the caller cuts again.</summary>
    private static N BestCut(Piece pc, Dictionary<N, Piece> roots, double limit)
    {
        var cands = new List<N>();
        foreach (var n in pc.Nodes)
        {
            foreach (var (_, c) in n.PKids!)
            {
                if (c.Kind is "conn_out" or "term" || pc.Heads.Contains(c) || roots.ContainsKey(c)) continue;
                if (!cands.Contains(c)) cands.Add(c);
            }
        }
        if (cands.Count == 0) throw new RenderException($"{pc.Event}: cannot cut to fit a page");
        double @base = pc.Height;
        ((int, double, double) Score, N C)? best = null;
        foreach (var c in cands)
        {
            var trial = new Piece(c, pc.Event);
            roots[c] = trial;
            double h1;
            int moved;
            try
            {
                if (LayoutPiece(pc, roots).Count > 0) continue; // the cut would leave an unroutable join
                h1 = pc.Height;
                moved = PcNodesFrom(c, roots).Count;
            }
            finally
            {
                roots.Remove(c);
            }
            bool fits = h1 <= limit;
            var score = fits ? (0, (double)moved, -h1) : (1, h1, (double)moved);
            if (best is null || CompareScore(score, best.Value.Score) < 0) best = (score, c);
        }
        LayoutPiece(pc, roots);
        if (best is null || (best.Value.Score.Item1 == 1 && best.Value.Score.Item2 >= @base))
            throw new RenderException($"{pc.Event}: no cut makes it shorter");
        return best.Value.C;
    }

    private static HashSet<N> PcNodesFrom(N c, Dictionary<N, Piece> roots)
    {
        var seen = new HashSet<N>();
        var stack = new List<N> { c };
        while (stack.Count > 0)
        {
            var n = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            if (seen.Contains(n) || (n != c && roots.ContainsKey(n))) continue;
            seen.Add(n);
            stack.AddRange(n.Kids.Select(k => k.C));
            if (n.Body is not null) stack.Add(n.Body);
        }
        return seen;
    }

    /// <summary>The tallest a piece may be on a printed page.</summary>
    public const double PieceLimit = AreaH - HeaderH - 25;

    /// <summary>The page width pieces are packed into, after the margins and
    /// the bus's off-page connector.</summary>
    public const double PageUsable = AreaW - 2 * PieceGap - ConnH - 50;

    /// <summary>Lay out a state's pieces. A piece taller than
    /// <paramref name="limit"/> is cut into continuations; with no limit
    /// (infinity) only unroutable joins and shared nodes are cut.</summary>
    public static (List<(string On, N Head)> Events, List<Piece> Pieces, Dictionary<N, Piece> Roots) BuildState(
        Model model, double limit = PieceLimit)
    {
        var events = Flow.BuildEvents(model);
        var groups = Flow.ShareEvents(events);
        Flow.GroupBoxes(events.Select(e => e.Head));
        var roots = new Dictionary<N, Piece>();
        var pieces = new List<Piece>();
        foreach (var g in groups)
        {
            var pc = new Piece(g.Select(e => e.Head).ToList(), g[0].On);
            foreach (var (_, h) in g) roots[h] = pc;
            pieces.Add(pc);
        }
        bool changed = true;
        while (changed)
        {
            changed = false;
            var owner = new Dictionary<N, Piece>();
            foreach (var pc in pieces.ToList())
            {
                var cut = LayoutPiece(pc, roots);
                if (cut.Count == 0 && pc.Height > limit) cut = [BestCut(pc, roots, limit)];
                // A node reached from two pieces must start a piece of its own;
                // only the first such node on each path, not everything below it.
                var dup = new HashSet<N>();
                foreach (var n in pc.Nodes)
                {
                    if (n.Kind == "conn_out" || pc.Heads.Contains(n)) continue;
                    if (!owner.TryGetValue(n, out var o)) owner[n] = o = pc;
                    if (o != pc) dup.Add(n);
                }
                if (dup.Count > 0)
                {
                    var inner = pc.Nodes.Where(dup.Contains).SelectMany(n => n.PKids!).Select(kc => kc.C).ToHashSet();
                    cut.AddRange(pc.Nodes.Where(n => dup.Contains(n) && !inner.Contains(n)));
                }
                foreach (var c in cut)
                {
                    if (!roots.ContainsKey(c))
                    {
                        var np = new Piece(c, pc.Event);
                        roots[c] = np;
                        pieces.Add(np);
                        changed = true;
                    }
                }
            }
        }
        return (events, pieces, roots);
    }

    private sealed class PageBuild
    {
        public List<Piece> Pieces { get; } = [];
        public List<(double X0, double X1, double Sh)> Sky { get; set; } = [];
        public double EvRight { get; set; }
        public double Band { get; set; }
    }

    private static int CompareTuple(double[] a, double[] b)
    {
        for (int i = 0; i < a.Length; i++)
        {
            int c = a[i].CompareTo(b[i]);
            if (c != 0) return c;
        }
        return 0;
    }

    /// <summary>Place pieces on pages. Event columns go along the top row under the
    /// bus, in model order. Each continuation follows its source in reading
    /// order and goes wherever it fits on the current page, preferring the
    /// space under shorter columns, so the top row stays free for events.
    /// With an infinite <paramref name="usable"/> width and <paramref name="limit"/>
    /// height everything goes on one page, events in one row.</summary>
    public static List<List<Piece>> Paginate(List<Piece> pieces, Dictionary<N, Piece> roots,
        double usable = PageUsable, double limit = PieceLimit)
    {
        var seq = new List<Piece>();
        var seenP = new HashSet<Piece>();

        void Emit(Piece pc)
        {
            if (!seenP.Add(pc)) return;
            seq.Add(pc);
            var stubs = pc.Nodes.Where(n => n.Kind == "conn_out").OrderBy(n => n.Top).ThenBy(n => n.Lane).ToList();
            foreach (var n in stubs)
            {
                var q = roots[n.Ref!];
                if (!seenP.Contains(q)) q.Src = pc;
                Emit(q);
            }
        }

        foreach (var pc in pieces)
            if (!pc.Cont) Emit(pc);
        // Anything no event leads to still gets a page.
        foreach (var pc in pieces) Emit(pc);

        PageBuild NewPage() => new() { Sky = [(0.0, usable, 0.0)], EvRight = 0.0, Band = 0.0 };

        (double X, double Y)? Fit(PageBuild pg, double w, double h, bool evt, double? near = null)
        {
            double band = pg.Band;
            (double[] Score, double X, double Y)? best = null;
            var xs = new SortedSet<double>(pg.Sky.Select(s => s.X0)) { pg.EvRight };
            foreach (var x in xs)
            {
                if ((evt && x < pg.EvRight) || x + w > usable + 0.01) continue;
                double y = 0.0;
                bool any = false;
                foreach (var (x0, x1, sh) in pg.Sky)
                {
                    if (x0 < x + w - 0.01 && x < x1 - 0.01)
                    {
                        y = any ? Math.Max(y, sh) : sh;
                        any = true;
                    }
                }
                if (evt)
                {
                    if (y > band + 0.01) continue;
                    y = band;
                }
                if (y + h > limit) continue;
                // A continuation keeps out of the open part of the event row
                // when it can.
                double blocks = (y <= band + 0.01 && x + 0.01 >= pg.EvRight) ? 1 : 0;
                // and sits as close to its source as it can.
                double dist = near is null ? 0.0 : Math.Abs(x - near.Value);
                double[] score = evt ? [0, y, x] : [blocks, dist, y, x];
                if (best is null || CompareTuple(score, best.Value.Score) < 0) best = (score, x, y);
            }
            return best is null ? null : (best.Value.X, best.Value.Y);
        }

        bool NewBand(PageBuild pg, double h)
        {
            // Open a second (third...) row of events below everything on the
            // page, fed by the bus. False if it would not fit.
            double top = pg.Sky.Max(s => s.Sh) + BandGap;
            if (pg.Pieces.Count == 0 || top + h > limit) return false;
            pg.Sky = [(0.0, usable, top)];
            pg.Band = top;
            pg.EvRight = 0.0;
            return true;
        }

        void Occupy(PageBuild pg, double x, double w, double top)
        {
            var sky = new List<(double X0, double X1, double Sh)>();
            foreach (var (x0, x1, sh) in pg.Sky)
            {
                if (x1 <= x || x0 >= x + w)
                {
                    sky.Add((x0, x1, sh));
                    continue;
                }
                if (x0 < x) sky.Add((x0, x, sh));
                if (x1 > x + w) sky.Add((x + w, x1, sh));
            }
            sky.Add((x, x + w, top));
            pg.Sky = [.. sky.OrderBy(s => s.X0).ThenBy(s => s.X1).ThenBy(s => s.Sh)];
        }

        var builds = new List<PageBuild>();
        PageBuild? page = null;
        foreach (var pc in seq)
        {
            double w = pc.Width + PieceGap, h = pc.Height;
            var src = pc.Src;
            double? near = src is not null && page is not null && page.Pieces.Contains(src) ? src.Px : null;
            var spot = page is not null ? Fit(page, w, h, !pc.Cont, near) : null;
            if (spot is null && page is not null && !pc.Cont && NewBand(page, h)) spot = Fit(page, w, h, true);
            if (spot is null)
            {
                page = NewPage();
                builds.Add(page);
                spot = Fit(page, w, h, !pc.Cont) ?? (0.0, 0.0);
            }
            var (x, y) = spot.Value;
            pc.Px = x;
            pc.Py = y;
            pc.BandTop = page!.Band;
            Occupy(page, x, w, y + h + 2 * PieceGap);
            if (!pc.Cont) page.EvRight = x + w;
            page.Pieces.Add(pc);
        }
        var pages = builds.Select(b => b.Pieces).ToList();

        for (int i = 0; i < pages.Count; i++)
        {
            foreach (var pc in pages[i])
            {
                pc.Page = i + 1;
                pc.SrcPages = [];
            }
        }
        foreach (var pc in seq)
            foreach (var n in pc.Nodes)
                if (n.Kind == "conn_out")
                    roots[n.Ref!].SrcPages.Add(pc.Page!.Value);
        int letter = 0;
        foreach (var pg in pages)
        {
            foreach (var pc in pg.OrderBy(q => q.Px).ThenBy(q => q.Py))
            {
                if (pc.Cont)
                {
                    pc.Letter = Names.Bijective(letter, 'A');
                    letter++;
                }
            }
        }
        return pages;
    }
}
