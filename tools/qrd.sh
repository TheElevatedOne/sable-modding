#!/bin/bash
# qrd.sh <script.py> [timeout s]: runs a qrenderdoc python script in a throwaway profile (scratch HOME/XDG dirs,
# window on workspace 9 silent), dismissing the first-run "Analytics" dialog with Escape (= no analytics).
S=${QRD_HOME:-/tmp/qrd-home}; mkdir -p $S/.local/share $S/.config
hyprctl dispatch 'function() hl.window_rule({ name = "claude-qrenderdoc", match = { class = "^(qrenderdoc|QRenderDoc)$" }, workspace = "9 silent" }) end' >/dev/null
HOME=$S XDG_DATA_HOME=$S/.local/share XDG_CONFIG_HOME=$S/.config QT_QPA_PLATFORM=xcb timeout ${2:-300} qrenderdoc --python "$1" >/dev/null 2>&1 &
P=$!
for i in $(seq 1 40); do
  W=$(xdotool search --name '^Analytics$' 2>/dev/null | head -1)
  [ -n "$W" ] && { xdotool key --window $W Escape; break; }
  kill -0 $P 2>/dev/null || break; sleep 0.5
done
wait $P
