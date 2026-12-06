using System.Text;

namespace Packet.Sdl.Render;

/// <summary>A drawn symbol. Kind: head, box, decision, loop, loopt, term, ret, conn_out.</summary>
public sealed class N
{
    public N(string kind, IEnumerable<string> lines, string? shape, string? key = null)
    {
        Kind = kind;
        Lines = [.. lines];
        Shape = shape;
        Key = key;
    }

    public string Kind { get; }
    public List<string> Lines { get; }
    public string? Shape { get; }
    /// <summary>PathStep identity, for folding paths.</summary>
    public string? Key { get; set; }
    /// <summary>What a decision tests (the second part of its key).</summary>
    public string? Predicate { get; set; }
    /// <summary>Model steps this symbol stands for.</summary>
    public List<string> Steps { get; set; } = [];
    public List<(string? Lb, N C)> Kids { get; set; } = [];
    /// <summary>loop: first body node.</summary>
    public N? Body { get; set; }
    /// <summary>conn_out: the continuation it points to.</summary>
    public N? Ref { get; set; }

    public string? LoopTest { get; set; }
    public N? BackTo { get; set; }
    public string? BackLabel { get; set; }
    public N? LoopEnd { get; set; }
    public N? LoopBack { get; set; }
    public string? NextState { get; set; }
    public List<(string? Lb, N C)>? PKids { get; set; }

    // layout
    public double W { get; set; }
    public double H { get; set; }
    public double Top { get; set; }
    public int Lane { get; set; }
    public int Rel { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double LaneL { get; set; }
    public double LaneR { get; set; }

    public double Bottom => Top + H;
}

/// <summary>Builds each event's flow graph from the transcription.</summary>
public static class Flow
{
    public static readonly Dictionary<string, string> ActionShape = new()
    {
        ["processing"] = "Processing description",
        ["signal_lower"] = "Signal generation to lower layer",
        ["signal_upper"] = "Signal generation to upper layer",
        ["subroutine"] = "Subroutine call",
        ["internal_out"] = "Internal Signal Generation",
    };

    public const int ShareMin = 3; // symbols a tail needs before two events share it
    public const int MaxGroupLines = 5;

    private static string K(params string?[] parts) => string.Join("\u001f", parts.Select(p => p ?? "\u0000"));

    public static string ActionStep(string action, string kind) => K("a", action, kind);

