# Build and install the mod.
#
#   make build       Build the plugin (bin/Release)
#   make install     Build and copy into the game's BepInEx/plugins
#   make uninstall   Remove it from the game
#   make clean       Remove build output
#
# Paths can be overridden, e.g.: make install GAME_DIR="/path/to/Sable"
GAME_DIR ?= $(HOME)/.local/share/Steam/steamapps/common/Sable
CONFIG   ?= Release

NAMESPACE := $(shell bash -c 'source ./mod.conf && echo $$NAMESPACE')
NAME      := $(shell bash -c 'source ./mod.conf && echo $$NAME')
VERSION   := $(shell bash -c 'source ./mod.conf && echo $$VERSION')

PLUGIN_DLL := bin/$(CONFIG)/$(NAME).dll
PLUGIN_DIR := $(GAME_DIR)/BepInEx/plugins/$(NAMESPACE)-$(NAME)

.PHONY: all build install uninstall clean probe-build probe-install probe-uninstall

all: build

build:
	dotnet build src/$(NAME)/$(NAME).csproj -c $(CONFIG) -p:Version=$(VERSION) -p:GameDir="$(GAME_DIR)"

install: build
	mkdir -p "$(PLUGIN_DIR)"
	cp "$(PLUGIN_DLL)" "$(PLUGIN_DIR)/"
	cp "bin/$(CONFIG)/$(NAME).pdb" "$(PLUGIN_DIR)/"
	@echo "Installed $(NAME) $(VERSION) to $(PLUGIN_DIR)"

uninstall:
	rm -rf "$(PLUGIN_DIR)"

PROBE_DIR := $(GAME_DIR)/BepInEx/plugins/$(NAMESPACE)-$(NAME)Probe

# Probe (not shipped): drives the game with no input to test the mod. Needs Picnic installed.
# Results: $(GAME_DIR)/BepInEx/unmaskedprobe/results.txt
probe-build:
	dotnet build tests/Probe/UnmaskedProbe.csproj -c $(CONFIG) -p:GameDir="$(GAME_DIR)"

probe-install: install probe-build
	mkdir -p "$(PROBE_DIR)"
	cp bin/$(CONFIG)/UnmaskedProbe.dll "$(PROBE_DIR)/"

probe-uninstall:
	rm -rf "$(PROBE_DIR)"

clean:
	-dotnet clean src/$(NAME)/$(NAME).csproj -c $(CONFIG) >/dev/null
	rm -rf bin obj src/*/obj tests/*/obj dist
