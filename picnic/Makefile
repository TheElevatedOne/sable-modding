# Build and install the mod.
#
#   make build       Build the plugin (bin/Release)
#   make install     Build and copy into the game's BepInEx/plugins
#   make uninstall   Remove it from the game
#   make test-install  Also install the test driver (see tests/TestDriver)
#   make test-uninstall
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

.PHONY: all build install uninstall clean test-build test-install test-uninstall

all: build

build:
	dotnet build src/$(NAME)/$(NAME).csproj -c $(CONFIG) -p:Version=$(VERSION) -p:GameDir="$(GAME_DIR)"

install: build
	mkdir -p "$(PLUGIN_DIR)"
	cp "$(PLUGIN_DLL)" "$(PLUGIN_DIR)/"
	@echo "Installed $(NAME) $(VERSION) to $(PLUGIN_DIR)"

uninstall:
	rm -rf "$(PLUGIN_DIR)"

TEST_DIR := $(GAME_DIR)/BepInEx/plugins/$(NAMESPACE)-$(NAME)TestDriver

# Test driver (not shipped): plays from the title screen through Picnic's API and quits.
# Results: $(GAME_DIR)/BepInEx/picnictest/results.txt
test-build:
	dotnet build tests/TestDriver/PicnicTestDriver.csproj -c $(CONFIG) -p:GameDir="$(GAME_DIR)"

test-install: install test-build
	mkdir -p "$(TEST_DIR)"
	cp bin/$(CONFIG)/PicnicTestDriver.dll "$(TEST_DIR)/"
	@echo "Installed the test driver to $(TEST_DIR)"

test-uninstall:
	rm -rf "$(TEST_DIR)"

clean:
	-dotnet clean src/$(NAME)/$(NAME).csproj -c $(CONFIG) >/dev/null
	rm -rf bin obj src/*/obj tests/*/obj dist
