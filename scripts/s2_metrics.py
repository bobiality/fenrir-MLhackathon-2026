"""Summarise ML-Agents tfevents of Stage 2 runs.
Usage: python -I s2_metrics.py <root> [--tags]
<root> contains gm-*/<run>/RobotAgent/events.out.tfevents.*"""
import glob, os, sys
from tensorboard.backend.event_processing.event_accumulator import EventAccumulator

root = sys.argv[1]
show_tags = "--tags" in sys.argv

WANT = [
    ("Mean Reward", ["Environment/Cumulative Reward"]),
    ("ELO", ["Self-play/ELO"]),
    ("Ep len", ["Environment/Episode Length"]),
    ("Entropy", ["Policy/Entropy"]),
    ("LR", ["Policy/Learning Rate"]),
]


def last_mean(ev, tag, n=5):
    s = ev.Scalars(tag)
    if not s:
        return None, None
    tail = s[-n:]
    return sum(x.value for x in tail) / len(tail), s[-1].step


for f in sorted(glob.glob(os.path.join(root, "gm-*", "*", "RobotAgent", "events.out.tfevents.*"))):
    if f.endswith(".gstmp"):
        continue
    vm = f.split(os.sep)[len(root.rstrip(os.sep).split(os.sep))]
    ev = EventAccumulator(f, size_guidance={"scalars": 0})
    ev.Reload()
    tags = ev.Tags()["scalars"]
    print(f"== {vm} {os.path.basename(os.path.dirname(os.path.dirname(f)))}")
    if show_tags:
        for t in tags:
            print("   tag", t)
    # steps/s from wall time of the reward tag
    r = ev.Scalars("Environment/Cumulative Reward") if "Environment/Cumulative Reward" in tags else []
    if len(r) >= 2:
        a, b = r[max(0, len(r) - 20)], r[-1]
        sps_recent = (b.step - a.step) / max(1e-6, b.wall_time - a.wall_time)
        sps_all = (b.step - r[0].step) / max(1e-6, b.wall_time - r[0].wall_time)
        print(f"   steps {b.step}  steps/s recent {sps_recent:.0f}  overall {sps_all:.0f}  hours {(b.wall_time - r[0].wall_time) / 3600:.2f}")
    for label, cands in WANT:
        for t in cands:
            if t in tags:
                v, st = last_mean(ev, t)
                first = ev.Scalars(t)[0].value
                print(f"   {label:12s} {v:9.4f} (first {first:9.4f})  [{t}]")
                break
    for t in tags:
        if t.startswith("Fight/") or "Custom" in t:
            v, st = last_mean(ev, t)
            first = ev.Scalars(t)[0].value
            print(f"   {t:40s} {v:9.4f} (first {first:9.4f})")
