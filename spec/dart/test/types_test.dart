import 'package:ax25sdl/ax25sdl.dart';
import 'package:test/test.dart';

void main() {
  group('ActionKind', () {
    test('maps to the canonical action kind spellings', () {
      expect(
        ActionKind.values.map((kind) => kind.value),
        [
          'signal_upper',
          'signal_lower',
          'processing',
          'subroutine',
          'internal_out'
        ],
      );
    });
  });

  group('GuardTerm', () {
    test('GuardAtom is affirmed and exposes its atom', () {
      const term = GuardAtom(Ax25Guard.fEq1);
      expect(term, isA<GuardTerm>());
      expect(term.atom, Ax25Guard.fEq1);
      expect(term.negate, isFalse);
    });

    test('NegatedGuard is negated and exposes its atom', () {
      const term = NegatedGuard(Ax25Guard.fEq1);
      expect(term, isA<GuardTerm>());
      expect(term.atom, Ax25Guard.fEq1);
      expect(term.negate, isTrue);
    });

    test('subclasses have value equality and hashes', () {
      expect(const GuardAtom(Ax25Guard.fEq1), const GuardAtom(Ax25Guard.fEq1));
      expect(
        const NegatedGuard(Ax25Guard.fEq1),
        const NegatedGuard(Ax25Guard.fEq1),
      );
      expect(
        const GuardAtom(Ax25Guard.fEq1) == const NegatedGuard(Ax25Guard.fEq1),
        isFalse,
      );
      expect(
        const GuardAtom(Ax25Guard.fEq1).hashCode,
        const GuardAtom(Ax25Guard.fEq1).hashCode,
      );
      expect(
        const NegatedGuard(Ax25Guard.fEq1).hashCode,
        const NegatedGuard(Ax25Guard.fEq1).hashCode,
      );
    });

    test('the sealed hierarchy switches exhaustively', () {
      String describe(GuardTerm term) => switch (term) {
            GuardAtom(:final atom) => 'affirmed:${atom.canonical}',
            NegatedGuard(:final atom) => 'negated:${atom.canonical}',
          };

      expect(describe(const GuardAtom(Ax25Guard.fEq1)), 'affirmed:F_eq_1');
      expect(describe(const NegatedGuard(Ax25Guard.fEq1)), 'negated:F_eq_1');
    });
  });

  group('const runtime types', () {
    test('constructors are const and fields are readable', () {
      const source = SdlSource(spec: 'spec', figure: 'figure');
      expect(source.spec, 'spec');
      expect(source.figure, 'figure');
      expect(source.url, '');

      const step = ActionStep(
        verb: Ax25ActionVerb.discardIFrameQueue,
        kind: ActionKind.processing,
      );
      expect(step.verb, Ax25ActionVerb.discardIFrameQueue);
      expect(step.kind, ActionKind.processing);

      const reference = ImplementationReference(
        source: 'spec_prose',
        cite: '7.4',
        quote: 'quoted text',
      );
      expect(reference.source, 'spec_prose');
      expect(reference.cite, '7.4');
      expect(reference.quote, 'quoted text');
      expect(reference.path, '');
      expect(reference.function, '');
      expect(reference.line, 0);
      expect(reference.note, '');

      const loop = LoopRange(
        start: 1,
        length: 2,
        predicate: GuardAtom(Ax25Guard.fEq1),
        testAtEnd: false,
      );
      expect(loop.start, 1);
      expect(loop.length, 2);
      expect(loop.predicate.negate, isFalse);
      expect(loop.testAtEnd, isFalse);

      const transition = TransitionSpec(
        id: 't01',
        from: 'Connected',
        on: Ax25Event.dlDisconnectRequest,
        guard: [GuardAtom(Ax25Guard.fEq1)],
        actions: [step],
        next: 'AwaitingRelease',
        notes: 'note',
        references: [reference],
        loops: [loop],
      );
      expect(transition.id, 't01');
      expect(transition.from, 'Connected');
      expect(transition.on, Ax25Event.dlDisconnectRequest);
      expect(transition.guard, hasLength(1));
      expect(transition.actions, hasLength(1));
      expect(transition.next, 'AwaitingRelease');
      expect(transition.notes, 'note');
      expect(transition.references, hasLength(1));
      expect(transition.loops, hasLength(1));

      const page = StatePage(
        machine: 'data_link',
        state: 'Connected',
        source: source,
        transitions: [transition],
        saves: [Ax25Event.dlDisconnectRequest],
      );
      expect(page.machine, 'data_link');
      expect(page.state, 'Connected');
      expect(page.transitions, hasLength(1));
      expect(page.saves, [Ax25Event.dlDisconnectRequest]);

      const path = SubroutinePath(
        id: 'p01',
        guard: [NegatedGuard(Ax25Guard.fEq1)],
        actions: [step],
        notes: 'path note',
        references: [reference],
        loops: [loop],
      );
      expect(path.id, 'p01');
      expect(path.guard.single.negate, isTrue);

      const subroutine = SubroutineSpec(
        name: 'UI_Check',
        paths: [path],
        notes: 'sub note',
        references: [reference],
      );
      expect(subroutine.name, 'UI_Check');
      expect(subroutine.paths, hasLength(1));

      const subroutinesPage = SubroutinesPage(
        machine: 'data_link',
        source: source,
        subroutines: [subroutine],
      );
      expect(subroutinesPage.machine, 'data_link');
      expect(subroutinesPage.subroutines, hasLength(1));
    });
  });

  group('closed sets', () {
    void checkClosedSet<T>(
      String name,
      List<T> values,
      String Function(T) canonical,
      int Function(T) id,
    ) {
      expect(values, isNotEmpty, reason: '$name must not be empty');
      final canonicals = values.map(canonical).toList();
      expect(
        canonicals.toSet(),
        hasLength(canonicals.length),
        reason: '$name canonical spellings must be unique',
      );
      expect(
        canonicals,
        equals([...canonicals]..sort()),
        reason: '$name values must be sorted by canonical spelling',
      );
      final ids = values.map(id).toList();
      expect(
        ids.toSet(),
        hasLength(ids.length),
        reason: '$name numeric ids must be unique',
      );
    }

    test('every enum is a non-empty, unique, sorted closed set', () {
      checkClosedSet(
        'Ax25ActionVerb',
        Ax25ActionVerb.values,
        (value) => value.canonical,
        (value) => value.id,
      );
      checkClosedSet(
        'Ax25Guard',
        Ax25Guard.values,
        (value) => value.canonical,
        (value) => value.id,
      );
      checkClosedSet(
        'Ax25Event',
        Ax25Event.values,
        (value) => value.canonical,
        (value) => value.id,
      );
    });

    test('values carry the canonical spec spellings', () {
      expect(
        Ax25Event.dlDisconnectRequest.canonical,
        'DL_DISCONNECT_request',
      );
      expect(
        Ax25Guard.fEq1AndFrameEqRrOrFrameEqRnrOrFrameEqI.canonical,
        'F_eq_1_and_frame_eq_RR_or_frame_eq_RNR_or_frame_eq_I',
      );
      expect(
        Ax25ActionVerb.discardIFrameQueue.canonical,
        'discard_I_frame_queue',
      );
    });

    test('numeric ids match the C# and Rust closed-set values', () {
      expect(Ax25Event.discReceived.id, 0);
      expect(Ax25Event.dlDisconnectRequest.id, 3);
      expect(Ax25Guard.fEq1.id, 0);
      expect(Ax25Guard.peerReceiverBusy.id, 24);
      expect(Ax25Guard.vsEqNr.id, 34);
      expect(Ax25ActionVerb.discardIFrameQueue.id, 135);
    });
  });
}
