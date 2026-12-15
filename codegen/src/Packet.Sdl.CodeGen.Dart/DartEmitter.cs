using System.Globalization;
using System.Text;
using Packet.Sdl.IR;

namespace Packet.Sdl.CodeGen.Dart;

/// <summary>
/// Dart emitter for the resolved SDL IR. Produces one <c>*.g.dart</c>
/// library per state page and subroutine page under
/// <c>spec/dart/lib/src/</c>, the typed closed-set enums, a generated
/// per-state-page test under <c>spec/dart/test/</c>, and the package
/// library entry file <c>spec/dart/lib/ax25sdl.dart</c>.
/// </summary>
/// <remarks>
/// <para>
/// The emitted data is all <c>const</c>: each page is a top-level
/// <c>const</c> value with nested const constructors and const lists,
/// so the tables are compile-time constants with no runtime set-up.
/// Output is formatted to match <c>dart format</c> at the package's
/// 80-column page width so regeneration never fights the formatter.
/// </para>
/// <para>
/// Closed sets are enhanced Dart enums carrying the canonical spec text
/// (<c>canonical</c>) and the stable numeric identifier shared with the
/// C# and Rust enums (<c>id</c>). <c>GuardTerm</c> is a hand-written
/// sealed class hierarchy in <c>types.dart</c> (<c>GuardAtom</c> /
/// <c>NegatedGuard</c>).
/// </para>
/// </remarks>
public static class DartEmitter
{
    public sealed record Emission(string FileName, string Content);

    private const int PageWidth = 80;

    // --- State pages ---

    public static Emission EmitStatePage(ResolvedPage page)
    {
        var stem = AnnexC.OutputStem(page.Machine, page.SourcePath);
        var fileName = stem + ".g.dart";
        var varName = PageIdentifier(page.Machine, page.State);

        var sb = new StringBuilder();
        EmitHeader(sb, page.SourcePath);
        sb.Append("import 'types.dart';\n\n");
        sb.Append("/// SDL transitions for the ").Append(page.State)
          .Append(" state of the ").Append(page.Machine).Append(" machine.\n");
        sb.Append("/// Source: ").Append(page.SourceSpec).Append(", figure ").Append(page.SourceFigure).Append(".\n");
        EmitTopLevelConstantOpen(sb, "StatePage", varName);
        sb.Append("  machine: ").Append(DartStringLiteral(page.Machine)).Append(",\n");
        sb.Append("  state: ").Append(DartStringLiteral(page.State)).Append(",\n");
        sb.Append("  source: ");
        EmitSource(sb, page.SourceSpec, page.SourceFigure, page.SourceUrl, "  ");
        sb.Append(",\n");
        EmitTransitions(sb, page.State, page.Transitions);
        sb.Append("  saves: ");
        EmitEventList(sb, page.Saves, "  ");
        sb.Append(",\n");
        sb.Append(");\n");

        return new Emission(fileName, sb.ToString());
    }

