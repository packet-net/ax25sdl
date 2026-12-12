#!/usr/bin/env python3
"""Tally merged grid results and check each cell appears once. Stdlib only.

Usage: python3 scripts/grid-tally.py RAWDIR MERGEDDIR

Reads MERGEDDIR/*.jsonl (the files scripts/grid-pick.py and TlaCheck
--merge-coverage produced), checks every record is a verbatim line of some
RAWDIR/*/*.jsonl except those --merge-coverage rewrote, that each cell is
there once, and that every finished cross-check cell has the same verdict in
both tools. Prints the tally per file.
"""
import collections, glob, json, os, sys

raw_dir, out_dir = sys.argv[1], sys.argv[2]
raw = set()
for p in glob.glob(os.path.join(raw_dir, "*", "*.jsonl")):
    with open(p, encoding="utf-8", newline="") as f:
        raw.update(f.read().splitlines())
bad = 0
for path in sorted(glob.glob(os.path.join(out_dir, "*.jsonl"))):
    with open(path, encoding="utf-8", newline="") as f:
        lines = f.read().splitlines()
    recs = [json.loads(l) for l in lines]
    cells = [r["cell"] for r in recs]
    assert len(set(cells)) == len(cells), f"{path}: duplicate cell"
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
sys.exit(1 if bad else 0)
