#!/bin/bash
# restore-saves.sh <backup-dir>: copies the given backup over the live SaveData (no default: pass the backup you mean).
[ -n "$1" ] && [ -d "$1" ] || { echo "usage: restore-saves.sh <backup-dir>"; exit 1; }
L=$HOME/.local/share/Steam/steamapps/compatdata/757310/pfx/drive_c/users/steamuser/AppData/LocalLow/Shedworks/Sable/SaveData
cp -a "$1"/. $L/ && touch $L/* && diff -rq "$1" $L && echo "live save = $1"
