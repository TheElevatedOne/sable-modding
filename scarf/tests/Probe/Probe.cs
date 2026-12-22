using System;
using System.IO;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Picnic;
using UIComponents.Layout.Components;
using UIComponents.Screens;
using UnityEngine;

namespace ScarfProbe
{
    // Not shipped (make probe-install). Mode = the extension of a file BepInEx/config/scarfprobe.<mode>.
    [BepInPlugin("com.elevated.scarf.probe", "ScarfProbe", "0.1.0")]
    [BepInDependency(PicnicPlugin.Guid)]
    public sealed class ProbePlugin : BasePlugin
    {
        internal static ProbePlugin Instance;
        internal static int Presses;
        internal static bool Toggle;
        internal static float Slide = 3f;
        internal BepInEx.Configuration.ConfigEntry<bool> Flag;
        internal BepInEx.Configuration.ConfigEntry<UnityEngine.FogMode> Mode;
        internal BepInEx.Configuration.ConfigEntry<int> Ranged;
        internal BepInEx.Configuration.ConfigEntry<float> Fraction;
        internal BepInEx.Configuration.ConfigEntry<int> Free;
        internal BepInEx.Configuration.ConfigEntry<string> Pick;
        internal BepInEx.Configuration.ConfigEntry<UnityEngine.KeyCode> Hotkey;

        public override void Load()
        {
            Instance = this;
            // One row of every kind, to test the menu without touching another mod's settings. Never written to disk.
            Config.SaveOnConfigSet = false;
            Flag = Config.Bind("Switches", "TestFlag", false, "A plain on/off entry.");
            Mode = Config.Bind("Switches", "FogMode", UnityEngine.FogMode.Linear, "An enum entry.");
            Pick = Config.Bind("Switches", "Flavour", "mint", new BepInEx.Configuration.ConfigDescription("A list of allowed strings.", new BepInEx.Configuration.AcceptableValueList<string>("mint", "lemon", "plum")));
            Ranged = Config.Bind("Numbers", "RangedInt", 4, new BepInEx.Configuration.ConfigDescription("A whole number from 0 to 10.", new BepInEx.Configuration.AcceptableValueRange<int>(0, 10)));
            Fraction = Config.Bind("Numbers", "Fraction", 0.5f, new BepInEx.Configuration.ConfigDescription("A number from 0 to 2, with a long description that has to wrap over more than one line so the space under the list can be checked.", new BepInEx.Configuration.AcceptableValueRange<float>(0f, 2f)));
            Free = Config.Bind("Numbers", "FreeInt", 72, "A whole number without limits.");
            Config.Bind("Other", "SomeText", "hello", "Text can't be edited in the menu.");
            Hotkey = Config.Bind("Other", "Hotkey", UnityEngine.KeyCode.F7, "A key.");
            try { System.IO.File.Delete(Config.ConfigFilePath); } catch { }
            Scarf.ModSettings.For(this)
                .Button("Actions", "Press me", "Counts presses.", () => Presses++)
                .Info("Actions", "Presses", "How often the button was pressed.", () => Presses.ToString())
                .Toggle("Actions", "Live toggle", "Not a config entry.", () => Toggle, v => Toggle = v)
                .Slider("Actions", "Live slider", "From 0 to 10 in halves.", 0f, 10f, 0.5f, () => Slide, v => Slide = v);
            Scarf.ModSettings.For(this).Summary = "Test rows of every kind.";
            AddComponent<ProbeBehaviour>();
        }
    }

    // Thin MonoBehaviour: Il2Cpp-injected classes can't have methods taking delegates, so the logic lives in Probe.
    internal sealed class ProbeBehaviour : MonoBehaviour
    {
        public ProbeBehaviour(IntPtr ptr) : base(ptr) { }
        private readonly Probe probe = new Probe();
        private void Start() => probe.Start();
        private void Update() => probe.Update();
    }

    internal sealed partial class Probe : Runner
    {
        protected override string Folder => "scarfprobe";

        protected override void Plan(string mode)
        {
            switch (mode)
            {
                case "dump": PlanDump(); break;
                case "title": PlanTitle(); break;
                default: PlanMenu(); break;
            }
        }

        protected override bool AtTitle(string mode) => mode == "title";