    public static Emission EmitStatePageTests(ResolvedPage page)
    {
        var stem = AnnexC.OutputStem(page.Machine, page.SourcePath);
        var fileName = stem + "_g_test.dart";
        var varName = PageIdentifier(page.Machine, page.State);

        var sb = new StringBuilder();
        EmitHeader(sb, page.SourcePath);
        sb.Append("import 'package:ax25sdl/ax25sdl.dart';\n");
        sb.Append("import 'package:test/test.dart';\n\n");
        sb.Append("void main() {\n");
        sb.Append("  group('").Append(varName).Append("', () {\n");
        sb.Append("    test('source figure', () {\n");
        EmitExpect(sb, "      ", varName + ".source.figure", DartStringLiteral(page.SourceFigure));
        sb.Append("    });\n\n");

        sb.Append("    test('transitions are present', () {\n");
        EmitExpect(sb, "      ", varName + ".transitions",
            "hasLength(" + page.Transitions.Count.ToString(CultureInfo.InvariantCulture) + ")");
        sb.Append("    });\n\n");

        sb.Append("    test('saves', () {\n");
        if (page.Saves.Count == 0)
        {
            EmitExpect(sb, "      ", varName + ".saves", "isEmpty");
        }
        else
        {
            var values = string.Join(", ", page.Saves.Select(EventEnumLiteral));
            EmitExpect(sb, "      ", varName + ".saves", "[" + values + "]");
        }
        sb.Append("    });\n");

        foreach (var t in page.Transitions)
        {
            sb.Append('\n');
            sb.Append("    test(").Append(DartStringLiteral(t.Id)).Append(", () {\n");
            sb.Append("      final t = _find(\n");
            sb.Append("        ").Append(varName).Append(".transitions,\n");
            sb.Append("        ").Append(DartStringLiteral(t.Id)).Append(",\n");
            sb.Append("      );\n");
            EmitExpect(sb, "      ", "t.on", EventEnumLiteral(t.On));
            EmitExpect(sb, "      ", "t.next", DartStringLiteral(t.Next));
            var guardTerms = GuardExpression.Parse(t.Guard);
            if (guardTerms.Count == 0)
            {
                EmitExpect(sb, "      ", "t.guard", "isEmpty");
            }
            else
            {
                EmitExpect(sb, "      ", "t.guard",
                    "hasLength(" + guardTerms.Count.ToString(CultureInfo.InvariantCulture) + ")");
                for (int i = 0; i < guardTerms.Count; i++)
                {
                    var idx = i.ToString(CultureInfo.InvariantCulture);
                    EmitExpect(sb, "      ", "t.guard[" + idx + "].atom", GuardEnumLiteral(guardTerms[i].Atom));
                    EmitExpect(sb, "      ", "t.guard[" + idx + "].negate",
                        guardTerms[i].Negate ? "isTrue" : "isFalse");
                }
            }
            EmitExpect(sb, "      ", "t.actions",
                "hasLength(" + t.Actions.Count.ToString(CultureInfo.InvariantCulture) + ")");
            for (int i = 0; i < t.Actions.Count; i++)
            {
                var a = t.Actions[i];
                var idx = i.ToString(CultureInfo.InvariantCulture);
                EmitExpect(sb, "      ", "t.actions[" + idx + "].verb", VerbEnumLiteral(a.Verb));
                EmitExpect(sb, "      ", "t.actions[" + idx + "].kind", DartKindLiteral(a.Kind));
            }
            sb.Append("    });\n");
        }

        sb.Append("  });\n");
        sb.Append("}\n\n");
        sb.Append("TransitionSpec _find(List<TransitionSpec> transitions, String id) {\n");
        sb.Append("  for (final t in transitions) {\n");
        sb.Append("    if (t.id == id) return t;\n");
        sb.Append("  }\n");
        sb.Append("  throw StateError('transition $id not found');\n");
        sb.Append("}\n");
        return new Emission(fileName, sb.ToString());
    }

    // --- Subroutine pages ---

