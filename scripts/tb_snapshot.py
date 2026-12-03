"""Read-only TensorBoard snapshot: python tb_snapshot.py <run_dir> [label]
Prints, per scalar: value at start / ~1M / ~2.5M / latest, mean of last 10 and previous 10 points, max, latest step."""
import os, sys, glob
from tensorboard.backend.event_processing.event_accumulator import EventAccumulator

KEYS = ["Fight/Damage Dealt", "Fight/Damage Taken", "Fight/Ended By Knockout", "Fight/Falls and Flips", "Fight/End HP",
        "Environment/Episode Length", "Environment/Cumulative Reward", "Self-play/ELO",
        "Policy/Entropy", "Policy/Learning Rate", "Policy/Beta", "Policy/Epsilon", "Policy/Extrinsic Value Estimate",
        "Losses/Value Loss", "Losses/Policy Loss"]

def at(ev, step):
    best = min(ev, key=lambda e: abs(e.step - step))
    return best.value if abs(best.step - step) <= max(step * 0.15, 60000) else None

def f(v):
    return "—" if v is None else (f"{v:.4g}" if abs(v) < 1000 else f"{v:.0f}")

def main():
    run, label = sys.argv[1], (sys.argv[2] if len(sys.argv) > 2 else os.path.basename(sys.argv[1].rstrip("/\\")))
    dirs = sorted({os.path.dirname(p) for p in glob.glob(os.path.join(run, "**", "events.out.tfevents.*"), recursive=True)})
    if not dirs:
        sys.exit("no tfevents in " + run)
    ea = EventAccumulator(dirs[0], size_guidance={"scalars": 0}); ea.Reload()
    tags = ea.Tags()["scalars"]
    print(f"### {label}  ({dirs[0]})")
    print("| metric | start | ~1M | ~2.5M | latest | last10 | prev10 | max | step | n |")
    print("|---|---|---|---|---|---|---|---|---|---|")
    for t in KEYS + sorted(x for x in tags if x not in KEYS):
        if t not in tags:
            continue
        ev = ea.Scalars(t)
        if not ev:
            continue
        v = [e.value for e in ev]
        l10 = sum(v[-10:]) / len(v[-10:])
        p10 = sum(v[-20:-10]) / len(v[-20:-10]) if len(v) > 10 else None
        print(f"| {t} | {f(v[0])} | {f(at(ev, 1_000_000))} | {f(at(ev, 2_500_000))} | {f(v[-1])} | {f(l10)} | {f(p10)} | {f(max(v))} | {ev[-1].step} | {len(v)} |")

if __name__ == "__main__":
    main()