        // The Mods category on the title screen's settings. Only looks: no value is changed, no save is loaded.
        // The title menu is driven with the game's own menu input, and Select is only sent while the highlighted
        // entry is the one whose text is the game's "Settings" string.
        private void PlanTitle()
        {
            float lastPress = -10f;
            int presses = 0;
            Control.KeepInputActiveInBackground(); // the game window has no focus during the run
            Do("press any button", 3f, () =>
            {
                var title = Game.CurrentState?.TryCast<Core.GameManagerStates.TitleScreenState>();
                if (title == null) return false;
                if (presses > 0 && !title.initializing) return true;
                if (Time.realtimeSinceStartup - lastPress < 3f || SableGameManager.MenuInput?.broadcastAction == null) return false;
                lastPress = Time.realtimeSinceStartup; presses++;
                Events.Publish(new Messages.UI.ControllerInputBroadcast(new UiPlayerInput { InputType = UIComponents.Values.Enums.UiPlayerInputType.Select, WasPressed = true, IsBeingPressed = true }));
                return false;
            });
            UIComponents.Layout.Components.Lists.UiList menu = null;
            int target = -1;
            Do("find Settings in the title menu", 0.5f, () =>
            {
                string wanted = Screen(true)?.textProvider?.TitleScreen_Settings_Text;
                Log($"  settings text: \"{wanted}\"");
                foreach (var b in Resources.FindObjectsOfTypeAll<UIComponents.Layout.AtomicObjects.Buttons.UiButtonBase>())
                {
                    if (b == null || !b.gameObject.activeInHierarchy) continue;
                    var label = b.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
                    var list = b.GetComponentInParent<UIComponents.Layout.Components.Lists.UiList>();
                    Log($"  button {b.name} \"{label?.text}\" list={list?.name} sibling={b.transform.GetSiblingIndex()}");
                    if (wanted != null && label != null && list != null && string.Equals(label.text?.Trim(), wanted.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        menu = list;
                        target = -1;
                        var children = list.children;
                        for (int i = 0; children != null && i < children.Count; i++)
                            if (children[i]?.Cast<Il2CppSystem.Object>().Pointer == b.Pointer) target = i;
                    }
                }
                Check("Settings entry found", menu != null && target >= 0, $"index {target}, list at {menu?.index}");
            });
            int moves = 0;
            bool entered = false;
            Do("move to Settings", 1.0f, () =>
            {
                if (menu == null || target < 0) return true;
                if (menu.index == target) return true;
                if (++moves > 8) { Check("reached Settings", false, $"list at {menu.index}"); menu = null; return true; }
                // Through the title canvas, like a controller press (the menu-input broadcast doesn't move this list).
                if (menu.index < target) Menus.Down(); else Menus.Up();
                return false;
            });
            Do("select Settings", 3f, () =>
            {
                if (menu == null || menu.index != target) { Check("on Settings before selecting", false); return; }
                entered = true;
                Menus.Select();
            });
            Do("settings open", 1.5f, () =>
            {
                var s = Screen(true);
                bool open = entered && s != null && s.gameObject.activeInHierarchy;
                Check("title settings open", open, $"state={Game.CurrentStateName} canvas={Menus.FocusedCanvas?.name}");
                if (!open) return;
                Log($"  {Scarf.ScarfPlugin.DebugState()}");
            });
            Shot("title-settings");
            for (int i = 0; i < 6; i++) Do("down", 0.5f, () => { if (entered) Menus.Down(); });
            Do("on Mods", 0, () => { var s = Screen(true); Log($"  splitIndex={s?.uiSplitInputContainer?.Index} settings={s?.currentSettings?.Count} {Scarf.ScarfPlugin.DebugState()}"); });
            Shot("title-mods-category");
            Do("select", 1.5f, () => { if (entered) Menus.Select(); });
            Shot("title-mods-list");
            Do("select", 1.5f, () => { if (entered) Menus.Select(); });
            Do("in page", 0, () => Check("a mod's page opens on the title screen", Scarf.ScarfPlugin.DebugState().Contains("TitleSettingsScreen: category=6 shown=True page=Glider"), Scarf.ScarfPlugin.DebugState()));
            Shot("title-page");
            Do("tree", 0, () => WriteTrees("title"));
            Do("back", 1.5f, () => { if (entered) Menus.Back(); });
            Do("back", 1.5f, () => { if (entered) Menus.Back(); });
            Shot("title-back-to-categories");
            Do("close settings", 3f, () => { if (entered) Menus.Back(); });
            Do("title again", 1f, () => { Check("back on the title screen", Game.CurrentStateName == "TitleScreenState", Game.CurrentStateName); });
        }

        private SettingsBase Screen(bool title = false)
        {
            foreach (var s in Resources.FindObjectsOfTypeAll<SettingsBase>())
                if (s != null && (s.TryCast<TitleSettingsScreen>() != null) == title) return s;
            return null;
        }

        private UiScreenContainer Container()
        {
            var s = Screen();
            return s != null ? s.GetComponentInParent<UiScreenContainer>() : null;
        }

        private void OpenSettings()
        {
            Do("open pause menu", 2.5f, () => Check("pause menu", Menus.OpenPauseMenu()));
            Do("go to settings", 2.5f, () =>
            {
                var c = Container();
                var screens = c?.screens;
                if (screens == null) { Check("screen container", false); return; }
                for (int i = 0; i < screens.Length; i++)
                {
                    Log($"  screen {i}: {screens[i]?.name} ({screens[i]?.GetIl2CppType().Name})");
                    if (screens[i]?.TryCast<SettingsBase>() != null) c.ChangeScreensTo(i);
                }
            });
        }

        // What the settings screen is made of, in both places it exists (pause menu and title screen).
        private void PlanDump()
        {
            if (System.IO.File.Exists(System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "scarfprobe.symbols"))) Do("symbols", 0.5f, () => Log($"symbols: {Dump.Symbols(OutDir)} methods"));
            Do("tree before open", 0.5f, () => WriteTrees("before"));
            OpenSettings();
            Shot("settings");
            Do("tree open", 0.5f, () => { WriteTrees("open"); State("open"); });
            for (int i = 1; i <= 7; i++)
            {
                int n = i;
                Do("down " + n, 1.2f, () => { Menus.Down(); });
                Do("state " + n, 0, () => State("down " + n));
                Shot("category-" + n);
            }
            Do("up x3", 1.2f, () => { Menus.Up(); Menus.Up(); Menus.Up(); });
            Do("select", 1.5f, () => { Menus.Select(); });
            Do("state selected", 0, () => State("selected"));
            Shot("in-category");
            Do("down in list", 1.0f, () => { Menus.Down(); });
            Do("right in list", 1.0f, () => { Menus.Right(); });
            Do("left in list", 1.0f, () => { Menus.Left(); State("in list"); });
            Shot("in-list");
            Do("tree in list", 0.5f, () => WriteTrees("inlist"));
            Do("back", 1.5f, () => { Menus.Back(); State("after back"); });
        }