    public static Emission EmitSubroutinePage(ResolvedSubroutinesPage page)
    {
        var fileName = AnnexC.OutputStem(page.Machine, page.SourcePath) + ".g.dart";
        var varName = SubroutinePageIdentifier(page.Machine, page.SourcePath);

        var sb = new StringBuilder();
        EmitHeader(sb, page.SourcePath);
        sb.Append("import 'types.dart';\n\n");
        sb.Append("/// SDL subroutines for the ").Append(page.Machine).Append(" machine.\n");
        sb.Append("/// Source: ").Append(page.SourceSpec).Append(", figure ").Append(page.SourceFigure).Append(".\n");
        EmitTopLevelConstantOpen(sb, "SubroutinesPage", varName);
        sb.Append("  machine: ").Append(DartStringLiteral(page.Machine)).Append(",\n");
        sb.Append("  source: ");
        EmitSource(sb, page.SourceSpec, page.SourceFigure, page.SourceUrl, "  ");
        sb.Append(",\n");
        sb.Append("  subroutines: [\n");
        foreach (var s in page.Subroutines)
        {
            sb.Append("    SubroutineSpec(\n");
            sb.Append("      name: ").Append(DartStringLiteral(s.Name)).Append(",\n");
            sb.Append("      paths: [\n");
            foreach (var p in s.Paths)
            {
                sb.Append("        SubroutinePath(\n");
                sb.Append("          id: ").Append(DartStringLiteral(p.Id)).Append(",\n");
                sb.Append("          guard: ");
                EmitGuardList(sb, p.Guard, "          ");
                sb.Append(",\n");
                sb.Append("          actions: ");
                EmitActions(sb, p.Actions, "          ");
                sb.Append(",\n");
                sb.Append("          notes: ").Append(DartStringLiteral(p.Notes ?? "")).Append(",\n");
                sb.Append("          references: ");
                EmitReferences(sb, p.References, "          ");
                sb.Append(",\n");
                sb.Append("          loops: ");
                EmitLoops(sb, p.Loops, "          ");
                sb.Append(",\n");
                sb.Append("        ),\n");
            }
            sb.Append("      ],\n");
            sb.Append("      notes: ").Append(DartStringLiteral(s.Notes ?? "")).Append(",\n");
            sb.Append("      references: ");
            EmitReferences(sb, s.References, "      ");
            sb.Append(",\n");
            sb.Append("    ),\n");
        }
        sb.Append("  ],\n");
        sb.Append(");\n");

        return new Emission(fileName, sb.ToString());
    }

    // --- Entry library ---

    /// <summary>
    /// Build the package entry library <c>lib/ax25sdl.dart</c>, exporting
    /// the hand-written types (which re-export the closed-set enums) and
    /// every generated page library.
    /// </summary>
    public static string EmitLibrary(
        IEnumerable<ResolvedPage> pages,
        IEnumerable<ResolvedSubroutinesPage> subPages)
    {
        var sb = new StringBuilder();
        sb.Append("// Code generated by codegen/src/Packet.Sdl.CodeGen. DO NOT EDIT.\n");
        sb.Append("// Re-exports the runtime types and every SDL page so consumers can\n");
        sb.Append("// `import 'package:ax25sdl/ax25sdl.dart';`.\n\n");
        sb.Append("export 'src/types.dart';\n");
        foreach (var page in pages.OrderBy(p => p.SourcePath, StringComparer.Ordinal))
        {
            var stem = AnnexC.OutputStem(page.Machine, page.SourcePath);
            sb.Append("export 'src/").Append(stem).Append(".g.dart';\n");
        }
        foreach (var page in subPages.OrderBy(p => p.SourcePath, StringComparer.Ordinal))
        {
            var stem = AnnexC.OutputStem(page.Machine, page.SourcePath);
            sb.Append("export 'src/").Append(stem).Append(".g.dart';\n");
        }
        return sb.ToString();
    }

    // --- Typed closed sets ---

    public static string EmitActionVerbEnum(IEnumerable<string> canonicalVerbs, IReadOnlyDictionary<string, int>? values = null)
        => EmitEnum(
            "Ax25ActionVerb",
            "spec-sdl/actions.yaml",
            "The closed set of canonical AX.25 SDL action verbs (figc4.x), one value per\n/// distinct semantic action across every page and subroutine. Carried by\n/// ActionStep.verb; a switch over it is exhaustive.",
            canonicalVerbs,
            VerbEnumMember,
            values);

    public static string EmitGuardEnum(IEnumerable<string> canonicalAtoms, IReadOnlyDictionary<string, int>? values = null)
        => EmitEnum(
            "Ax25Guard",
            "spec-sdl/predicates.yaml",
            "The closed set of canonical AX.25 SDL guard atoms (figc4.x decision\n/// predicates), one value per distinct predicate across every page and\n/// subroutine. A transition's guard is a conjunction of GuardTerm values over\n/// these atoms; a guard evaluator switches over them exhaustively.",
            canonicalAtoms,
            GuardEnumMember,
            values);

