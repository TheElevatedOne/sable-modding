#!/usr/bin/env python3
"""perf-tree.py RUN_DIR [--thread NAME] [--min PCT] [--depth N] [--under TEXT] [--top N] [--data FILE]

Call trees for a perf profile of the Wine game (tools/rig.sh perf, recorded with user stacks). perf itself can't
unwind Windows code, so this reads perf.data directly and unwinds every sample with the unwind tables (.pdata) of
UnityPlayer.dll, GameAssembly.dll and the other DLLs of the game. RUN_DIR holds results.txt (module addresses),
gameassembly.sym and perf-*.data.

Prints per thread (or the threads whose name starts with NAME): functions by inclusive and by own time, then the tree
down to PCT percent of the thread. --under starts the tree at the functions whose name contains TEXT."""
import argparse, bisect, collections, glob, mmap, os, re, struct, sys

ap = argparse.ArgumentParser()
ap.add_argument("run"); ap.add_argument("--thread"); ap.add_argument("--min", type=float, default=1.0)
ap.add_argument("--depth", type=int, default=14); ap.add_argument("--under"); ap.add_argument("--top", type=int, default=25)
ap.add_argument("--data"); ap.add_argument("--only", help="lists show only names that start with this, e.g. 'G ' for the game's own code")
ap.add_argument("--callers", help="who calls functions whose name contains this")
ap.add_argument("--over", type=float, help="only samples from frames that took longer than this (ms), from RUN_DIR/frames.csv")
ap.add_argument("--between", help="FROM:TO, only samples from frames in this time of the run (s), from RUN_DIR/frames.csv")
ap.add_argument("--rel", action="store_true", help="with --under: percent of that part instead of the whole thread")
ap.add_argument("--each", action="store_true", help="with --over: what every one of these frames was busy with")
args = ap.parse_args()
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
GAME = os.path.expanduser("~/.local/share/Steam/steamapps/common/Sable")
u16 = lambda d, o: d[o] | d[o + 1] << 8
u32 = lambda d, o: struct.unpack_from("<I", d, o)[0]
u64 = lambda d, o: struct.unpack_from("<Q", d, o)[0]


class Module:
    def __init__(self, name, base, size, path, symfile=None):
        self.name, self.base, self.size = name, base, size
        self.tag = {"UnityPlayer.dll": "U", "GameAssembly.dll": "G"}.get(name, name.rsplit(".", 1)[0])
        self.begins, self.d = [], None
        self.addrs, self.names = [], []
        if symfile:
            for line in open(symfile):
                a, _, n = line.rstrip("\n").partition(" ")
                self.addrs.append(int(a, 16)); self.names.append(n)
        if path:
            f = open(path, "rb"); self.d = d = mmap.mmap(f.fileno(), 0, prot=mmap.PROT_READ)
            pe = u32(d, 0x3c); n = u16(d, pe + 6); opt = pe + 24; sec = opt + u16(d, pe + 20)
            self.sections = [struct.unpack_from("<IIII", d, sec + 40 * i + 8) for i in range(n)]
            rva, size = struct.unpack_from("<II", d, opt + 112 + 8 * 3)
            o = self.off(rva)
            self.funcs = [struct.unpack_from("<III", d, o + i) for i in range(0, size - 11, 12)] if size else []
            self.funcs = sorted(f for f in self.funcs if f[0])
            self.begins = [f[0] for f in self.funcs]
        self.cache = {}

    def off(self, rva):
        for vs, va, rs, rp in self.sections:
            if va <= rva < va + max(vs, rs): return rp + rva - va
        return None

    def func(self, rva):
        i = bisect.bisect_right(self.begins, rva) - 1
        if i >= 0 and rva < self.funcs[i][1]: return self.funcs[i]
        return None

    def info(self, ui):
        r = self.cache.get(ui)
        if r: return r
        d, o = self.d, self.off(ui)
        flags, prolog, count, frame = d[o] >> 3, d[o + 1], d[o + 2], d[o + 3]
        codes, i = [], 0
        while i < count:
            at, op = d[o + 4 + 2 * i], d[o + 5 + 2 * i]
            info, op = op >> 4, op & 15
            nxt = o + 6 + 2 * i
            if op == 0: codes.append((at, 0, info, 0)); i += 1
            elif op == 1:
                if info == 0: codes.append((at, 1, 0, u16(d, nxt) * 8)); i += 2
                else: codes.append((at, 1, 0, u32(d, nxt))); i += 3
            elif op == 2: codes.append((at, 1, 0, info * 8 + 8)); i += 1
            elif op == 3: codes.append((at, 3, 0, 0)); i += 1
            elif op == 4: codes.append((at, 4, info, u16(d, nxt) * 8)); i += 2
            elif op == 5: codes.append((at, 4, info, u32(d, nxt))); i += 3
            elif op in (8, 7): i += 2
            elif op == 9: i += 3
            else: i += 1
        chain = None
        if flags & 4:
            c = o + 4 + 2 * ((count + 1) & ~1)
            chain = struct.unpack_from("<III", d, c)
        r = self.cache[ui] = (codes, frame & 15, (frame >> 4) * 16, chain)
        return r

    def start(self, rva):
        """Start of the function rva is in (cold parts belong to their parent)."""
        f = self.func(rva)
        if not f: return None
        for _ in range(8):
            chain = self.info(f[2])[3]
            if not chain: break
            f = chain
        return f[0]

    def label(self, rva):
        s = self.start(rva) if self.d else None
        i = bisect.bisect_right(self.addrs, rva if s is None else s) - 1
        if i >= 0 and (s is None or self.addrs[i] == s): return self.tag + " " + pretty(self.names[i])
        if s is not None: return "%s sub_%x" % (self.tag, s)
        return self.tag


