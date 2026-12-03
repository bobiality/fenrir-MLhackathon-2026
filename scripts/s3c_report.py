"""Stage 3C eval report: match/round results + behaviour from track.csv (start back-off, stalls, hammer use).
usage: python -I s3c_report.py <dir1,dir2,...> [ours_prefix=s3]
Track rows are written every 10 frames (~0.2 s); columns armA/armB exist since the S3C EvalRunner patch."""
import csv, os, sys, math, collections

dirs = sys.argv[1].split(",")
PFX = tuple((sys.argv[2] if len(sys.argv) > 2 else "s3").split("|"))
ours = lambda n: n.startswith(PFX)

matches, rounds, track = [], [], collections.defaultdict(list)
for i, d in enumerate(dirs):
    def rd(name):
        p = os.path.join(d, name)
        return list(csv.DictReader(open(p, encoding="utf-8"))) if os.path.exists(p) else []
    matches += [dict(m, key=f"{i}:{m['match']}") for m in rd("matches.csv")]
    rounds += [dict(r, key=f"{i}:{r['match']}") for r in rd("rounds.csv")]
    for t in rd("track.csv"):
        if t["phase"] == "Fight":
            track[(f"{i}:{t['match']}", t["round"])].append(t)

f = lambda x: float(x) if x not in ("", "NaN", "nan") else math.nan

# ---- results
M = collections.defaultdict(collections.Counter)
for m in matches:
    for me, op, pm, po, sw, sl in ((m["teamA"], m["teamB"], m["ptsA"], m["ptsB"], m["scoreA"], m["scoreB"]),
                                   (m["teamB"], m["teamA"], m["ptsB"], m["ptsA"], m["scoreB"], m["scoreA"])):
        if not ours(me): continue
        s = M[(me, op)]
        s["m"] += 1; s["W"] += int(pm) > int(po); s["L"] += int(pm) < int(po); s["D"] += pm == po
        s["rw"] += int(sw); s["rl"] += int(sl)

# ---- behaviour per (ours, opp)
B = collections.defaultdict(lambda: collections.defaultdict(list))
for r in rounds:
    rows = track.get((r["key"], r["round"]), [])
    for me, op, S, O in ((r["teamA"], r["teamB"], "A", "B"), (r["teamB"], r["teamA"], "B", "A")):
        if not ours(me): continue
        b = B[(me, op)]
        b["trap"].append(int(r.get(f"trapHits{S}", 0) or 0))
        b["fall"].append(int(r.get(f"falls{S}", 0) or 0))
        b["dmgOut"].append(f(r.get(f"robotDmgTo{O}", 0) or 0))
        if len(rows) < 5: continue
        P = [(f(t[f"{S.lower()}x"]), f(t[f"{S.lower()}z"])) for t in rows]
        Q = [(f(t[f"{O.lower()}x"]), f(t[f"{O.lower()}z"])) for t in rows]
        T = [f(t["t"]) for t in rows]
        V = [f(t[f"speed{S}"]) for t in rows]
        arm = [f(t.get(f"arm{S}", "nan")) for t in rows]
        D = [math.dist(p, q) for p, q in zip(P, Q)]
        t0 = T[0]
        # start back-off: own displacement along the initial line to the enemy during the first 2 s (negative = backing off)
        k = next((j for j, t in enumerate(T) if t0 - t >= 2.0), len(T) - 1)
        ux, uz = Q[0][0] - P[0][0], Q[0][1] - P[0][1]; n = math.hypot(ux, uz) or 1.0
        adv = ((P[k][0] - P[0][0]) * ux + (P[k][1] - P[0][1]) * uz) / n
        b["adv2s"].append(adv); b["backoff"].append(adv < -0.10)
        # stalls: own speed < 0.25 m/s while nobody loses HP (like the training stall term); longest continuous run
        H = [(f(t["hpA"]), f(t["hpB"])) for t in rows]
        run = best = tot = 0.0
        for j in range(1, len(T)):
            dt = max(0.0, T[j - 1] - T[j])
            if V[j] < 0.25 and H[j] == H[j - 1]: run += dt; tot += dt; best = max(best, run)
            else: run = 0.0
        b["stallMax"].append(best); b["stallTot"].append(tot); b["fight"].append(t0 - T[-1])
        # hammer: share of time "down" (> 30 deg), down-strokes (crossing 35 deg upwards), mean angle when enemy < 0.78 m
        a = [x for x in arm if not math.isnan(x)]
        if a:
            b["armDown"].append(sum(x > 30 for x in a) / len(a))
            b["strokes"].append(sum(1 for x, y in zip(a, a[1:]) if x < 35 <= y))
            near = [x for x, d in zip(arm, D) if d < 0.78 and not math.isnan(x)]
            if near: b["armNear"].append(sum(near) / len(near))

mean = lambda v: sum(v) / len(v) if v else math.nan
models = sorted({k[0] for k in M})
opps = sorted({k[1] for k in M})
print(f"dirs: {dirs}  matches {len(matches)} rounds {len(rounds)}")
print("\n| model | opponent | matches W-D-L | rounds W-L | dmg dealt/rnd | back-off rnds | adv 2s m | stall max s | stall tot s | arm down % | strokes/rnd | arm near deg | traps/rnd | falls/rnd |")
print("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|")
for me in models:
    tot = collections.Counter(); tb = collections.defaultdict(list)
    for op in opps:
        s = M.get((me, op))
        if not s: continue
        b = B[(me, op)]
        tot += s
        for kk, vv in b.items(): tb[kk] += vv
        print(f"| {me} | {op} | {s['W']}-{s['D']}-{s['L']} | {s['rw']}-{s['rl']} | {mean(b['dmgOut']):.2f} | {sum(b['backoff'])}/{len(b['backoff'])} | "
              f"{mean(b['adv2s']):+.2f} | {max(b['stallMax'] or [math.nan]):.1f} | {mean(b['stallTot']):.1f} | {100 * mean(b['armDown']):.0f} | "
              f"{mean(b['strokes']):.1f} | {mean(b['armNear']):.0f} | {mean(b['trap']):.2f} | {mean(b['fall']):.2f} |")
    print(f"| **{me}** | **all** | **{tot['W']}-{tot['D']}-{tot['L']}** | **{tot['rw']}-{tot['rl']}** | {mean(tb['dmgOut']):.2f} | {sum(tb['backoff'])}/{len(tb['backoff'])} | "
          f"{mean(tb['adv2s']):+.2f} | {max(tb['stallMax'] or [math.nan]):.1f} | {mean(tb['stallTot']):.1f} | {100 * mean(tb['armDown']):.0f} | "
          f"{mean(tb['strokes']):.1f} | {mean(tb['armNear']):.0f} | {mean(tb['trap']):.2f} | {mean(tb['fall']):.2f} |")