        private void State(string label)
        {
            var s = Screen();
            var split = s?.uiSplitInputContainer;
            Log($"  [{label}] subMenu={s?.SubMenuSelected} state={s?.state} modal={s?.modalOpen} splitIndex={split?.Index} listIndex={split?.list?.index} listSelected={split?.ListElementSelected} transitioning={split?.Transitioning} settings={s?.currentSettings?.Count} canvas={Menus.FocusedCanvas?.name}");
            var comps = split?.Components;
            if (comps != null) for (int i = 0; i < comps.Length; i++) Log($"    component {i}: {comps[i]?.name} active={comps[i]?.activeSelf}");
            var cs = s?.currentSettings;
            if (cs != null) for (int i = 0; i < cs.Count; i++) Log($"    settings {i}: {cs[i]?.Cast<Il2CppSystem.Object>().GetIl2CppType().Name}");
            var order = s?.orderedListOfSettings;
            if (order != null) Log("    order: " + string.Join(",", (UIComponents.Screens.Settings.SettingTypes[])order));
        }

        private void WriteTrees(string label)
        {
            foreach (var title in new[] { false, true })
            {
                var s = Screen(title);
                if (s == null) { Log($"  no {(title ? "title" : "pause")} settings screen"); continue; }
                string path = "";
                for (var t = s.transform; t != null; t = t.parent) path = "/" + t.name + path;
                Log($"  {(title ? "title" : "pause")} settings screen: {path}");
                using var w = new StreamWriter(Path.Combine(OutDir, $"tree-{(title ? "title" : "pause")}-{label}.txt"));
                // From the canvas down, so prompts and tabs that sit beside the screen are included.
                var root = s.transform;
                var canvas = s.GetComponentInParent<UiCanvas>();
                if (canvas != null) root = canvas.transform;
                w.WriteLine(path);
                Dump.Tree(root, w);
            }
        }

        private string Values()
        {
            var p = ProbePlugin.Instance;
            return $"flag={p.Flag.Value} mode={p.Mode.Value} pick={p.Pick.Value} ranged={p.Ranged.Value} fraction={p.Fraction.Value:0.###} free={p.Free.Value} key={p.Hotkey.Value} presses={ProbePlugin.Presses} toggle={ProbePlugin.Toggle} slide={ProbePlugin.Slide}";
        }

