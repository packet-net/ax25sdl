# Grid runs, 14 November to 12 December 2026

The inj-srej and local-busy grids and the 13 November leftovers, finished and merged: one record per cell, as `TlaCheck --results` wrote it. This replaces the raw folder of draft PR #133; follow-ups are tracked in #112. It sits next to [`2026-11-13`](../2026-11-13/README.md), whose runs left these cells open.

| File | Cells | Result |
|---|---|---|
| `inj-srej-b01.jsonl` (`inject=both,inject-frame=srej-command`) | 384 | 384 agree |
| `local-busy-b01.jsonl` (`local-busy=both`) | 381 of 384 | 336 agree; 45 capped by the explorer, with the same Deadlock in both tools |
| `leftovers.jsonl` | 14 | all 14 agree |
| `leftovers-lockstep.jsonl` | 1 | finished: differ, on the known D2 and D6 retransmission differences (`docs/tla-independent/differences.md`), like 239 cells of the 13 November lockstep grid |
| `open-local-busy-cells.txt` | 3 | stopped unfinished, below |

No disagreement and no finding in any finished cell.

The leftovers are the 13 November cross-check leftovers that are not in one of the two grids above (the 4 srej-command and 5 local-busy leftovers are counted there). The lockstep cell has its own file because it is a different mode.

## Where it ran

An r6i.32xlarge spot box (14 to 16 Nov), an r7a.12xlarge spot box (15 to 16 Nov), then proxmox0's tla-grid container, a WSL machine and a lent box for the tail. Both spot boxes were reclaimed or terminated mid-run, so some cells ran twice. The raw files are in git history (PR #133, branch `grid-runs-2026-11-14-raw`).

## How the files were made

- One finished record per cell. When a cell has several (reruns, duplicates run by mistake, older runs whose Coverage pass was cut, stopped duplicates marked `error`), the first finished one that agrees and has a complete Coverage pass is kept. Records are copied unchanged.
- Cells whose Coverage pass was cut have the coverage-only rerun folded in with `TlaCheck --merge-coverage` (docs/tla.md, "Grid runs"): 3 in inj-srej and 1 in local-busy (explorer-capped). Those 4 records are the only ones TlaCheck rewrote. They keep the recorded `agree` and `why`, so the 3 srej-command ones still say "transitions fired" differ, but their `explorerOnly` and `tlcOnly` are now empty and they agree.
- A capped cell's coverage is never compared, so it does not affect the tally.

## Stopped unfinished

Three local-busy cells (`g-ab3-ba3-b1-k4-nosrej-{drop,dup,drop+dup}`) were stopped on 12 December by decision: they are the three largest in the grid, all explorer-capped, and their queues were still growing after weeks. Their Safety passes found no violation; state counts are in [`open-local-busy-cells.txt`](open-local-busy-cells.txt). The `drop` cell also lost its TLC checkpoint on 5 December when its host restarted. The explorer's verdict on all three is the family's Deadlock, as for the 45 capped local-busy cells that finished, where TLC agreed every time.

## Reproduce

```
python3 scripts/grid-pick.py docs/grid-runs/2026-11-14-raw OUT   # raw folder from the #133 branch
dotnet run --project codegen/src/Packet.Sdl.TlaCheck -- --merge-coverage OUT/pick-inj-srej-b01.jsonl OUT/coverage-inj-srej-b01.jsonl docs/grid-runs/2026-12-12/inj-srej-b01.jsonl   # and the same for local-busy-b01
python3 scripts/grid-tally.py docs/grid-runs/2026-11-14-raw docs/grid-runs/2026-12-12
```

`grid-tally.py` checks that each cell is in its file once, local-busy plus the open cells make up the same 384 cells as inj-srej, the leftovers match the 13 November list, every record is verbatim or merged, and prints the tally above. `grid-pick.py` also lists the unfinished cells of each grid.
