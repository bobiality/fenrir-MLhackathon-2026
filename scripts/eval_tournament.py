"""Job generator + report for the EvalRunner tournament player (Assets/_EvalTemp).
  python eval_tournament.py rr  <jobs.txt>                       # round robin ours + ours vs external
  python eval_tournament.py det <rr_dir> <jobs.txt> [k=4] [n=2]  # top-k stochastic vs deterministic, n matches per side
  python eval_tournament.py report <rr_dir> [det_dir] <out.md>
"""
import csv, sys, itertools, os, collections

OURS = ["gm1_20M", "gm1_15M", "gm2_20M", "gm2_15M", "gm3_20M", "gm3_15M", "laptop_20M", "laptop_15M", "ppo2070_26.5M", "ppo2070_20M"]
EXT = ["ext_ReferenceBot", "ext_Santabumpers", "ext_Panzeres", "ext_GREGORI", "ext_JobB"]


def bar(hp):
    return min(1.0, max(0.0, (float(hp) - 0.2) / 0.8))


def load(dirs):
    """dirs: one dir or comma-separated dirs (parallel player processes); match ids are made unique per dir."""
    rounds, matches = [], []
    for i, d in enumerate(dirs.split(",")):
        with open(os.path.join(d, "rounds.csv"), encoding="utf-8") as f:
            rounds += [dict(r, match=f"{i}:{r['match']}") for r in csv.DictReader(f)]
        with open(os.path.join(d, "matches.csv"), encoding="utf-8") as f:
            matches += [dict(m, match=f"{i}:{m['match']}") for m in csv.DictReader(f)]
    return rounds, matches


def table(rounds, matches, names=None):
    S = collections.defaultdict(lambda: collections.Counter())
    for m in matches:
        for me, op, pts, sw, sl in ((m["teamA"], m["teamB"], m["ptsA"], m["scoreA"], m["scoreB"]), (m["teamB"], m["teamA"], m["ptsB"], m["scoreB"], m["scoreA"])):
            s = S[me]; s["matches"] += 1; s["pts"] += int(pts); s["mw"] += int(sw) > int(sl)
    for r in rounds:
        for side, me in (("A", r["teamA"]), ("B", r["teamB"])):
            o = "B" if side == "A" else "A"
            s = S[me]; s["rounds"] += 1
            if r["winner"] == me:
                s["won"] += 1; s["ko"] += r["reason"] == "Knockout"; s["to"] += r["reason"] == "Timeout"; s["sd"] += r["reason"] == "SuddenDeath"
                s["flaw"] += r["flawless"] == "1"
            elif r["winner"] == "draw":
                s["draw"] += 1
            else:
                s["lost"] += 1; s["koed"] += r["reason"] == "Knockout"
            s["hp"] += bar(r["hp" + side]); s["falls"] += int(r["falls" + side])
            s["dmgIn"] += float(r["robotDmgTo" + side]); s["dmgOut"] += float(r["robotDmgTo" + o]); s["t"] += float(r["fightTime"])
    names = names or sorted(S)
    rows = []
    for n in names:
        s = S[n]
        if not s["rounds"]:
            continue
        R = s["rounds"]
        rows.append(dict(name=n, matches=s["matches"], pts=s["pts"], ppm=s["pts"] / max(1, s["matches"]), mwin=s["mw"] / max(1, s["matches"]),
                         rounds=R, win=s["won"] / R, ko=s["ko"] / max(1, s["won"]), koed=s["koed"] / max(1, s["lost"]), draw=s["draw"] / R,
                         hp=s["hp"] / R, falls=s["falls"] / R, dmgOut=s["dmgOut"] / R, dmgIn=s["dmgIn"] / R, t=s["t"] / R, flaw=s["flaw"] / max(1, s["won"])))
    rows.sort(key=lambda x: (-x["ppm"], -x["win"], -x["hp"]))
    return rows


