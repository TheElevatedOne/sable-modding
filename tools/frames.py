#!/usr/bin/env python3
"""frames.py RUN...: frame time summary of lean drives (frames.csv of the glider probe), one line per run.
A RUN is a run directory or a frames.csv. --drive counts only frames on the bike, --from S / --to S cut by time.
Runs with the same label (directory name after the time) are also averaged. gc/min: garbage collections, KB/frame: garbage made, >16.7/m and >6.9/m: frames a minute that miss the beat of a 60 Hz and of a 144 Hz display."""
import csv, os, re, sys
args = sys.argv[1:]
opt = {"--from": 0.0, "--to": 1e9}
for k in opt:
    if k in args: i = args.index(k); opt[k] = float(args[i + 1]); del args[i:i + 2]
drive = "--drive" in args
runs = [a for a in args if not a.startswith("--")]
def load(p):
    f = p if p.endswith(".csv") else os.path.join(p, "frames.csv")
    out, dist, last, gcs, garbage = [], 0.0, None, 0, 0
    for r in csv.DictReader(open(f)):
        t = float(r["t"])
        if not opt["--from"] <= t <= opt["--to"] or (drive and r["driving"] != "1"): last = None; continue
        out.append(float(r["ms"])); xz = (float(r["x"]), float(r["z"]))
        if last: dist += ((xz[0] - last[0]) ** 2 + (xz[1] - last[1]) ** 2) ** .5
        last = xz; gcs += int(r["gc"]); garbage += int(r.get("garbage") or 0)
    return out, dist, gcs, garbage
def stats(ms, dist, gcs, garbage):
    s = sorted(ms); n = len(s); total = sum(s); worst = s[-max(1, n // 100):]
    return [1000 * n / total, s[n // 2], s[int(n * .95)], s[int(n * .99)], 1000 * len(worst) / sum(worst),
            100 * sum(v > 22.2 for v in s) / n, 100 * sum(v > 33.3 for v in s) / n, s[-1], total / 1000, dist,
            60000 * gcs / total, garbage / 1024 / n, 60000 * sum(v > 16.7 for v in s) / total, 60000 * sum(v > 6.94 for v in s) / total]
head = ["fps", "p50", "p95", "p99", "1%low", ">22ms%", ">33ms%", "max", "sec", "metres", "gc/min", "KB/frame", ">16.7/m", ">6.9/m"]
print("%-34s" % "run" + "".join("%9s" % h for h in head))
groups = {}
for r in runs:
    r = r.rstrip("/"); st = stats(*load(r))
    name = os.path.basename(os.path.realpath(r)); name = re.sub(r"^\d{8}-\d{6}-", "", name)
    groups.setdefault(name, []).append(st)
    print("%-34s" % name[:34] + "".join("%9.2f" % v if v < 1000 else "%9.0f" % v for v in st))
if any(len(g) > 1 for g in groups.values()):
    print("averages")
    for name, g in groups.items():
        st = [sum(c) / len(g) for c in zip(*g)]
        print("%-34s" % ("%s (%d)" % (name, len(g)))[:34] + "".join("%9.2f" % v if v < 1000 else "%9.0f" % v for v in st))
