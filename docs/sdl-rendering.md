# SDL figure rendering (graphml → SVG)

> **Note (2026-07):** the figures and this renderer moved to [`packethacking/ax25spec`](https://github.com/packethacking/ax25spec) (`spec-sdl/` + `tools/render/` there). Figure PRs and SVG regeneration happen in that repo, drift-locked by its CI; this repo reads the results through the `ax25spec/` submodule. Paths below are as they appear in ax25spec.


The `*.graphml` files in `spec-sdl/**/sdl/` are the canonical transcriptions
of the AX.25 SDL figures, but raw XML is unreviewable: a PR that rewires a
branch or relabels a box needs a **visual** before/after for a human to
check it against the spec figure. This pipeline provides that, reusably,
for every graphml change.

## How it works

`tools/render/render_graphml_svg.py` (Python stdlib only, no dependencies)
re-renders a yEd graphml page into a standalone SVG using only what the
file already contains:

- node geometry + the 13-shape SDL palette embedded as SVG resources,
  scaled to each node's visual bounds exactly as yEd does
  (`usingVisualBounds="true"`);
- polyline edge paths with their source/target offsets, clipped to node
  borders, with arrowheads;
- node labels (word-wrapped at node width, like yEd's cropping labels) and
  Yes/No edge labels (white-halo'd for legibility, nudged off nodes when
  the cached yEd offset collides).

Output is **deterministic**: the same graphml always produces the same
bytes, so renders are committed as generated artifacts and drift-checked
in CI (`render-drift` job), exactly like the code backends:

```sh
# regenerate all committed renders (repo root)
python3 tools/render/render_all.py
```

Committed outputs live next to the sources: `spec-sdl/**/svg/<Page>.svg`
(full page) and `<Page>.<viewport>.svg` (named crops).

## Viewports

The original spec presents each state machine as several figure pages
(figc4.5a to figc4.5e etc.); a full graphml page is one huge canvas. A
`viewports.json` sidecar in each `sdl/` directory names crops that map
back to those figure-page regions, so review can focus on one column:

```json
{
  "DataLink_TimerRecovery": {
    "srej-received": {
      "comment": "SREJ-received column (the figc4.5e page region)",
      "nodes": ["n205", "n206", "..."],
      "restrict": true,
      "pad": 50
    }
  }
}
```

- `nodes`: anchor node ids; the crop box is their bounding box (plus
  `pad`). Anchors that no longer exist are ignored with a warning, so a
  correction that deletes nodes doesn't invalidate the viewport.
- `restrict: true`: render *only* the listed nodes and the edges between
  them (recommended for column crops; without it, unrelated columns that
  happen to fall inside the bounding box appear too).

Ad-hoc crops without a sidecar entry: `--nodes n205,n233 --pad 60`.

## Reviewing graphml PRs

Because the SVGs are committed, any PR that touches a graphml also carries
regenerated SVGs, and GitHub renders **rich image diffs** for modified SVG
files (Files changed → the image's "rich diff" view: 2-up, swipe,
onion-skin). That is the primary review surface for figure changes; PR
descriptions can additionally pin before/after images via
`raw.githubusercontent.com` URLs (see `docs/renders/figc45-srej/` for the
worked example from ax25sdl#55 / PR #69).

When you add a new state-machine page or a correction viewport:

1. draw / edit the graphml in yEd as usual;
2. add or extend the `viewports.json` entry if a focused crop helps review;
3. `python3 tools/render/render_all.py` and commit the SVGs with the
   graphml + regenerated yaml/backends.

## Fidelity caveats

The renderer reproduces yEd geometry faithfully but is not pixel-identical
to yEd: fonts are approximated (Helvetica stack), yEd's "smart" edge-label
placement model is honoured via its cached offsets with a collision
fallback, and multi-line labels taller than their node (as drawn in some
processing boxes) overflow exactly as they do in yEd. The renders are a
review aid grounded in the drawn figure; the graphml stays canonical.

## Print pages from the transcriptions (Packet.Sdl.Render)

`codegen/src/Packet.Sdl.Render` draws every state and subroutine page of every machine (`spec-sdl/v2.2-errata/*/yaml/*.sdl.yaml`) as printed SDL pages (A4 landscape SVG), with its own layout. It began as a C# port of ax25spec `tools/render/render_model.py` and is now the reference.

```sh
dotnet run --project codegen/src/Packet.Sdl.Render -- -o OUT [--layout-json DIR] [--whole DIR] [--doc MD] [machine/stem ...]
```

A stem names one transcription, e.g. `data-link/timer_recovery`; its layout dump is `data-link.timer_recovery.layout.json`.

Nothing is guessed: every label and symbol comes from the transcription. The trigger symbol follows `on_kind`, terminals print `next_label`, the page's state symbol prints `state_label`, subroutine starts print their `label`, and each entry of `save_columns` is drawn as its trigger followed by the Save symbol, in column order among the events. Titles are the machine's display name with the state label (less its number) and "State", or "Subroutines". The only table in the renderer is the machine display names. A transcription without these fields is refused; regenerate it with `Packet.Sdl.Transcribe`. Labels are verbatim, typos included, except that primitives are written in dot notation (`DL-DATA.Request`).

A figure that fits on one page is `figc4.3.svg`; longer ones are `figc4.5a.svg`, `figc4.5b.svg`, and so on.

`-o` is required. A run over every transcription removes figure pages in `OUT` that it did not write and leaves every other file alone, so `OUT` can be a document's media folder. It also writes `figc1.1.svg`, Figure C1.1 (the SDL symbol definitions), drawn by the same code with an example of each symbol the pages use. `--doc` rewrites a markdown document's figure entries, keeping the document's own caption wording (taken from the figure's first entry), writing the number canonically (`C6.1`, not `C-6.1`), and adding page letters and " (Continued)" for figures of several pages. It points the Figure C1.1 entry at that file. Image paths are relative to the document's folder.

On a full run, `--doc` also fills state-table regions: each pair of lines `<!-- BEGIN GENERATED state-tables data_link -->` and `<!-- END GENERATED state-tables data_link -->` (any machine id from the schema) has everything between it replaced by that machine's tables. The region opens with a fixed note saying the tables are informative and the figure governs. Then, in figure order, each figure gets a `###` heading ("State 2 Awaiting Release (Figure C4.3)"; a subroutine page takes the document's own caption) and a markdown table with one row per transition arm and per save column, in column order: Event, Conditions (each decision's question and branch, in path order), Actions (in order, a loop as its test, branch and body) and Next state (`next_label`, with " (unchanged)" when it is the page's own state). A subroutine table has Subroutine, Conditions, Actions and Ends ("Return"). Signals carry their `on_kind` or step kind as a tag (`[upper]`, `[lower]`, `[internal]`, `[subroutine]`); processing steps have none. Labels are written as the figures draw them (dot notation, whitespace collapsed) and escaped for markdown; nothing else changes. A marker is a whole line (surrounding spaces aside); markers inside fenced code blocks, and mentions of them in running text, are ignored. A document with no markers is not touched. A malformed, unmatched, nested or repeated marker (including one in the wrong case), an unknown machine, a machine with no transcriptions, or mixed CRLF and LF line endings in a document with regions fails the run with a one-line error. Output keeps the document's line endings and is byte-stable, so a drift check on the document also catches hand edits inside a region.

The tests compare each machine's tables with `Golden/state-tables/<machine>.md`. After a change to the generator, or a pin bump that changes the transcriptions, refresh them from the repo root and review the diff:

```sh
UPDATE_STATE_TABLE_GOLDENS=1 dotnet test codegen/tests/Packet.Sdl.Render.Tests --filter "FullyQualifiedName~StateTablesTests.Tables_match_golden"
```

`--whole DIR` also writes each figure as one canvas for a web viewer with pan and zoom: `DIR/figc4.5.svg` and `DIR/figc4.5.json`. The layout is the pages' with the limits lifted: no height cuts, every event column in one row under one bus, no off-page connectors (joins that cannot be routed still become lettered circles). The SVG is in layout units, its root carries `data-figure`, and every id it defines is prefixed with the figure id, so several can be inlined in one HTML page. Each event head is wrapped in `<g id="figc4.5-ev-I_received">` (`figc4.7-sub-Establish_Data_Link` on a subroutine page). A terminal links to its state's figure (`#sdl-figc4.4`), and a subroutine call whose text equals a subroutine's label (whitespace and case aside) links to its start (`#sdl-figc4.7-sub-Establish_Data_Link`); links reach only figures in the same run, and an unmatched call is printed as a note. The JSON gives the title, the viewBox and each anchor's box. The whole layout passes the same checks as the pages. A full run removes stale `figc*.svg` and `figc*.json` from `DIR`.

The tests in `codegen/tests/Packet.Sdl.Render.Tests` compare every page, layout and whole-state drawing with the goldens in `Golden/`. After a submodule pin bump that changes the transcriptions, regenerate them from the repo root:

```sh
dotnet run --project codegen/src/Packet.Sdl.Render -- -o codegen/tests/Packet.Sdl.Render.Tests/Golden/svg --layout-json codegen/tests/Packet.Sdl.Render.Tests/Golden/layout --whole codegen/tests/Packet.Sdl.Render.Tests/Golden/whole
```

Review the change as an SVG diff and commit it with the bump.