def pretty(n):
    if n.startswith("??$"):
        m = re.match(r"\?\?\$(\w+)@", n)
        return (m.group(1) if m else n[:60]) + "<> " + n[3:70]
    m = re.match(r"\?+(\w+)@((?:\w+@)*)@", n)
    return "::".join(reversed([m.group(1)] + [p for p in m.group(2).split("@") if p])) if m else n


results = open(os.path.join(args.run, "results.txt"), errors="replace").read()
mods = []
for m in re.finditer(r"module (\S+) 0x([0-9A-Fa-f]+) 0x([0-9A-Fa-f]+)", results):
    name, base, size = m.group(1), int(m.group(2), 16), int(m.group(3), 16)
    path = next((p for p in (os.path.join(GAME, name), os.path.join(GAME, "Sable_Data/Plugins/x86_64", name)) if os.path.exists(p)), None)
    mods.append((name, base, size, path))
m = re.search(r"modules: GameAssembly 0x([0-9A-F]+) UnityPlayer 0x([0-9A-F]+)", results)
for name, base in (("GameAssembly.dll", int(m.group(1), 16)), ("UnityPlayer.dll", int(m.group(2), 16))):
    mods = [x for x in mods if x[0] != name] + [(name, base, 0x5000000 if name[0] == "G" else 0x1C00000, os.path.join(GAME, name))]
syms = {"GameAssembly.dll": os.path.join(ROOT, ".claude/sym/gameassembly.full.sym"), "UnityPlayer.dll": os.path.join(ROOT, ".claude/sym/unityplayer.sym")}
modules = sorted((Module(n, b, s, p, syms.get(n)) for n, b, s, p in mods), key=lambda m: m.base)
bases = [m.base for m in modules]


def module(ip):
    i = bisect.bisect_right(bases, ip) - 1
    return modules[i] if i >= 0 and ip < modules[i].base + modules[i].size else None


# perf register order -> x64 register numbers
PERF2X64 = {0: 0, 1: 3, 2: 1, 3: 2, 4: 6, 5: 7, 6: 5, 7: 4, **{16 + i: 8 + i for i in range(8)}}


def epilog(m, rva, gpr, rd):
    """If rva is inside an epilogue, returns the caller's rip and rsp."""
    d, o = m.d, m.off(rva)
    if o is None: return None
    sp, regs = gpr[4], {}
    for _ in range(12):
        b = d[o]
        if b == 0xc3 or (b == 0xf3 and d[o + 1] == 0xc3):
            ret = rd(sp)
            if ret is None: return None
            for r, v in regs.items(): gpr[r] = v
            gpr[4] = sp + 8
            return ret
        if 0x58 <= b <= 0x5f: r, o = b - 0x58, o + 1
        elif b == 0x41 and 0x58 <= d[o + 1] <= 0x5f: r, o = d[o + 1] - 0x58 + 8, o + 2
        elif b == 0x48 and d[o + 1] == 0x83 and d[o + 2] == 0xc4: sp += d[o + 3]; o += 4; continue
        elif b == 0x48 and d[o + 1] == 0x81 and d[o + 2] == 0xc4: sp += u32(d, o + 3); o += 7; continue
        else: return None
        v = rd(sp)
        if v is None: return None
        regs[r] = v; sp += 8
    return None


