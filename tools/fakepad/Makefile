# The scripted controller of the test rig. Needs mingw-w64 gcc (the author keeps one with the other game mods).
MINGW ?= $(wildcard $(HOME)/workdir/modding/elden/ERBetterLod/.toolchain/mingw/usr/bin)
export PATH := $(if $(MINGW),$(MINGW):)$(PATH)

fakepad.dll: fakepad.c fakepad.def
	x86_64-w64-mingw32-gcc -O2 -Wall -Wextra -s -static -shared -o $@ fakepad.c fakepad.def -lws2_32

clean:
	rm -f fakepad.dll
.PHONY: clean
