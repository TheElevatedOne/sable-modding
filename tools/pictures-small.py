#!/usr/bin/env python3
"""How much the picture changes when things smaller than 1, 2, 3, 4, 6 pixels are not drawn (GLIDER_PROBE_SMALL, see
glider/tests/Probe/Pictures.cs): compares every step of a run with the first one.

    tools/pictures-small.py RUN_DIR
"""
import glob, os, re, sys
import numpy as np
from PIL import Image

STEPS = [0, 1, 2, 3, 4, 6, 0]
load = lambda p: np.asarray(Image.open(p).convert('RGB')).astype(np.int16)
for first in sorted(glob.glob(os.path.join(sys.argv[1], 'pic*-small0.png'))):
    base, a = first[:-len('-small0.png')], load(first)
    out = []
    for i, step in enumerate(STEPS[1:], 1):
        p = f'{base}-small{i}.png'
        if not os.path.exists(p): continue
        d = np.abs(a - load(p)).max(axis=2)
        out.append(f"{'same' if step == 0 else f'<{step} px'}: {int((d > 8).sum())} pixels (worst {d.max()})")
        Image.fromarray(np.clip(d * 4, 0, 255).astype(np.uint8)).save(f'{base}-smalldiff{i}.png')
    print(os.path.basename(base), '; '.join(out))
