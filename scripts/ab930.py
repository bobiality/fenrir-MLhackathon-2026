"""Old vs new (930882f) geometry summary from EvalRunner csvs.
usage: python -I ab930.py <old_dir1,old_dir2,...> <new_dir>"""
import csv, os, sys, collections

OURS = ["gm2_20M", "ppo2070_26.5M", "gm1_20M", "s2gm1_10.9M", "s2gm2_11.0M", "s2gm3_11.2M"]


def bar(hp):
    return min(1.0, max(0.0, (float(hp) - 0.2) / 0.8))


def load(dirs):
    R, M = [], []
    for d in dirs:
        for fn, acc in (("rounds.csv", R), ("matches.csv", M)):
            p = os.path.join(d, fn)
            if os.path.exists(p):
                with open(p, encoding="utf-8") as f:
                    acc += list(csv.DictReader(f))
    return R, M


def stats(R, M):
    S = collections.defaultdict(collections.Counter)
    for m in M:
        for me, op, sw, sl in ((m["teamA"], m["teamB"], m["scoreA"], m["scoreB"]), (m["teamB"], m["teamA"], m["scoreB"], m["scoreA"])):
            if me in OURS:
                s = S[(me, op)]; s["m"] += 1; s["mw"] += int(sw) > int(sl)
    for r in R:
        for me, op, hm, ho, fm in ((r["teamA"], r["teamB"], r["hpA"], r["hpB"], r["fallsA"]), (r["teamB"], r["teamA"], r["hpB"], r["hpA"], r["fallsB"])):
            if me in OURS:
                s = S[(me, op)]; s["r"] += 1; s["rw"] += r["winner"] == me; s["ko"] += r["winner"] == me and r["reason"] == "Knockout"
                s["hp"] += bar(hm); s["ohp"] += bar(ho); s["falls"] += int(fm or 0); s["t"] += float(r["fightTime"] or 0)
    return S


old = stats(*load(sys.argv[1].split(",")))
new = stats(*load([sys.argv[2]]))
opps = sorted({k[1] for k in list(old) + list(new)})
print(f"{'ours':15s} {'opp':17s} | {'OLD m':>6s} {'r':>6s} {'myHP':>5s} {'opHP':>5s} | {'NEW m':>6s} {'r':>6s} {'myHP':>5s} {'opHP':>5s} {'KO':>3s} {'fall':>4s} {'t/r':>5s}")
tot = collections.defaultdict(collections.Counter)
for me in OURS:
    for op in opps:
        o, n = old.get((me, op)), new.get((me, op))
        if not n:
            continue
        def cell(s):
            if not s or not s["r"]:
                return f"{'-':>6s} {'-':>6s} {'-':>5s} {'-':>5s}"
            return f"{s['mw']:>3d}/{s['m']:<2d} {s['rw']:>3d}/{s['r']:<2d} {s['hp'] / s['r']:5.2f} {s['ohp'] / s['r']:5.2f}"
        print(f"{me:15s} {op:17s} | {cell(o)} | {cell(n)} {n['ko']:3d} {n['falls']:4d} {n['t'] / max(1, n['r']):5.1f}")
        for k, s in (("old", o), ("new", n)):
            if s:
                tot[(me, k)].update(s)
print()
for me in OURS:
    for k in ("old", "new"):
        s = tot.get((me, k))
        if s and s["r"]:
            print(f"{me:15s} {k}: matches {s['mw']}/{s['m']}  rounds {s['rw']}/{s['r']}  myHP {s['hp'] / s['r']:.2f}  oppHP {s['ohp'] / s['r']:.2f}  falls {s['falls']}")