    private static string Squash(string q) => string.Join(" ", q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static N StepNode(PathStep step, Dictionary<string, Decision> decisions)
    {
        if (step.Action is not null)
        {
            var n = new N("box", [Names.Display(step.Action)], ActionShape[step.Kind!], key: K("a", step.Action, step.Kind));
            n.Steps = [ActionStep(step.Action, step.Kind!)];
            return n;
        }
        if (step.Decision is not null)
        {
            var d = decisions[step.Decision];
            // Keyed by what the decision tests, not its id: the transcription
            // gives each event's copy of a test its own id (rr_..., rnr_...).
            return new N("decision", [Squash(d.Question)], "Test or decision", key: K("d", d.Predicate))
            {
                Predicate = d.Predicate,
            };
        }
        if (step.LoopWhile is not null)
        {
            var q = decisions[step.LoopWhile].Question;
            return new N("loop", [Squash(q)], "Test or decision", key: K("l", step.LoopWhile, PathStep.ReprList(step.Body!)))
            {
                LoopTest = step.LoopWhile,
            };
        }
        throw new RenderException("unknown step");
    }

    /// <summary>The event id of a save column, kept apart from transitions' events.</summary>
    public static string SaveEvent(string on) => "save:" + on;

    /// <summary>Fold each event's paths into a tree, and add each save column as
    /// its trigger followed by the Save symbol. Returns [(event, head)] in
    /// column order (model order on a subroutine page).</summary>
    public static List<(string On, N Head)> BuildEvents(Model model)
    {
        var decisions = model.Decisions;
        var events = new List<(int Column, string On, N Head)>();
        var byOn = new Dictionary<string, N>();
        foreach (var t in model.Transitions)
        {
            string on = t.On;
            if (!byOn.TryGetValue(on, out var head))
            {
                string shape = model.Subroutines ? "Subroutine start" : Names.HeadShapes[t.OnKind];
                head = new N("head", [Names.Display(t.OnLabel)], shape, key: K("h", on));
                byOn[on] = head;
                events.Add((t.Column, on, head));
            }
            N cur = head;
            string? label = null;
            foreach (var step in t.Path)
            {
                if (step.Test == "tail")
                {
                    (cur, label) = TailLoop(cur, label, step, decisions);
                    continue;
                }
                string key = StepNode(step, decisions).Key!;
                N? nxt = null;
                foreach (var (lb, c) in cur.Kids)
                {
                    if (lb == label && c.Key == key)
                    {
                        nxt = c;
                        break;
                    }
                }
                if (nxt is null)
                {
                    nxt = StepNode(step, decisions);
                    if (nxt.Kind == "loop") nxt.Body = LoopBody(step.Body!, decisions, nxt);
                    cur.Kids.Add((label, nxt));
                }
                cur = nxt;
                label = step.Decision is not null ? step.Branch : (cur.Kind == "loop" ? "No" : null);
            }
            N term = t.Next is null
                // One return symbol per subroutine: ShareEvents merges these.
                ? new N("ret", [], "", key: K("r"))
                : new N("term", [t.NextLabel!], "State", key: K("t", t.Next, t.NextLabel));
            term.NextState = t.Next;
            cur.Kids.Add((label, term));
        }
        foreach (var c in model.SaveColumns)
        {
            string on = SaveEvent(c.On);
            var head = new N("head", [Names.Display(c.OnLabel)], Names.HeadShapes[c.OnKind], key: K("h", on));
            var save = new N("save", [Names.Display(c.Label)], Names.SaveShape, key: K("s", c.Label));
            if (c.Next is not null)
                save.Kids.Add((null, new N("term", [c.NextLabel!], "State", key: K("t", c.Next, c.NextLabel)) { NextState = c.Next }));
            head.Kids.Add((null, save));
            events.Add((c.Column, on, head));
        }
        return [.. events.OrderBy(e => e.Column).Select(e => (e.On, e.Head))];
    }

    /// <summary>A loop tested at its end: the body runs, then the test; the
    /// <c>branch</c> answer goes back to the top of the body. Returns the test
    /// node and the label of the way out.</summary>
    private static (N, string) TailLoop(N cur, string? label, PathStep step, Dictionary<string, Decision> decisions)
    {
        string key = K("lt", step.LoopWhile, PathStep.ReprList(step.Body!));
        N? first = null;
        foreach (var (lb, c) in cur.Kids)
        {
            if (lb == label && c.Key == key)
            {
                first = c;
                break;
            }
        }
        if (first is null)
        {
            var nodes = step.Body!.Select(s => StepNode(s, decisions)).ToList();
            for (int i = 0; i + 1 < nodes.Count; i++) nodes[i].Kids.Add((null, nodes[i + 1]));
            var q = decisions[step.LoopWhile!].Question;
            var test = new N("loopt", [Squash(q)], "Test or decision", key: K("ltd", step.LoopWhile))
            {
                LoopTest = step.LoopWhile,
                BackTo = nodes[0],
                BackLabel = step.Branch,
            };
            nodes[^1].Kids.Add((null, test));
            first = nodes[0];
            first.Key = key;
            first.LoopEnd = test;
            cur.Kids.Add((label, first));
        }
        var t = first.LoopEnd!;
        return (t, t.BackLabel == "No" ? "Yes" : "No");
    }

    private static N LoopBody(List<PathStep> steps, Dictionary<string, Decision> decisions, N loop)
    {
        N? first = null, prev = null;
        foreach (var s in steps)
        {
            var n = StepNode(s, decisions);
            if (n.Kind != "box") throw new RenderException("only actions are supported in a loop body");
            if (prev is null) first = n;
            else prev.Kids.Add((null, n));
            prev = n;
        }
        prev!.LoopBack = loop;
        return first!;
    }

    /// <summary>Merge chains of processing boxes into one multi-line box.</summary>
    public static void GroupBoxes(IEnumerable<N> heads)
    {
        var everything = new List<N>();
        var seen = new HashSet<N>();
        foreach (var h in heads)
            foreach (var n in Walk(h))
                if (seen.Add(n)) everything.Add(n);
        var parents = new Dictionary<N, int>();
        foreach (var n in everything)
            foreach (var (_, c) in n.Kids)
                parents[c] = parents.GetValueOrDefault(c) + 1;
        string proc = ActionShape["processing"];
        foreach (var n in everything)
        {
            while (n.Kind == "box" && n.Shape == proc && n.Kids.Count == 1 && n.LoopBack is null)
            {
                var c = n.Kids[0].C;
                if (c.Kind != "box" || c.Shape != n.Shape || parents.GetValueOrDefault(c) != 1
                    || c.LoopEnd is not null
                    || n.Lines.Count + c.Lines.Count > MaxGroupLines)
                    break;
                n.Lines.AddRange(c.Lines);
                n.Steps.AddRange(c.Steps);
                n.Kids = c.Kids;
                if (c.LoopBack is not null) n.LoopBack = c.LoopBack;
            }
        }
    }

    public static List<N> Walk(N head)
    {
        var seen = new HashSet<N>();
        var order = new List<N>();
        var stack = new Stack<N>();
        stack.Push(head);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (!seen.Add(n)) continue;
            order.Add(n);
            var nxt = n.Kids.Select(k => k.C).ToList();
            if (n.Body is not null) nxt.Add(n.Body);
            for (int i = nxt.Count - 1; i >= 0; i--) stack.Push(nxt[i]);
        }
        return order;
    }

