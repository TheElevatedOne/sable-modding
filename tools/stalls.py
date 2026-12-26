#!/usr/bin/env python3
"""What the long frames of a run were busy with: RUN/stalls.txt (glider probe, GLIDER_PROBE_STALLS=<ms>) with names.

  tools/stalls.py RUN [--over MS] [--depth N] [--each]

For every frame that was sampled: when, how long, and the functions that were on the main thread's stack in most samples
(innermost first). Names come from RUN/gameassembly.sym and .claude/sym/unityplayer.sym; other libraries show as name+offset.
"""
import argparse, bisect, collections, csv, os, sys

ap = argparse.ArgumentParser()
ap.add_argument("run"); ap.add_argument("--over", type=float, default=0); ap.add_argument("--depth", type=int, default=14)
ap.add_argument("--each", action="store_true", help="every sample of a frame instead of the summary")
ap.add_argument("--others", action="store_true", help="what the other threads were doing in those frames")
a = ap.parse_args()
here = os.path.dirname(os.path.abspath(__file__))

def symbols(path):
    rvas, names = [], []
    if os.path.exists(path):
        for line in open(path, errors="replace"):
            p = line.rstrip("\n").split(" ", 1)
            if len(p) == 2:
                try: rvas.append(int(p[0], 16)); names.append(p[1])
                except ValueError: pass
        order = sorted(range(len(rvas)), key=rvas.__getitem__)
        rvas, names = [rvas[i] for i in order], [names[i] for i in order]
    return rvas, names

tables = {"gameassembly.dll": symbols(os.path.join(a.run, "gameassembly.sym")),
          "unityplayer.dll": symbols(os.path.join(here, "..", ".claude", "sym", "unityplayer.sym"))}
modules, samples, others, threads = [], [], [], {}
for line in open(os.path.join(a.run, "stalls.txt")):
    p = line.split()
    if p[0] == "module": modules.append((int(p[1], 16), int(p[2], 16), " ".join(p[3:])))
    elif p[0] == "sample": samples.append((float(p[1]), float(p[2]), [int(x, 16) for x in p[3:]]))
    elif p[0] == "thread": threads[p[1]] = p[2] if len(p) > 2 else ""
    elif p[0] == "other": others.append((float(p[1]), float(p[2]), p[3], [int(x, 16) for x in p[4:]]))
modules.sort()
starts = [m[0] for m in modules]

def name(address):
    i = bisect.bisect_right(starts, address) - 1
    if i < 0 or address >= modules[i][1]: return None
    base, _, module = modules[i]
    rva = address - base
    rvas, names = tables.get(module.lower(), ([], []))
    if rvas:
        k = bisect.bisect_right(rvas, rva) - 1
        if k >= 0 and rva - rvas[k] < 0x8000: return ("G " if module.lower().startswith("game") else "U ") + names[k][:90]
    return f"{module}+{rva:x}"

# Frames: samples with the same beginning.
frames = collections.OrderedDict()
for clock, began, addresses in samples: frames.setdefault(began, []).append((clock, clock - began, addresses))
rows = {}
path = os.path.join(a.run, "frames.csv")
if os.path.exists(path):
    for r in csv.DictReader(open(path)):
        try: rows[float(r["clock"])] = (float(r["t"]), float(r["ms"]), r["x"], r["z"])
        except (ValueError, KeyError): pass
clocks = sorted(rows)
for key, group in frames.items():
    began = key
    i = bisect.bisect_right(clocks, began + 1.0)
    info = rows[clocks[i]] if i < len(clocks) else None
    length = info[1] if info else group[-1][1]
    if length < a.over: continue
    where = f"{info[0]:.1f} s, {info[1]:.1f} ms at ({info[2]}, {info[3]})" if info else f"clock {began:.0f}, at least {group[-1][1]:.0f} ms"
    print(f"== frame {where}: {len(group)} samples from {group[0][1]:.0f} ms on")
    if a.others:
        for clock, began, thread, addresses in others:
            if began != key: continue
            names = [n for n in (name(x) for x in addresses[:a.depth]) if n]
            # (threads that sleep in the same place as most others say nothing)
            print(f"  {clock - began:6.1f} ms  {thread:>6} {threads.get(thread, '')[:22]:22}  " + " < ".join(names))
        continue
    if a.each:
        for clock, into, addresses in group:
            print(f"  {into:6.1f} ms  " + " < ".join(n for n in (name(x) for x in addresses[:a.depth]) if n))
        continue
    seen = collections.Counter(); first = {}
    for clock, into, addresses in group:
        names = []
        for x in addresses:
            n = name(x)
            if n and n not in names: names.append(n)
        for depth, n in enumerate(names):
            seen[n] += 1; first.setdefault(n, []).append(depth)
    for n, c in sorted(seen.items(), key=lambda kv: (-kv[1], sum(first[kv[0]]) / len(first[kv[0]])))[:a.depth * 3]:
        print(f"  {100 * c / len(group):5.0f}%  depth {sum(first[n]) / len(first[n]):4.1f}  {n}")
