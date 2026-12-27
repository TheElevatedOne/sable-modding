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
    [BepInDependency(Scarf.ScarfPlugin.Guid)]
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
        internal BepInEx.Configuration.ConfigEntry<string> Text;
        internal BepInEx.Configuration.ConfigEntry<UnityEngine.Color> Paint;
        internal BepInEx.Configuration.ConfigEntry<UnityEngine.Vector2> Pair;
        internal static readonly System.Collections.Generic.Dictionary<string, int> Sounds = new System.Collections.Generic.Dictionary<string, int>();
        private static void CountSound(UiSfx action) { Sounds.TryGetValue(action.ToString(), out int n); Sounds[action.ToString()] = n + 1; }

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
            Text = Config.Bind("Other", "SomeText", "hello", "Any text.");
            Paint = Config.Bind("Other", "Paint", new UnityEngine.Color(1f, 0.5f, 0f, 1f), "A colour.");
            Pair = Config.Bind("Other", "Pair", new UnityEngine.Vector2(1f, 2f), "Something Scarf has no row for: edited as it is written in the config file.");
            Hotkey = Config.Bind("Other", "Hotkey", UnityEngine.KeyCode.F7, "A key.");
            // Advanced by tag (no reference to Scarf needed), never shown, and a section marked through the API.
            Config.Bind("Tuning", "Depth", 3, new BepInEx.Configuration.ConfigDescription("An advanced number.", null, new ConfigurationManagerAttributes { IsAdvanced = true }));
            Config.Bind("Other", "Secret", 1, new BepInEx.Configuration.ConfigDescription("Never shown.", null, new ConfigurationManagerAttributes { Browsable = false }));
            Scarf.ModSettings.For(this).Info("Workshop", "State", "A status line for the curious.", () => "fine").AdvancedSection("Workshop");
            try { System.IO.File.Delete(Config.ConfigFilePath); } catch { }
            Scarf.ModSettings.For(this)
                .Button("Actions", "Press me", "Counts presses.", () => Presses++)
                .Info("Actions", "Presses", "How often the button was pressed.", () => Presses.ToString())
                .Toggle("Actions", "Live toggle", "Not a config entry.", () => Toggle, v => Toggle = v)
                .Slider("Actions", "Live slider", "From 0 to 10 in halves.", 0f, 10f, 0.5f, () => Slide, v => Slide = v);
            Scarf.ModSettings.For(this).Summary = "Test rows of every kind.";
            Scarf.ModSettings.For(this).NeedsRestart(Free);
            new HarmonyLib.Harmony("com.elevated.scarf.probe").Patch(HarmonyLib.AccessTools.Method(typeof(AudioManager), nameof(AudioManager.PlayUiSfx)),
                postfix: new HarmonyLib.HarmonyMethod(typeof(ProbePlugin), nameof(CountSound)));
            AddComponent<ProbeBehaviour>();
        }
    }

    // Thin MonoBehaviour: Il2Cpp-injected classes can't have methods taking delegates, so the logic lives in Probe.
    internal sealed class ProbeBehaviour : MonoBehaviour
    {
        public ProbeBehaviour(IntPtr ptr) : base(ptr) { }
        private readonly Probe probe = new Probe();
        private void Start() => probe.Start();
        private void Update() { probe.Update(); probe.Keys(); probe.PadTick(); }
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
                case "pad": PlanPad(); break;
                case "manual": OpenSettings(); Manual(); break;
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
            Do("down past the end", 1f, () => { if (entered) Menus.Down(); });
            Do("wrapped", 0, () => Check("Down on the last category goes to the first (title screen)", Screen(true)?.uiSplitInputContainer?.Index == 0, $"category {Screen(true)?.uiSplitInputContainer?.Index}"));
            Do("up past the start", 1f, () => { if (entered) Menus.Up(); });
            Do("wrapped back", 0, () => Check("Up on the first category goes to Mods (title screen)", Screen(true)?.uiSplitInputContainer?.Index == 6, $"category {Screen(true)?.uiSplitInputContainer?.Index}"));
            Do("close settings", 3f, () => { if (entered) Menus.Back(); });
            Do("title again", 1f, () => { Check("back on the title screen", Game.CurrentStateName == "TitleScreenState", Game.CurrentStateName); });

            // The game throws its settings objects away when the screen closes: Mods has to work the second time too.
            Do("open settings again", 3f, () => { if (entered) Menus.Select(); });
            ToMods(true);
            Do("select", 1.5f, () => { if (entered) Menus.Select(); });
            Do("settings object", 0, () => { var s = Screen(true); Check("second opening: Mods has its settings object (title screen)", s?.currentSettings?.Count == 7, $"{s?.currentSettings?.Count} objects"); });
            Do("select", 1.5f, () => { if (entered) Menus.Select(); });
            Do("in page", 0, () => Check("second opening: a mod's page opens (title screen)", Scarf.ScarfPlugin.DebugState().Contains("TitleSettingsScreen: category=6 shown=True page=Glider"), Scarf.ScarfPlugin.DebugState()));
            for (int i = 0; i < 3; i++) Do("back", 1.5f, () => { if (entered) Menus.Back(); });
        }

        // Moves through the categories until Mods, the last one, is shown.
        private void ToMods(bool title = false)
        {
            float next = 0f;
            int presses = 0;
            Do("to the Mods category", 0.8f, () =>
            {
                var split = Screen(title)?.uiSplitInputContainer;
                if (split == null) return Time.realtimeSinceStartup > next + 20f;
                if (split.Index == split.components.Length - 1) return true;
                if (Time.realtimeSinceStartup < next) return false;
                next = Time.realtimeSinceStartup + 0.4f;
                if (++presses > 12) { Check("reached the Mods category", false, $"category {split.Index}"); return true; }
                Menus.Down();
                return false;
            });
        }

        // Closes the pause menu, opens it again and uses Mods: the way the dead menu of 2026-12-25 came about.
        private void Reopen(int opening)
        {
            // With the real key, as a player does: only then the game throws its settings objects away.
            Hands("close with Esc", "key Escape", 3f);
            Do("playing again", 1f, () => Check($"opening {opening}: Esc closed the menu", Game.InGameplay && !Menus.PauseMenuOpen, Game.CurrentStateName));
            Hands("open with Esc", "key Escape", 3f);
            Do("menu open", 0.5f, () => { if (!Menus.PauseMenuOpen) { Log("  Esc did not open the menu"); Menus.OpenPauseMenu(); } });
            GoToSettings();
            ToMods();
            Press("select", 1.5f);
            Do("settings object", 0, () =>
            {
                var s = Screen();
                Check($"opening {opening}: the game made its settings objects anew and Mods has its own again", s.currentSettings.Count == s.uiSplitInputContainer.components.Length && Added() == opening,
                      $"{s.currentSettings.Count} objects for {s.uiSplitInputContainer.components.Length} categories, added {Added()} times");
            });
            Goto("ScarfProbe");
            CheckRow($"opening {opening}: the rows of Mods can be reached", "ScarfProbe");
            Press("select", 1.5f);
            Do("page", 0, () => Check($"opening {opening}: a page opens", Scarf.ScarfPlugin.DebugState().Contains("page=ScarfProbe"), Scarf.ScarfPlugin.DebugState()));
            Press("back", 1.5f);
            Press("back", 1.5f);
        }

        // ---- the scripted controller of the test rig (tools/fakepad): buttons as a player presses them

        private const int PadA = 1, PadB = 2, PadStart = 1 << 7, PadUp = 1 << 10, PadDown = 1 << 11;
        private System.Net.Sockets.UdpClient pad;
        private int padButtons;
        private float padUntil;

        internal void PadTick()
        {
            if (pad == null) return;
            if (Time.realtimeSinceStartup > padUntil) padButtons = 0;
            try
            {
                var msg = System.Text.Encoding.ASCII.GetBytes("0 0 0 0 0 0 " + padButtons);
                pad.Send(msg, msg.Length, "127.0.0.1", 47777);
            }
            catch { pad = null; }
        }

        private void Pad(string what, int buttons, float held = 0.12f, float wait = 0.7f)
        {
            Do("pad " + what, held + wait, () => { pad ??= new System.Net.Sockets.UdpClient(); padButtons = buttons; padUntil = Time.realtimeSinceStartup + held; });
            Do("after pad " + what, 0, () => Log($"  category {Screen()?.uiSplitInputContainer?.Index} row \"{Scarf.ScarfPlugin.DebugRow()}\" {Scarf.ScarfPlugin.DebugState()}"));
        }

        // The rows of the page on screen, as Scarf reports them.
        private static string[] Rows()
        {
            var m = System.Text.RegularExpressions.Regex.Match(Scarf.ScarfPlugin.DebugState(), @"shown=True page=[^\]]*? rows=(.*?) views=");
            return m.Success ? m.Groups[1].Value.Split('|') : new string[0];
        }

        private static BepInEx.Configuration.ConfigEntry<bool> Advanced =>
            (BepInEx.Configuration.ConfigEntry<bool>)((BasePlugin)IL2CPPChainloader.Instance.Plugins[Scarf.ScarfPlugin.Guid].Instance).Config["Menus", "ShowAdvanced"];

        private static BepInEx.Configuration.ConfigEntry<bool> WrapAround =>
            (BepInEx.Configuration.ConfigEntry<bool>)System.Linq.Enumerable.First(((BasePlugin)IL2CPPChainloader.Instance.Plugins[Scarf.ScarfPlugin.Guid].Instance).Config, e => e.Key.Key == "WrapAround").Value;

        // The game ignores the first press after its menu has opened (in play, that is the button that opened it). Here
        // the menu is opened without one: press once, then go to the first category.
        private void FirstPress()
        {
            Pad("first press", PadDown);
            float next = 0f;
            Do("to the first category", 0.8f, () =>
            {
                if (Screen()?.uiSplitInputContainer?.Index == 0) return true;
                if (Time.realtimeSinceStartup >= next) { next = Time.realtimeSinceStartup + 0.4f; Menus.Up(); }
                return false;
            });
        }

        // Wrap-around with a real controller: one more press at an end of a list goes to the other end, a held
        // direction stops there.
        private void PlanPad()
        {
            int Category() => Screen()?.uiSplitInputContainer?.Index ?? -1;
            int last = -1;
            OpenSettings();
            Do("categories", 0.5f, () => { last = Screen().uiSplitInputContainer.components.Length - 1; Log($"  {last + 1} categories, on {Category()}"); });
            FirstPress();
            Pad("down", PadDown);
            Do("moved", 0, () => Check("pad: Down moves one category", Category() == 1, $"category {Category()}"));
            Pad("up", PadUp);
            Do("moved back", 0, () => Check("pad: Up moves one category back", Category() == 0, $"category {Category()}"));
            Pad("up at the top", PadUp);
            Do("wrapped", 0, () => Check("pad: Up on the first category lands on Mods", Category() == last, $"category {Category()} of {last}"));
            Shot("pad-wrapped-to-mods");
            Pad("down at the bottom", PadDown);
            Do("wrapped", 0, () => Check("pad: Down on Mods lands on the first category", Category() == 0, $"category {Category()}"));
            Pad("hold down", PadDown, 4f, 0.7f);
            Do("held", 0, () => Check("pad: a held Down stops at the last category", Category() == last, $"category {Category()} of {last}"));
            Pad("select", PadA, 0.12f, 1.5f);
            string[] rows = null;
            Do("in the list", 0, () =>
            {
                rows = Rows();
                Check("pad: A enters the list of mods", Screen().uiSplitInputContainer.ListElementSelected && rows.Length > 1 && Scarf.ScarfPlugin.DebugRow().StartsWith(rows[0]), $"{string.Join("|", rows)} on \"{Scarf.ScarfPlugin.DebugRow()}\"");
            });
            Pad("up at the top", PadUp);
            Do("wrapped", 0, () => Check("pad: Up on the first mod lands on the last row", Scarf.ScarfPlugin.DebugRow().StartsWith(rows[rows.Length - 1]), Scarf.ScarfPlugin.DebugRow()));
            Shot("pad-wrapped-in-list");
            Pad("down at the bottom", PadDown);
            Do("wrapped", 0, () => Check("pad: Down on the last row lands on the first mod", Scarf.ScarfPlugin.DebugRow().StartsWith(rows[0]), Scarf.ScarfPlugin.DebugRow()));
            Pad("hold down", PadDown, 4f, 0.7f);
            Do("held", 0, () => Check("pad: a held Down stops at the last row", Scarf.ScarfPlugin.DebugRow().StartsWith(rows[rows.Length - 1]), Scarf.ScarfPlugin.DebugRow()));
            Pad("hold up", PadUp, 4f, 0.7f);
            Do("held", 0, () => Check("pad: a held Up stops at the first row", Scarf.ScarfPlugin.DebugRow().StartsWith(rows[0]), Scarf.ScarfPlugin.DebugRow()));
            Do("switch off", 0.3f, () => { WrapAround.Value = false; });
            Pad("up at the top", PadUp);
            Do("stayed", 0, () => Check("pad: with WrapAround off the list stops at its top", Scarf.ScarfPlugin.DebugRow().StartsWith(rows[0]), Scarf.ScarfPlugin.DebugRow()));
            Do("switch on", 0.3f, () => { WrapAround.Value = true; });
            Pad("select", PadA, 0.12f, 1.5f);
            Do("page", 0, () => Check("pad: A opens the page of the first mod", Scarf.ScarfPlugin.DebugState().Contains("page=" + rows[0]), Scarf.ScarfPlugin.DebugState()));
            Pad("back", PadB, 0.12f, 1.5f);
            Do("mods", 0, () => Check("pad: B returns to the list of mods", Scarf.ScarfPlugin.DebugState().Contains("page=(mods)"), Scarf.ScarfPlugin.DebugState()));
            Pad("back", PadB, 0.12f, 1.5f);
            Do("categories", 0, () => Check("pad: B leaves the list", !Screen().uiSplitInputContainer.ListElementSelected));
            // And once more after the menu was closed, as the user found it.
            for (int opening = 2; opening <= 3; opening++)
            {
                int n = opening;
                Pad("close with B", PadB, 0.12f, 3f);
                Do("playing again", 1f, () => Check($"pad, opening {n}: B closed the menu", Game.InGameplay && !Menus.PauseMenuOpen, Game.CurrentStateName));
                Pad("open with Start", PadStart, 0.12f, 3f);
                Do("menu open", 0.5f, () => { if (!Menus.PauseMenuOpen) { Log("  Start did not open the menu"); Menus.OpenPauseMenu(); } });
                GoToSettings();
                // (Whether the first press counts depends on how the menu was opened: go by where the list is.)
                float wait = 0f;
                int presses = 0;
                Do("up to Mods", 0.8f, () =>
                {
                    if (Category() == last) return true;
                    if (Time.realtimeSinceStartup < wait || padButtons != 0) return false;
                    if (++presses > 4) { Check($"pad, opening {n}: Up reaches Mods", false, $"category {Category()}"); return true; }
                    wait = Time.realtimeSinceStartup + 0.8f;
                    pad ??= new System.Net.Sockets.UdpClient(); padButtons = PadUp; padUntil = Time.realtimeSinceStartup + 0.12f;
                    return false;
                });
                Pad("select", PadA, 0.12f, 1.5f);
                // (The list is where it was left the last time.)
                string before = null;
                Do("row", 0, () => before = Scarf.ScarfPlugin.DebugRow());
                Pad("down", PadDown);
                Do("opening", 0, () =>
                {
                    var s = Screen();
                    string row = Scarf.ScarfPlugin.DebugRow();
                    Check($"pad, opening {n}: Mods takes input after the menu was closed and opened again",
                          Category() == last && row.Length > 0 && before.Length > 0 && row != before && s.currentSettings.Count == last + 1 && Added() == n,
                          $"category {Category()}, from \"{before}\" to \"{row}\", {s.currentSettings.Count} settings objects, added {Added()} times");
                });
                Pad("back", PadB, 0.12f, 1.5f);
            }
            LogErrors();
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

        // How often Scarf had to give the pause menu's settings screen its object for Mods.
        private static int Added()
        {
            var m = System.Text.RegularExpressions.Regex.Match(Scarf.ScarfPlugin.DebugState(), @"\[SettingsScreen:.*? added=(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : -1;
        }

        private void OpenSettings()
        {
            Do("open pause menu", 2.5f, () => Check("pause menu", Menus.OpenPauseMenu()));
            GoToSettings();
        }

        private void GoToSettings()
        {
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
            return $"flag={p.Flag.Value} mode={p.Mode.Value} pick={p.Pick.Value} ranged={p.Ranged.Value} fraction={p.Fraction.Value:0.###} free={p.Free.Value} key={p.Hotkey.Value} text={p.Text.Value} paint={p.Paint.Value} presses={ProbePlugin.Presses} toggle={ProbePlugin.Toggle} slide={ProbePlugin.Slide}";
        }

        // Mode "manual": does what it reads from BepInEx/scarfprobe/cmd, one step per line, until "quit":
        // press NAME, goto LABEL, state, hands XDOTOOL-ARGS, shot NAME, wait SECONDS.
        private void Manual() => Do("manual", 0f, () =>
        {
            string path = Path.Combine(Paths.BepInExRootPath, "scarfprobe", "cmd");
            if (!File.Exists(path)) return false;
            var lines = File.ReadAllLines(path);
            File.Delete(path);
            bool quit = false;
            Insert(() =>
            {
                foreach (var line in lines)
                {
                    int s = line.IndexOf(' ');
                    string verb = s < 0 ? line : line.Substring(0, s), rest = s < 0 ? "" : line.Substring(s + 1);
                    switch (verb)
                    {
                        case "press": Press(rest); break;
                        case "goto": Goto(rest); break;
                        case "state": Do("state", 0f, () => State("manual")); break;
                        case "hands": Hands("hands", rest, 1f); break;
                        case "shot": Shot(rest); break;
                        case "wait": Do("wait", float.Parse(rest), () => { }); break;
                        case "quit": quit = true; break;
                    }
                }
                if (!quit) Manual();
            });
            return true;
        });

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

        // Moves down until the highlighted row starts with this text.
        private void Goto(string label)
        {
            float next = 0f;
            bool up = false;
            string last = null;
            Do("go to " + label, 0.5f, () =>
            {
                string row = Scarf.ScarfPlugin.DebugRow();
                if (row.StartsWith(label, StringComparison.OrdinalIgnoreCase)) return true;
                if (Time.realtimeSinceStartup < next) return false;
                next = Time.realtimeSinceStartup + 0.3f;
                // (The list ends at its last row: then back up.)
                if (row == last) up = !up;
                last = row;
                if (up) Menus.Up(); else Menus.Down();
                return false;
            });
        }

        private static object GliderSetting(string key) =>
            System.Linq.Enumerable.First(((BasePlugin)IL2CPPChainloader.Instance.Plugins["com.elevated.glider"].Instance).Config, e => e.Key.Key == key).Value.BoxedValue;

        // Real keyboard or mouse input: the test rig runs xdotool for these lines.
        private void Hands(string what, string args, float wait) => Do(what, wait, () => Log("@x " + args));

        private static readonly KeyCode[] keyCodes = (KeyCode[])Enum.GetValues(typeof(KeyCode));

        // What Unity sees of the keyboard while a row is being typed.
        internal void Keys()
        {
            if (Scarf.ScarfPlugin.DebugTyped() == null) return;
            string input = UnityEngine.Input.inputString ?? "";
            var seen = "";
            if (UnityEngine.Input.anyKeyDown || input.Length > 0)
                foreach (var k in keyCodes) if ((int)k < (int)KeyCode.Mouse0 && UnityEngine.Input.GetKeyDown(k)) seen += " " + k;
            if (seen.Length > 0 || input.Length > 0) Log($"    keys{seen}; text {string.Join(" ", System.Linq.Enumerable.Select(input, c => ((int)c).ToString("X")))}; frame {Time.unscaledDeltaTime * 1000f:0} ms");
        }

        // Real keys while a row is being typed: goes on when that much has arrived ("(key)": waits for a key, null: done).
        private void Typing(string what, string args, string arrived)
        {
            if (args != null) Hands(what, args, 0f);
            Do($"{what}: until \"{arrived ?? "done"}\"", 0.3f, () => Scarf.ScarfPlugin.DebugTyped() == arrived);
        }

        private void CheckRow(string what, string expected) => Do(what, 0, () => Check(what, Scarf.ScarfPlugin.DebugRow().StartsWith(expected, StringComparison.OrdinalIgnoreCase), Scarf.ScarfPlugin.DebugRow()));

        // Clicks the middle of the highlighted row with the real mouse.
        private void Click(string what)
        {
            Do(what, 1.8f, () =>
            {
                var row = Scarf.ScarfPlugin.DebugRowObject();
                var canvas = row?.GetComponentInParent<Canvas>()?.rootCanvas;
                if (canvas == null) { Check(what, false, "no row"); return; }
                var p = RectTransformUtility.WorldToScreenPoint(canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, row.position);
                Log($"@x mousemove {p.x + 40:0} {UnityEngine.Screen.height - p.y + 60:0} sleep 0.2 mousemove {p.x:0} {UnityEngine.Screen.height - p.y:0} sleep 0.3 click 1 sleep 0.4 mousemove 3 3 sleep 0.3 key Up");     // a real key: the game stays in mouse mode until one is pressed
            });
            // The game goes by the pointer until a real key or button is pressed. Menus.* presses are not real ones.
            Do("back to keys", 0.3f, () => Events.Publish(new Messages.UI.InputSwitchedToControllerAndKeyboard()));
        }

        // Walks the Mods category like a player: into the test page, every kind of row, and back out.
        private void PlanMenu()
        {
            var p = ProbePlugin.Instance;
            OpenSettings();
            for (int i = 0; i < 7; i++) Press("down", 0.5f);
            Do("state", 0, () => State("on Mods"));
            Shot("mods-category");
            Press("select", 1.5f);
            Shot("mods-list");
            Goto("ScarfProbe");
            Press("select", 1.5f);
            Do("sections", 0, () => Check("a long page shows its sections", Scarf.ScarfPlugin.DebugState().Contains("rows=Actions|Switches|Numbers|Other|Reset "), Scarf.ScarfPlugin.DebugState()));
            Shot("page-sections");
            // Advanced settings: hidden until the switch on Scarf's page is on.
            Do("show advanced", 1f, () => { Advanced.Value = true; });
            Do("advanced", 0, () =>
            {
                string state = Scarf.ScarfPlugin.DebugState();
                Check("advanced settings appear with the switch on", state.Contains("rows=Workshop|Actions|Switches|Numbers|Other|Tuning|Reset "), state);
            });
            Shot("page-sections-advanced");
            Do("hide advanced", 1f, () => { Advanced.Value = false; });
            Do("plain", 0, () => Check("and are gone with it off", Scarf.ScarfPlugin.DebugState().Contains("rows=Actions|Switches|Numbers|Other|Reset "), Scarf.ScarfPlugin.DebugState()));

            Goto("Actions"); Press("select", 1.5f);
            Goto("Press me"); Press("select"); Press("select");
            Goto("Live toggle"); Press("right");
            Goto("Live slider"); Hold(UIComponents.Values.Enums.UiPlayerInputType.Right, 0.6f);
            Shot("section-actions");
            Press("up"); Press("up"); Press("up");
            Click("mouse click on a button");
            Do("actions done", 0, () =>
            {
                Check("button pressed twice, then clicked", ProbePlugin.Presses == 3, ProbePlugin.Presses.ToString());
                Check("live toggle on", ProbePlugin.Toggle);
                Check("live slider moved", ProbePlugin.Slide > 3f, ProbePlugin.Slide.ToString());
            });
            Press("back", 1.5f);
            CheckRow("Back returns to the section it was opened from", "Actions");

            Goto("Switches"); Press("select", 1.5f);
            Goto("Test flag"); Press("right");
            Goto("Fog mode"); Press("right");
            Goto("Flavour"); Press("right"); Press("right");
            Shot("section-switches");
            Do("switches done", 0, () =>
            {
                Check("bool entry on", p.Flag.Value);
                Check("enum entry changed", p.Mode.Value != FogMode.Linear, p.Mode.Value.ToString());
                Check("list entry changed", p.Pick.Value == "plum", p.Pick.Value);
            });
            Press("back", 1.5f);

            Goto("Numbers"); Press("select", 1.5f);
            Goto("Ranged int"); Hold(UIComponents.Values.Enums.UiPlayerInputType.Right, 0.5f);
            Goto("Fraction"); Hold(UIComponents.Values.Enums.UiPlayerInputType.Left, 0.4f);
            Goto("Free int"); Press("right"); Press("right"); Press("left");
            Shot("section-numbers");
            Do("numbers done", 0, () =>
            {
                Check("ranged int raised", p.Ranged.Value > 4, p.Ranged.Value.ToString());
                Check("fraction lowered", p.Fraction.Value < 0.5f, p.Fraction.Value.ToString());
                Check("free int +1 step", p.Free.Value == 73, p.Free.Value.ToString());
                Check("restart note", Scarf.ScarfPlugin.DebugState().Contains("after a restart"));
            });
            Press("back", 1.5f);

            Goto("Other"); Press("select", 1.5f);
            Goto("Some text"); Press("select");
            Typing("type", null, "hello"); Typing("type a text", "type --delay 60 ' world!'", "hello world!");
            Shot("typing");
            Typing("backspace", "key BackSpace", "hello world"); Typing("enter", "key Return", null);
            Do("text", 0, () => Check("text typed", p.Text.Value == "hello world", p.Text.Value));
            Press("select"); Typing("type and cancel", "type --delay 60 xyz", "hello worldxyz"); Typing("escape", "key Escape", null);
            Do("cancelled", 0, () => Check("Escape cancels typing and keeps the menu open", p.Text.Value == "hello world" && Menus.PauseMenuOpen, p.Text.Value));
            Goto("Hotkey"); Press("select"); Typing("wait", null, "(key)"); Typing("press a key", "key F9", null);
            Do("key", 0, () => Check("key bound", p.Hotkey.Value == KeyCode.F9, p.Hotkey.Value.ToString()));
            Goto("Pair"); Press("select"); Typing("clear", "key --delay 40 " + string.Join(" ", System.Linq.Enumerable.Repeat("BackSpace", 24)), "");
            Typing("type a pair", "type --delay 60 '{\"x\":3.0,\"y\":4.0}'", "{\"x\":3.0,\"y\":4.0}"); Typing("enter", "key Return", null);
            Do("pair", 0, () => Check("other types edited as text", p.Pair.Value == new Vector2(3f, 4f), p.Pair.Value.ToString()));
            Goto("Paint"); Press("select", 1.5f);
            Goto("Green"); Hold(UIComponents.Values.Enums.UiPlayerInputType.Right, 0.6f);
            Shot("colour");
            Do("colour", 0, () => Check("colour slider", p.Paint.Value.g > 0.55f, p.Paint.Value.ToString()));
            Do("bars", 0, () => Check("every bar shows its value", Scarf.ScarfPlugin.DebugWrongBars() == "", Scarf.ScarfPlugin.DebugWrongBars()));
            Goto("Code"); Press("select"); Typing("clear", "key --delay 40 " + string.Join(" ", System.Linq.Enumerable.Repeat("BackSpace", 9)), "");
            Typing("type a colour", "type --delay 60 3366cc", "3366cc"); Typing("enter", "key Return", null);
            Do("colour code", 0, () => Check("colour code", (Color32)p.Paint.Value is { r: 0x33, g: 0x66, b: 0xCC }, p.Paint.Value.ToString()));
            Press("back", 1.5f);
            Shot("section-other");
            Press("back", 1.5f);

            Goto("Reset"); Press("select");
            CheckRow("Reset asks again", "Press again");
            Press("select", 1.5f);
            Do("reset", 0, () => Check("all settings back to default", !p.Flag.Value && p.Pick.Value == "mint" && p.Free.Value == 72 && p.Text.Value == "hello" && p.Hotkey.Value == KeyCode.F7 && p.Paint.Value.g == 0.5f, Values()));
            Press("back", 1.5f);
            Do("back to mods", 0, () => Check("Back returns to the list of mods", Scarf.ScarfPlugin.DebugState().Contains("page=(mods)"), Scarf.ScarfPlugin.DebugState()));
            CheckRow("on the mod it was opened from", "ScarfProbe");

            if (BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.ContainsKey("com.elevated.glider"))
            {
                Goto("Glider"); Press("select", 1.5f);
                Shot("glider");
                Goto("General"); Press("select", 1.5f);
                Shot("glider-general");
                Goto("Preset"); Press("right", 1f);
                Do("preset", 0.5f, () => Check("Glider's preset changes on its page", GliderSetting("SmallerShadowMap") is true, $"SmallerShadowMap {GliderSetting("SmallerShadowMap")}"));
                Press("left", 1f);
                Press("back", 1.5f); Press("back", 1.5f);
            }

            Goto("Search"); Press("select"); Typing("search", "type --delay 60 fog", "fog"); Typing("enter", "key Return", null); Do("results", 1.5f, () => { });
            Do("search", 0, () => Check("search finds a row of another page", Scarf.ScarfPlugin.DebugState().Contains("rows=Fog mode"), Scarf.ScarfPlugin.DebugState()));
            Shot("search");
            Press("back", 1.5f);
            Press("back", 1.5f);
            Do("state", 0, () => { State("after second back"); Check("Back leaves the list", !Screen().SubMenuSelected); });
            Shot("back-to-categories");
            Do("sounds", 0, () => { foreach (var s in new[] { "Move", "Select", "Toggle", "Back" }) Check("sound " + s, ProbePlugin.Sounds.TryGetValue(s, out int n) && n > 0, n.ToString()); });
            Press("up", 1.0f);
            Shot("credits");
            for (int opening = 2; opening <= 3; opening++) Reopen(opening);
            LogErrors();
        }

        private void LogErrors()
        {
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

    internal sealed class ConfigurationManagerAttributes
    {
        public bool? IsAdvanced;
        public bool? Browsable;
    }
}