def unwind(ip, gpr, stack):
    sp0, size = gpr[4], len(stack)
    def rd(a):
        a -= sp0
        return u64(stack, a) if 0 <= a <= size - 8 else None
    out = []
    first = True
    while len(out) < 120:
        m = module(ip if first else ip - 1)
        if m is None or m.d is None:
            out.append((m, ip)); break
        rva = ip - m.base
        out.append((m, rva if first else rva - 1))
        f = m.func(rva if first else rva - 1)
        if f is None:
            if not first: break
            ip = rd(gpr[4])
            if ip is None: break
            gpr[4] += 8; first = False
            continue
        if first:
            r = epilog(m, rva, gpr, rd)
            if r is not None: ip = r; first = False; continue
        off, inprolog = rva - f[0], True
        ui, bad = f[2], False
        while True:
            codes, freg, foff, chain = m.info(ui)
            fp_set = freg and (not inprolog or any(c[1] == 3 and c[0] <= off for c in codes) or not any(c[1] == 3 for c in codes))
            basesp = gpr[freg] - foff if fp_set else gpr[4]
            for at, op, reg, val in codes:
                if inprolog and at > off: continue
                if op == 0:
                    v = rd(gpr[4])
                    if v is None: bad = True; break
                    gpr[reg] = v; gpr[4] += 8
                elif op == 1: gpr[4] += val
                elif op == 3: gpr[4] = gpr[freg] - foff
                elif op == 4:
                    v = rd(basesp + val)
                    if v is not None: gpr[reg] = v
            if bad or not chain: break
            ui, inprolog = chain[2], False
        if bad: break
        ip = rd(gpr[4])
        if ip is None or ip == 0: break
        gpr[4] += 8; first = False
    return out


data = args.data or sorted(glob.glob(os.path.join(args.run, "perf-*.data")))[0]
f = open(data, "rb"); d = mmap.mmap(f.fileno(), 0, prot=mmap.PROT_READ)
assert d[:8] == b"PERFILE2", "not a perf.data file"
attr_size, attrs_off, attrs_len, data_off, data_len = struct.unpack_from("<QQQQQ", d, 16)
sample_type = u64(d, attrs_off + 24); regs_user = u64(d, attrs_off + 80)
assert sample_type & (1 << 13), "recorded without user stacks (use tools/rig.sh perf)"
reglist = [i for i in range(64) if regs_user >> i & 1]
comms, samples = {}, collections.defaultdict(collections.Counter)

# Frames by the clock perf used (rig.sh records with CLOCK_MONOTONIC_RAW, which is also what the game's timer shows).
slow = []
if args.over or args.between:
    first, last = (float(x) for x in args.between.split(":")) if args.between else (0, 1e9)
    rows = [l.rstrip("\n").split(",") for l in open(os.path.join(args.run, "frames.csv"))]
    if "clock" not in rows[0]: sys.exit("frames.csv has no clock column: record the run again")
    c, m, t = rows[0].index("clock"), rows[0].index("ms"), rows[0].index("t")
    slow = [(float(r[c]) - float(r[m]), float(r[c]), float(r[t])) for r in rows[1:]
            if float(r[m]) > (args.over or 0) and first <= float(r[t]) < last]
starts = [s[0] for s in slow]
perframe = collections.defaultdict(collections.Counter)


def frame_at(ns):
    i = bisect.bisect_right(starts, ns / 1e6) - 1
    return i if i >= 0 and ns / 1e6 < slow[i][1] else None
names = {}


def name_of(m, rva):
    if m is None: return "? %x" % (rva >> 24)
    k = (m.base, m.start(rva) if m.d else 0)
    if k[1] is None: k = (m.base, rva)
    n = names.get(k)
    if n is None: n = names[k] = m.label(rva)
    return n


pos, end, total = data_off, data_off + data_len, 0
while pos < end:
    typ, misc, size = struct.unpack_from("<IHH", d, pos)
    if size < 8: break
    if typ == 3:
        tid = u32(d, pos + 12); comms[tid] = d[pos + 16:pos + size].split(b"\0")[0].decode(errors="replace")
    elif typ == 9:
        o = pos + 8
        if sample_type & 1 << 16: o += 8
        ip = u64(d, o); o += 8
        tid = u32(d, o + 4); o += 8
        if starts:
            at = frame_at(u64(d, o))
            if at is None: pos += size; continue
        for bit in (2, 3, 6, 9):                                # TIME ADDR ID STREAM_ID
            if sample_type & 1 << bit: o += 8
        if sample_type & 1 << 7: o += 8                         # CPU
        if sample_type & 1 << 8: o += 8                         # PERIOD
        if sample_type & 1 << 5: o += 8 + 8 * u64(d, o)         # CALLCHAIN
        abi = u64(d, o); o += 8
        if abi:
            vals = struct.unpack_from("<%dQ" % len(reglist), d, o); o += 8 * len(reglist)
            gpr = [0] * 16
            uip = ip
            for r, v in zip(reglist, vals):
                if r in PERF2X64: gpr[PERF2X64[r]] = v
                elif r == 8: uip = v
            n = u64(d, o); o += 8
            dyn = u64(d, o + n) if n else 0
            frames = unwind(uip, gpr, d[o:o + min(n, dyn)])
            stack = tuple(name_of(m, r) for m, r in frames[::-1])
            samples[tid][stack] += 1
            if args.each: perframe[at, tid][stack] += 1
            total += 1
    pos += size

