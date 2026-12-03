import sys, glob, os, json, csv
from tensorboard.backend.event_processing.event_accumulator import EventAccumulator

def main():
    if len(sys.argv) < 2:
        sys.exit("Usage: python dump_stats.py <run_id> [--csv]")

    run_id = sys.argv[1]
    export_csv = "--csv" in sys.argv
    base = os.path.expanduser(f"~/gamemind/results/{run_id}")
    files = sorted(glob.glob(f"{base}/**/events.out.tfevents.*", recursive=True))
    if not files:
        sys.exit(f"No tfevents found in {base}")

    ea = EventAccumulator(os.path.dirname(files[-1]), size_guidance={"scalars": 0})
    ea.Reload()
    tags = sorted(ea.Tags().get("scalars", []))

    print(f"### Run: `{run_id}` | Source: `{os.path.basename(files[-1])}`")
    print("| Metric | Start | Q1 | Mid | Q3 | Latest | Min | Max | Step |")
    print("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |")

    csv_rows = []
    for tag in tags:
        ev = ea.Scalars(tag)
        if not ev:
            continue
        vals = [x.value for x in ev]
        n = len(vals)
        q1, mid, q3 = vals[n // 4], vals[n // 2], vals[(3 * n) // 4]
        print(f"| `{tag}` | {vals[0]:.4f} | {q1:.4f} | {mid:.4f} | {q3:.4f} | "
              f"{vals[-1]:.4f} | {min(vals):.4f} | {max(vals):.4f} | {ev[-1].step} |")
        if export_csv:
            for x in ev:
                csv_rows.append((x.step, round(x.wall_time, 2), tag, x.value))

    timer_files = sorted(glob.glob(f"{base}/run_logs/*timers*.json"))
    if timer_files:
        with open(timer_files[-1], "r", encoding="utf-8") as f:
            tdata = json.load(f)
        root = tdata.get("hierarchies", {}).get("root", tdata)
        total_sec = root.get("total", 0.0)
        print(f"\n### Profiling (`{os.path.basename(timer_files[-1])}`)")
        print(f"- Total wall time logged: **{total_sec:.1f} s**")
        children = root.get("children", {})
        if isinstance(children, dict) and children:
            top_nodes = sorted(
                ((k, v.get("total", 0.0), v.get("self", 0.0)) for k, v in children.items() if isinstance(v, dict)),
                key=lambda item: item[1],
                reverse=True,
            )[:6]
            for name, t_val, s_val in top_nodes:
                pct = (100.0 * t_val / total_sec) if total_sec > 0 else 0.0
                print(f"- Block `{name}`: total={t_val:.1f}s ({pct:.1f}%), self={s_val:.1f}s")
        for k, v in sorted(tdata.get("gauges", {}).items()):
            if isinstance(v, dict) and "value" in v:
                print(f"- Gauge `{k}`: {v['value']:.4f}")

    if export_csv and csv_rows:
        out_path = os.path.join(base, f"{run_id}_metrics.csv")
        with open(out_path, "w", newline="", encoding="utf-8") as f:
            w = csv.writer(f)
            w.writerow(["step", "wall_time", "tag", "value"])
            w.writerows(csv_rows)
        print(f"\nCSV exported for ChatGPT Data Analysis: `{out_path}` ({len(csv_rows)} rows)")

if __name__ == "__main__":
    main()
