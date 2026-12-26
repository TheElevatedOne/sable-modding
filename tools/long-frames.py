#!/usr/bin/env python3
"""long-frames.py [--over MS] [--from S] [--to S] RUN...: the frames of a drive that took longer than MS (default 16.7),
with the time into the drive and the place (x, z), from frames.csv of the glider probe. A RUN is a run directory or a
frames.csv. Frames of several runs that are at the same place (within 40 m) are in every ride; the rest come and go."""
import csv, os, sys
args = sys.argv[1:]
opt = {"--over": 16.7, "--from": 0.0, "--to": 1e9}
for k in opt:
    if k in args: i = args.index(k); opt[k] = float(args[i + 1]); del args[i:i + 2]
runs = []
for a in args:
    f = a if a.endswith(".csv") else os.path.join(a, "frames.csv")
    name = os.path.basename(os.path.dirname(os.path.abspath(f)))
    rows = [(float(r["t"]), float(r["ms"]), float(r["x"]), float(r["z"])) for r in csv.DictReader(open(f))]
    runs.append((name, [r for r in rows if opt["--from"] <= r[0] <= opt["--to"] and r[1] > opt["--over"]]))
for name, rows in runs:
    print("%s: %d frames over %.1f ms" % (name, len(rows), opt["--over"]))
    for t, ms, x, z in rows:
        others = sum(1 for n, o in runs if n != name and any((x - ox) ** 2 + (z - oz) ** 2 < 1600 for _, _, ox, oz in o))
        print("  %7.1f s  %6.1f ms  at (%.0f, %.0f)%s" % (t, ms, x, z, "  also in %d other run(s)" % others if others else ""))
