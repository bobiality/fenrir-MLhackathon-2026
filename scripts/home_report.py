"""Home-arena eval report (EvalRunner rounds.csv with arena/trap columns).
usage: python -I home_report.py <dir1,dir2,...>
Per (ours, opp): rounds on our arena vs other arenas, wins, trap hits/damage taken by us and by them, heals."""
import csv, os, sys, collections

OURS_PREFIX = ("gm", "ppo", "s2gm", "s3gm", "s3c")


def ours(name):
    return name.startswith(OURS_PREFIX)


R = []
for d in sys.argv[1].split(","):
    p = os.path.join(d, "rounds.csv")
    if os.path.exists(p):
        with open(p, encoding="utf-8") as f:
            R += list(csv.DictReader(f))

S = collections.defaultdict(collections.Counter)
for r in R:
    arena = r.get("arena", "neutral") or "neutral"
    for me, op, side, oside in ((r["teamA"], r["teamB"], "A", "B"), (r["teamB"], r["teamA"], "B", "A")):
        if not ours(me):
            continue
        where = "home" if arena != "neutral" and f"({me})" in arena else ("away" if arena != "neutral" else "neutral")
        s = S[(me, op, where)]
        s["r"] += 1
        s["w"] += r["winner"] == me
        s["d"] += r["winner"] == "draw"
        s["ko"] += r["winner"] == me and r["reason"] == "Knockout"
        s["myTrapN"] += int(r.get("trapHits" + side) or 0)
        s["myTrap"] += float(r.get("trapDmg" + side) or 0)
        s["opTrapN"] += int(r.get("trapHits" + oside) or 0)
        s["opTrap"] += float(r.get("trapDmg" + oside) or 0)
        s["myHealN"] += int(r.get("heals" + side) or 0)
        s["myHeal"] += float(r.get("heal" + side) or 0)
        s["opHealN"] += int(r.get("heals" + oside) or 0)
        s["myHp"] += float(r["hp" + side])
        s["opHp"] += float(r["hp" + oside])
        s["t"] += float(r["fightTime"] or 0)

print(f"{'ours':15s} {'opp':17s} {'arena':7s} | {'win':>6s} {'draw':>4s} {'KO':>3s} | {'myTrap n/dmg':>13s} {'opTrap n/dmg':>13s} | {'myHeal n/hp':>11s} {'opHeal':>6s} | {'myHP':>5s} {'opHP':>5s} {'t/r':>5s}")
tot = collections.defaultdict(collections.Counter)
for (me, op, where), s in sorted(S.items()):
    n = s["r"]
    print(f"{me:15s} {op:17s} {where:7s} | {s['w']:>3d}/{n:<2d} {s['d']:4d} {s['ko']:3d} | {s['myTrapN']:4d} {s['myTrap']:8.2f} {s['opTrapN']:4d} {s['opTrap']:8.2f} | "
          f"{s['myHealN']:3d} {s['myHeal']:7.2f} {s['opHealN']:6d} | {s['myHp'] / n:5.2f} {s['opHp'] / n:5.2f} {s['t'] / n:5.1f}")
    tot[(me, where)].update(s)
print()
for (me, where), s in sorted(tot.items()):
    n = s["r"]
    print(f"{me:15s} {where:7s}: rounds won {s['w']}/{n}  draws {s['d']}  trap taken {s['myTrapN']}x {s['myTrap']:.2f} HP ({s['myTrap'] / n:.3f}/round)  "
          f"trap dealt to opp {s['opTrapN']}x {s['opTrap']:.2f} HP ({s['opTrap'] / n:.3f}/round)  heals {s['myHealN']}x +{s['myHeal']:.2f}  opp heals {s['opHealN']}")
