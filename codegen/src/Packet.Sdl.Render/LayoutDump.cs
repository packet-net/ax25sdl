using System.Globalization;
using System.Text;

namespace Packet.Sdl.Render;

/// <summary>Everything the layout decided, as plain data: a porting oracle and a
/// debugging aid. Written the way Python's <c>json.dumps(indent=1,
/// sort_keys=True)</c> writes it.</summary>
public static class LayoutDump
{
    public static Dictionary<string, object?> Build(Model model, List<List<Piece>> pages, Dictionary<N, Piece> roots)
    {
        static double R(double v) => Svg.Round2(v + 0.0);
        var pagesOut = new List<object?>();
        for (int i = 0; i < pages.Count; i++)
        {
            var pcs = new List<object?>();
            foreach (var pc in pages[i])
            {
                var index = new Dictionary<N, int>();
                for (int k = 0; k < pc.Nodes.Count; k++) index[pc.Nodes[k]] = k;
                pcs.Add(new Dictionary<string, object?>
                {
                    ["heads"] = pc.Heads.Select(h => (object?)string.Join(" ", h.Lines)).ToList(),
                    ["cont"] = pc.Cont,
                    ["letter"] = pc.Letter,
                    ["x"] = R(pc.Px),
                    ["y"] = R(pc.Py),
                    ["width"] = R(pc.Width),
                    ["height"] = R(pc.Height),
                    ["nodes"] = pc.Nodes.Select(n => (object?)new Dictionary<string, object?>
                    {
                        ["kind"] = n.Kind,
                        ["shape"] = n.Shape,
                        ["lines"] = (n.Kind != "conn_out" ? Layout.Wrapped(n) : []).Select(s => (object?)s).ToList(),
                        ["x"] = R(n.X),
                        ["y"] = R(n.Y),
                        ["w"] = R(n.W),
                        ["h"] = R(n.H),
                        ["to"] = n.Kind != "conn_out" ? null : new Dictionary<string, object?>
                        {
                            ["page"] = roots[n.Ref!].Page,
                            ["letter"] = roots[n.Ref!].Letter,
                        },
                    }).ToList(),
                    ["edges"] = pc.Edges.Select(e => (object?)new Dictionary<string, object?>
                    {
                        ["from"] = index[e.S],
                        ["to"] = index.TryGetValue(e.T, out int t) ? t : null,
                        ["label"] = e.Lb,
                        ["points"] = e.Pts.Select(p => (object?)new List<object?> { R(p.X), R(p.Y) }).ToList(),
                    }).ToList(),
                });
            }
            pagesOut.Add(new Dictionary<string, object?> { ["page"] = i + 1, ["pieces"] = pcs });
        }
        return new Dictionary<string, object?> { ["figure_title"] = Names.FigureTitle(model), ["pages"] = pagesOut };
    }

    public static string ToJson(object? v)
    {
        var sb = new StringBuilder();
        Write(sb, v, 0);
        return sb.Append('\n').ToString();
    }

    private static void Write(StringBuilder sb, object? v, int depth)
    {
        switch (v)
        {
            case null:
                sb.Append("null");
                break;
            case bool b:
                sb.Append(b ? "true" : "false");
                break;
            case int i:
                sb.Append(i.ToString(CultureInfo.InvariantCulture));
                break;
            case double d:
                sb.Append(PyFloat(d));
                break;
            case string s:
                WriteString(sb, s);
                break;
            case Dictionary<string, object?> dict:
                if (dict.Count == 0)
                {
                    sb.Append("{}");
                    break;
                }
                sb.Append('{');
                bool first = true;
                foreach (var kv in dict.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    sb.Append(first ? "\n" : ",\n").Append(' ', depth + 1);
                    first = false;
                    WriteString(sb, kv.Key);
                    sb.Append(": ");
                    Write(sb, kv.Value, depth + 1);
                }
                sb.Append('\n').Append(' ', depth).Append('}');
                break;
            case List<object?> list:
                if (list.Count == 0)
                {
                    sb.Append("[]");
                    break;
                }
                sb.Append('[');
                for (int k = 0; k < list.Count; k++)
                {
                    sb.Append(k == 0 ? "\n" : ",\n").Append(' ', depth + 1);
                    Write(sb, list[k], depth + 1);
                }
                sb.Append('\n').Append(' ', depth).Append(']');
                break;
            default:
                throw new InvalidOperationException($"cannot write {v.GetType()}");
        }
    }

    /// <summary>Python's repr() of a float, for the magnitudes a layout has.</summary>
    private static string PyFloat(double d)
    {
        string s = d.ToString("R", CultureInfo.InvariantCulture);
        if (d == 0 && double.IsNegative(d)) return "-0.0";
        return s.Contains('.', StringComparison.Ordinal) || s.Contains('E', StringComparison.Ordinal) ? s : s + ".0";
    }

    private static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20 || c > 0x7f) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}