    public static string EmitEventEnum(IEnumerable<string> events, IReadOnlyDictionary<string, int>? values = null)
        => EmitEnum(
            "Ax25Event",
            "spec-sdl/events.yaml",
            "The closed set of AX.25 SDL events: every primitive, received frame, timer\n/// expiry, internal queue/error signal, and catch-all in spec-sdl/events.yaml.\n/// Carried by TransitionSpec.on; a dispatcher switches over them exhaustively.",
            events,
            EventEnumMember,
            values);

    private static string EmitEnum(
        string enumName,
        string sourceFile,
        string summary,
        IEnumerable<string> canonicals,
        Func<string, string> member,
        IReadOnlyDictionary<string, int>? values)
    {
        var distinct = canonicals.Distinct(StringComparer.Ordinal)
                                 .OrderBy(v => v, StringComparer.Ordinal)
                                 .ToList();

        // Dart enum identifiers must be unique and lowerCamelCase. Collisions
        // still fail codegen loudly, as in the C# / Rust emitters, so a future
        // spelling change cannot silently drop or merge a member.
        var byMember = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var v in distinct)
        {
            var m = member(v);
            if (byMember.TryGetValue(m, out var clash))
                throw new InvalidOperationException(
                    $"{enumName} identifier collision: '{v}' and '{clash}' both sanitise to '{m}'. " +
                    $"Disambiguate one of the canonical spellings in {sourceFile}.");
            byMember[m] = v;
        }

