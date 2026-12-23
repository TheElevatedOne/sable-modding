#!/usr/bin/env bash
# Test rig. Runs a private copy of Sable with the freshly built mods, without touching the installed game, its
# config, the real Proton prefix, the real saves, Steam or the desktop: the game gets its own directory (a reflink
# copy), its own prefix with a copy of the saves and settings, no sound device, a scripted controller only it can
# see (tools/fakepad) and an offscreen gamescope.
#
#   tools/rig.sh run    [options]      start, wait until the probe is done, stop, collect the results
#   tools/rig.sh build  [options]      only build the mods, for later runs with --built (also while a run is active)
#   tools/rig.sh start  [options]      only start
#   tools/rig.sh wait   [SECONDS]      until the probe writes DONE, the game is gone or SECONDS (900) are over
#   tools/rig.sh stop                  stop the game and collect the results under .rig/runs/<time>-<label>/
#   tools/rig.sh pad "lx ly rx ry lt rt buttons"   one controller packet (needs --pad)
#   tools/rig.sh x ARGS...             xdotool on the rig's own X display (keyboard, mouse)
#   tools/rig.sh shot FILE.png         screenshot of the game
#   tools/rig.sh perf SECONDS [NAME]   Linux perf profile of the running game -> .rig/out/perf-NAME.data
#   tools/rig.sh status | pid | setup [--refresh]
#
# Options:
#   --slow            a weaker PC: four CPU cores (the game sees no others), 4 GB of video memory, 1600x900
#   --cores LIST      other cores for --slow (comma separated)
#   --vram MB         other video memory size
#   --size WxH        resolution (default 1920x1080)
#   --alongside       start even if another game is running (for tests that measure nothing)
#   --hz N            refresh rate of the screen the game sees (default 144, 60 with --slow)
#   --mods "a b"      mods to install (default: picnic glider scarf unmasked)
#   --probe NAME      also install that mod's probe (glider, scarf, unmasked) or the picnic test driver
#   --mode NAME       mode flag of the probe (config/<name>probe.<mode>)
#   --slot N          save slot loaded from the title screen (default -1 = latest, -2 = stay on the title)
#   --save DIR        use the SaveData in DIR instead of the snapshot
#   --set MOD:Section.Key=Value    config entry of a mod (com.elevated.<mod>.cfg); can be repeated
#   --game KEY=VALUE  entry of the game's own settings file; can be repeated
#   --boot KEY=VALUE  entry of the rig's boot.config; can be repeated
#   --env K=V         environment variable for the game; can be repeated
#   --args "..."      command line arguments for the game
#   --file SRC        copy a file into BepInEx/config; can be repeated
#   --pad             connect the scripted controller
#   --window          a window on workspace 9 instead of the offscreen gamescope
#   --built           use what "build" made (or the last run with the same mods) instead of building again
#   --sample A:N      A seconds into the drive (or the first phase) record every thread's CPU use for N seconds
#   --perf A:N        the same with a perf profile
#   --label NAME, --seconds N (time limit)
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/.." && pwd)
RIG=${SABLE_RIG:-$ROOT/.rig}
STEAM=$HOME/.local/share/Steam
GAME=${GAME_DIR:-$STEAM/steamapps/common/Sable}
REAL_PREFIX=${SABLE_PREFIX:-$STEAM/steamapps/compatdata/757310/pfx}
PROTON=${SABLE_PROTON:-$STEAM/compatibilitytools.d/GE-Proton11_11}
DATA=drive_c/users/steamuser/AppData/LocalLow/Shedworks/Sable
WORKSPACE=${SABLE_WORKSPACE:-9}
B=$RIG/game/BepInEx
OUT=$RIG/out

die() { echo "rig: $*" >&2; exit 1; }

