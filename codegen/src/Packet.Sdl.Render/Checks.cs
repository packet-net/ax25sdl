using System.Globalization;

namespace Packet.Sdl.Render;

public static class Checks
{
    private static string Path(string on, IEnumerable<string> steps, string? next)
        => on + "\u0003" + string.Join("\u0004", steps) + "\u0003" + (next ?? "\u0000");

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

        return [.. model.Transitions.Select(t => Path(t.On, Steps(t.Path), t.Next)).Order(StringComparer.Ordinal)];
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

    public static (List<string> Errors, List<string> Notes) Check(Model model, List<(string On, N Head)> events,
        List<Piece> pieces, List<List<Piece>> pages, List<PageResult> results)
    {
        var errors = new List<string>();
        var notes = new List<string>();
        var want = ModelPaths(model);
        var got = DrawnPaths(events);
        if (!want.SequenceEqual(got))
        {
            int missing = want.Count(p => !got.Contains(p));
            int extra = got.Count(p => !want.Contains(p));
            errors.Add($"drawn paths differ from the transcription: {missing} missing, {extra} extra");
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
                var boxes = pc.Nodes.Select(n => (n.X, n.Y, n.W, n.H)).ToList();
                for (int a = 0; a < boxes.Count; a++)
                    for (int b = a + 1; b < boxes.Count; b++)
                        if (Svg.RectsIntersect(boxes[a], boxes[b]))
                            errors.Add($"page {i}: symbols overlap in {pc.Event}");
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
