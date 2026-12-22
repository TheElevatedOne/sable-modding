#!/bin/bash
# run-probe.sh <label> <mod dir> [mode]: runs that mod's probe (make probe-install) with no real input.
# Modes: scarf: default (Mods page in the pause menu), title (Mods page on the title screen), dump (UI tree);
#        unmasked: default.
# Backs up the live save first and puts exactly that state back afterwards; the game is muted; Picnic's
# AutoContinueSlot is set for the run and restored; the probe is removed again; the user's workspace is restored.
# Results -> /tmp/sable-runs/<label>/ (results.txt, screenshots, dumps).
set -u
T=$(cd "$(dirname "$0")" && pwd); ROOT=$T/..
MOD=$2; MODE=${3:-default}; P=${MOD}probe
G=$HOME/.local/share/Steam/steamapps/common/Sable; C=$G/BepInEx/config; O=/tmp/sable-runs; mkdir -p $O/$1
L=$HOME/.local/share/Steam/steamapps/compatdata/757310/pfx/drive_c/users/steamuser/AppData/LocalLow/Shedworks/Sable/SaveData
B=$ROOT/.claude/save-backup-$(date +%Y%m%d-%H%M%S)-preprobe
ws=$(hyprctl activeworkspace -j | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')

pgrep -f '^[A-Z]:.*Sable\.exe$' >/dev/null && { echo "Sable is already running, not starting"; exit 1; }
cp -a $L $B && diff -rq $L $B >/dev/null || { echo "save backup failed, not running"; exit 1; }
echo "save backup: $B"
cp $C/com.elevated.picnic.cfg $O/picnic.cfg.before
grep -q '^BlockSteamAchievements = true' $C/com.elevated.picnic.cfg || { echo "achievement block is off, not running"; exit 1; }
make -s -C $ROOT/$MOD probe-install >/dev/null || { echo "probe build failed"; exit 1; }
# Mode "title" stays on the title screen: no save is loaded.
[ "$MODE" = title ] || sed -i 's/^AutoContinueSlot = .*/AutoContinueSlot = -1/' $C/com.elevated.picnic.cfg
rm -f $C/$P.*; touch $C/$P.$MODE
nohup $T/mute-sable.sh >/dev/null 2>&1 &
RESULTS=$G/BepInEx/$P/results.txt $T/run-auto.sh "$1"
cp $G/BepInEx/$P/* $O/$1/ 2>/dev/null
cp $G/BepInEx/LogOutput.log $O/$1/LogOutput.log

pkill -f 'mute-[s]able.sh'
make -s -C $ROOT/$MOD probe-uninstall >/dev/null
rm -f $C/$P.$MODE
cp $O/picnic.cfg.before $C/com.elevated.picnic.cfg
$T/restore-saves.sh $B
$T/unmute-stored.sh >/dev/null 2>&1
hyprctl dispatch "hl.dsp.focus({ workspace = \"$ws\" })" >/dev/null
echo "restored workspace $ws"
