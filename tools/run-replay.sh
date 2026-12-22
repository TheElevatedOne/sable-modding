#!/bin/bash
# run-replay.sh <label>: GliderProbe rides the bike along the recorded route (virtual pad, tools/vpad.py) and
# traces every hitch frame. No real input needed.
# Backs up the live save first and puts exactly that state back afterwards; the game is muted; Picnic's
# AutoContinueSlot is set for the run and restored; the probe is removed again; the user's workspace is restored.
# Results -> /tmp/sable-runs/probe-<label>.txt and hitches-<label>.txt
set -u
T=$(cd "$(dirname "$0")" && pwd); ROOT=$T/..
G=$HOME/.local/share/Steam/steamapps/common/Sable; C=$G/BepInEx/config; O=/tmp/sable-runs; mkdir -p $O
L=$HOME/.local/share/Steam/steamapps/compatdata/757310/pfx/drive_c/users/steamuser/AppData/LocalLow/Shedworks/Sable/SaveData
B=$ROOT/.claude/save-backup-$(date +%Y%m%d-%H%M)-prereplay
ws=$(hyprctl activeworkspace -j | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')

pgrep -f '^[A-Z]:.*Sable\.exe$' >/dev/null && { echo "Sable is already running, not starting"; exit 1; }
cp -a $L $B && diff -rq $L $B >/dev/null || { echo "save backup failed, not running"; exit 1; }
echo "save backup: $B"
cp $C/com.elevated.picnic.cfg $O/picnic.cfg.before
sed -i 's/^AutoContinueSlot = .*/AutoContinueSlot = -1/' $C/com.elevated.picnic.cfg
grep -q '^BlockSteamAchievements = true' $C/com.elevated.picnic.cfg || { echo "achievement block is off, not running"; cp $O/picnic.cfg.before $C/com.elevated.picnic.cfg; exit 1; }
MODE=${2:-inputreplay}; touch $C/gliderprobe.$MODE
make -s -C $ROOT/glider probe-install >/dev/null || { echo "probe build failed"; exit 1; }
nohup $T/mute-sable.sh >/dev/null 2>&1 &
VP=
if [ "$MODE" = inputreplay ] || [ "$MODE" = replay ]; then
  python3 -I $T/vpad.py > $O/vpad-$1.log 2>&1 & VP=$!
  sleep 1; kill -0 $VP 2>/dev/null || { echo "virtual pad failed:"; tail -3 $O/vpad-$1.log; }
fi

python3 -I $T/gpu-sample.py $G/BepInEx/gliderprobe/results.txt $O/gpu-$1.csv & GS=$!
if [ "${CAPTURE:-}" = rd ]; then
  # Direct Proton launch (run-auto.sh DIRECT_ENV): RenderDoc layer only in this game process tree.
  export DIRECT_ENV="ENABLE_VULKAN_RENDERDOC_CAPTURE=1 GLIDER_PROBE_MODE=$MODE"
  hyprctl dispatch 'function() hl.window_rule({ name = "claude-qrenderdoc", match = { class = "^(qrenderdoc|QRenderDoc)$" }, workspace = "9 silent" }) end' >/dev/null
  rm -f $O/rd-capture.txt
  ( R=$G/BepInEx/gliderprobe/results.txt
    for i in $(seq 1 600); do sleep 1; grep -qE '^phase [0-9]+: census A' $R 2>/dev/null && break; done
    sleep 3; GAME_PID=$(pgrep -f '^[A-Z]:.*Sable\.exe$' | head -1) QRD_HOME=/tmp/claude-1000/qrd-home $T/qrd.sh $T/rd-trigger.py 120 ) &
elif [ "$MODE" = census ]; then
  ( R=$G/BepInEx/gliderprobe/results.txt
    for i in $(seq 1 600); do sleep 1; grep -qE 'census B .* r0' $R 2>/dev/null && break; done
    P=$(pgrep -f '^[A-Z]:.*Sable\.exe$' | head -1); [ -n "$P" ] && perf record -q -F 1999 -p $P -o $O/perf-$1.data -- sleep 30 >/dev/null 2>&1 ) &
fi
$T/run-auto.sh "$1"
kill $GS 2>/dev/null; pkill -f "amdgpu_top -J -s 250"
cp $G/BepInEx/gliderprobe/*.csv $G/BepInEx/gliderprobe/*.txt $G/BepInEx/gliderprobe/*.sym $O/ 2>/dev/null

pkill -f 'mute-[s]able.sh'
rm -f $HOME/.local/share/vulkan/implicit_layer.d/claude-renderdoc-sable.json
[ -n "$VP" ] && kill $VP 2>/dev/null
make -s -C $ROOT/glider probe-uninstall >/dev/null
rm -f $C/gliderprobe.$MODE
cp $O/picnic.cfg.before $C/com.elevated.picnic.cfg
$T/restore-saves.sh $B
$T/unmute-stored.sh >/dev/null 2>&1
hyprctl dispatch "hl.dsp.focus({ workspace = \"$ws\" })" >/dev/null
echo "restored workspace $ws"
