#!/usr/bin/env python3
"""Tally merged grid results and check each cell appears once. Stdlib only.

Usage: python3 scripts/grid-tally.py RAWDIR MERGEDDIR

Reads MERGEDDIR/*.jsonl (the files scripts/grid-pick.py and TlaCheck
--merge-coverage produced), checks every record is a verbatim line of some
RAWDIR/*/*.jsonl except those --merge-coverage rewrote, that each cell is
there once, and that every finished cross-check cell has the same verdict in
both tools. Also checks that local-busy plus open-local-busy-cells.txt cover the same 384\ncells as inj-srej, and that leftovers match docs/grid-runs/2026-11-13/leftovers.txt\nminus its srej-command and local-busy cells. Prints the tally per file.
"""
import collections, glob, json, os, sys

raw_dir, out_dir = sys.argv[1], sys.argv[2]
raw = set()
for p in glob.glob(os.path.join(raw_dir, "*", "*.jsonl")):
    with open(p, encoding="utf-8", newline="") as f:
        raw.update(f.read().splitlines())
bad = 0
srej = "@inject=both,inject-frame=srej-command"
here = os.path.dirname(os.path.abspath(__file__))
names = {}
for path in sorted(glob.glob(os.path.join(out_dir, "*.jsonl"))):
    with open(path, encoding="utf-8", newline="") as f:
        lines = f.read().splitlines()
    recs = [json.loads(l) for l in lines]
    cells = [r["cell"] for r in recs]
    assert len(set(cells)) == len(cells), f"{path}: duplicate cell"
    names[os.path.basename(path)] = set(cells)
    verbatim = sum(l in raw for l in lines)
    merged = sum(bool(r.get("coverageMerged")) for r in recs)
    assert verbatim + merged == len(lines), f"{path}: records neither verbatim nor merged"
    tally = collections.Counter()
    for r in recs:
        if r.get("mode") == "lockstep":
            tally["lockstep " + r["result"]] += 1
            continue
        assert r["done"] and not r["timedOut"] and not r.get("error") and r["explorerKind"] == r["tlcKind"], r["cell"]
        if r.get("capped"):
            assert not r.get("cappedFinding"), r["cell"]
            tally["capped, same verdict: " + r["explorerKind"]] += 1
        elif r["agree"] or (r.get("coverageMerged") and not r["explorerOnly"] and not r["tlcOnly"]):
            tally["agree"] += 1
        else:
            tally["DISAGREE"] += 1
            bad += 1
    print(f"{os.path.basename(path)}: {len(recs)} cells, {verbatim} verbatim, {merged} coverage-merged, {dict(tally)}")
def base(cells, suffix):
    return {c[: -len(suffix)] for c in cells if c.endswith(suffix)}

grid = base(names["inj-srej-b01.jsonl"], srej)
assert len(grid) == 384, f"inj-srej: {len(grid)} cells, expected 384"
opened = set()
with open(os.path.join(out_dir, "open-local-busy-cells.txt"), encoding="utf-8") as f:
    for line in f:
        line = line.split("#")[0].strip()
        if line:
            opened.add(line)
lb_done = base(names["local-busy-b01.jsonl"], "@local-busy=both")
lb_open = base(opened, "@local-busy=both")
assert not lb_done & lb_open, "local-busy: a cell is both finished and open"
assert lb_done | lb_open == grid, "local-busy: finished plus open cells differ from the inj-srej cell set"
print(f"local-busy: {len(lb_done)} finished + {len(lb_open)} open = {len(grid)} cells, same set as inj-srej")
with open(os.path.join(here, "..", "docs", "grid-runs", "2026-11-13", "leftovers.txt"), encoding="utf-8") as f:
    old = {l.split("#")[0].strip() for l in f if l.strip() and not l.startswith("#")}
want = {c for c in old if not c.endswith(srej) and not c.endswith("@local-busy=both")}
assert names["leftovers.jsonl"] == want, "leftovers differ from the 13 November list minus srej-command and local-busy"
print(f"leftovers: {len(want)} cells, same as 13 November leftovers.txt minus srej-command and local-busy")
sys.exit(1 if bad else 0)