def md(rows, title):
    out = [f"### {title}", "", "| # | bot | M | Pts | Pts/M | Match W% | Rnds | Round W% | KO% of wins | KO'd% of losses | Draw% | avg HP left | falls/rnd | dmg dealt/rnd | dmg taken/rnd | fight s/rnd |",
           "|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|"]
    for i, r in enumerate(rows, 1):
        out.append(f"| {i} | {r['name']} | {r['matches']} | {r['pts']} | {r['ppm']:.2f} | {r['mwin']*100:.0f} | {r['rounds']} | {r['win']*100:.0f} | {r['ko']*100:.0f} | "
                   f"{r['koed']*100:.0f} | {r['draw']*100:.0f} | {r['hp']*100:.0f}% | {r['falls']:.2f} | {r['dmgOut']:.2f} | {r['dmgIn']:.2f} | {r['t']:.0f} |")
    return "\n".join(out) + "\n"


def h2h(rounds, names):
    W = collections.Counter(); N = collections.Counter()
    for r in rounds:
        a, b = r["teamA"], r["teamB"]
        N[(a, b)] += 1; N[(b, a)] += 1
        if r["winner"] in (a, b):
            W[(r["winner"], b if r["winner"] == a else a)] += 1
    head = "| row beats col (rounds won/played) | " + " | ".join(n.replace("ext_", "") for n in names) + " |"
    out = [head, "|" + "---|" * (len(names) + 1)]
    for x in names:
        out.append(f"| **{x}** | " + " | ".join("—" if x == y else (f"{W[(x, y)]}/{N[(x, y)]}" if N[(x, y)] else "") for y in names) + " |")
    return "\n".join(out) + "\n"


def jobs_rr(path):
    L = []
    for a, b in itertools.combinations(OURS, 2):
        L += [f"rr;{a};{b}", f"rr;{b};{a}"]
    for a in OURS:
        for e in EXT:
            L += [f"ext;{a};{e}", f"ext;{e};{a}"]
    open(path, "w", encoding="utf-8").write("\n".join(L) + "\n")
    print(len(L), "matches ->", path)


def top_ours(rr_dir, k):
    rounds, matches = load(rr_dir)
    rr = [m for m in matches if m["tag"] in ("rr", "ext")]
    rows = table([r for r in rounds if r["tag"] in ("rr", "ext")], rr, OURS)
    return [r["name"] for r in rows[:k]]


def jobs_det(rr_dir, path, k=4, n=2):
    top = top_ours(rr_dir, k)
    L = []
    for x in top:
        for v in (x, x + "_det"):
            for o in top:
                for _ in range(n):
                    L += [f"sd:{x};{v};{o}", f"sd:{x};{o};{v}"]
    open(path, "w", encoding="utf-8").write("\n".join(L) + "\n")
    print("top", top, len(L), "matches ->", path)


def report(rr_dir, det_dir, out):
    rounds, matches = load(rr_dir)
    txt = ["# Night 1 — internal tournament results", "",
           "Generated by `GameMind2026/scripts/eval_tournament.py` from the `Assets/_EvalTemp` EvalRunner player "
           "(TournamentManager + MatchRules logic, NeutralArena, 90 s rounds, Bo3, league points 3/2/1/0).", ""]
    rr_r = [r for r in rounds if r["tag"] == "rr"]; rr_m = [m for m in matches if m["tag"] == "rr"]
    all_r = [r for r in rounds if r["tag"] in ("rr", "ext")]; all_m = [m for m in matches if m["tag"] in ("rr", "ext")]
    txt.append(md(table(rr_r, rr_m, OURS), "A1. Round robin among our 10 policies (2 Bo3 per pair, TeamA swapped)"))
    txt.append(md(table(all_r, all_m, OURS), "A2. Ours overall (round robin + vs external sparring)"))
    ext_r = [r for r in rounds if r["tag"] == "ext"]; ext_m = [m for m in matches if m["tag"] == "ext"]
    txt.append(md(table(ext_r, ext_m, OURS + EXT), "A3. Ours vs external sparring only (external bots listed with their own totals)"))
    txt.append("### A4. Head-to-head (rounds)\n\n" + h2h(all_r, OURS + EXT))
    reasons = collections.Counter(r["reason"] for r in all_r)
    txt.append(f"Round end reasons (A): {dict(reasons)}; matches {len(all_m)}, rounds {len(all_r)}\n")
    if det_dir:
        dr, dm = load(det_dir)
        txt.append("## B. Stochastic vs DeterministicInference (same opponents: the stochastic Top-4)\n")
        lines = ["| policy | variant | M | Pts/M | Round W% | KO% of wins | avg HP left | falls/rnd | dmg dealt/rnd | dmg taken/rnd |", "|---|---|---|---|---|---|---|---|---|---|"]
        for tag in sorted({m["tag"] for m in dm}):
            x = tag.split(":", 1)[1]
            tr = [r for r in dr if r["tag"] == tag]; tm = [m for m in dm if m["tag"] == tag]
            for v in (x, x + "_det"):
                # only the rounds where v is the tested side (when x plays its own stochastic self, count it from x's perspective once)
                rows = {r["name"]: r for r in table([r for r in tr if v in (r["teamA"], r["teamB"])], [m for m in tm if v in (m["teamA"], m["teamB"])])}
                r = rows.get(v)
                if r:
                    lines.append(f"| {x} | {'det' if v.endswith('_det') else 'stoch'} | {r['matches']} | {r['ppm']:.2f} | {r['win']*100:.0f} | {r['ko']*100:.0f} | {r['hp']*100:.0f}% | {r['falls']:.2f} | {r['dmgOut']:.2f} | {r['dmgIn']:.2f} |")
        txt.append("\n".join(lines) + "\n")
    open(out, "w", encoding="utf-8").write("\n".join(txt))
    print("\n".join(txt))


