# ADR-0004 - Dart backend: typed closed sets and const tables

- **Status:** Accepted
- **Date:** 2026-12-15
- **Deciders:** Tom Fanning M0LTE; DeepSeek V4.1 Flash implementing

## Context

[ADR-0002](0002-typed-guard-and-event-closed-sets.md) and [ADR-0003](0003-rust-typed-closed-sets-and-no-std.md) gave action verbs, guard atoms, events and the composed guard a typed closed-set treatment in C#, TypeScript and Rust. The Dart backend is added for the Dart AX.25 library `packet-net/ax25-dart` (used by the Packet Mail app, `M0LTE/packet-mail#38`), which needs the same tables as a pure-Dart package with no Flutter dependency.

Dart differs enough from the three existing typed backends to need a short record of the encoding choices:

- Dart has no `enum` with arbitrary string values; its enums are classes and can carry fields through an enhanced-enum `const` constructor.
- The recommended Dart lints require lowerCamelCase identifiers, including enum values, so the C#/Rust PascalCase member names do not fit as written.
- Dart has sealed classes and exhaustive pattern matching, which suits the two-shape `GuardTerm` better than a plain `(atom, negate)` record.
- The generated tables must be `const` throughout so they are compile-time constants with no runtime set-up, and must be canonically `dart format` clean so regeneration never fights the formatter.

## Decision

### 1. Enhanced enums carry canonical text and stable numbers

`Ax25ActionVerb`, `Ax25Guard` and `Ax25Event` are generated Dart enhanced enums, one per closed set, ordered by canonical string. Each value carries the canonical spec spelling and the stable numeric id shared with the C# and Rust enums:

```dart
enum Ax25Event {
  /// `DL_DISCONNECT_request`
  dlDisconnectRequest('DL_DISCONNECT_request', 3),
  ...
  ;

  const Ax25Event(this.canonical, this.id);
  final String canonical;
  final int id;
}
```

`Ax25Event.values`, `Ax25Guard.values` and `Ax25ActionVerb.values` give a consumer the enumeration that C#/Rust enums provide for free and that the TypeScript backend emits as runtime arrays. The `canonical` field is the string-typed surface the JSON tables and the source catalogues use; `id` keeps stable numeric identity across C#, Rust and Dart.

Member names are folded to lowerCamelCase for Dart style (`DL_DISCONNECT_request` -> `dlDisconnectRequest`, `F_eq_1` -> `fEq1`, `discard_I_frame_queue` -> `discardIFrameQueue`) rather than the PascalCase members of C#/Rust. This is a naming departure only: the canonical text and numeric id make the mapping unambiguous, and the emitter still asserts collision-free names and fails codegen on a clash.

### 2. `GuardTerm` is a hand-written sealed hierarchy

`GuardTerm` lives in the hand-written `spec/dart/lib/src/types.dart`, as `GuardTerm` does in C#/TS/Rust, and is a sealed class with exactly two subclasses:

```dart
sealed class GuardTerm {
  const GuardTerm();
  Ax25Guard get atom;
  bool get negate;
}
final class GuardAtom extends GuardTerm { ... }      // affirmed
final class NegatedGuard extends GuardTerm { ... }   // "not"
```

Both subclasses expose `atom` and `negate` and have value equality. A guard evaluator can switch over `GuardAtom` and `NegatedGuard` without a default and get compile-time exhaustiveness from Dart's sealed-class rules. A transition or subroutine path guard is a `List<GuardTerm>` conjunction, empty when unguarded; a loop predicate is a single `GuardTerm`.

### 3. Const data and generated formatting

Every page is a top-level `const StatePage` or `const SubroutinesPage` with const constructors and const list literals throughout; `types.dart` has matching `const` constructors. The emitter aims for output close to canonical as a fallback, and the codegen driver then runs `dart format` on the generated pages, closed-set enums, generated tests and entry library, mirroring how the Rust emitter runs `rustfmt`. The formatter uses `--language-version=3.0` to match the package's `sdk: ^3.0.0` constraint even before `dart pub get` has written a package config. If the Dart SDK is missing from `PATH`, codegen warns and keeps the hand-formatted output instead of failing, because the codegen test suite also runs in jobs without Dart. CI's `dart-drift` job still checks regeneration, `dart format --output=none --set-exit-if-changed .`, `dart analyze --fatal-infos` and `dart test`; a codegen test also runs `dart format` when a Dart SDK is on `PATH`.

### 4. Package layout

`spec/dart/` is a pure-Dart publishable package named `ax25sdl` (no Flutter dependency). Generated state and subroutine pages and the three closed-set enums live under `lib/src/*.g.dart`; generated per-page tests live under `test/*_g_test.dart`; `lib/ax25sdl.dart` is the generated entry library re-exporting the runtime types and every page. The repository-only JSON cross-check test is excluded from the published package with `.pubignore`. Publishing is issue #176 and is not part of this decision.

## Alternatives considered

1. **Keep the C#/Rust PascalCase enum member names.** Rejected: the recommended Dart lints require lowerCamelCase constants, and adding a lint exemption just to preserve spelling the canonical string and id already carry buys nothing.
2. **A plain `GuardTerm(atom, negate)` class instead of a sealed hierarchy.** Rejected: it cannot be switched on exhaustively by shape, and Dart's sealed classes make the affirmed/negated split both const and checked by the analyzer. (`negate` remains available on the base so evaluation code can still treat both terms uniformly.)
3. **String-typed tables with separately generated enum constants.** Rejected for the same reason ADR-0002 rejected raw strings: a typo'd or renamed verb/atom/event must be a compile error, and the tables must name the enum members directly.
4. **Hand-format only, with no formatter pass in codegen.** Rejected: relying on the emitter to reproduce `dart format` exactly makes every future formatter change a drift risk; running the real formatter after generation, like `rustfmt` for Rust, keeps the canonical form delegated to the tool.
5. **Make the Dart SDK mandatory in codegen.** Rejected: the C# codegen test job does not install Dart, and a missing SDK should leave the hand-formatted fallback rather than block unrelated backends.

## Consequences

### Positive

- Dart consumers get the same compile-checked exhaustive dispatch and typed guard terms as C#, TypeScript and Rust, with Dart-idiomatic names and pattern matching.
- The tables are compile-time constants with zero runtime set-up, and the Dart package is pure Dart (Android, iOS, desktop, web).
- Canonical text and stable numeric ids stay aligned across all typed backends; the JSON cross-check test proves the Dart tables say the same thing as `spec/json/`.

### Negative

- One more hand-written runtime type home (`spec/dart/lib/src/types.dart`) to keep in sync with `spec/csharp/`.
- Dart enum member spellings differ from C#/Rust; cross-backend tooling that compares identifiers must use `canonical` or `id` rather than `.name`.
- The package is publishable but not yet published; publishing is tracked by issue #176.
