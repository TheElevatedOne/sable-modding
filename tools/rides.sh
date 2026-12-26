#!/usr/bin/env bash
# rides.sh NAME ROUNDS LABEL "MINUTES rig options" [LABEL "MINUTES rig options"]...: rides the recorded route once per
# pair and round in the rig (interleaved, for A/B) and prints the frame time table. Unlike drives.sh it uses what
# "rig.sh build" made before (--built), and asks for the machine before every single ride: other sessions get their turn
# between two rides, and no ride is measured beside somebody else's job.
#
#   tools/rig.sh build --probe glider --mods "picnic glider" && tools/rig.sh build --probe glider --mods picnic
#   tools/rides.sh ab 2 off "7 --mods 'picnic glider' --set glider:Streaming.SpreadPathLoading=false" on "7 --mods 'picnic glider'"
#
# MINUTES is how long the machine is asked for (a ride takes 4 with Glider, 5 to 6 without or with --slow).
# The runs are listed in .rig/out/NAME.runs.
main() {
    cd "$(dirname "$0")/.." || exit 1
    local name=$1 rounds=$2 r i j opts run
    hw=~/.claude/scripts/hw
    # (a stopped script must not leave the machine reserved)
    trap '[ -x "$hw" ] && "$hw" done > /dev/null 2>&1' EXIT
    trap 'exit 143' TERM INT
    shift 2
    : > ".rig/out/$name.runs"
    for ((r = 0; r < rounds; r++)); do
        for ((i = 1; i < $#; i += 2)); do
            j=$((i + 1))
            eval "opts=(${!j})"
            # (whoever waited during the last ride goes first: asking again at once would overtake them)
            if [ -x "$hw" ]; then while "$hw" status 2> /dev/null | grep -q '^waiting:'; do sleep 5; done; sleep 3; fi
            if [ -x "$hw" ]; then "$hw" quiet "${opts[0]}" "Sable ride ${!i}" > /dev/null 2>&1 || "$hw" wait > /dev/null 2>&1; fi
            tools/rig.sh run --built --probe glider --mode inputreplay --env GLIDER_PROBE_LEAN=1 --env GLIDER_PROBE_NOLOOP=1 \
                --file .rig/routes/gliderprobe.inputs.csv --label "${!i}" --seconds 420 "${opts[@]:1}" > ".rig/out/ride-$name.log" 2>&1
            [ -x "$hw" ] && "$hw" done > /dev/null 2>&1
            run=$(readlink -f .rig/last)
            echo "$run" >> ".rig/out/$name.runs"
            echo "$(date +%H:%M) ${!i}: $(grep -a -c 'input replay done' "$run/results.txt" 2> /dev/null) of 1 replays done"
        done
    done
    # shellcheck disable=SC2046
    python3 -I tools/frames.py $(cat ".rig/out/$name.runs") --from 15
}
main "$@"