        var sb = new StringBuilder();
        sb.Append("// Code generated by codegen/src/Packet.Sdl.CodeGen. DO NOT EDIT.\n");
        sb.Append("// The closed set generated from ").Append(sourceFile).Append(".\n\n");
        sb.Append("/// ").Append(summary).Append('\n');
        sb.Append("enum ").Append(enumName).Append(" {\n");
        for (int i = 0; i < distinct.Count; i++)
        {
            var v = distinct[i];
            var m = member(v);
            var doc = v.Replace("\r", " ", StringComparison.Ordinal)
                       .Replace("\n", " ", StringComparison.Ordinal);
            var number = values is not null ? values[v] : i;
            var lit = DartStringLiteral(v);
            sb.Append("  /// `").Append(doc).Append("`\n");
            var single = "  " + m + "(" + lit + ", " + number.ToString(CultureInfo.InvariantCulture) + "),";
            if (single.Length <= PageWidth)
            {
                sb.Append(single).Append('\n');
            }
            else
            {
                sb.Append("  ").Append(m).Append("(\n");
                sb.Append("    ").Append(lit).Append(",\n");
                sb.Append("    ").Append(number.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  ),\n");
            }
            // dart format puts a blank line between documented enum values.
            if (i + 1 < distinct.Count) sb.Append('\n');
        }
        sb.Append("  ;\n\n");
        sb.Append("  const ").Append(enumName).Append("(this.canonical, this.id);\n\n");
        sb.Append("  /// The canonical spelling from the spec.\n");
        sb.Append("  final String canonical;\n\n");
        sb.Append("  /// Stable numeric identifier shared with the C# and Rust backends.\n");
        sb.Append("  final int id;\n");
        sb.Append("}\n");
        return sb.ToString();
    }

    // --- Formatting helpers ---

    private static void EmitHeader(StringBuilder sb, string sourcePath)
    {
        sb.Append("// Code generated by codegen/src/Packet.Sdl.CodeGen from ")
          .Append(sourcePath.Replace('\\', '/')).Append(".\n");
        sb.Append("// DO NOT EDIT. Run `dotnet run --project codegen/src/Packet.Sdl.CodeGen` to regenerate.\n\n");
    }

    /// <summary>
    /// Emit <c>const &lt;Type&gt; &lt;var&gt; = &lt;Type&gt;(</c>, breaking the
    /// declaration the way dart format does when it would exceed the page width.
    /// </summary>
    private static void EmitTopLevelConstantOpen(StringBuilder sb, string typeName, string varName)
    {
        var single = "const " + typeName + " " + varName + " = " + typeName + "(";
        if (single.Length <= PageWidth)
        {
            sb.Append(single).Append('\n');
            return;
        }
        var header = "const " + typeName + " " + varName + " =";
        if (header.Length <= PageWidth)
        {
            sb.Append(header).Append('\n');
        }
        else
        {
            sb.Append("const ").Append(typeName).Append('\n');
            sb.Append("    ").Append(varName).Append(" =\n");
        }
        sb.Append("    ").Append(typeName).Append("(\n");
    }

    private static void EmitSource(StringBuilder sb, string spec, string figure, string? url, string indent)
    {
        sb.Append("SdlSource(\n");
        sb.Append(indent).Append("  spec: ").Append(DartStringLiteral(spec)).Append(",\n");
        sb.Append(indent).Append("  figure: ").Append(DartStringLiteral(figure)).Append(",\n");
        sb.Append(indent).Append("  url: ").Append(DartStringLiteral(url ?? "")).Append(",\n");
        sb.Append(indent).Append(')');
    }

    private static void EmitTransitions(StringBuilder sb, string state, IReadOnlyList<ResolvedTransition> transitions)
    {
        if (transitions.Count == 0)
        {
            sb.Append("  transitions: [],\n");
            return;
        }
        sb.Append("  transitions: [\n");
        foreach (var t in transitions)
        {
            sb.Append("    TransitionSpec(\n");
            sb.Append("      id: ").Append(DartStringLiteral(t.Id)).Append(",\n");
            sb.Append("      from: ").Append(DartStringLiteral(state)).Append(",\n");
            sb.Append("      on: ").Append(EventEnumLiteral(t.On)).Append(",\n");
            sb.Append("      guard: ");
            EmitGuardList(sb, t.Guard, "      ");
            sb.Append(",\n");
            sb.Append("      actions: ");
            EmitActions(sb, t.Actions, "      ");
            sb.Append(",\n");
            sb.Append("      next: ").Append(DartStringLiteral(t.Next)).Append(",\n");
            sb.Append("      notes: ").Append(DartStringLiteral(t.Notes ?? "")).Append(",\n");
            sb.Append("      references: ");
            EmitReferences(sb, t.References, "      ");
            sb.Append(",\n");
            sb.Append("      loops: ");
            EmitLoops(sb, t.Loops, "      ");
            sb.Append(",\n");
            sb.Append("    ),\n");
        }
        sb.Append("  ],\n");
    }

    private static string FormatGuard(IReadOnlyList<GuardTermIR> terms, string indent)
    {
        if (terms.Count == 0) return "[]";
        var sb = new StringBuilder();
        sb.Append("[\n");
        foreach (var term in terms)
        {
            EmitGuardTerm(sb, term, indent + "  ");
            sb.Append(",\n");
        }
        sb.Append(indent).Append(']');
        return sb.ToString();
    }

    private static void EmitGuardTerm(StringBuilder sb, GuardTermIR term, string indent)
    {
        var ctor = term.Negate ? "NegatedGuard" : "GuardAtom";
        var call = ctor + "(" + GuardEnumLiteral(term.Atom) + ")";
        if (indent.Length + call.Length + 1 <= PageWidth)
        {
            sb.Append(indent).Append(call);
            return;
        }
        sb.Append(indent).Append(ctor).Append("(\n");
        sb.Append(indent).Append("  ").Append(GuardEnumLiteral(term.Atom)).Append(",\n");
        sb.Append(indent).Append(')');
    }

    /// <summary>
    /// Render a guard term after an already-emitted prefix (e.g.
    /// <c>predicate: </c>) on the current line, wrapping the argument list
    /// when the single line would exceed the page width.
    /// </summary>
    private static void EmitGuardTermAfterPrefix(StringBuilder sb, GuardTermIR term, string fieldIndent, string prefix)
    {
        var ctor = term.Negate ? "NegatedGuard" : "GuardAtom";
        var call = ctor + "(" + GuardEnumLiteral(term.Atom) + ")";
        if (fieldIndent.Length + prefix.Length + call.Length + 1 <= PageWidth)
        {
            sb.Append(fieldIndent).Append(prefix).Append(call);
            return;
        }
        sb.Append(fieldIndent).Append(prefix).Append(ctor).Append("(\n");
        sb.Append(fieldIndent).Append("  ").Append(GuardEnumLiteral(term.Atom)).Append(",\n");
        sb.Append(fieldIndent).Append(')');
    }

    /// <summary>
    /// Render a single-line <c>expect(actual, matcher);</c> call, or split
    /// its arguments across lines with trailing commas when it would exceed
    /// the page width. dart format keeps the split form verbatim.
    /// </summary>
    private static void EmitExpect(StringBuilder sb, string indent, string actual, string expected)
    {
        var single = indent + "expect(" + actual + ", " + expected + ");";
        if (single.Length <= PageWidth)
        {
            sb.Append(single).Append('\n');
            return;
        }
        sb.Append(indent).Append("expect(\n");
        sb.Append(indent).Append("  ").Append(actual).Append(",\n");
        sb.Append(indent).Append("  ").Append(expected).Append(",\n");
        sb.Append(indent).Append(");\n");
    }

    private static void EmitGuardList(StringBuilder sb, string? guard, string indent)
    {
        var terms = GuardExpression.Parse(guard);
        sb.Append(FormatGuard(terms, indent));
    }

    private static void EmitActions(StringBuilder sb, IReadOnlyList<ResolvedAction> actions, string indent)
    {
        if (actions.Count == 0)
        {
            sb.Append("[]");
            return;
        }
        sb.Append("[\n");
        foreach (var a in actions)
        {
            var call = "ActionStep(verb: " + VerbEnumLiteral(a.Verb)
                       + ", kind: " + DartKindLiteral(a.Kind) + ")";
            if (indent.Length + 2 + call.Length + 1 <= PageWidth)
            {
                sb.Append(indent).Append("  ").Append(call).Append(",\n");
            }
            else
            {
                var fieldIndent = indent + "    ";
                sb.Append(indent).Append("  ActionStep(\n");
                var verbPrefix = "verb: ";
                var verbLiteral = VerbEnumLiteral(a.Verb);
                var verbLine = fieldIndent + verbPrefix + verbLiteral + ",";
                if (verbLine.Length <= PageWidth)
                {
                    sb.Append(verbLine).Append('\n');
                }
                else if (fieldIndent.Length + 4 + verbLiteral.Length + 1 <= PageWidth)
                {
                    // dart format puts the value on the continuation line when it fits there.
                    sb.Append(fieldIndent).Append("verb:\n");
                    sb.Append(fieldIndent).Append("    ").Append(verbLiteral).Append(",\n");
                }
                else
                {
                    // Otherwise it breaks the long `Type.member` after the dot.
                    var dot = verbLiteral.IndexOf('.');
                    sb.Append(fieldIndent).Append(verbPrefix)
                      .Append(verbLiteral, 0, dot).Append('\n');
                    sb.Append(fieldIndent).Append("    ")
                      .Append(verbLiteral, dot, verbLiteral.Length - dot).Append(",\n");
                }
                sb.Append(fieldIndent).Append("kind: ").Append(DartKindLiteral(a.Kind)).Append(",\n");
                sb.Append(indent).Append("  ),\n");
            }
        }
        sb.Append(indent).Append(']');
    }

    private static void EmitReferences(StringBuilder sb, IReadOnlyList<ResolvedReference> refs, string indent)
    {
        if (refs.Count == 0)
        {
            sb.Append("[]");
            return;
        }
        sb.Append("[\n");
        foreach (var r in refs)
        {
            sb.Append(indent).Append("  ImplementationReference(\n");
            sb.Append(indent).Append("    source: ").Append(DartStringLiteral(r.Source)).Append(",\n");
            sb.Append(indent).Append("    cite: ").Append(DartStringLiteral(r.Cite ?? "")).Append(",\n");
            sb.Append(indent).Append("    quote: ").Append(DartStringLiteral(r.Quote ?? "")).Append(",\n");
            sb.Append(indent).Append("    path: ").Append(DartStringLiteral(r.Path ?? "")).Append(",\n");
            sb.Append(indent).Append("    function: ").Append(DartStringLiteral(r.Function ?? "")).Append(",\n");
            sb.Append(indent).Append("    line: ").Append((r.Line ?? 0).ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append(indent).Append("    note: ").Append(DartStringLiteral(r.Note ?? "")).Append(",\n");
            sb.Append(indent).Append("  ),\n");
        }
        sb.Append(indent).Append(']');
    }

    private static void EmitLoops(StringBuilder sb, IReadOnlyList<ResolvedLoop> loops, string indent)
    {
        if (loops.Count == 0)
        {
            sb.Append("[]");
            return;
        }
        sb.Append("[\n");
        foreach (var l in loops)
        {
            sb.Append(indent).Append("  LoopRange(\n");
            sb.Append(indent).Append("    start: ").Append(l.Start.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append(indent).Append("    length: ").Append(l.Length.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            EmitGuardTermAfterPrefix(sb, GuardExpression.ParseSingle(l.Predicate), indent + "    ", "predicate: ");
            sb.Append(",\n");
            sb.Append(indent).Append("    testAtEnd: ").Append(l.TestAtEnd ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  ),\n");
        }
        sb.Append(indent).Append(']');
    }

    private static void EmitEventList(StringBuilder sb, IReadOnlyList<string> events, string indent)
    {
        if (events.Count == 0)
        {
            sb.Append("[]");
            return;
        }
        var values = string.Join(", ", events.Select(EventEnumLiteral));
        var single = "[" + values + "]";
        if (indent.Length + "saves: ".Length + single.Length + 1 <= PageWidth)
        {
            sb.Append(single);
            return;
        }
        sb.Append("[\n");
        foreach (var e in events)
        {
            sb.Append(indent).Append("  ").Append(EventEnumLiteral(e)).Append(",\n");
        }
        sb.Append(indent).Append(']');
    }

    private static string DartKindLiteral(ResolvedActionKind kind) => kind switch
    {
        ResolvedActionKind.SignalUpper => "ActionKind.signalUpper",
        ResolvedActionKind.SignalLower => "ActionKind.signalLower",
        ResolvedActionKind.Processing  => "ActionKind.processing",
        ResolvedActionKind.Subroutine  => "ActionKind.subroutine",
        ResolvedActionKind.InternalOut => "ActionKind.internalOut",
        _ => throw new InvalidOperationException($"unknown action kind '{kind}'"),
    };

    // --- Identifiers and literals ---

    /// <summary>
    /// Dart string literal, single-quoted with backslash escapes. Escapes
    /// <c>$</c> so no canonical text is interpolated, and escapes non-ASCII
    /// as UTF-16 code units so source files stay plain ASCII.
    /// </summary>
    internal static string DartStringLiteral(string s)
    {
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('\'');
        foreach (var c in s)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '\'': sb.Append("\\'"); break;
                case '$':  sb.Append("\\$"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20 || c == 0x7f)
                        sb.AppendFormat(CultureInfo.InvariantCulture, "\\x{0:x2}", (int)c);
                    else if (c > 0x7e)
                        sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                    else
                        sb.Append(c);
                    break;
            }
        }
        sb.Append('\'');
        return sb.ToString();
    }

    /// <summary>
    /// PascalCase machine id plus PascalCase page key, then lowerCamelCase.
    /// Matches the TypeScript variable naming so a consumer porting between
    /// the two backends finds the same page names apart from initial case.
    /// </summary>
    internal static string PageIdentifier(string machine, string state)
    {
        var pascal = Pascal(machine) + state;
        return LowerFirst(pascal);
    }

    internal static string SubroutinePageIdentifier(string machine, string sourcePath)
    {
        var fileStem = Path.GetFileNameWithoutExtension(sourcePath)
            .Replace(".sdl", string.Empty, StringComparison.Ordinal);
        return LowerFirst(Pascal(machine) + Pascal(fileStem));
    }

    internal static string Pascal(string snake)
    {
        var parts = snake.Split('_');
        return string.Concat(parts.Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));
    }

    private static string LowerFirst(string s)
        => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    /// <summary>
    /// Map a canonical action verb to a lowerCamelCase Dart enum value name.
    /// Uses the same operator-word replacements as the C#/Rust folds
    /// (<c>:=</c> Assign, <c>*</c> Times, <c>+</c> Plus, <c>=</c> Eq), with
    /// tokens folded to Dart's lowerCamelCase convention.
    /// </summary>
    internal static string VerbEnumMember(string verb)
    {
        var s = verb
            .Replace(":=", " Assign ", StringComparison.Ordinal)
            .Replace("*",  " Times ",  StringComparison.Ordinal)
            .Replace("+",  " Plus ",   StringComparison.Ordinal)
            .Replace("=",  " Eq ",     StringComparison.Ordinal);
        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (var ch in s)
        {
            if (char.IsLetterOrDigit(ch))
            {
                current.Append(ch);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }
        if (current.Length > 0) tokens.Add(current.ToString());
        return FoldTokens(verb, tokens);
    }

    /// <summary>
    /// Map a canonical guard atom to a lowerCamelCase Dart enum value name:
    /// underscores are token boundaries, each token is folded to lowerCamel.
    /// </summary>
    internal static string GuardEnumMember(string atom)
        => FoldTokens(atom, atom.Split('_').Where(t => t.Length > 0).ToList());

    internal static string EventEnumMember(string evt) => GuardEnumMember(evt);

    private static string FoldTokens(string canonical, List<string> tokens)
    {
        if (tokens.Count == 0)
            throw new InvalidOperationException($"'{canonical}' sanitised to an empty Dart enum identifier");
        var sb = new StringBuilder();
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (i == 0)
                sb.Append(FirstToken(token));
            else
                sb.Append(TitleToken(token));
        }
        var id = sb.ToString();
        if (id.Length == 0)
            throw new InvalidOperationException($"'{canonical}' sanitised to an empty Dart enum identifier");
        if (char.IsDigit(id[0]))
            id = "_" + id;
        return id;
    }

    private static string FirstToken(string token)
    {
        if (AllUpperOrDigit(token)) return token.ToLowerInvariant();
        return char.ToLowerInvariant(token[0]) + token[1..];
    }

    private static string TitleToken(string token)
    {
        if (token.Length == 0) return token;
        if (AllUpperOrDigit(token))
            return char.ToUpperInvariant(token[0]) + token[1..].ToLowerInvariant();
        return char.ToUpperInvariant(token[0]) + token[1..];
    }

    private static bool AllUpperOrDigit(string token)
    {
        bool sawLetter = false;
        foreach (var c in token)
        {
            if (char.IsLower(c)) return false;
            if (char.IsLetter(c)) sawLetter = true;
        }
        return sawLetter;
    }

    internal static string VerbEnumLiteral(string verb) => "Ax25ActionVerb." + VerbEnumMember(verb);
    internal static string GuardEnumLiteral(string atom) => "Ax25Guard." + GuardEnumMember(atom);
    internal static string EventEnumLiteral(string evt) => "Ax25Event." + EventEnumMember(evt);
}
