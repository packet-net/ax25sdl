#!/usr/bin/env python3
"""Pick one finished record per cell from raw TlaCheck --results files. Stdlib only.

Usage: python3 scripts/grid-pick.py RAWDIR OUTDIR
Writes OUTDIR/pick-<grid>.jsonl (lines copied byte for byte) and OUTDIR/coverage-<grid>.jsonl
(the coverage-only records for cells whose picked record has a cut Coverage pass).
"""
import glob, json, os, sys, collections

raw, out = sys.argv[1], sys.argv[2]
os.makedirs(out, exist_ok=True)
recs = collections.defaultdict(list)   # cell -> [(path, lineno, text, obj)]
for p in sorted(glob.glob(os.path.join(raw, "*", "*.jsonl"))):
    with open(p, encoding="utf-8", newline="") as f:
        for i, line in enumerate(f):
            if line.strip():
                r = json.loads(line)
                recs[r["cell"]].append((os.path.relpath(p, raw), i, line if line.endswith("\n") else line + "\n", r))

def grid(cell):
    return cell.split("@", 1)[1] if "@" in cell else "lockstep"

def verdict_ok(r):
    if r.get("mode") == "lockstep":
        return r.get("done") and r.get("result") in ("same", "differ") and not r.get("timedOut")
    if not r.get("done") or r.get("error") or r.get("timedOut"):
        return False
    k, t = r.get("explorerKind"), r.get("tlcKind")
    if k in ("timeout", "error") or t in ("timeout", "error") or k != t:
        return False
    return bool(r.get("agree") or r.get("capped") or r.get("why", "").startswith("transitions fired"))

def complete(r):
    if r.get("mode") == "lockstep" or r.get("coverageSkipped"):
        return True
    return not r.get("explorerOnly") and not r.get("tlcOnly")

def rank(r):
    if not verdict_ok(r): return 9
    return 0 if complete(r) else 1

def pick(cell):
    cands = [x for x in recs[cell] if not x[3].get("coverageOnly")]
    for path, i, _, r in cands:
        if (r.get("mode") != "lockstep" and r.get("done") and not r.get("timedOut") and not r.get("error")
                and r.get("explorerKind") != r.get("tlcKind")
                and r.get("explorerKind") not in ("timeout", "error") and r.get("tlcKind") not in ("timeout", "error")):
            print(f"warning: verdicts differ ({r.get('explorerKind')} vs {r.get('tlcKind')}): {cell} in {path} line {i + 1}", file=sys.stderr)
    best = min(cands, key=lambda x: rank(x[3]), default=None)  # min keeps the first on ties
    return best if best and rank(best[3]) < 9 else None

if __name__ == "__main__":
    srej = "inject=both,inject-frame=srej-command"
    srej_cells = sorted((c for c in recs if grid(c) == srej), key=lambda c: recs[c][0][3]["index"])
    base = [c.split("@")[0] for c in srej_cells]
    universe = {
        "inj-srej-b01": srej_cells,
        "local-busy-b01": [b + "@local-busy=both" for b in base],
        "leftovers": [c for c in sorted(recs, key=lambda c: recs[c][0][3].get("index", 0))
                      if grid(c) not in (srej, "local-busy=both", "lockstep")],
        "leftovers-lockstep": [c for c in recs if grid(c) == "lockstep"],
    }
    for name, cells in universe.items():
        assert len(set(cells)) == len(cells)
        picked, open_ = [], []
        for c in cells:
            x = pick(c)
            (picked if x else open_).append((c, x))
        with open(os.path.join(out, f"pick-{name}.jsonl"), "w", encoding="utf-8", newline="") as f:
            for c, x in picked: f.write(x[2])
        cov = []
        for c, x in picked:
            if rank(x[3]) == 1:
                cs = [y for y in recs[c] if y[3].get("coverageOnly") and y[3].get("done") and y[3].get("arms") and y[3].get("coverageKind") == "clean"]
                if cs: cov.append(cs[0][2])
        with open(os.path.join(out, f"coverage-{name}.jsonl"), "w", encoding="utf-8", newline="") as f:
            f.writelines(cov)
        with open(os.path.join(out, f"open-{name}.txt"), "w") as f:
            f.write("".join(c + "\n" for c, _ in open_))
        print(name, "cells", len(cells), "picked", len(picked), "open", len(open_), "to merge", len(cov))
