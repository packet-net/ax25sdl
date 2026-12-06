using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Packet.Sdl.Render;

/// <summary>
/// The parts of ax25spec tools/render/render_graphml_svg.py the page
/// renderer uses: number formatting, text width estimates, the palette's
/// embedded SVG resources and their serialisation, which must match
/// Python's ElementTree byte for byte.
/// </summary>
public static class Svg
{
    public const string SvgNs = "http://www.w3.org/2000/svg";
    public const string FontFamily = "Helvetica, Arial, sans-serif";
    public const double LinePitch = 1.256; // yEd's ~15.09px line height at fontSize 12
    public const double CharW = 0.56; // average glyph width in em for Helvetica-ish text

    public const string ArrowDefs =
        "<defs><marker id=\"arrow\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" " +
        "markerWidth=\"8\" markerHeight=\"8\" orient=\"auto-start-reverse\">" +
        "<path d=\"M 0 1 L 9 5 L 0 9 z\" fill=\"#000000\"/></marker></defs>";

    // Share of a parallelogram ShapeNode's width taken by its slant (the Save
    // symbol). yEd's own rendering of the palette node is close to this.
    public const double ParallelogramSlant = 0.15;

    /// <summary>Python's <c>f"{v:.2f}"</c>: the exact value of the double,
    /// rounded half to even at two places.</summary>
    public static string Fixed2(double v)
    {
        bool neg = v < 0 || (v == 0 && double.IsNegative(v));
        long bits = BitConverter.DoubleToInt64Bits(Math.Abs(v));
        int exp = (int)((bits >> 52) & 0x7FF);
        long mant = bits & 0xFFFFFFFFFFFFFL;
        if (exp == 0) exp = 1; else mant |= 1L << 52;
        int e = exp - 1075; // |v| = mant * 2^e
        var num = new BigInteger(mant) * 100;
        BigInteger q;
        if (e >= 0)
        {
            q = num << e;
        }
        else
        {
            var den = BigInteger.One << -e;
            q = BigInteger.DivRem(num, den, out var r);
            int c = (r * 2).CompareTo(den);
            if (c > 0 || (c == 0 && !q.IsEven)) q += 1;
        }
        string digits = q.ToString(CultureInfo.InvariantCulture).PadLeft(3, '0');
        return (neg ? "-" : "") + digits[..^2] + "." + digits[^2..];
    }

    /// <summary>Python's <c>round(v, 2)</c>.</summary>
    public static double Round2(double v) => double.Parse(Fixed2(v), CultureInfo.InvariantCulture);

    public static string Fnum(double v)
    {
        string s = Fixed2(v).TrimEnd('0').TrimEnd('.');
        return s is "-0" or "" ? "0" : s;
    }

    public static double EstWidth(string text, double size) => text.Length * size * CharW;

