#!/bin/sh
# Compiles the C files here to bare machine code (gcc on x86-64 Linux, no Windows toolchain needed) and writes it to
# src/Glider/Native/*Code.cs, after testing hierarchy.c against the engine's algorithm. Only needed after a change here.
set -e
cd "$(dirname "$0")"
t=$(mktemp -d); trap 'rm -rf "$t"' EXIT
gcc -O2 -mno-red-zone -fno-strict-aliasing -Wall -Wno-unused-function -Wno-pointer-to-int-cast test.c -o "$t/test" -lm
"$t/test"
mkdir -p ../src/Glider/Native

# pack FILE CLASS "Constant=symbol ...": the constants are the symbols' offsets in the code.
pack() {
    gcc -c -O2 -Wall -ffreestanding -fpie -mno-red-zone -mno-avx -fno-strict-aliasing -fno-stack-protector -fcf-protection=none \
        -fno-asynchronous-unwind-tables -fno-tree-loop-distribute-patterns "$1.c" -o "$t/$1.o"
    ld -N -Ttext=0 -e 0 --build-id=none --no-warn-rwx-segments "$t/$1.o" -o "$t/$1.elf"
    objcopy -O binary -j .text -j .rodata -j .data "$t/$1.elf" "$t/$1.bin"
    # Nothing in it may depend on where it is loaded.
    if readelf -r "$t/$1.elf" | grep -q R_X86; then echo "$1: relocations left" >&2; exit 1; fi
    {
        echo "// Written by native/build.sh from native/$1.c, which has the readable version."
        echo "namespace Glider.Native"
        echo "{"
        echo "    internal static class $2"
        echo "    {"
        for c in $3; do
            echo "        internal const int ${c%%=*} = 0x$(nm "$t/$1.elf" | awk -v n="${c##*=}" '$3 == n { print toupper(substr($1, 13)) }');"
        done
        echo "        internal static readonly byte[] Code = System.Convert.FromBase64String("
        base64 -w 100 "$t/$1.bin" | sed 's/.*/            "&" +/; $ s/ +$/);/'
        echo "    }"
        echo "}"
    } > "$t/$2.cs"
    mv "$t/$2.cs" "../src/Glider/Native/$2.cs"
    echo "$2.cs: $(wc -c < "$t/$1.bin") bytes of code"
}
pack hierarchy HierarchyCode "FreeSlots=FreeSlots CreateHierarchy=CreateHierarchy CollectMoved=CollectMoved CreateInEngine=createInEngine"
pack arrivals ArrivalsCode "AnimatorAdded=AnimatorAdded BodyAwake=BodyAwake Animators=animators Bodies=bodies AnimatorInEngine=animatorInEngine BodyInEngine=bodyInEngine EffectAdded=EffectAdded Effects=effects EffectInEngine=effectInEngine EffectPlay=EffectPlay Cold=cold Spread=spread PlayInEngine=playInEngine"
pack tiny TinyCode "SetFilter=SetFilter Shared=shared"
