#!/bin/bash
# run-auto.sh <label> [launch args]: probe run with no real input (Picnic AutoContinueSlot + probe phases).
# Results -> /tmp/sable-runs/probe-<label>.txt; phases with "(shot)" get a screenshot.
O=/tmp/sable-runs; mkdir -p $O
G=$HOME/.local/share/Steam/steamapps/common/Sable; L=$G/BepInEx/LogOutput.log; R=${RESULTS:-$G/BepInEx/gliderprobe/results.txt}
rm -f $R
hyprctl dispatch 'function() hl.window_rule({ name = "claude-sable-tmp", match = { class = "steam_app_757310" }, workspace = "9 silent" }) end' >/dev/null
if [ -n "${DIRECT_ENV:-}" ]; then
  # Direct Proton launch (same overrides as the Steam launch options) with extra environment, e.g. capture layers.
  hyprctl dispatch 'function() hl.window_rule({ name = "claude-sable-direct", match = { class = "^(steam_app_.*|sable\\.exe)$" }, workspace = "9 silent" }) end' >/dev/null
  ( cd $G && env STEAM_COMPAT_DATA_PATH=$HOME/.local/share/Steam/steamapps/compatdata/757310 STEAM_COMPAT_CLIENT_INSTALL_PATH=$HOME/.local/share/Steam \
      SteamAppId=757310 SteamGameId=757310 WINEDLLOVERRIDES="winhttp=n,b" MANGOHUD=1 $DIRECT_ENV \
      $HOME/games/.proton/GE-Proton11_11/proton run $G/Sable.exe > /tmp/sable-runs/direct-$1.log 2>&1 & )
else
  steam -applaunch 757310 $2 >/dev/null 2>&1 &
fi
game_win() { hyprctl clients -j | python3 -c 'import json,sys; c=[c for c in json.load(sys.stdin) if c["title"]=="Sable" or c["class"].lower().startswith("steam_app_") or c["class"].lower()=="sable.exe"]; print("%s %s" % (c[0]["address"], c[0]["workspace"]["id"]) if c else "")'; }
for i in $(seq 1 120); do sleep 1; [ -n "$(game_win)" ] && break; done
gw=$(game_win); echo "game window: $gw"
# Make sure it is on workspace 9 (direct launches may not match the rule).
[ -n "$gw" ] && [ "${gw#* }" != 9 ] && hyprctl dispatch "hl.dsp.window.move({ window = \"address:${gw% *}\", workspace = \"9\" })" >/dev/null
hyprctl dispatch 'hl.dsp.focus({ workspace = "9" })' >/dev/null   # the game only renders on a visible workspace
start=$SECONDS
while [ $((SECONDS - start)) -lt ${RUN_TIMEOUT:-900} ]; do
  # Which game windows exist (an error box is a second window): one line per change.
  wl=$(hyprctl clients -j | python3 -c 'import json,sys; print("; ".join(sorted("%s|%s|%dx%d|fs%s" % (c["class"], c["title"], c["size"][0], c["size"][1], c["fullscreen"]) for c in json.load(sys.stdin) if c["class"].lower().startswith("steam_app_") or c["title"] == "Sable")))')
  [ "$wl" != "${wl_last:-}" ] && { wl_last="$wl"; echo "$((SECONDS - start))s windows: $wl" >> $O/windows-$1.log; }
  sleep 3
  grep -q '^DONE' $R 2>/dev/null && break
  # Unattended runs: keep workspace 9 (the game) visible, Unity pauses/stops rendering otherwise.
  [ -n "${KEEP_VISIBLE:-}" ] && [ "$(hyprctl activeworkspace -j | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')" != 9 ] && hyprctl dispatch 'hl.dsp.focus({ workspace = "9" })' >/dev/null
  pgrep -f '^[A-Z]:.*Sable\.exe$' >/dev/null || break
  cur=$(grep -E '^phase ' $R 2>/dev/null | tail -1)
  if echo "$cur" | grep -q '(shot)' && [ "$cur" != "$shot" ]; then shot="$cur"; sleep 6; n=$((n+1)); grim -o DP-3 -s 0.5 $O/shot-$1-$n.png; echo "screenshot"; fi
done
grep -E 'TitleFlow: [A-Z][a-z]+ \(' $L | sed 's/^\[[^]]*\] //' | cut -c1-120
for i in $(seq 1 60); do sleep 1; pgrep -f '^[A-Z]:.*Sable\.exe$' >/dev/null || break; done
# Still open (e.g. an error box): close its windows so the next run starts a fresh game.
if pgrep -f '^[A-Z]:.*Sable\.exe$' >/dev/null; then
  for a in $(hyprctl clients -j | python3 -c 'import json,sys; [print(c["address"]) for c in json.load(sys.stdin) if c["class"]=="steam_app_757310"]'); do hyprctl dispatch "hl.dsp.window.close({ window = \"address:$a\" })" >/dev/null; done
  for i in $(seq 1 30); do sleep 1; pgrep -f '^[A-Z]:.*Sable\.exe$' >/dev/null || break; done
fi
pgrep -f '^[A-Z]:.*Sable\.exe$' >/dev/null && echo "game still running" || echo "game exited"
cp $R $O/probe-$1.txt 2>/dev/null
