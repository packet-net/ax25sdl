# ax25sdl

**Tooling + distribution for the AX.25 SDL state tables: a codegen pipeline that turns the normative SDL transcriptions into ready-to-consume libraries in eight languages.** The figc4.x state-machine figures are encoded *once*, with discipline, in [`packethacking/ax25spec`](https://github.com/packethacking/ax25spec), the community home of everything normative about AX.25, prose and figures, and this repo emits that single source of truth as native idiomatic code for C#, Go, TypeScript, JSON, Rust, C, Python, and Dart. Downstream runtimes walk the generated tables; they don't have an opinion of their own about what AX.25 says.

> **Where changes go:** figure/spec changes (graphml, yaml transcriptions, citations, catalogues) are PRs against [`packethacking/ax25spec`](https://github.com/packethacking/ax25spec). The pin then advances automatically here: [`spec-watch.yml`](.github/workflows/spec-watch.yml) opens or updates a `spec-bump/<sha>` PR that advances the submodule and regenerates every backend, and [`spec-bump-merge.yml`](.github/workflows/spec-bump-merge.yml) squash-merges it once CI is green (a failed run leaves the PR open and raises or updates an issue naming the failing jobs). Only tooling (walker/emitters/lint), generated backends and packaging change in this repo.

## Inputs

The SDL sources live in the [`packethacking/ax25spec`](https://github.com/packethacking/ax25spec) **git submodule** at [`ax25spec/`](ax25spec), pinned to a specific commit (the same pin-bump cadence packet.net uses towards this repo). A `spec-sdl -> ax25spec/spec-sdl` symlink keeps every historical path working. Clone with `git clone --recurse-submodules` (or run `git submodule update --init` after a plain clone).

| Path | What |
| --- | --- |
| `spec-sdl/v2.2-errata/data-link/` | The figc4.1 – figc4.7 data-link state machine (v2.2 + errata), split by artefact kind: `sdl/` holds the canonical `*.graphml` yEd sources, `yaml/` holds the `*.sdl.yaml` transcriptions (derived) plus the `*.citations.yaml` human-curated sidecars, `mmd/` holds the `*.g.mmd` Mermaid renderings (derived). |
| `spec-sdl/v2.2/` | Clean published v2.2 (black-only, no errata). **Currently empty — backfill pending.** |
| `spec-sdl/schema/` | JSON Schema for `*.sdl.yaml` |
| `spec-sdl/actions.yaml` | Action-verb normalisation table (figure spellings → canonical verbs) |
| `spec-sdl/events.yaml` | Canonical event catalog |
| Upstream | The AX.25 v2.2 specification figures themselves — the source of truth for every transcription |

## Outputs

| Artefact | Where | Name | In-repo source |
| --- | --- | --- | --- |
| C# library | NuGet | [`Packet.Ax25.Sdl`](https://www.nuget.org/packages/Packet.Ax25.Sdl) | [`spec/csharp/`](spec/csharp/) |
| TypeScript library | npm | [`ax25sdl`](https://www.npmjs.com/package/ax25sdl) | [`spec/ts/`](spec/ts/) |
| Go module | git | `github.com/m0lte/ax25sdl/spec/go` | [`spec/go/`](spec/go/) |
| Rust crate | crates.io | [`ax25sdl`](https://crates.io/crates/ax25sdl) (`no_std`-capable) | [`spec/rust/`](spec/rust/) |
| Dart library | pub.dev | [`ax25sdl`](https://pub.dev/packages/ax25sdl) (pure Dart, no Flutter dependency) | [`spec/dart/`](spec/dart/) |
| C / Python / JSON | _not externally packaged_ | codegen output for in-tree consumers | per-backend dirs |

### Saves

Each state also carries the inputs it **saves** (the figures' Save symbol, "Requeue"; `save:` in the yaml): C# `DataLink_AwaitingConnection.Saves` (`IReadOnlyList<Ax25Event>`), Go `StatePage.Saves`, TypeScript `StatePage.saves`, Rust `StatePage::saves`, Dart `StatePage.saves`, C `StatePage.saves` / `saves_len`, Python `StatePage.saves`, JSON `"saves"`. A saved input has no transition in that state. A runtime must not treat it as unhandled: hold it in arrival order, and each time the machine enters a state (the same state included) consume the first held input that state does not save. An explicit save beats the page's "all other" column. Today four exist: DL-DISCONNECT Request in Awaiting Connection and Awaiting V2.2 Connection, and MDL-NEGOTIATE Request and XID Command in Management Data Link Negotiating. The full semantics are in [`docs/golden-traces.md`](docs/golden-traces.md#saves).

Tagging `v*` on `main` fires [`.github/workflows/publish.yml`](.github/workflows/publish.yml) — NuGet + npm publish from the same tag, version taken from the tag stripped of its leading `v`.

### Automatic releases

- **Pin and spec bumps:** `.github/workflows/spec-watch.yml` runs daily (and on demand with a `dry_run` input). When `packethacking/ax25spec` main is ahead of the pinned submodule it creates or updates a `spec-bump/<short-sha>` PR with the pin advanced and every backend regenerated; it only updates bump PRs authored by the release App's bot, and does not reopen one that was closed without merging. `.github/workflows/spec-bump-merge.yml` squash-merges it once the `ci` pull_request run for exactly that head is green (jobs that were skipped, such as the main-only TLA+ jobs, count as passed), and only when the PR is from a branch of this repository, authored by the App's bot, and changes just the `ax25spec` pin and generated paths under `spec/`. A failing run leaves the PR open and raises or updates one `Spec bump <sha> failing CI` issue with the failing jobs and run link; it is closed when the bump merges.
- **Dart:** `.github/workflows/dart-auto-release.yml` runs when `ci` succeeds on a push to main. When `spec/dart/lib/` differs from the last `dart-v*` tag (or from the 0.1.0 publish commit `1e95324d7d6aeadad4b333400a51f7c9cfeafa3e` if no tag exists) it bumps `spec/dart/pubspec.yaml` from the higher of its version and the newest tag (minor if a generated closed-set enum changed, otherwise patch), adds a `CHANGELOG.md` entry naming the ax25spec commit, commits as the App's bot identity, and pushes main and `dart-v<version>` atomically to trigger [`.github/workflows/publish-pub.yml`](.github/workflows/publish-pub.yml), which skips cleanly when that version is already on pub.dev. No `dart-v0.1.0` tag is created; the 0.1.0 publish commit is only the diff base until the first automatic tag.
- **Prerequisite:** the `packet-net-release` GitHub App must have **Contents, Issues and Pull requests read/write** on this repo (Pull requests write is needed to open, update and merge the bump PRs), with `RELEASE_APP_ID` and `RELEASE_APP_PRIVATE_KEY` as org secrets.
- **Everything else:** NuGet/npm (`v*`) and the crate (`crate-v*`) still release by hand; see [#181](https://github.com/packet-net/ax25sdl/issues/181).

## Discipline

The transcription rules and how to add a new figure live in:

- [`docs/sdl-primer.md`](docs/sdl-primer.md) — SDL shape reference
- [`docs/sdl-transcription-runbook.md`](docs/sdl-transcription-runbook.md) — end-to-end per-figure workflow
- [`docs/sdl-verb-catalogue.md`](docs/sdl-verb-catalogue.md) — action-verb normalisation
- [`docs/lint-totality.md`](docs/lint-totality.md) - the totality / determinism lint: every (state, event) arm and subroutine must decide every feasible guard-atom valuation exactly once, and the allow-list contract for known figure findings
- [`docs/adr/0001-sdl-dsl.md`](docs/adr/0001-sdl-dsl.md) — why YAML + codegen rather than hand-written tables

## Semantic validation — golden traces

Transcription fidelity (graphml → YAML → generated tables) is proved by the
drift jobs; **behavioural** fidelity is proved by the golden-trace suite. A
reference interpreter ([`codegen/src/Packet.Sdl.Interpreter/`](codegen/src/Packet.Sdl.Interpreter/))
executes the emitted JSON tables directly — events in, abstract effects
(frames, DL primitives, internal-queue posts) out — and each scenario in
[`traces/`](traces/) replays a protocol exchange against it with
expectations derived from the AX.25 v2.2 **prose**, cited section by section.

```sh
dotnet test codegen/tests/Packet.Sdl.Interpreter.Tests
```

Where a trace fails because the *figure itself* is defective, it is not bent
to match: it carries `expected_failure: <upstream-issue-url>` and runs as a
strict xfail (it must keep failing until the upstream fix lands, then the
suite demands the marker's removal). How to add a trace, the file format,
and the interpreter's execution policies are documented in
[`docs/golden-traces.md`](docs/golden-traces.md).

Beyond single-machine traces, the two-station explorer (`codegen/src/Packet.Sdl.Explorer`) composes two interpreter instances over a modelled lossy channel and searches every interleaving for cross-station invariant violations (delivery safety, reject coherence, acknowledgement coherence, quiescence). Its calibration suite must rediscover the catalogued figure defects on pre-fix table fixtures before any novel finding is believed; see [`docs/explorer.md`](docs/explorer.md).

The SREJ sender-side scenarios (`traces/srej-*.trace.yaml`) were authored clean-room from the prose and direwolf alone and committed before they were ever executed, as an independence control on the SREJ table fix; the protocol and its outcome are recorded in [packet-net/ax25sdl#76](https://github.com/packet-net/ax25sdl/pull/76).

## Provenance

Extracted from `packet.net` (then `m0lte/packet.net`) on 2026-05-17 — the transcriptions and codegen previously lived alongside the .NET runtime in that monorepo. The SDL transcriptions moved on again to [`packethacking/ax25spec`](https://github.com/packethacking/ax25spec) in 2026-07, making that repo the single normative home (prose + figures) and this one tooling + distribution. History preserved via `git filter-repo` at both steps.

## Sibling repos

| Repo | Relationship |
| --- | --- |
| [`packethacking/ax25spec`](https://github.com/packethacking/ax25spec) | **upstream** — normative SDL sources, consumed here as a pinned submodule |
| [`packet-net/packet.net`](https://github.com/packet-net/packet.net) | consumes `Packet.Ax25.Sdl` (NuGet) |
| [`packet-net/ax25-ts`](https://github.com/packet-net/ax25-ts) | consumes `ax25sdl` (npm) |
| [`packet-net/packet-term-tui`](https://github.com/packet-net/packet-term-tui) | transitive: `Packet.Ax25` → `Packet.Ax25.Sdl` |
| [`packet-net/packet-term-web`](https://github.com/packet-net/packet-term-web) | transitive: `@packet-net/ax25` → `ax25sdl` |
| [`packet-net/ax25-dart`](https://github.com/packet-net/ax25-dart) | consumes `ax25sdl` (Dart); in progress |

## License

The tooling is [BSD-2-Clause](LICENSE). The generated state tables derive from [packethacking/ax25spec](https://github.com/packethacking/ax25spec) and, through it, the AX.25 v2.2 specification; see [NOTICE.md](NOTICE.md). The transcription discipline that turns figures into machine-checkable YAML is documented in [`docs/sdl-transcription-runbook.md`](docs/sdl-transcription-runbook.md).
