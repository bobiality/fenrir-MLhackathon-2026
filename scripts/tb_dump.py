# Dump the latest values of selected tensorboard scalars: tb_dump.py <run_dir> [prefix ...]
import sys, glob, os
from tensorboard.backend.event_processing.event_accumulator import EventAccumulator
run = sys.argv[1]; prefixes = sys.argv[2:] or [""]
files = sorted(glob.glob(os.path.join(run, "events.out.tfevents.*")))
ea = EventAccumulator(run, size_guidance={"scalars": 0}); ea.Reload()
for tag in sorted(ea.Tags()["scalars"]):
    if not any(tag.startswith(p) for p in prefixes): continue
    ev = ea.Scalars(tag)
    pts = " ".join(f"{e.step//1000}k:{e.value:.3g}" for e in ev[-8:])
    print(f"{tag:42s} {pts}")
