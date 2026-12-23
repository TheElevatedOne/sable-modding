#!/usr/bin/env python3
"""Compares the picture sets of a run (see glider/tests/Probe/Pictures.cs): how much differs between two pictures with
the fixes on (what moves by itself) and between on and off. Writes difference images next to the pictures.

    tools/pictures.py RUN_DIR
"""
import glob, os, sys
import numpy as np
from PIL import Image

def load(p): return np.asarray(Image.open(p).convert('RGB')).astype(np.int16)

run = sys.argv[1]
print(f"{'picture':<14}{'itself %':>10}{'fixes %':>10}{'worst':>7}{'proof %':>10}   (share of pixels that differ by more than 8 of 255)")
for on1 in sorted(glob.glob(os.path.join(run, 'pic*-on1.png'))):
    base = on1[:-len('-on1.png')]
    a, b, c = load(on1), load(base + '-on2.png'), load(base + '-off.png')
    own, fix = np.abs(a - b).max(axis=2), np.abs(b - c).max(axis=2)
    # The proof picture leaves things out: if it shows no difference either, the pictures are all the same old frame.
    proof = base + '-proof.png'
    p = (np.abs(c - load(proof)).max(axis=2) > 8).mean() * 100 if os.path.exists(proof) else float('nan')
    print(f"{os.path.basename(base):<14}{(own > 8).mean() * 100:>10.3f}{(fix > 8).mean() * 100:>10.3f}{fix.max():>7}{p:>10.1f}")
    Image.fromarray(np.clip(fix * 4, 0, 255).astype(np.uint8)).save(base + '-diff.png')
