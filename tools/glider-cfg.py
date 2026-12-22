#!/usr/bin/env python3
# glider-cfg.py <Section> <Key> <value>: set one entry of Glider's BepInEx config (adds it when missing).
import os, re, sys
p = os.path.expanduser('~/.local/share/Steam/steamapps/common/Sable/BepInEx/config/com.elevated.glider.cfg')
sec, key, val = sys.argv[1:4]
raw = open(p, newline='').read()
nl = '\r\n' if '\r\n' in raw else '\n'
lines = raw.split(nl)
cur, done, at = None, False, None
for i, l in enumerate(lines):
    m = re.match(r'\[(.+)\]$', l.strip())
    if m:
        cur = m.group(1)
        if cur == sec: at = i
    elif cur == sec and re.match(re.escape(key) + r'\s*=', l):
        lines[i] = f'{key} = {val}'; done = True
if not done:
    if at is None: lines += ['', f'[{sec}]', '', f'{key} = {val}']
    else: lines[at + 1:at + 1] = ['', f'{key} = {val}']
open(p, 'w', newline='').write(nl.join(lines))
print(f'[{sec}] {key} = {val}')
