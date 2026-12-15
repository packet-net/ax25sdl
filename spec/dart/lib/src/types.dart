// Hand-written runtime types for the generated SDL pages.
//
// The *.g.dart files in this directory are produced by
// codegen/src/Packet.Sdl.CodeGen.Dart and import the types defined here.
// This file is not generated; it lives outside the *.g.dart codegen glob
// and stays in sync with the C# types in spec/csharp/.
//
// The closed sets Ax25ActionVerb, Ax25Guard and Ax25Event are generated
// enums (ax25_action_verb.g.dart, ax25_guard.g.dart, ax25_event.g.dart)
// and are imported and re-exported here so ActionStep, TransitionSpec and
// GuardTerm name them directly. Each enum value carries its canonical spec
// spelling and the stable numeric id shared with the C# and Rust enums.
//
// Empty-string and zero-int conventions stand in for nullable fields
// throughout: an empty guard list means unguarded, a line number of 0 in
// an ImplementationReference means no line citation, and so on.

import 'ax25_action_verb.g.dart';
import 'ax25_event.g.dart';
import 'ax25_guard.g.dart';

export 'ax25_action_verb.g.dart';
export 'ax25_event.g.dart';
export 'ax25_guard.g.dart';

/// Classifies how an SDL action verb interacts with the surrounding system.
/// Mirrors spec-sdl/actions.yaml and the C# ActionKind enum.
enum ActionKind {
  signalUpper('signal_upper'),
  signalLower('signal_lower'),
  processing('processing'),
  subroutine('subroutine'),
  internalOut('internal_out');

  const ActionKind(this.value);

  /// The canonical snake_case spelling from the spec.
  final String value;
}

/// One conjunct of a guard: a typed [Ax25Guard] atom and whether it is
/// negated. A guard holds when every term holds; an empty list means the
/// transition is unguarded (always fires).
///
/// A sealed hierarchy so a guard evaluator can switch exhaustively over
/// the two shapes: [GuardAtom] (affirmed) and [NegatedGuard] ("not").
sealed class GuardTerm {
  const GuardTerm();

  /// The typed guard atom this term tests.
  Ax25Guard get atom;

  /// Whether the atom is negated.
  bool get negate;
}

/// An affirmed guard term: [atom] holds.
final class GuardAtom extends GuardTerm {
  const GuardAtom(this.atom);

  @override
  final Ax25Guard atom;

  @override
  bool get negate => false;

  @override
  bool operator ==(Object other) => other is GuardAtom && other.atom == atom;

  @override
  int get hashCode => Object.hash(GuardAtom, atom);
}

/// A negated guard term: not [atom].
final class NegatedGuard extends GuardTerm {
  const NegatedGuard(this.atom);

  @override
  final Ax25Guard atom;

  @override
  bool get negate => true;

  @override
  bool operator ==(Object other) => other is NegatedGuard && other.atom == atom;

  @override
  int get hashCode => Object.hash(NegatedGuard, atom);
}

/// Identifies which figure of which specification a page was transcribed from.
class SdlSource {
  const SdlSource({required this.spec, required this.figure, this.url = ''});

  final String spec;
  final String figure;
  final String url;
}

/// One verb and kind pair along a transition or subroutine path. The verb
/// is the canonical spelling from spec-sdl/actions.yaml; aliases are
/// normalised at codegen time.
class ActionStep {
  const ActionStep({required this.verb, required this.kind});

  final Ax25ActionVerb verb;
  final ActionKind kind;
}

/// A loop_while construct as a slice over the flat actions list. start and
/// length describe the body; predicate is the continue condition (already
/// negated where the figure's continuing edge is the decision's No branch,
/// carried by the term's negate flag). testAtEnd false means test-at-head
/// (while; body may run zero times); true means test-at-tail (do-while;
/// body runs at least once).
class LoopRange {
  const LoopRange({
    required this.start,
    required this.length,
    required this.predicate,
    required this.testAtEnd,
  });

  final int start;
  final int length;
  final GuardTerm predicate;
  final bool testAtEnd;
}

/// One citation supporting a transition or subroutine path. source is
/// "spec_prose" or the key of a pinned_refs entry. Spec-prose citations
/// populate cite and quote; code citations populate path, function and line.
class ImplementationReference {
  const ImplementationReference({
    required this.source,
    this.cite = '',
    this.quote = '',
    this.path = '',
    this.function = '',
    this.line = 0,
    this.note = '',
  });

  final String source;
  final String cite;
  final String quote;
  final String path;
  final String function;

  /// 0 means no line citation.
  final int line;
  final String note;
}

/// One SDL transition column on a state-machine page.
class TransitionSpec {
  const TransitionSpec({
    required this.id,
    required this.from,
    required this.on,
    required this.guard,
    required this.actions,
    required this.next,
    required this.notes,
    required this.references,
    required this.loops,
  });

  final String id;
  final String from;
  final Ax25Event on;

  /// Conjunction of guard terms; empty when unguarded.
  final List<GuardTerm> guard;
  final List<ActionStep> actions;
  final String next;

  /// Empty means no notes.
  final String notes;
  final List<ImplementationReference> references;
  final List<LoopRange> loops;
}

/// One generated state-machine page (figc4.1 / 4.2 / 4.3 / 4.4 / 4.5 /
/// 4.6 etc.).
class StatePage {
  const StatePage({
    required this.machine,
    required this.state,
    required this.source,
    required this.transitions,
    required this.saves,
  });

  final String machine;
  final String state;
  final SdlSource source;
  final List<TransitionSpec> transitions;

  /// Events this state saves (the figure's Save symbol, "Requeue"), in page
  /// order. A saved event has no transition here: hold it in arrival order,
  /// and each time the machine enters a state (the same state included)
  /// consume the first held event that state does not save. An explicit save
  /// beats the page's "all other" column. Empty for most states.
  final List<Ax25Event> saves;
}

/// One path through a subroutine. Unlike a TransitionSpec there is no
/// incoming event or destination state.
class SubroutinePath {
  const SubroutinePath({
    required this.id,
    required this.guard,
    required this.actions,
    required this.notes,
    required this.references,
    required this.loops,
  });

  final String id;

  /// Conjunction of guard terms; empty when unguarded.
  final List<GuardTerm> guard;
  final List<ActionStep> actions;
  final String notes;
  final List<ImplementationReference> references;
  final List<LoopRange> loops;
}

/// One subroutine on a subroutine page.
class SubroutineSpec {
  const SubroutineSpec({
    required this.name,
    required this.paths,
    required this.notes,
    required this.references,
  });

  final String name;
  final List<SubroutinePath> paths;
  final String notes;
  final List<ImplementationReference> references;
}

/// One generated subroutine page (figc4.7 and siblings).
class SubroutinesPage {
  const SubroutinesPage({
    required this.machine,
    required this.source,
    required this.subroutines,
  });

  final String machine;
  final SdlSource source;
  final List<SubroutineSpec> subroutines;
}
