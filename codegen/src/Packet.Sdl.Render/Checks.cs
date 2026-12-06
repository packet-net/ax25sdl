using System.Globalization;

namespace Packet.Sdl.Render;

public static class Checks
{
    private static string Path(string on, IEnumerable<string> steps, string? next)
        => on + "\u0003" + string.Join("\u0004", steps) + "\u0003" + (next ?? "\u0000");

    private const string SaveStep = "save";

    private static string LoopStep(string test, IEnumerable<string> body)
        => "l\u001f" + test + "\u001f" + string.Join("\u0002", body);

    /// <summary>The transcription's paths, as comparable keys. Decisions compare by
    /// what they test, as they are drawn.</summary>
    public static List<string> ModelPaths(Model model)
    {
        var pred = model.Decisions.ToDictionary(kv => kv.Key, kv => kv.Value.Predicate);

        List<string> Steps(List<PathStep> path)
        {
            var o = new List<string>();
            foreach (var s in path)
            {
                if (s.Action is not null) o.Add(Flow.ActionStep(s.Action, s.Kind!));
                else if (s.Decision is not null) o.Add("d\u001f" + pred[s.Decision] + "\u001f" + s.Branch);
                else o.Add(LoopStep(s.LoopWhile!, Steps(s.Body!)));
            }
            return o;
        }

        // A save column reads as its trigger, the Save symbol with its label,
        // and the state it is drawn leading back to, if any.
        return [.. model.Transitions.Select(t => Path(t.On, Steps(t.Path), t.Next))
            .Concat(model.SaveColumns.Select(c => Path(Flow.SaveEvent(c.On), [SaveStep + "\u001f" + Names.Display(c.Label)], c.Next)))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>Every path through the drawn symbols, following connectors.</summary>
    public static List<string> DrawnPaths(List<(string On, N Head)> events)
    {
        var found = new List<string>();

        void Go(N n, List<string> acc, string on)
        {
            if (n.Kind == "conn_out")
            {
                Go(n.Ref!, acc, on);
                return;
            }
            if (n.Kind == "save")
            {
                var step = SaveStep + "\u001f" + string.Join(" ", n.Lines);
                if (n.Kids.Count == 0) found.Add(Path(on, [.. acc, step], null));
                foreach (var (_, c) in n.Kids) Go(c, [.. acc, step], on);
                return;
            }
            if (n.Kind is "term" or "ret")
            {
                found.Add(Path(on, acc, n.NextState));
                return;
            }
            if (n.LoopEnd is not null)
            {
                var body = new List<string>();
                var b = n;
                while (b != n.LoopEnd)
                {
                    body.AddRange(b.Steps);
                    b = b.Kids[0].C; // the model's chain, whatever page it is on
                }
                var acc2 = new List<string>(acc) { LoopStep(n.LoopEnd.LoopTest!, body) };
                foreach (var (_, c) in n.LoopEnd.PKids!) Go(c, acc2, on);
                return;
            }
            acc = [.. acc, .. (n.Kind == "box" ? n.Steps : [])];
            if (n.Kind == "loop")
            {
                var body = new List<string>();
                var b = n.Body;
                while (b is not null)
                {
                    body.AddRange(b.Steps);
                    b = b.Kids.Count > 0 ? b.Kids[0].C : null;
                }
                var acc2 = new List<string>(acc) { LoopStep(n.LoopTest!, body) };
                foreach (var (_, c) in n.PKids!) Go(c, acc2, on);
                return;
            }
            foreach (var (lb, c) in n.PKids!)
            {
                if (n.Kind == "decision") Go(c, [.. acc, "d\u001f" + n.Predicate + "\u001f" + lb], on);
                else Go(c, acc, on);
            }
        }

        foreach (var (on, h) in events) Go(h, [], on);
        return [.. found.Order(StringComparer.Ordinal)];
    }

    private static string Cut(string s, int n) => s.Length > n ? s[..n] : s;

    /// <summary>How many of <paramref name="a"/> are left once each item of
    /// <paramref name="b"/> has cancelled one equal item (multiset difference).</summary>
    public static int Excess(IEnumerable<string> a, IEnumerable<string> b)
    {
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var x in a) count[x] = count.GetValueOrDefault(x) + 1;
        foreach (var x in b)
            if (count.TryGetValue(x, out int c) && c > 0) count[x] = c - 1;
        return count.Values.Sum();
    }

    /// <summary>Whether two routes have segments lying along each other, or
    /// closer than half a track apart.</summary>
    public static bool Overlapping(List<(double X, double Y)> a, List<(double X, double Y)> b)
    {
        for (int i = 0; i + 1 < a.Count; i++)
        {
            for (int j = 0; j + 1 < b.Count; j++)
            {
                var (a0, a1, b0, b1) = (a[i], a[i + 1], b[j], b[j + 1]);
                if (Math.Abs(a0.X - a1.X) < 0.01 && Math.Abs(b0.X - b1.X) < 0.01 && Math.Abs(a0.X - b0.X) < Layout.TrackGap / 2
                    && Math.Min(Math.Max(a0.Y, a1.Y), Math.Max(b0.Y, b1.Y)) - Math.Max(Math.Min(a0.Y, a1.Y), Math.Min(b0.Y, b1.Y)) > 1)
                    return true;
                if (Math.Abs(a0.Y - a1.Y) < 0.01 && Math.Abs(b0.Y - b1.Y) < 0.01 && Math.Abs(a0.Y - b0.Y) < Layout.TrackGap / 2
                    && Math.Min(Math.Max(a0.X, a1.X), Math.Max(b0.X, b1.X)) - Math.Max(Math.Min(a0.X, a1.X), Math.Min(b0.X, b1.X)) > 1)
                    return true;
            }
        }
        return false;
    }

    /// <summary>The edges a piece's layout must draw: each kid edge (a loop's
    /// body entry among them) and each loop-back edge, with its label.</summary>
    private static List<(N S, N T, string? Lb)> ExpectedEdges(Piece pc, List<string> errors, int page)
    {
        var inPiece = pc.Nodes.ToHashSet();
        var o = new List<(N, N, string?)>();
        foreach (var n in pc.Nodes)
        {
            if (n.Kind == "loop" && n.Body is not null) o.Add((n, n.Body, "Yes"));
            foreach (var (lb, c) in n.PKids!) o.Add((n, c, lb));
            if (n.Kind == "loopt")
            {
                if (inPiece.Contains(n.BackTo!)) o.Add((n, n.BackTo!, n.BackLabel));
                else errors.Add($"page {page}: a loop in {pc.Event} is split across pieces");
            }
            if (n.LoopBack is { } back)
            {
                if (inPiece.Contains(back)) o.Add((n, back, null));
                else errors.Add($"page {page}: a loop in {pc.Event} is split across pieces");
            }
        }
        return o;
    }

    public static (List<string> Errors, List<string> Notes) Check(Rendering r)
    {
        var (model, events, pieces, roots, pages, results) = (r.Model, r.Events, r.Pieces, r.Roots, r.Pages, r.Results);
        var errors = new List<string>();
        var notes = new List<string>();
        var want = ModelPaths(model);
        var got = DrawnPaths(events);
        if (!want.SequenceEqual(got))
            errors.Add($"drawn paths differ from the transcription: {Excess(want, got)} missing, {Excess(got, want)} extra");
        foreach (var pc in pieces)
        {
            if (pc.Page is null) errors.Add($"{pc.Event}: a continuation is on no page");
            foreach (var n in pc.Nodes)
            {
                if (n.Kind != "conn_out") continue;
                var tgt = roots[n.Ref!];
                if (tgt.Page is null || tgt.Letter is null)
                    errors.Add($"{pc.Event}: a connector points at a continuation with no page or letter");
            }
        }
        var ci = CultureInfo.InvariantCulture;
        for (int i = 1; i <= pages.Count; i++)
        {
            var res = results[i - 1];
            double pt = res.MinSize * Layout.MmPerUnit / Layout.PtMm;
            if (pt < Layout.MinFontPt - 1e-6) errors.Add($"page {i}: text {pt.ToString("F1", ci)} pt");
            if (res.Overflow) errors.Add($"page {i}: content {res.W.ToString("F0", ci)}x{res.H.ToString("F0", ci)} exceeds the page");
            foreach (var pc in pages[i - 1])
            {
                foreach (var e in pc.Edges)
                {
                    var pts = e.Pts;
                    int nseg = pts.Count - 1;
                    for (int k = 0; k < nseg; k++)
                    {
                        var (x0, y0) = pts[k];
                        var (x1, y1) = pts[k + 1];
                        foreach (var m in pc.Nodes)
                        {
                            if ((m == e.S && k == 0) || (m == e.T && k == nseg - 1)) continue;
                            double sx0 = Math.Min(x0, x1), sx1 = Math.Max(x0, x1);
                            double sy0 = Math.Min(y0, y1), sy1 = Math.Max(y0, y1);
                            if (sx0 < m.X + m.W - 1 && m.X + 1 < sx1 + 0.01 && sy0 < m.Y + m.H - 1 && m.Y + 1 < sy1 + 0.01)
                                errors.Add($"page {i}: a line crosses '{Cut(string.Join(" ", m.Lines), 30)}' in {pc.Event}");
                        }
                    }
                }
                // Lines to different symbols never run along each other, so
                // each can be followed to its own target.
                for (int a = 0; a < pc.Edges.Count; a++)
                    for (int b = a + 1; b < pc.Edges.Count; b++)
                        if (pc.Edges[a].T != pc.Edges[b].T && Overlapping(pc.Edges[a].Pts, pc.Edges[b].Pts))
                            errors.Add($"page {i}: lines from '{Cut(string.Join(" ", pc.Edges[a].S.Lines), 30)}' and " +
                                       $"'{Cut(string.Join(" ", pc.Edges[b].S.Lines), 30)}' share a track in {pc.Event}");
                var expected = ExpectedEdges(pc, errors, i);
                var drawn = pc.Edges.Select(e => (e.S, e.T, e.Lb)).ToList();
                foreach (var x in expected)
                {
                    int at = drawn.IndexOf(x);
                    if (at < 0) errors.Add($"page {i}: an edge from '{Cut(string.Join(" ", x.S.Lines), 30)}' is not drawn in {pc.Event}");
                    else drawn.RemoveAt(at);
                }
                foreach (var x in drawn)
                    errors.Add($"page {i}: an extra edge from '{Cut(string.Join(" ", x.S.Lines), 30)}' in {pc.Event}");
                var boxes = pc.Nodes.Select(n => (n.X, n.Y, n.W, n.H)).ToList();
                for (int a = 0; a < boxes.Count; a++)
                    for (int b = a + 1; b < boxes.Count; b++)
                        if (Svg.RectsIntersect(boxes[a], boxes[b]))
                            errors.Add($"page {i}: symbols overlap in {pc.Event}");
            }
        }
        for (int i = 1; i <= pages.Count; i++)
        {
            var res = results[i - 1];
            var rects = pages[i - 1].Select(pc => (pc, Rect: (pc.Px, res.Oy0 + pc.Py, pc.Width, pc.Height))).ToList();
            for (int a = 0; a < rects.Count; a++)
            {
                for (int b = a + 1; b < rects.Count; b++)
                    if (Svg.RectsIntersect(rects[a].Rect, rects[b].Rect))
                        errors.Add($"page {i}: pieces overlap ({rects[a].pc.Event}, {rects[b].pc.Event})");
                if (res.Header.Any(hd => Svg.RectsIntersect(rects[a].Rect, hd)))
                    errors.Add($"page {i}: {rects[a].pc.Event} overlaps the header");
            }
        }
        foreach (var pc in pieces)
        {
            if (pc.Cont)
                notes.Add($"{pc.Event}: continued on page {(pc.Page?.ToString(ci) ?? "None")} ({Draw.Py(pc.Letter)}) " +
                          $"from '{Cut(string.Join(" ", pc.Root.Lines), 40)}'");
        }
        return (errors, notes);
    }
}