    /// <summary>Greedy word-wrap to max_w, mirroring yEd's node-width
    /// CroppingLabel (the stored label heights in the graphml match this
    /// wrapping).</summary>
    public static List<string> WrapLine(string text, double size, double maxW)
    {
        var lines = new List<string>();
        string cur = "";
        foreach (var w in text.Split(' '))
        {
            string cand = cur.Length == 0 ? w : cur + " " + w;
            if (cur.Length > 0 && EstWidth(cand, size) > maxW)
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
        return lines.Count > 0 ? lines : [""];
    }

    public static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static bool RectsIntersect((double X, double Y, double W, double H) a, (double X, double Y, double W, double H) b)
        => a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

    // -- geometry helpers --

    private static readonly Regex TransformRe = new(@"(\w+)\s*\(([^)]*)\)", RegexOptions.CultureInvariant);
    private static readonly Regex SepRe = new(@"[,\s]+", RegexOptions.CultureInvariant);
    private static readonly Regex PathTokenRe = new(@"([MmLlHhVvZzCcSsQqTtAa])|(-?\d*\.?\d+(?:[eE][-+]?\d+)?)", RegexOptions.CultureInvariant);

    private static double F(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static List<double> Floats(string s)
        => SepRe.Split(s.Trim()).Where(v => v.Length > 0).Select(F).ToList();

    public readonly record struct Matrix(double A, double B, double C, double D, double E, double F);

    public static readonly Matrix Identity = new(1.0, 0.0, 0.0, 1.0, 0.0, 0.0);

    /// <summary>Affine matrix for an SVG transform attribute supporting
    /// translate/scale/matrix chains.</summary>
    public static Matrix ParseTransform(string? s)
    {
        var m = Identity;
        foreach (Match mt in TransformRe.Matches(s ?? ""))
        {
            string name = mt.Groups[1].Value;
            var vals = Floats(mt.Groups[2].Value);
            Matrix n;
            if (name == "translate")
            {
                double tx = vals[0];
                double ty = vals.Count > 1 ? vals[1] : 0.0;
                n = new Matrix(1, 0, 0, 1, tx, ty);
            }
            else if (name == "scale")
            {
                double sx = vals[0];
                double sy = vals.Count > 1 ? vals[1] : sx;
                n = new Matrix(sx, 0, 0, sy, 0, 0);
            }
            else if (name == "matrix" && vals.Count == 6)
            {
                n = new Matrix(vals[0], vals[1], vals[2], vals[3], vals[4], vals[5]);
            }
            else
            {
                continue;
            }
            m = Compose(m, n);
        }
        return m;
    }

    public static (double, double) Apply(Matrix m, double x, double y)
        => (m.A * x + m.C * y + m.E, m.B * x + m.D * y + m.F);

    public static Matrix Compose(Matrix m1, Matrix m2) => new(
        m1.A * m2.A + m1.C * m2.B,
        m1.B * m2.A + m1.D * m2.B,
        m1.A * m2.C + m1.C * m2.D,
        m1.B * m2.C + m1.D * m2.D,
        m1.A * m2.E + m1.C * m2.F + m1.E,
        m1.B * m2.E + m1.D * m2.F + m1.F);

    /// <summary>The on-path / control points of a path <c>d</c> string
    /// (bounds approximation: curve control points over-approximate the hull).</summary>
    public static IEnumerable<(double, double)> PathPoints(string d)
    {
        char? cmd = null;
        double cx = 0, cy = 0, sx = 0, sy = 0;
        var nums = new List<double>();
        static int Need(char c) => c switch
        {
            'M' => 2, 'L' => 2, 'H' => 1, 'V' => 1, 'C' => 6, 'S' => 4, 'Q' => 4, 'T' => 2, 'A' => 7,
            _ => throw new InvalidOperationException(),
        };
        foreach (Match tok in PathTokenRe.Matches(d))
        {
            if (tok.Groups[1].Success)
            {
                char tc = tok.Groups[1].Value[0];
                if (tc is 'Z' or 'z')
                {
                    cx = sx;
                    cy = sy;
                    cmd = null;
                    nums = [];
                    continue;
                }
                cmd = tc;
                nums = [];
                continue;
            }
            if (cmd is null) continue;
            nums.Add(F(tok.Groups[2].Value));
            char u = char.ToUpperInvariant(cmd.Value);
            int n = Need(u);
            if (nums.Count < n) continue;
            bool rel = char.IsLower(cmd.Value);
            if (u == 'H')
            {
                cx = rel ? cx + nums[0] : nums[0];
                yield return (cx, cy);
            }
            else if (u == 'V')
            {
                cy = rel ? cy + nums[0] : nums[0];
                yield return (cx, cy);
            }
            else if (u == 'A')
            {
                double x = nums[5], y = nums[6];
                (cx, cy) = rel ? (cx + x, cy + y) : (x, y);
                yield return (cx, cy);
            }
            else
            {
                var pts = new List<(double, double)>();
                for (int i = 0; i < n; i += 2) pts.Add((nums[i], nums[i + 1]));
                foreach (var (px, py) in pts)
                    yield return rel ? (cx + px, cy + py) : (px, py);
                (cx, cy) = rel ? (cx + pts[^1].Item1, cy + pts[^1].Item2) : pts[^1];
                if (u == 'M')
                {
                    sx = cx;
                    sy = cy;
                    cmd = rel ? 'l' : 'L';
                }
            }
            nums = [];
        }
    }

    private static string? Get(XElement el, string name) => el.Attribute(name)?.Value;

    private static double GetF(XElement el, string name, double dflt = 0)
        => Get(el, name) is { } v ? F(v) : dflt;

    /// <summary>Transformed boundary points for basic SVG shape elements.</summary>
    private static IEnumerable<(double, double)> ElementPoints(XElement el, Matrix m)
    {
        string tag = el.Name.LocalName;
        m = Compose(m, ParseTransform(Get(el, "transform")));
        if (tag == "path" && !string.IsNullOrEmpty(Get(el, "d")))
        {
            foreach (var (x, y) in PathPoints(Get(el, "d")!)) yield return Apply(m, x, y);
        }
        else if (tag == "rect")
        {
            double x = GetF(el, "x"), y = GetF(el, "y");
            double w = GetF(el, "width"), h = GetF(el, "height");
            foreach (var (px, py) in new[] { (x, y), (x + w, y), (x, y + h), (x + w, y + h) })
                yield return Apply(m, px, py);
        }
        else if (tag is "ellipse" or "circle")
        {
            double cx = GetF(el, "cx"), cy = GetF(el, "cy");
            double rx = Get(el, "rx") is { } rxs ? F(rxs) : GetF(el, "r");
            double ry = Get(el, "ry") is { } rys ? F(rys) : GetF(el, "r");
            foreach (var (px, py) in new[] { (cx - rx, cy - ry), (cx + rx, cy + ry) })
                yield return Apply(m, px, py);
        }
        else if (tag is "polygon" or "polyline" && !string.IsNullOrEmpty(Get(el, "points")))
        {
            var vals = Floats(Get(el, "points")!);
            for (int i = 0; i < vals.Count - 1; i += 2) yield return Apply(m, vals[i], vals[i + 1]);
        }
        else if (tag == "line")
        {
            yield return Apply(m, GetF(el, "x1"), GetF(el, "y1"));
            yield return Apply(m, GetF(el, "x2"), GetF(el, "y2"));
        }
        foreach (var child in el.Elements())
            foreach (var p in ElementPoints(child, m)) yield return p;
    }

    /// <summary>Visual bounds of an SVG resource's drawn content: the region
    /// yEd scales to the node box when usingVisualBounds="true".</summary>
    public static (double X, double Y, double W, double H) ContentBounds(XElement root)
    {
        var pts = ElementPoints(root, Identity).ToList();
        if (pts.Count == 0)
        {
            var vb = (Get(root, "viewBox") ?? "0 0 120 60").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return (F(vb[0]), F(vb[1]), F(vb[2]), F(vb[3]));
        }
        double minX = pts.Min(p => p.Item1), minY = pts.Min(p => p.Item2);
        double maxX = pts.Max(p => p.Item1), maxY = pts.Max(p => p.Item2);
        return (minX, minY, maxX - minX, maxY - minY);
    }

    // -- an ElementTree-shaped element and its serialisation --

    /// <summary>An element as Python's ElementTree holds it: text before
    /// the first child, and each child's tail after it.</summary>
    public sealed class Elem(string tag)
    {
        public string Tag { get; } = tag;
        public List<KeyValuePair<string, string>> Attrs { get; } = [];
        public string? Text { get; set; }
        public string? Tail { get; set; }
        public List<Elem> Children { get; } = [];

        public void Set(string k, string v) => Attrs.Add(new(k, v));

        /// <summary><c>ET.tostring(el, encoding="unicode")</c>.</summary>
        public string ToXml()
        {
            var sb = new StringBuilder();
            Write(sb, this);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, Elem e)
        {
            sb.Append('<').Append(e.Tag);
            foreach (var (k, v) in e.Attrs) sb.Append(' ').Append(k).Append("=\"").Append(EscAttrib(v)).Append('"');
            if (!string.IsNullOrEmpty(e.Text) || e.Children.Count > 0)
            {
                sb.Append('>');
                if (!string.IsNullOrEmpty(e.Text)) sb.Append(Esc(e.Text));
                foreach (var c in e.Children) Write(sb, c);
                sb.Append("</").Append(e.Tag).Append('>');
            }
            else
            {
                sb.Append(" />");
            }
            if (!string.IsNullOrEmpty(e.Tail)) sb.Append(Esc(e.Tail));
        }
    }

    private static string EscAttrib(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
        .Replace("\"", "&quot;").Replace("\r", "&#13;").Replace("\n", "&#10;").Replace("\t", "&#09;");

    /// <summary>Text runs as ElementTree reads them: comments and processing
    /// instructions are dropped, so the text either side of one joins up.</summary>
    private static string? TextRun(IEnumerable<XNode> nodes)
    {
        StringBuilder? sb = null;
        foreach (var n in nodes)
        {
            if (n is XElement) break;
            if (n is XText t) (sb ??= new StringBuilder()).Append(t.Value);
        }
        return sb?.ToString();
    }

    /// <summary>Deep-copy an element keeping only SVG-namespace tags/attributes.</summary>
    public static Elem? Sanitize(XElement el)
    {
        string ns = el.Name.NamespaceName;
        if (ns.Length > 0 && ns != SvgNs) return null;
        var o = new Elem(el.Name.LocalName);
        foreach (var a in el.Attributes())
        {
            if (a.IsNamespaceDeclaration || a.Name.NamespaceName.Length > 0) continue;
            if (a.Name.LocalName == "id") continue;
            o.Set(a.Name.LocalName, a.Value);
        }
        o.Text = TextRun(el.Nodes());
        o.Tail = TextRun(el.NodesAfterSelf());
        foreach (var child in el.Elements())
        {
            var c = Sanitize(child);
            if (c is not null) o.Children.Add(c);
        }
        return o;
    }

    private static readonly Dictionary<string, (Elem Group, (double X, double Y, double W, double H) Bounds)> GroupCache = [];

    /// <summary>Parse a resource SVG once; return (inner_group_element, bounds).
    /// Keyed on the resource text itself.</summary>
    public static (Elem Group, (double X, double Y, double W, double H) Bounds) ResourceGroup(string resText)
    {
        lock (GroupCache)
        {
            if (GroupCache.TryGetValue(resText, out var hit)) return hit;
            var root = XDocument.Parse(resText, LoadOptions.PreserveWhitespace).Root!;
            var bounds = ContentBounds(root);
            var group = new Elem("g");
            foreach (var child in root.Elements())
            {
                string tag = child.Name.LocalName;
                if (tag is "title" or "defs" or "metadata" or "namedview") continue;
                var c = Sanitize(child);
                if (c is not null) group.Children.Add(c);
            }
            return GroupCache[resText] = (group, bounds);
        }
    }

    // -- nodes --

    public sealed class Label
    {
        public string Text { get; init; } = "";
        public double X { get; init; }
        public double Y { get; init; }
        public double W { get; init; }
        public double Size { get; init; }
    }

    public sealed class Node
    {
        public string? Id { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
        public string? RefId { get; set; }
        public string? Shape { get; set; }
        public List<Label> Labels { get; set; } = [];
    }

    /// <summary>Outline of a yEd ShapeNode with a built-in shape, or null for a box.</summary>
    public static List<(double, double)>? ShapeRing(Node node)
    {
        if (node.Shape == "parallelogram")
        {
            // yEd slants its parallelogram by a fixed share of the width.
            double k = Math.Min(node.W * ParallelogramSlant, node.H);
            double x = node.X, y = node.Y, w = node.W, h = node.H;
            return [(x + k, y), (x + w, y), (x + w - k, y + h), (x, y + h)];
        }
        return null;
    }

    /// <summary>Append one node (shape and labels) to <paramref name="out"/>.
    /// Returns the font sizes actually drawn, after any shrink-to-fit.</summary>
    public static List<double> DrawNode(List<string> @out, Node n, IReadOnlyDictionary<string, string> resources)
    {
        var sizes = new List<double>();
        string? res = n.RefId is not null && resources.TryGetValue(n.RefId, out var r) ? r : null;
        if (!string.IsNullOrEmpty(res))
        {
            var (group, (bx, by, bw, bh)) = ResourceGroup(res);
            double sx = bw != 0 ? n.W / bw : 1.0;
            double sy = bh != 0 ? n.H / bh : 1.0;
            var g = new Elem("g");
            g.Set("transform",
                $"translate({Fnum(n.X)} {Fnum(n.Y)}) scale({Fnum(sx)} {Fnum(sy)}) translate({Fnum(-bx)} {Fnum(-by)})");
            // keep stroke width visually ~1px despite scaling
            g.Set("style", $"stroke-width:{Fnum(1.0 / Math.Max(sx, sy))}");
            g.Children.AddRange(group.Children);
            @out.Add(g.ToXml());
        }
        else if (ShapeRing(n) is { } ring)
        {
            string pts = string.Join(" ", ring.Select(p => $"{Fnum(p.Item1)},{Fnum(p.Item2)}"));
            @out.Add($"<polygon points=\"{pts}\" fill=\"#FFFFFF\" stroke=\"#000000\"/>");
        }
        else
        {
            @out.Add($"<rect x=\"{Fnum(n.X)}\" y=\"{Fnum(n.Y)}\" width=\"{Fnum(n.W)}\" " +
                     $"height=\"{Fnum(n.H)}\" fill=\"#FFFFFF\" stroke=\"#000000\"/>");
        }
        foreach (var lab in n.Labels)
        {
            double size = lab.Size;
            double maxW = lab.W - 4;
            var lines = new List<string>();
            foreach (var raw in lab.Text.Split('\n')) lines.AddRange(WrapLine(raw, size, maxW));
            double longest = lines.Count > 0 ? lines.Max(ln => EstWidth(ln, size)) : 0.0;
            if (longest > maxW + 2) size = Math.Max(8.0, size * (maxW + 2) / longest);
            double pitch = size * LinePitch;
            sizes.Add(size);
            double cx = n.X + lab.X + lab.W / 2;
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;
                double ly = n.Y + lab.Y + size + i * pitch;
                @out.Add($"<text x=\"{Fnum(cx)}\" y=\"{Fnum(ly)}\" font-size=\"{Fnum(size)}\" " +
                         $"text-anchor=\"middle\">{Esc(line)}</text>");
            }
        }
        return sizes;
    }
}

/// <summary>The SDL symbol palette: shape name to its embedded SVG resource.</summary>
public sealed class Palette
{
    private static readonly XNamespace G = "http://graphml.graphdrawing.org/xmlns";
    private static readonly XNamespace Y = "http://www.yworks.com/xml/graphml";

    public Dictionary<string, string?> RefId { get; } = [];
    public Dictionary<string, string?> Shape { get; } = [];
    public Dictionary<string, string> Resources { get; } = [];

    public Palette(string graphmlPath)
    {
        var root = XDocument.Load(graphmlPath, LoadOptions.PreserveWhitespace).Root!;
        foreach (var res in root.Descendants(Y + "Resources").Elements(Y + "Resource"))
        {
            string id = res.Attribute("id")?.Value ?? "";
            Resources[id] = res.Nodes().TakeWhile(n => n is not XElement).OfType<XText>()
                .Aggregate("", (s, t) => s + t.Value);
        }
        var graph = root.Element(G + "graph")!;
        foreach (var n in graph.Elements(G + "node"))
        {
            // Most palette shapes are SVGNodes drawn from an embedded resource.
            // The Save symbol is a yEd ShapeNode (a built-in parallelogram).
            var svgnode = n.Descendants(Y + "SVGNode").FirstOrDefault()
                          ?? n.Descendants(Y + "ShapeNode").FirstOrDefault();
            if (svgnode is null) continue;
            var labels = svgnode.Elements(Y + "NodeLabel")
                .Where(l => l.Attribute("visible")?.Value != "false").ToList();
            if (labels.Count == 0) continue;
            string text = string.Concat(labels[0].DescendantNodes().OfType<XText>().Select(t => t.Value));
            RefId[text] = svgnode.Element(Y + "SVGModel")?.Element(Y + "SVGContent")?.Attribute("refid")?.Value;
            Shape[text] = svgnode.Element(Y + "Shape")?.Attribute("type")?.Value;
        }
    }
}
