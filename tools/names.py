#!/usr/bin/env python3
"""names.py: turns Il2CppDumper's script.json (.tools/dump) into the name lists the other tools use:
.claude/sym/script.names (addresses of classes, methods and strings in the data section, for Ghidra) and
.claude/sym/gameassembly.full.sym (every compiled method, the shared generic ones included)."""
import json, os, re, struct
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SYM = os.path.join(ROOT, ".claude/sym")
d = json.load(open(os.path.join(ROOT, ".tools/dump/script.json"), encoding="utf-8"))
with open(os.path.join(SYM, "script.names"), "w") as f:
    for m in d["ScriptMetadata"]: f.write("%x %s\n" % (m["Address"], m["Name"].replace(" ", "")))
    for m in d["ScriptMetadataMethod"]: f.write("%x %s\n" % (m["Address"], "M_" + m["Name"].replace(" ", "")))
    for s in d["ScriptString"]: f.write("%x str_%s\n" % (s["Address"], re.sub(r"[^A-Za-z0-9_]+", "_", s["Value"])[:60]))
names = {}
for line in open(os.path.join(SYM, "gameassembly.sym")):
    a, _, n = line.rstrip("\n").partition(" ")
    names.setdefault(int(a, 16), n)
for m in d["ScriptMethod"]:
    names.setdefault(m["Address"], m["Name"].replace("$$", "::"))
# The runtime's own functions that the DLL exports.
p = open(os.path.expanduser("~/.local/share/Steam/steamapps/common/Sable/GameAssembly.dll"), "rb").read()
pe = struct.unpack_from("<I", p, 0x3c)[0]; n = struct.unpack_from("<H", p, pe + 6)[0]; opt = pe + 24; sec = opt + struct.unpack_from("<H", p, pe + 20)[0]
S = [struct.unpack_from("<IIII", p, sec + 40 * i + 8) for i in range(n)]
off = lambda r: next(rp + r - va for vs, va, rs, rp in S if va <= r < va + max(vs, rs))
e = off(struct.unpack_from("<I", p, opt + 112)[0])
cnt, fa, na, oa = struct.unpack_from("<I", p, e + 24)[0], *struct.unpack_from("<III", p, e + 28)
for i in range(cnt):
    q = off(struct.unpack_from("<I", p, off(na) + 4 * i)[0])
    o = struct.unpack_from("<H", p, off(oa) + 2 * i)[0]
    names.setdefault(struct.unpack_from("<I", p, off(fa) + 4 * o)[0], p[q:p.index(b"\0", q)].decode())
with open(os.path.join(SYM, "gameassembly.full.sym"), "w") as f:
    for a in sorted(names): f.write("%x %s\n" % (a, names[a]))
print(len(names), "methods,", len(d["ScriptMetadata"]), "classes and fields,", len(d["ScriptString"]), "strings")