    /// <summary>Share identical tails: any size within one event, and ShareMin
    /// symbols or more between neighbouring events (a run of consecutive
    /// events in model order), as the printed figures merge e.g. RR and RNR.
    /// Returns the events grouped by what they share, in model order.</summary>
    public static List<List<(string On, N Head)>> ShareEvents(List<(string On, N Head)> events)
    {
        // Structural keys are interned to ints: equal subtrees, equal ints.
        var memo = new Dictionary<N, (int K, int Size)>();
        var intern = new Dictionary<string, int>();

        (int K, int Size) Skey(N n)
        {
            if (!memo.TryGetValue(n, out var r))
            {
                var subs = n.Kids.Select(kc => (kc.Lb, Skey(kc.C))).ToList();
                var sb = new StringBuilder();
                sb.Append(n.Kind).Append('\u001e').Append(n.Shape ?? "\u0000").Append('\u001e')
                  .Append(string.Join("\u001d", n.Lines)).Append('\u001e').Append(n.Key ?? "\u0000").Append('\u001e');
                foreach (var (lb, (kk, _)) in subs) sb.Append(lb ?? "\u0000").Append('\u001c').Append(kk).Append('\u001b');
                string s = sb.ToString();
                if (!intern.TryGetValue(s, out int id)) intern[s] = id = intern.Count;
                r = (id, (n.Kind != "term" ? 1 : 0) + subs.Sum(x => x.Item2.Size));
                memo[n] = r;
            }
            return r;
        }

        var order = new Dictionary<string, int>();
        for (int i = 0; i < events.Count; i++) order[events[i].On] = i;
        var where = new Dictionary<int, HashSet<int>>();
        foreach (var (on, h) in events)
        {
            foreach (var n in Walk(h))
            {
                var (k, size) = Skey(n);
                if (n.Kind != "term" && size >= ShareMin)
                {
                    if (!where.TryGetValue(k, out var set)) where[k] = set = [];
                    set.Add(order[on]);
                }
            }
        }
        var shareable = where.Where(kv => kv.Value.Max() - kv.Value.Min() + 1 == kv.Value.Count)
            .Select(kv => kv.Key).ToHashSet();

        var canon = new Dictionary<string, N>();
        var users = new Dictionary<N, HashSet<string>>();
        var usersOrder = new List<N>();
        var done = new HashSet<N>();

        N Visit(N n, string on)
        {
            var (k, _) = Skey(n);
            if (n.Kind == "term") return n;
            string ck = shareable.Contains(k) ? "S" + k : on + "\u001f" + k;
            if (!canon.TryGetValue(ck, out var c)) canon[ck] = c = n;
            if (!users.TryGetValue(c, out var us))
            {
                users[c] = us = [];
                usersOrder.Add(c);
            }
            us.Add(on);
            if (done.Add(c)) c.Kids = c.Kids.Select(kc => (kc.Lb, Visit(kc.C, on))).ToList();
            return c;
        }

        foreach (var (on, h) in events) Visit(h, on);
        var parent = events.ToDictionary(e => e.On, e => e.On);

        string Find(string a)
        {
            while (parent[a] != a)
            {
                parent[a] = parent[parent[a]];
                a = parent[a];
            }
            return a;
        }

        foreach (var c in usersOrder)
        {
            var ons = users[c].OrderBy(x => x, StringComparer.Ordinal).ToList();
            foreach (var o in ons.Skip(1)) parent[Find(o)] = Find(ons[0]);
        }
        var groups = new Dictionary<string, List<(string, N)>>();
        var groupOrder = new List<List<(string, N)>>();
        foreach (var (on, h) in events)
        {
            string root = Find(on);
            if (!groups.TryGetValue(root, out var g))
            {
                groups[root] = g = [];
                groupOrder.Add(g);
            }
            g.Add((on, h));
        }
        return groupOrder;
    }
}