def track(dirs, out=None):
    """Behaviour from track.csv (5 Hz, Fight/SuddenDeath only): per bot distance, contact, speed, facing, flanking."""
    import math
    B = collections.defaultdict(collections.Counter)
    for d in dirs.split(","):
        p = os.path.join(d, "track.csv")
        if not os.path.exists(p):
            continue
        for r in csv.DictReader(open(p, encoding="utf-8")):
            if r["phase"] not in ("Fight", "SuddenDeath"):
                continue
            A = (float(r["ax"]), float(r["az"]), math.radians(float(r["ayaw"])), float(r["speedA"]))
            Bp = (float(r["bx"]), float(r["bz"]), math.radians(float(r["byaw"])), float(r["speedB"]))
            dist = math.hypot(A[0] - Bp[0], A[1] - Bp[1])
            for me, op, name in ((A, Bp, r["teamA"]), (Bp, A, r["teamB"])):
                s = B[name]; s["n"] += 1; s["dist"] += dist; s["contact"] += dist < 0.5; s["speed"] += me[3]
                s["rad"] += math.hypot(me[0], me[1]); s["wall"] += math.hypot(me[0], me[1]) > 1.6
                to_op = math.atan2(op[0] - me[0], op[1] - me[1])
                fa = abs((to_op - me[2] + math.pi) % (2 * math.pi) - math.pi)          # my nose vs bearing to enemy
                to_me = math.atan2(me[0] - op[0], me[1] - op[1])
                fb = abs((to_me - op[2] + math.pi) % (2 * math.pi) - math.pi)          # enemy nose vs bearing to me
                s["face"] += math.degrees(fa); s["front"] += fa < math.radians(45); s["flank"] += fb > math.radians(120)
                s["exposed"] += fa > math.radians(120)
    lines = ["| bot | samples | avg dist m | contact% (<0.5 m) | avg speed m/s | avg radius m | near wall% (>1.6 m) | avg nose-to-enemy ° | enemy in front cone% | I'm behind enemy% | enemy behind me% |",
             "|---|---|---|---|---|---|---|---|---|---|---|"]
    for name, s in sorted(B.items()):
        n = s["n"]
        lines.append(f"| {name} | {n} | {s['dist']/n:.2f} | {s['contact']/n*100:.0f} | {s['speed']/n:.2f} | {s['rad']/n:.2f} | {s['wall']/n*100:.0f} | {s['face']/n:.0f} | "
                     f"{s['front']/n*100:.0f} | {s['flank']/n*100:.0f} | {s['exposed']/n*100:.0f} |")
    txt = "\n".join(lines) + "\n"
    print(txt)
    return txt


if __name__ == "__main__":
    c = sys.argv[1]
    if c == "rr":
        jobs_rr(sys.argv[2])
    elif c == "det":
        jobs_det(sys.argv[2], sys.argv[3], int(sys.argv[4]) if len(sys.argv) > 4 else 4, int(sys.argv[5]) if len(sys.argv) > 5 else 2)
    elif c == "track":
        track(sys.argv[2])
    elif c == "report":
        if len(sys.argv) == 4:
            report(sys.argv[2], None, sys.argv[3])
        else:
            report(sys.argv[2], sys.argv[3], sys.argv[4])
