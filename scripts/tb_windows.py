"""Read-only: mean of key scalars per 0.5M-step window. python tb_windows.py <run_dir> [window]"""
import os, sys, glob
from tensorboard.backend.event_processing.event_accumulator import EventAccumulator
T = {"KO": "Fight/Ended By Knockout", "Falls": "Fight/Falls and Flips", "Dmg": "Fight/Damage Dealt", "EndHP": "Fight/End HP",
     "EpLen": "Environment/Episode Length", "Rew": "Environment/Cumulative Reward", "Ent": "Policy/Entropy",
     "V": "Policy/Extrinsic Value Estimate", "VLoss": "Losses/Value Loss", "PLoss": "Losses/Policy Loss", "Beta": "Policy/Beta"}
run = sys.argv[1]; W = int(sys.argv[2]) if len(sys.argv) > 2 else 500000
d = os.path.dirname(sorted(glob.glob(os.path.join(run, "**", "events.out.tfevents.*"), recursive=True))[0])
ea = EventAccumulator(d, size_guidance={"scalars": 0}); ea.Reload()
data = {k: ea.Scalars(t) for k, t in T.items() if t in ea.Tags()["scalars"]}
last = max(e.step for v in data.values() for e in v)
print("| window | " + " | ".join(data) + " |"); print("|---" * (len(data) + 1) + "|")
for lo in range(0, last + 1, W):
    row = []
    for k, ev in data.items():
        xs = [e.value for e in ev if lo < e.step <= lo + W]
        row.append(f"{sum(xs)/len(xs):.4g}" if xs else "â€”")
    print(f"| {lo/1e6:.1f}-{(lo+W)/1e6:.1f}M | " + " | ".join(row) + " |")
row = []
for k, ev in data.items():
    xs = [e.value for e in ev if e.step > last - 500000]
    row.append(f"{sum(xs)/len(xs):.4g}" if xs else "—")
print(f"| last0.5M (to {last/1e6:.2f}M) | " + " | ".join(row) + " |")