        private void Press(string what, float wait = 0.8f)
        {
            Do(what, wait, () =>
            {
                switch (what)
                {
                    case "down": Menus.Down(); break;
                    case "up": Menus.Up(); break;
                    case "left": Menus.Left(); break;
                    case "right": Menus.Right(); break;
                    case "select": Menus.Select(); break;
                    case "back": Menus.Back(); break;
                }
            });
            Do("after " + what, 0, () => Log($"  {Scarf.ScarfPlugin.DebugState()} | {Values()}"));
        }

        // Sliders move while the direction is held: press, wait, release.
        private void Hold(UIComponents.Values.Enums.UiPlayerInputType dir, float seconds)
        {
            Do("hold " + dir, seconds, () => { Menus.FocusedCanvas?.TryHandleInput(new UiPlayerInput { InputType = dir, WasPressed = true, IsBeingPressed = true }); });
            Do("release " + dir, 0.5f, () => { Menus.FocusedCanvas?.TryHandleInput(new UiPlayerInput { InputType = dir, WasReleased = true }); });
            Do("after hold", 0, () => Log($"  {Scarf.ScarfPlugin.DebugState()} | {Values()}"));
        }

        // Walks the Mods category like a player: into the test page, every kind of row, and back out.
        private void PlanMenu()
        {
            OpenSettings();
            for (int i = 0; i < 7; i++) Press("down", 0.5f);
            Do("state", 0, () => State("on Mods"));
            Shot("mods-category");
            Press("select", 1.5f);
            Shot("mods-list");
            // Mods are sorted by name: Glider, Picnic, ScarfProbe.
            Press("down"); Press("down");
            Shot("probe-highlighted");
            Press("select", 1.5f);
            Do("page tree", 0, () => WriteTrees("page"));
            Shot("page-top");
            // Actions: Press me, Presses, Live toggle, Live slider
            Press("select"); Press("select");
            Press("down"); Press("down"); Press("right");
            Press("down"); Hold(UIComponents.Values.Enums.UiPlayerInputType.Right, 0.6f);
            Shot("page-actions");
            // Switches: TestFlag, FogMode, Flavour
            Press("down"); Press("right");
            Press("down"); Press("right");
            Press("down"); Press("right"); Press("right");
            Shot("page-switches");
            // Numbers: RangedInt, Fraction, FreeInt
            Press("down"); Hold(UIComponents.Values.Enums.UiPlayerInputType.Right, 0.5f);
            Press("down"); Hold(UIComponents.Values.Enums.UiPlayerInputType.Left, 0.4f);
            Press("down"); Press("right"); Press("right"); Press("left");
            Shot("page-numbers");
            // Other: SomeText, Hotkey
            Press("down"); Press("select");
            Press("down");
            Shot("page-bottom");
            Do("check values", 0, () =>
            {
                var p = ProbePlugin.Instance;
                Check("button pressed twice", ProbePlugin.Presses == 2, ProbePlugin.Presses.ToString());
                Check("live toggle on", ProbePlugin.Toggle);
                Check("live slider moved", ProbePlugin.Slide > 3f, ProbePlugin.Slide.ToString());
                Check("bool entry on", p.Flag.Value);
                Check("enum entry changed", p.Mode.Value != FogMode.Linear, p.Mode.Value.ToString());
                Check("list entry changed", p.Pick.Value == "plum", p.Pick.Value);
                Check("ranged int raised", p.Ranged.Value > 4, p.Ranged.Value.ToString());
                Check("fraction lowered", p.Fraction.Value < 0.5f, p.Fraction.Value.ToString());
                Check("free int +1 step", p.Free.Value == 73, p.Free.Value.ToString());
            });
            Press("back", 1.5f);
            Do("back to mods", 0, () => Check("Back returns to the list of mods", Scarf.ScarfPlugin.DebugState().Contains("page=(mods)"), Scarf.ScarfPlugin.DebugState()));
            Shot("back-to-mods");
            Press("back", 1.5f);
            Do("state", 0, () => { State("after second back"); Check("second Back leaves the list", !Screen().SubMenuSelected); });
            Shot("back-to-categories");
            Press("up", 1.0f);
            Shot("credits");
            Do("log errors", 0, () =>
            {
                int errors = 0;
                using (var fs = new FileStream(Path.Combine(Paths.BepInExRootPath, "LogOutput.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(fs))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                        if (line.StartsWith("[Error")) { errors++; if (errors <= 8) Log("  " + (line.Length > 300 ? line.Substring(0, 300) : line)); }
                }
                Check("no errors in the BepInEx log", errors == 0, errors + " error lines");
            });
        }
    }
}