if args.each:
    # For every slow frame: the calls that made up most of it, each as deep as it stays above a third of its caller.
    for (i, tid), stacks in sorted(perframe.items()):
        if args.thread and not comms.get(tid, "").startswith(args.thread): continue
        n = sum(stacks.values())
        if n < 4: continue
        print("frame at %.1f s, %.0f ms (%s, %d samples)" % (slow[i][2], slow[i][1] - slow[i][0], comms.get(tid, tid), n))
        incl = collections.Counter()
        for s, k in stacks.items():
            for x in set(s): incl[x] += k
        shown = 0
        for x, k in incl.most_common(400):
            if args.under and args.under not in x: continue
            if x[:2] not in ("U ", "G ") or " sub_" in x or 100 * k / n < args.min or 100 * k / n > 92: continue
            print("    %5.1f%%  %s" % (100 * k / n, x[:140])); shown += 1
            if shown == args.top: break
    sys.exit()

threads = sorted(samples.items(), key=lambda kv: -sum(kv[1].values()))
groups = collections.OrderedDict()
for tid, c in threads:
    n = comms.get(tid, str(tid))
    key = "Job.Worker (all)" if n.startswith("Job.Worker") else "%s %d" % (n, tid)
    groups.setdefault(key, collections.Counter()).update(c)
for key, stacks in list(groups.items()):
    if args.thread and not key.startswith(args.thread): continue
    n = sum(stacks.values())
    if not args.thread and n < total * 0.03: continue
    print("== %s: %d samples, %.0f%% of the process" % (key, n, 100 * n / total))
    if args.callers:
        by = collections.Counter()
        for s, k in stacks.items():
            for i, x in enumerate(s):
                if args.callers in x: by[" < ".join(s[max(0, i - 5):i + 1][::-1])] += k; break
        for x, k in by.most_common(args.top): print("  %5.1f%%  %s" % (100 * k / n, x[:260]))
        continue
    incl, own = collections.Counter(), collections.Counter()
    tree = lambda: [0, {}]
    root = tree()
    for s, k in stacks.items():
        for x in set(s): incl[x] += k
        own[s[-1]] += k
        if args.under:
            i = next((i for i, x in enumerate(s) if args.under in x), None)
            if i is None: continue
            s = s[i:]
        node = root; node[0] += k
        for x in s[:args.depth + 12]:
            node = node[1].setdefault(x, tree()); node[0] += k
    if args.only:
        incl = collections.Counter({x: k for x, k in incl.items() if x.startswith(args.only) and " sub_" not in x})
        own = collections.Counter({x: k for x, k in own.items() if x.startswith(args.only)})
    if not args.under:
        print("  -- inclusive"); [print("  %5.1f%%  %s" % (100 * k / n, x[:150])) for x, k in incl.most_common(args.top)]
        print("  -- own"); [print("  %5.1f%%  %s" % (100 * k / n, x[:150])) for x, k in own.most_common(args.top)]
    if args.rel: n = root[0] or 1; print("  %d samples under %s" % (n, args.under))
    print("  -- tree")
    def show(node, depth, prefix=""):
        for x, c in sorted(node[1].items(), key=lambda kv: -kv[1][0]):
            if 100 * c[0] / n < args.min: continue
            # A chain of single calls stays on one line.
            chain = [x]
            while len(c[1]) == 1:
                (y, nxt), = c[1].items()
                if nxt[0] < c[0] * 0.97: break
                chain.append(y); c = nxt
            text = " > ".join(z[:70] for z in (chain if len(chain) < 4 else [chain[0], "..", chain[-1]]))
            print("  %5.1f%% %s%s" % (100 * c[0] / n, "  " * depth, text))
            if depth < args.depth: show(c, depth + 1)
    show(root, 0)
