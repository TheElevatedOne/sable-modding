#!/usr/bin/env python3
"""smooth.py RUN_DIR...: how even the motion on screen is, from smooth.csv (probe with GLIDER_PROBE_SMOOTH=1).

For every frame while riding faster than 5 m/s: how far the bike and the camera moved, compared with what their speed in
the frames before and after says for the time this frame was on screen. 0 % = perfectly even; judder shows as a high
share of frames that are off by more than a quarter. "apart" is the same for the bike as the camera sees it, in mm."""
import csv, os, sys
import numpy as np


def rotate(q, v):       # by the inverse of q
    x, y, z, w = -q[:, 0], -q[:, 1], -q[:, 2], q[:, 3]
    u = np.stack([x, y, z], 1)
    return 2 * np.sum(u * v, 1)[:, None] * u + (w * w - np.sum(u * u, 1))[:, None] * v + 2 * w[:, None] * np.cross(u, v)


print(f"{'run':<34}{'frames':>8}{'steps/frame':>12}{'camera p50 %':>14}{'p95 %':>8}{'>25 %':>8}{'bike p50 %':>12}{'p95 %':>8}{'>25 %':>8}{'apart p50':>11}{'p95 mm':>8}")
for run in sys.argv[1:]:
    a = np.genfromtxt(os.path.join(run, "smooth.csv"), delimiter=",", skip_header=1)
    dt = a[:, 1] / 1000
    out = []
    ok = None
    for k in (2, 5):
        d = np.linalg.norm(np.diff(a[:, k:k + 3], axis=0), axis=1)
        v = d / np.maximum(dt[1:], 1e-4)
        near = (d[:-2] + d[2:]) / np.maximum(dt[1:-2] + dt[3:], 1e-4)    # speed of the neighbours
        if k == 5: moving = near > 5
        out.append(np.abs(v[1:-1] - near) / np.maximum(near, 0.1) * 100)
    still = np.mean(np.linalg.norm(np.diff(a[:, 5:8], axis=0), axis=1)[1:-1][moving] < 1e-4) if moving.any() else 0
    rel = rotate(a[:, 8:12], a[:, 5:8] - a[:, 2:5])
    jump = np.linalg.norm(rel[1:-1] - (rel[:-2] + rel[2:]) / 2, axis=1)[:len(moving)] * 1000
    row = []
    for e in out:
        e = e[moving]
        row += [np.percentile(e, 50), np.percentile(e, 95), np.mean(e > 25) * 100]
    j = jump[moving]
    print(f"{os.path.basename(run.rstrip('/'))[:33]:<34}{moving.sum():>8}{1 - still:>12.2f}{row[0]:>14.2f}{row[1]:>8.1f}{row[2]:>8.1f}{row[3]:>12.2f}{row[4]:>8.1f}{row[5]:>8.1f}{np.percentile(j, 50):>11.2f}{np.percentile(j, 95):>8.1f}")
