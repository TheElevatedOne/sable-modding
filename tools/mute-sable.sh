#!/bin/bash
# Mutes every audio stream of Sable while the game runs; exits 60 s after the game is gone.
seen=0; gone=0
while true; do
  if pgrep -f '^[A-Z]:.*Sable\.exe$' >/dev/null; then seen=1; gone=0; elif [ $seen = 1 ]; then gone=$((gone+1)); [ $gone -gt 600 ] && exit 0; fi
  for id in $(pactl -f json list sink-inputs 2>/dev/null | python3 -c 'import json,sys; [print(s["index"]) for s in json.load(sys.stdin) if s["properties"].get("application.name")=="Sable.exe" and not s["mute"]]' 2>/dev/null); do pactl set-sink-input-mute $id 1; done
  sleep 0.1
done
