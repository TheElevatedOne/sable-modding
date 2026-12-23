#!/usr/bin/env bash
# drives.sh LABEL "rig options" [LABEL "rig options"]...: rides the recorded route once per pair in the rig, one after
# the other, and prints the frame time table. ROUNDS=n repeats the whole list (interleaved, for A/B). Everything is
# built once at the start, so the sources can be edited while it runs.
main() {
    cd "$(dirname "$0")/.." || exit 1
    local runs=() opts=() i j r
    export SABLE_BUILDS=$PWD/.rig/builds/batch-$$
    for ((i = 1; i < $#; i += 2)); do
        j=$((i + 1))
        eval "opts=(${!j})"
        tools/rig.sh build --probe glider "${opts[@]}" || exit 1
    done
    for ((r = 0; r < ${ROUNDS:-1}; r++)); do
        for ((i = 1; i < $#; i += 2)); do
            j=$((i + 1))
            eval "opts=(${!j})"
            tools/rig.sh run --built --probe glider --mode inputreplay --env GLIDER_PROBE_LEAN=1 --env GLIDER_PROBE_NOLOOP=1 \
                --file .rig/routes/gliderprobe.inputs.csv --label "${!i}" --seconds 420 --sample 50:60 "${opts[@]}" > .rig/out/drive.log 2>&1
            tail -2 .rig/out/drive.log | head -1
            runs+=("$(readlink -f .rig/last)")
        done
    done
    rm -rf "${SABLE_BUILDS:?}"
    python3 -I tools/frames.py "${runs[@]}" --from 15
    for r in "${runs[@]}"; do echo "$(basename "$r")"; head -4 "$r/threads.txt"; tail -2 "$r/threads.txt"; done
}
main "$@"; exit