setup() {
    mkdir -p "$RIG" "$OUT"
    if [ "${1:-}" = --refresh ] || ! cmp -s "$GAME/GameAssembly.dll" "$RIG/game/GameAssembly.dll"; then
        echo "copying the game"
        rm -rf "${RIG:?}/game"
        mkdir -p "$RIG/game"
        # Reflinks: the copy takes no space, and nothing written in the rig reaches the installed game.
        local f
        for f in "$GAME"/* "$GAME"/.doorstop_version; do
            [ "$(basename "$f")" = BepInEx ] || cp -a --reflink=auto "$f" "$RIG/game/"
        done
        mkdir -p "$B"
        cp -a --reflink=auto "$GAME/BepInEx/core" "$GAME/BepInEx/interop" "$GAME/BepInEx/unity-libs" "$B/"
        [ -d "$GAME/BepInEx/patchers" ] && cp -a --reflink=auto "$GAME/BepInEx/patchers" "$B/"
        cp "$RIG/game/Sable_Data/boot.config" "$RIG/boot.config.orig"
    fi
    if [ "${1:-}" = --refresh ] || [ ! -d "$RIG/snapshot" ]; then
        rm -rf "${RIG:?}/snapshot"
        cp -a "$REAL_PREFIX/$DATA/SaveData" "$RIG/snapshot"
    fi
    make -s -C "$ROOT/tools/fakepad"
}

# Wine without the services that give it the computer's own controllers and HID devices.
prepare_prefix() {
    [ -f "$RIG/pfx/ready" ] && return
    echo "creating the prefix"
    mkdir -p "$RIG/pfx"
    export WINEPREFIX=$RIG/pfx GAMEID=0 STORE=none PROTONPATH=$PROTON UMU_RUNTIME_UPDATE=0 SteamAppId=0 SteamGameId=0
    umu-run reg add 'HKLM\System\CurrentControlSet\Services\winebus' /v Start /t REG_DWORD /d 4 /f > "$RIG/prefix.log" 2>&1
    WINEPREFIX=$RIG/pfx "$PROTON/files/bin/wineserver" -k 2>/dev/null || true
    sleep 2
    touch "$RIG/pfx/ready"
}

# prepare_save DIR WIDTH HEIGHT [KEY=VALUE...]: the saves are put back before every run.
prepare_save() {
    local from=$1 width=$2 height=$3; shift 3
    rm -rf "${RIG:?}/pfx/$DATA"
    mkdir -p "$RIG/pfx/$DATA"
    cp -a "$from" "$RIG/pfx/$DATA/SaveData"
    python3 -I - "$RIG/pfx/$DATA/SaveData/SettingsManager" "$width" "$height" "$@" <<'EOF'
import re, sys
path, width, height, *sets = sys.argv[1:]
text = open(path, newline="").read()
def put(key, value):
    global text
    text, n = re.subn(r'("%s"\s*:\s*)[^,\r\n{]+' % re.escape(key), lambda m: m.group(1) + value, text, count=1)
    if not n: sys.exit("rig: no setting " + key)
put("x", width); put("y", height)
for s in sets: put(*s.split("=", 1))
open(path, "w", newline="").write(text)
EOF
}

# set_config MOD:Section.Key=Value (BepInEx reads the entry when the mod binds it and adds the comments itself).
set_config() {
    python3 -I - "$B/config" "$1" <<'EOF'
import os, re, sys
folder, spec = sys.argv[1:]
mod, rest = spec.split(":", 1); name, value = rest.split("=", 1); section, key = name.split(".", 1)
path = os.path.join(folder, "com.elevated.%s.cfg" % mod)
lines = open(path).read().splitlines() if os.path.exists(path) else []
head = "[%s]" % section
if head not in lines: lines += [head, ""]
at = lines.index(head) + 1
for i in range(at, len(lines)):
    if lines[i].startswith("["): break
    if re.match(re.escape(key) + r"\s*=", lines[i]): del lines[i]; break
lines.insert(at, "%s = %s" % (key, value))
open(path, "w").write("\n".join(lines) + "\n")
EOF
}

# The game process of this rig (not one the user may be playing).
game_pid() {
    local p
    for p in $(pgrep -f '^[A-Z]:.*Sable\.exe' || true); do
        # (No pipe: with pipefail a grep that is done early makes it fail now and then.)
        if grep -qz "^WINEPREFIX=$RIG/pfx" "/proc/$p/environ" 2>/dev/null; then echo "$p"; return 0; fi
    done
    return 1
}

# build_mods: builds the caller's $mods and $probe into .rig/builds/<names>, a plugins directory. Never touches the
# rig's game, which may be running.
build_mods() {
    local stage=$RIG/stage m
    # (SABLE_BUILDS: a batch of runs keeps its own builds, see drives.sh.)
    store="${SABLE_BUILDS:-$RIG/builds}/$(echo "$mods $probe" | tr -s ' ' '_')"
    [ -n "$built" ] && [ -d "$store" ] && return 0
    mkdir -p "$stage/BepInEx" "$(dirname "$store")"
    ln -sfn "$B/core" "$stage/BepInEx/core"; ln -sfn "$B/interop" "$stage/BepInEx/interop"
    rm -rf "${stage:?}/BepInEx/plugins"; mkdir -p "$stage/BepInEx/plugins"
    for m in $mods; do make -s -C "$ROOT/$m" install GAME_DIR="$stage" > "$OUT/build-$m.log" 2>&1 || { grep -m15 'error' "$OUT/build-$m.log"; die "$m does not build"; }; done
    case $probe in
        '') ;;
        picnic) make -s -C "$ROOT/picnic" test-install GAME_DIR="$stage" > "$OUT/build-probe.log" 2>&1 || { grep -m15 'error' "$OUT/build-probe.log"; die "the test driver does not build"; } ;;
        *) make -s -C "$ROOT/$probe" probe-install GAME_DIR="$stage" > "$OUT/build-probe.log" 2>&1 || { grep -m15 'error' "$OUT/build-probe.log"; die "the probe does not build"; } ;;
    esac
    # Lets the game start without Steam.
    dotnet build "$ROOT/tools/rigmod/RigHelper.csproj" -c Release -p:GameDir="$stage" > "$OUT/build-rig.log" 2>&1 || { tail -15 "$OUT/build-rig.log"; die "the rig helper does not build"; }
    cp "$ROOT/tools/rigmod/bin/Release/RigHelper.dll" "$stage/BepInEx/plugins/"
    rm -rf "${store:?}"; mv "$stage/BepInEx/plugins" "$store"
}

start() {
    local slow= cores=0,1,2,3 vram= width=1920 height=1080 mods="picnic glider scarf unmasked" probe= mode= slot=-1
    local save= label=run seconds=900 pad= window= built= sized= sample= perf= refresh=144 args= alongside=
    local -a sets=() game=() env=() boot=() files=()
    while [ $# -gt 0 ]; do
        case $1 in
            --slow) slow=1 ;;
            --cores) cores=$2; slow=1; shift ;;
            --vram) vram=$2; shift ;;
            --size) width=${2%x*}; height=${2#*x}; sized=1; shift ;;
            --mods) mods=$2; shift ;;
            --probe) probe=$2; shift ;;
            --mode) mode=$2; shift ;;
            --slot) slot=$2; shift ;;
            --save) save=$2; shift ;;
            --set) sets+=("$2"); shift ;;
            --game) game+=("$2"); shift ;;
            --boot) boot+=("$2"); shift ;;
            --env) env+=("$2"); shift ;;
            --file) files+=("$2"); shift ;;
            --pad) pad=1 ;;
            --hz) refresh=$2; shift ;;
            --window) window=1 ;;
            --built) built=1 ;;
            --alongside) alongside=1 ;;
            --args) args=$2; shift ;;
            --label) label=$2; shift ;;
            --seconds) seconds=$2; shift ;;
            --sample) sample=$2; shift ;;
            --perf) perf=$2; shift ;;
            *) die "unknown option $1" ;;
        esac
        shift
    done
    [ -n "$only_build" ] && { build_mods; return 0; }
    [ -f "$RIG/run.pid" ] && die "a run is active; tools/rig.sh stop"
    [ -z "$alongside" ] && { pgrep 'Solar-Win64' || pgrep -f '^[A-Z]:.*Sable\.exe'; } >/dev/null && die "a game is running, it would disturb the measurements"
    [ -n "$slow" ] && [ -z "$sized" ] && { width=1600; height=900; }
    [ -n "$slow" ] && [ "$refresh" = 144 ] && refresh=60
    [ -n "$slow" ] && [ -z "$vram" ] && vram=4096
    [ "$mode" = inputreplay ] && pad=1

    setup
    local store=
    build_mods
    rm -rf "${B:?}/plugins"; cp -a "$store" "$B/plugins"
    rm -rf "${B:?}/config" "$B"/*probe "$B"/picnictest "$B"/picnicframelog "$B/LogOutput.log" "$B/ErrorLog.log"
    mkdir -p "$B/config"
    cp "$GAME/BepInEx/config/BepInEx.cfg" "$B/config/"
    python3 -I - "$B/config/BepInEx.cfg" <<'EOF'
import re, sys
t = open(sys.argv[1]).read()
t = re.sub(r"(\[Logging\.Console\].*?\nEnabled = )\w+", r"\1false", t, flags=re.S)
t = re.sub(r"(\nInstantFlushing = )\w+", r"\1true", t)
t = re.sub(r"(\[Logging\.Disk\].*?\nLogLevels = )[^\n]*", r"\1All", t, flags=re.S)
open(sys.argv[1], "w").write(t)
EOF
    # No run may reach the Steam account. (Steam isn't there either: SteamAppId=0.)
    set_config picnic:Safety.BlockSteamAchievements=true
    set_config picnic:Debug.AutoContinueSlot=$slot
    local s
    for s in "${sets[@]}"; do set_config "$s"; done
    for s in "${files[@]}"; do cp "$s" "$B/config/"; done
    [ -n "$mode" ] && touch "$B/config/${probe}probe.$mode"
    cp "$RIG/boot.config.orig" "$RIG/game/Sable_Data/boot.config"
    for s in "${boot[@]}"; do
        sed -i "/^${s%%=*}=/d" "$RIG/game/Sable_Data/boot.config"
        printf '%s\n' "$s" >> "$RIG/game/Sable_Data/boot.config"
    done
    for s in xinput1_3 xinput1_4 xinput9_1_0; do cp "$ROOT/tools/fakepad/fakepad.dll" "$RIG/game/$s.dll"; done
    prepare_prefix
    prepare_save "${save:-$RIG/snapshot}" "$width" "$height" "${game[@]}"
    rm -f "$OUT"/display "$RIG/sound-guard.txt"

    {
        echo '#!/usr/bin/env bash'
        echo "export WINEPREFIX='$RIG/pfx' GAMEID=0 STORE=none PROTONPATH='$PROTON' UMU_RUNTIME_UPDATE=0"
        # No Steam: the test must not show the account in the game or earn achievements.
        echo "export SteamAppId=0 SteamGameId=0"
        # No sound driver, so the game has no sound device at all. (A silent sink isn't enough: programs like
        # EasyEffects move every stream to their own sink.)
        echo "export WINEDLLOVERRIDES='winhttp=n,b;xinput1_3,xinput1_4,xinput9_1_0=n;winepulse.drv,winealsa.drv,wineoss.drv=d'"
        echo "export FAKEPAD=${pad:-0}"
        if [ -n "$vram" ]; then
            echo "dxgi.maxDeviceMemory = $vram" > "$RIG/dxvk.conf"
            echo "export DXVK_CONFIG_FILE='$RIG/dxvk.conf'"
        fi
        local pair
        for pair in "${env[@]}"; do echo "export ${pair%%=*}='${pair#*=}'"; done
        echo "echo \"\${DISPLAY:-} \${GAMESCOPE_WAYLAND_DISPLAY:-}\" > '$OUT/display'"
        echo "cd '$RIG/game'"
        # Four cores as far as the game can tell, too: it starts a worker thread per core.
        [ -n "$slow" ] && echo "export WINE_CPU_TOPOLOGY='$(echo "$cores" | tr ',' '\n' | wc -l):$cores'"
        echo "exec ${slow:+taskset -c $cores }umu-run '$RIG/game/Sable.exe' $args"
    } > "$RIG/launch.sh"
    chmod +x "$RIG/launch.sh"

    printf 'label=%s\nslow=%s\nstarted=%s\nlimit=%s\nprobe=%s\n' "$label" "${slow:-0}" "$(date +%Y%m%d-%H%M%S)" "$seconds" "$probe" > "$RIG/run.info"
    if [ -n "$window" ]; then
        hyprctl dispatch "hl.dsp.exec_cmd(\"$RIG/launch.sh\", { workspace = \"$WORKSPACE silent\" })" >/dev/null
        echo window > "$RIG/run.pid"
    else
        setsid gamescope --backend headless -W "$width" -H "$height" -w "$width" -h "$height" -r "$refresh" -- \
            "$RIG/launch.sh" > "$OUT/gamescope.log" 2>&1 &
        echo $! > "$RIG/run.pid"
    fi
    guard_sound > /dev/null 2>&1 &
    hands > "$OUT/hands.log" 2>&1 &
    [ -n "$sample" ] && { at_drive "${sample%:*}" && python3 -I "$ROOT/tools/threads.py" "$(game_pid)" "${sample#*:}" "$OUT/threads.txt"; } > /dev/null 2>&1 &
    [ -n "$perf" ] && { at_drive "${perf%:*}" && record_perf "${perf#*:}" run; } > /dev/null 2>&1 &
    return 0
}

# hands: real keyboard and mouse input for probes: runs xdotool for every line "@x ARGS" they write to their results.
hands() {
    local r line
    r=$(results)
    while [ -f "$RIG/run.pid" ] && [ ! -f "$r" ]; do sleep 0.5; done
    [ -f "$r" ] || return 0
    tail -n +1 -F --pid="$(game_pid || echo 1)" "$r" 2>/dev/null | while read -r line; do
        line=${line%$'\r'}      # (the probe writes Windows line ends; xdotool would type them)
        case $line in "@x "*) eval "DISPLAY='$(display 1)' xdotool ${line#@x }" ;; esac
    done
}

# at_drive SECONDS: returns SECONDS after the probe started its drive or first phase.
at_drive() {
    local r i
    r=$(results)
    for i in $(seq 1 300); do
        sleep 1
        [ -f "$RIG/run.pid" ] || return 1
        grep -qE '^(input replay starts|phase 0)' "$r" 2>/dev/null && { sleep "$1"; return 0; }
    done
    return 1
}

record_perf() {
    local p
    p=$(game_pid) || die "the game is not running"
    # With a copy of the stack in every sample, for the call trees of tools/perf-tree.py.
    # The clock is the one the game's own timer uses, so that samples can be matched to frames.
    perf record -q -e cycles:u --clockid monotonic_raw --user-callchains -F 499 --call-graph dwarf,16384 -p "$p" -o "$OUT/perf-$2.data" -- sleep "$1" > /dev/null 2>&1
}

# Stops the run if the game makes sound after all: the tests run while the computer is in use.
guard_sound() {
    local i p
    command -v pactl > /dev/null || return 0
    for i in $(seq 1 90); do
        sleep 2
        [ -f "$RIG/run.pid" ] || return 0
        for p in $(pactl -f json list sink-inputs 2>/dev/null | python3 -I -c '
import json, sys
for s in json.load(sys.stdin):
    p = s.get("properties", {})
    if "Sable" in p.get("application.name", ""): print(p.get("application.process.id", 0))' 2>/dev/null); do
            if grep -qz "^WINEPREFIX=$RIG/pfx" "/proc/$p/environ" 2>/dev/null; then
                echo "the game has a sound stream, run stopped" > "$RIG/sound-guard.txt"
                stop
                return 1
            fi
        done
    done
}

results() {
    local probe
    probe=$(sed -n 's/^probe=//p' "$RIG/run.info" 2>/dev/null)
    case $probe in picnic) echo "$B/picnictest/results.txt" ;; *) echo "$B/${probe:-none}probe/results.txt" ;; esac
}

wait_done() {
    local limit=${1:-900} r i seen=
    r=$(results)
    for ((i = 0; i < limit; i += 2)); do
        sleep 2
        [ -f "$RIG/run.pid" ] || { echo "stopped"; return; }
        if game_pid > /dev/null; then seen=1; elif [ -n "$seen" ]; then echo "game exited"; return; elif [ $i -gt 120 ]; then echo "the game did not start"; return; fi
        grep -q '^DONE' "$r" 2>/dev/null && { echo "probe done"; return; }
        grep -q 'TitleFlow: Failed' "$B/LogOutput.log" 2>/dev/null && { echo "the title screen never came"; return; }
    done
    echo "time limit"
}

stop() {
    local pid out label started
    # Only this prefix's processes.
    WINEPREFIX=$RIG/pfx "$PROTON/files/bin/wineserver" -k 2>/dev/null || true
    pid=$(cat "$RIG/run.pid" 2>/dev/null || true)
    if [ -n "$pid" ] && [ "$pid" != window ]; then
        sleep 2
        kill -- "-$pid" 2>/dev/null || kill "$pid" 2>/dev/null || true
    fi
    rm -f "$RIG/run.pid"
    [ -f "$RIG/run.info" ] || return 0
    label=$(sed -n 's/^label=//p' "$RIG/run.info"); started=$(sed -n 's/^started=//p' "$RIG/run.info")
    out=$RIG/runs/$started-$label
    mkdir -p "$out"
    mv "$OUT"/*.png "$OUT"/perf-*.data "$OUT"/gpu*.csv "$OUT"/threads.txt "$out/" 2>/dev/null || true
    cp "$OUT/gamescope.log" "$B/LogOutput.log" "$B/ErrorLog.log" "$RIG/pfx/$DATA/Player.log" "$RIG/run.info" "$out/" 2>/dev/null || true
    cp -r "$B"/*probe/. "$out/" 2>/dev/null || true
    cp -r "$B"/picnictest/. "$B"/picnicframelog/. "$out/" 2>/dev/null || true
    cp "$B"/config/com.elevated.*.cfg "$out/" 2>/dev/null || true
    [ -f "$RIG/sound-guard.txt" ] && cat "$RIG/sound-guard.txt"
    rm -f "$RIG/run.info"
    ln -sfn "$out" "$RIG/last"
    echo "$out"
}

display() { cut -d' ' -f"$1" "$OUT/display" 2>/dev/null; }

# (A function, so that bash has read the whole file before it starts: it can be edited while a run is active.)
main() {
    local only_build=
    case ${1:-} in
        setup) shift; setup "$@"; prepare_prefix ;;
        start) shift; start "$@" ;;
        build) shift; only_build=1; start "$@" ;;
        wait) wait_done "${2:-}" ;;
        stop) stop ;;
        run)
            shift
            start "$@"
            wait_done "$(sed -n 's/^limit=//p' "$RIG/run.info")"
            stop ;;
        pad) printf '%s' "$2" > /dev/udp/127.0.0.1/47777 ;;
        x) shift; DISPLAY=$(display 1) xdotool "$@" ;;
        shot) GAMESCOPE_WAYLAND_DISPLAY=$(display 2) gamescopectl screenshot "$(realpath -m "$2")" >/dev/null ;;
        perf) record_perf "$2" "${3:-run}" ;;
        pid) game_pid ;;
        status) cat "$RIG/run.info" 2>/dev/null || echo "no run"; game_pid || true; tail -n 3 "$B/LogOutput.log" 2>/dev/null || true ;;
        *) sed -n '2,43p' "$0" ;;
    esac
}
main "$@"; exit
