#!/usr/bin/env python3
# gpu-sample.py <results.txt> <out.csv>: samples amdgpu_top every 250 ms (GFX busy, shader/pipe busy, VRAM/GTT
# totals, Sable's own VRAM/GTT and GFX share) tagged with the probe's current phase. Runs until killed.
import json, subprocess, sys
res, out = sys.argv[1], open(sys.argv[2], "w", buffering=1)
out.write("gfx,pipe,shaderexp,tex,color,depth,vram,gtt,sable_vram,sable_gtt,sable_gfx,phase\n")
p = subprocess.Popen(["amdgpu_top", "-J", "-s", "250"], stdout=subprocess.PIPE, text=True)
def phase():
    try: return [l for l in open(res) if l.startswith("phase")][-1].strip().replace(",", ";")
    except Exception: return ""
def val(d, *k):
    for x in k: d = (d or {}).get(x)
    return (d or {}).get("value") if isinstance(d, dict) else d
for line in p.stdout:
    try: d = json.loads(line)
    except Exception: continue
    for dev in d.get("devices", []):
        if not val(dev, "VRAM", "Total VRAM"): continue
        sv = sg = sx = 0
        for proc in (dev.get("fdinfo") or {}).values():
            if "sable" in proc.get("name", "").lower():
                u = proc.get("usage", {}).get("usage", proc.get("usage", {}))
                sv += val(u, "VRAM") or 0; sg += val(u, "GTT") or 0; sx = max(sx, val(u, "GFX") or 0)
        out.write(f'{val(dev,"gpu_activity","GFX")},{val(dev,"GRBM","Graphics Pipe")},{val(dev,"GRBM","Shader Export")},{val(dev,"GRBM","Texture Pipe")},{val(dev,"GRBM","Color Block")},{val(dev,"GRBM","Depth Block")},{val(dev,"VRAM","Total VRAM Usage")},{val(dev,"VRAM","Total GTT Usage")},{sv},{sg},{sx},{phase()}\n')
