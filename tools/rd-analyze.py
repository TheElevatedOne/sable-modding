# Run inside qrenderdoc: RD_CAPTURE=<file.rdc> QT_QPA_PLATFORM=offscreen qrenderdoc --python rd-analyze.py
# Replays the capture, times every action on the GPU and groups consecutive actions by render target set into
# passes. Writes /tmp/sable-runs/rd-passes.txt.
import os, collections
import renderdoc as rd
path = os.environ["RD_CAPTURE"]; out = open("/tmp/sable-runs/rd-passes.txt", "w")
def p(s): out.write(s + "\n"); out.flush()
cap = rd.OpenCaptureFile()
if cap.OpenFile(path, "", None) != rd.ResultCode.Succeeded: p("open failed"); os._exit(1)
status, ctrl = cap.OpenCapture(rd.ReplayOptions(), None)
if status != rd.ResultCode.Succeeded: p("replay failed %s" % status); os._exit(1)
tex = {t.resourceId: t for t in ctrl.GetTextures()}
def desc(rid):
    t = tex.get(rid)
    return "%dx%d %s" % (t.width, t.height, t.format.Name()) if t else "-"
dur = {}
try:
    for r in ctrl.FetchCounters([rd.GPUCounter.EventGPUDuration]): dur[r.eventId] = r.value.d
except Exception as e: p("counters failed: %s" % e)
acts = []
def walk(a):
    for x in a:
        if x.children: walk(x.children)
        else: acts.append(x)
walk(ctrl.GetRootActions())
passes = []; cur = None
for a in acts:
    outs = tuple(o for o in a.outputs if o != rd.ResourceId.Null())
    key = (outs, a.depthOut)
    kind = "draw" if a.flags & rd.ActionFlags.Drawcall else "dispatch" if a.flags & rd.ActionFlags.Dispatch else "clear" if a.flags & rd.ActionFlags.Clear else "copy" if a.flags & (rd.ActionFlags.Copy | rd.ActionFlags.Resolve) else "other"
    if kind == "dispatch": key = ("dispatch",)
    if cur is None or cur["key"] != key:
        cur = {"key": key, "first": a.eventId, "n": collections.Counter(), "ms": 0.0, "tris": 0,
               "desc": "compute" if key == ("dispatch",) else " + ".join(desc(o) for o in outs) + (" | depth " + desc(a.depthOut) if a.depthOut != rd.ResourceId.Null() else "")}
        passes.append(cur)
    cur["n"][kind] += 1; cur["ms"] += dur.get(a.eventId, 0) * 1000
    if kind == "draw": cur["tris"] += a.numIndices * max(1, a.numInstances) // 3
total = sum(x["ms"] for x in passes)
p("actions %d, passes %d, GPU total %.2f ms, draws %d, dispatches %d" % (len(acts), len(passes), total, sum(x["n"]["draw"] for x in passes), sum(x["n"]["dispatch"] for x in passes)))
for i, x in enumerate(passes):
    if x["ms"] < 0.02 and x["n"]["draw"] < 5: continue
    p("%3d ev%-6d %6.3f ms %4d draws %3d disp %8d tris  %s" % (i, x["first"], x["ms"], x["n"]["draw"], x["n"]["dispatch"], x["tris"], x["desc"]))
os._exit(0)
