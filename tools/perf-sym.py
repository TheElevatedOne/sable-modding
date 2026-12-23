#!/usr/bin/env python3
# perf-sym.py <perf.data> <results.txt> <gameassembly.sym> <unityplayer.sym> [top]
# Names perf samples of the Wine Sable process: GameAssembly via the probe's runtime symbol dump, UnityPlayer via
# Unity's public PDB symbols (module bases from the probe's "modules:" log line). Prints per thread the top
# functions by self time.
import bisect, collections, re, subprocess, sys

data, results, gsym, usym = sys.argv[1:5]
top = int(sys.argv[5]) if len(sys.argv) > 5 else 25
by_class = "--by-class" in sys.argv  # also print GameAssembly time per class for the busiest thread

def load(path):
    addrs, names = [], []
    for line in open(path):
        a, _, n = line.rstrip("\n").partition(" ")
        addrs.append(int(a, 16)); names.append(n)
    return addrs, names

m = re.search(r"modules: GameAssembly 0x([0-9A-F]+) UnityPlayer 0x([0-9A-F]+)", open(results).read())
gbase, ubase = int(m.group(1), 16), int(m.group(2), 16)
mods = sorted([("GA", gbase, 0x5000000, load(gsym)), ("UP", ubase, 0x1C00000, load(usym))], key=lambda m: -m[1])

def name(ip, dso, sym):
    for tag, base, size, (addrs, names) in mods:
        if base <= ip < base + size:  # highest base first
            i = bisect.bisect_right(addrs, ip - base) - 1
            return f"{tag} {names[i] if i >= 0 else '?'}"
    if sym and sym != "[unknown]": return f"{dso.split('/')[-1]} {sym}"
    if dso and dso != "[unknown]": return dso.split("/")[-1]
    return f"anon 0x{ip >> 20:x}xxxxx"

out = subprocess.run(["perf", "script", "-i", data, "-F", "tid,comm,ip,sym,dso"], capture_output=True, text=True).stdout
per = collections.defaultdict(collections.Counter); comms = {}
for line in out.splitlines():
    mm = re.match(r"^\s*(.+?)\s+(\d{4,})\s+([0-9a-f]{6,})\s*(.*)$", line)  # thread names contain numbers, too
    if not mm: continue
    comm, tid, ip, rest = mm.group(1), int(mm.group(2)), int(mm.group(3), 16), mm.group(4)
    dm = re.search(r"\(([^)]*)\)\s*$", rest)
    dso = dm.group(1) if dm else ""
    sym = rest[:dm.start()].strip() if dm else rest
    per[tid][name(ip, dso, sym)] += 1
    comms[tid] = comm
total = sum(sum(c.values()) for c in per.values())
for tid, c in sorted(per.items(), key=lambda kv: -sum(kv[1].values()))[:6]:
    n = sum(c.values())
    print(f"== thread {tid} {comms[tid]}: {n} samples ({100 * n / total:.0f}% of process)")
    for fn, k in c.most_common(top): print(f"  {100 * k / n:5.1f}%  {fn[:150]}")

if by_class:
    tid, c = max(per.items(), key=lambda kv: sum(kv[1].values()))
    n = sum(c.values()); cls = collections.Counter()
    for fn, k in c.items():
        if fn.startswith("GA "): cls[fn[3:].split("::")[0]] += k
    print(f"== GameAssembly by class, thread {tid} ({100 * sum(cls.values()) / n:.0f}% of thread)")
    for name, k in cls.most_common(top): print(f"  {100 * k / n:5.1f}%  {name[:120]}")
