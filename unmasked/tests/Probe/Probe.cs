using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Picnic;
using ScarfProbe;
using UIComponents.Layout.Components;
using UIComponents.Layout.Components.Lists;
using UIComponents.Screens;
using UnityEngine;

namespace UnmaskedProbe
{
    // Not shipped (make probe-install). Uses Unmasked's page through the menu, then checks the tools while playing.
    // The cheats change the loaded save: run it through tools/run-probe.sh, which restores the save afterwards.
    [BepInPlugin("com.elevated.unmasked.probe", "UnmaskedProbe", "0.1.0")]
    [BepInDependency(PicnicPlugin.Guid)]
    [BepInDependency(Unmasked.UnmaskedPlugin.Guid)]
    public sealed class ProbePlugin : BasePlugin
    {
        public override void Load() => AddComponent<ProbeBehaviour>();
    }

    internal sealed class ProbeBehaviour : MonoBehaviour
    {
        public ProbeBehaviour(IntPtr ptr) : base(ptr) { }
        private readonly Probe probe = new Probe();
        private void Start() => probe.Start();
        private void Update() => probe.Update();
    }

    internal sealed class Probe : Runner
    {
        protected override string Folder => "unmaskedprobe";

        private void Press(string what, float wait = 0.7f)
        {
            Do(what, wait, () =>
            {
                switch (what)
                {
                    case "down": Menus.Down(); break;
                    case "right": Menus.Right(); break;
                    case "left": Menus.Left(); break;
                    case "select": Menus.Select(); break;
                    case "back": Menus.Back(); break;
                }
            });
        }

        // Moves the highlight down to the row with this label.
        private void Goto(string label)
        {
            float next = 0f;
            Do("go to " + label, 0.4f, () =>
            {
                if (Scarf.ScarfPlugin.DebugRow().StartsWith(label, StringComparison.OrdinalIgnoreCase)) return true;
                if (Time.realtimeSinceStartup < next) return false;
                next = Time.realtimeSinceStartup + 0.25f;
                Menus.Down();
                return false;
            });
        }

        // Opens a section of the page, does something there and comes back.
        private void Section(string name, params Action[] steps)
        {
            Goto(name); Press("select", 1.2f);
            foreach (var step in steps) step();
            Shot("section-" + name.ToLowerInvariant());
            Press("back", 1f);
        }

        private static BepInEx.Configuration.ConfigEntry<bool> ShowAdvanced =>
            (BepInEx.Configuration.ConfigEntry<bool>)((BasePlugin)IL2CPPChainloader.Instance.Plugins[Scarf.ScarfPlugin.Guid].Instance).Config["Menus", "ShowAdvanced"];

        private static BepInEx.Configuration.ConfigEntryBase Setting(string section, string key) =>
            ((BasePlugin)IL2CPPChainloader.Instance.Plugins[Unmasked.UnmaskedPlugin.Guid].Instance).Config[section, key];

        // Real keys: the test rig runs xdotool for these lines.
        private void Keys(string what, string args, float wait) => Do(what, wait, () => Log("@x " + args));

        // The heading with the flattest ground and nothing in the way for 150 m.
        private static float OpenDirection(Vector3 from, out float steepest)
        {
            float best = 0f; steepest = float.MaxValue;
            for (float yaw = 0f; yaw < 360f; yaw += 15f)
            {
                var way = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                float worst = 0f, last = from.y;
                for (float d = 6f; d <= 150f; d += 6f)
                {
                    float y = Map.ToWorld(Map.ToMap(from + way * d)).y;
                    worst = Mathf.Max(worst, Mathf.Abs(y - last)); last = y;
                }
                if (worst < steepest) { steepest = worst; best = yaw; }
            }
            return best;
        }

        private void OpenMods()
        {
            Do("open pause menu", 2.5f, () => Check("pause menu", Menus.OpenPauseMenu()));
            Do("go to settings", 2.5f, () =>
            {
                foreach (var s in Resources.FindObjectsOfTypeAll<SettingsBase>())
                {
                    if (s == null || s.TryCast<TitleSettingsScreen>() != null) continue;
                    var c = s.GetComponentInParent<UiScreenContainer>();
                    if (c?.screens == null) continue;
                    for (int i = 0; i < c.screens.Length; i++) if (c.screens[i]?.TryCast<SettingsBase>() != null) c.ChangeScreensTo(i);
                }
            });
            // Mods is the last category; where the list stands depends on what was open before.
            float next = 0f;
            int presses = 0;
            Do("to the Mods category", 0.8f, () =>
            {
                UIComponents.Layout.Components.Containers.UiSplitInputContainer split = null;
                foreach (var s in Resources.FindObjectsOfTypeAll<SettingsBase>())
                    if (split == null && s != null && s.TryCast<TitleSettingsScreen>() == null && s.gameObject.activeInHierarchy) split = s.uiSplitInputContainer;
                if (split == null) return false;
                if (split.Index == split.components.Length - 1) return true;
                if (Time.realtimeSinceStartup < next) return false;
                next = Time.realtimeSinceStartup + 0.35f;
                if (++presses > 12) { Check("reached the Mods category", false, $"category {split.Index}"); return true; }
                Menus.Down();
                return false;
            });
            Press("select", 1.5f);
            Goto("Unmasked"); Press("select", 1.5f);
        }

        private void CloseMenu()
        {
            Do("close pause menu", 2.5f, () => { Menus.ClosePauseMenu(); });
            Do("playing again", 1f, () => Game.InGameplay);
        }

        // --mode travelmenu: only the travel from the open menu, with the calls of the game's menu written down.
        private static Probe tracer;
        private static void Trace(System.Reflection.MethodBase __originalMethod, object __instance) =>
            tracer?.Log($"  trace f{Time.frameCount} {__originalMethod.DeclaringType.Name}.{__originalMethod.Name} {(__instance as UnityEngine.Object)?.name} state {Game.CurrentStateName}");

        private static string Count(UiList l) => l == null ? "-" : $"{l.children?.Count}/{l.transform.childCount}";
        private static void TraceClothing(System.Reflection.MethodBase __originalMethod, ClothingScreen __instance)
        {
            var s = __instance;
            string items = "-";
            try { if (s.unlockedItems != null) { items = ""; foreach (var kv in s.unlockedItems) items += $"{kv.Key}={kv.Value?.Count} "; } } catch (Exception e) { items = e.Message; }
            tracer?.Log($"  trace f{Time.frameCount} ClothingScreen.{__originalMethod.Name} opened={s.isOpened} lists mask {Count(s.maskList)} body {Count(s.bodyList)} legs {Count(s.legsList)} items {items}");
        }
        private static void TraceList(System.Reflection.MethodBase __originalMethod, UiList __instance)
        {
            bool ours = false;
            for (var at = __instance.transform; at != null && !ours; at = at.parent) ours = at.GetComponent<ClothingScreen>() != null;
            if (!ours) return;
            tracer?.Log($"  trace f{Time.frameCount} UiList.{__originalMethod.Name} {__instance.name} {Count(__instance)} keep={__instance.shouldNotTearDownList}");
        }

        private void TraceMenu()
        {
            tracer = this;
            var h = new HarmonyLib.Harmony("unmasked.probe.trace");
            var prefix = new HarmonyLib.HarmonyMethod(typeof(Probe).GetMethod(nameof(Trace), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static));
            void On(Type type, params string[] names)
            {
                foreach (var m in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                    if (names.Contains(m.Name))
                        try { h.Patch(m, prefix: prefix); } catch (Exception e) { Log($"  no trace of {type.Name}.{m.Name}: {e.Message}"); }
            }
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var plain = prefix;
            prefix = new HarmonyLib.HarmonyMethod(typeof(Probe).GetMethod(nameof(TraceClothing), flags));
            On(typeof(ClothingScreen), "OnOpen", "OnClose", "SetInitialListSizes", "OnScreenEnter", "OnScreenExit", "LoadAllImagesForList", "AddNewEntryToList");
            prefix = new HarmonyLib.HarmonyMethod(typeof(Probe).GetMethod(nameof(TraceList), flags));
            On(typeof(UiList), "OnOpen", "OnClose", "ClearListState", "RemoveFromList", "RemoveLastFromList", "AddDumbObjectToList");
            prefix = plain;
            On(typeof(UiCanvas), "AnimateIn", "AnimateOut", "Close", "ForceClose", "OnOpen", "CloseRequested", "Hide");
            On(typeof(UiComponent), "OnClose");
            On(typeof(Core.GameManagerStates.MainMenuState), "OnEnter", "OnExit", "OnCloseRequested");
            On(typeof(FastTravelState), "OnEnter", "OnExit");
            On(typeof(UiScreen), "OnClose");
            On(typeof(UIComponents.UiController), "OnScreenClosed", "OnScreenOpened", "CloseAllScreens");
        }

        private void TravelFromMenu(Func<Vector3> where, string shot, Func<int> errors, Func<string> first)
        {
            Vector3 to = Vector3.zero;
            OpenMods();
            Do("travel from the menu", 1f, () => { to = where(); Check("travel from the open menu accepted", Cheats.Travel(to)); });
            Do("arrive", 3f, () => Game.InGameplay && !Cheats.TravelPending && Player.Exists && (Player.Position - to).magnitude < 60f);
            Do("open pause menu", 3f, () => Check("pause menu after the travel", Menus.OpenPauseMenu()));
            Shot(shot);
            Do("check the menu", 0, () => Check("the pause menu opens after a travel from the menu", errors() == 0 && Menus.PauseMenuOpen, errors() + " errors " + first()));
            CloseMenu();
        }

        private int uiErrors; private string uiError = "";
        private void ListenForUiErrors() => Do("listen to the game's log", 0, () => Application.add_logMessageReceived(
            Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<Application.LogCallback>(new Action<string, string, LogType>((text, stack, kind) =>
            {
                if (kind != LogType.Exception || stack == null || !stack.Contains("UIComponents.")) return;
                if (uiErrors++ == 0) uiError = text + " @ " + stack.Split('\n').FirstOrDefault(l => l.Contains("UIComponents."))?.Trim();
            }))));

        protected override void Plan(string mode)
        {
            if (mode == "travelmenu")
            {
                Vector3 here = Vector3.zero;
                Do("trace", 0, () => { TraceMenu(); here = Player.Position; });
                ListenForUiErrors();
                // For comparison: closed the usual way and opened again.
                OpenMods();
                CloseMenu();
                Do("open pause menu", 3f, () => Check("pause menu a second time", Menus.OpenPauseMenu()));
                Do("check the menu", 0, () => Check("the pause menu opens a second time", uiErrors == 0 && Menus.PauseMenuOpen, uiErrors + " errors " + uiError));
                CloseMenu();
                Do("mark", 0, () => Log("  trace ---- closed with the back button"));
                Do("open pause menu", 3f, () => Check("pause menu", Menus.OpenPauseMenu()));
                for (int i = 0; i < 4; i++) Do("back", 1.2f, () => { if (Menus.PauseMenuOpen) Menus.Back(); });
                Do("playing again", 1f, () => Game.InGameplay);
                Do("open pause menu", 3f, () => Check("pause menu a third time", Menus.OpenPauseMenu()));
                CloseMenu();
                Do("mark", 0, () => Log("  trace ---- now the travel"));
                TravelFromMenu(() => here + new Vector3(30f, 2f, 0f), "menu-after-travel", () => uiErrors, () => uiError);
                return;
            }
            int moneyBefore = 0;
            Do("before", 0, () =>
            {
                moneyBefore = Inventory.Money;
                Log($"  money={moneyBefore} noclip={Cheats.NoClip} time={World.TimeOfDay:0.00} dayLength={Cheats.DayLengthMinutes} blockActive={Achievements.SteamBlockActive}");
                Check("Steam blocked or absent before any cheat", Achievements.SteamBlockActive || !Achievements.SteamRunning, $"Steam running: {Achievements.SteamRunning}");
            });

            // The page through the menu, section by section.
            OpenMods();
            Shot("page");
            Section("Player", () => { Goto("No clip"); Press("right"); Goto("Cuts"); Press("right"); Press("right"); });
            foreach (var name in new[] { "Travel", "Bike", "Looks", "Fishing", "Quests", "Items", "World", "Camera" }) Section(name);
            // The debug tools are advanced: only there with Scarf's switch on.
            Do("sections", 0, () => Check("Debug and Overlay are hidden", !Scarf.ScarfPlugin.DebugState().Contains("Debug") && !Scarf.ScarfPlugin.DebugState().Contains("|Overlay"), Scarf.ScarfPlugin.DebugState()));
            Do("show advanced", 1f, () => { ShowAdvanced.Value = true; });
            Do("sections", 0, () => Check("Debug and Overlay appear with advanced settings shown", Scarf.ScarfPlugin.DebugState().Contains("|Debug|") && Scarf.ScarfPlugin.DebugState().Contains("|Overlay"), Scarf.ScarfPlugin.DebugState()));
            Section("Debug");
            Do("hide advanced", 1f, () => { ShowAdvanced.Value = false; });
            Do("after menu", 0, () =>
            {
                Check("no clip switched on from the menu", Cheats.NoClip);
                Check("money raised by two steps", Inventory.Money == moneyBefore + 200, $"{moneyBefore} -> {Inventory.Money}");
                Check("session marked as cheated", Unmasked.UnmaskedPlugin.Cheated);
            });
            CloseMenu();
            Do("no clip off, overlay and FPS counter on", 2f, () => { Cheats.NoClip = false; DevTools.FpsCounter = true; Unmasked.UnmaskedPlugin.OverlayVisible = true; });
            Shot("playing-overlay");

            // Movement speed: walk forward for 3 s at 1x, then at 3x.
            Vector3 from = Vector3.zero;
            float normal = 0f;
            Do("walk 1x", 3f, () => { from = Player.Position; Control.Move(new Vector2(0f, 1f)); });
            Do("walk 3x", 3f, () => { normal = Flat(Player.Position - from); from = Player.Position; Cheats.MoveSpeed = 3f; });
            Do("stop", 1f, () =>
            {
                float fast = Flat(Player.Position - from);
                Control.ReleaseAll(); Cheats.MoveSpeed = 1f;
                Check("walked at normal speed", normal > 2f, $"{normal:0.0} m in 3 s");
                Check("movement speed 3x is about three times as far", fast > normal * 2f && fast < normal * 4.5f, $"{normal:0.0} m -> {fast:0.0} m in 3 s");
            });

            // Day length: one minute per day moves the clock 1.2 h in 3 s.
            float dayLength = 0f, clock = 0f;
            Do("short day", 3f, () => { dayLength = Cheats.DayLengthMinutes; clock = World.TimeOfDay; Cheats.DayNightCycleRunning = true; Cheats.DayLengthMinutes = 1f; });
            Do("check day", 0, () =>
            {
                float passed = (World.TimeOfDay - clock + 24f) % 24f;
                Cheats.DayLengthMinutes = dayLength;
                Check("day length was readable", dayLength > 1f, dayLength + " min");
                Check("a 1 minute day runs fast", passed > 0.6f && passed < 3f, $"{passed:0.00} h in 3 s");
            });

            // Gravity and bike speed: the values hold while set and return afterwards.
            float gravity = 0f, bikeSpeed = 0f;
            Do("tune", 1.5f, () => { gravity = Physics.gravity.y; bikeSpeed = Bike.Exists ? Bike.Vehicle.VehicleHandling.MaxSpeed : 0f; Cheats.Gravity = 0.5f; Cheats.BikeSpeed = 2f; });
            Do("check tune", 0, () =>
            {
                Check("gravity halved", Mathf.Abs(Physics.gravity.y - gravity * 0.5f) < 0.01f, $"{gravity} -> {Physics.gravity.y}");
                Check("bike top speed doubled", Bike.Exists && bikeSpeed > 0f && Mathf.Abs(Bike.Vehicle.VehicleHandling.MaxSpeed - bikeSpeed * 2f) < 0.01f, $"{bikeSpeed} -> {(Bike.Exists ? Bike.Vehicle.VehicleHandling.MaxSpeed : 0f)}");
                Cheats.Gravity = 1f; Cheats.BikeSpeed = 1f;
            });
            Do("check untune", 0, () =>
            {
                Check("gravity back", Mathf.Abs(Physics.gravity.y - gravity) < 0.01f, Physics.gravity.y.ToString());
                Check("bike top speed back", !Bike.Exists || Mathf.Abs(Bike.Vehicle.VehicleHandling.MaxSpeed - bikeSpeed) < 0.01f, Bike.Exists ? Bike.Vehicle.VehicleHandling.MaxSpeed.ToString() : "-");
            });

            // The bike: brought here, mounted, ridden at normal and at double speed.
            float ridden = 0f; Vector3 start = Vector3.zero;
            Do("bring the bike", 2.5f, () => { Cheats.UnlockBike(); Check("bike brought here", Bike.Summon() && (Bike.Position - Player.Position).magnitude < 6f); });
            Do("turn it to open ground", 1f, () => { float yaw = OpenDirection(Bike.Position, out float slope); Bike.Vehicle.transform.rotation = Quaternion.Euler(0f, yaw, 0f); Log($"  heading {yaw:0}, steepest {slope:0} m per 6 m"); });
            Do("get on", 2f, () => Check("mounted", Bike.Mount()));
            void Riding(string what)
            {
                var vehicle = Bike.Vehicle; var body = vehicle.GetComponent<Rigidbody>(); var input = UnityEngine.Object.FindObjectOfType<VehicleControllerInput>();
                bool hit = Physics.Raycast(Bike.Position + Vector3.up * 0.5f, Bike.Transform.forward, out var ahead, 60f);
                Log($"  {what}: throttle {vehicle.Accelerator:0.00} (action {input?.Actions?.Accelerator?.Value:0.00}, input {(input == null ? "missing" : input.enabled ? "on" : "off")}), engine {vehicle.EngineOn}, grounded {vehicle.Grounded}, locked {vehicle.RigidbodyLocked}, " +
                    $"{(body == null ? 0f : body.velocity.magnitude):0.0} m/s of {vehicle.VehicleHandling.MaxSpeed:0}, heading {Bike.Transform.eulerAngles.y:0}, pitch {Bike.Transform.eulerAngles.x:0}, at {Bike.Position}, ahead {(hit ? $"{ahead.collider.name} in {ahead.distance:0} m" : "free")}, time scale {Time.timeScale:0.00}");
            }
            Do("ride 1x", 4f, () => { Check("riding", Bike.Riding, Player.MovementState); Control.Drive(1f, 0f); });
            Do("ride 1x more", 3f, () => { Riding("1x"); start = Player.Position; });
            Do("ride 2x", 4f, () => { ridden = Flat(Player.Position - start); Cheats.BikeSpeed = 2f; });
            Do("ride 2x more", 3f, () => { Riding("2x"); start = Player.Position; });
            Shot("riding");
            Do("get off", 3f, () =>
            {
                float fast = Flat(Player.Position - start);
                Control.ReleaseAll(); Cheats.BikeSpeed = 1f;
                Check("bike speed 2x rides faster", ridden > 10f && fast > ridden * 1.3f, $"{ridden:0} m -> {fast:0} m in 3 s");
            });
            Do("stand", 2f, () => Check("dismounted", Bike.Dismount()));

            // Glide speed and air control: values hold while set and return afterwards.
            float glide = 0f, air = 0f;
            Do("tune the air", 0.5f, () => { glide = Player.Character.HoverLateralSpeed; air = Player.Character.MaxAirMoveSpeed; Cheats.GlideSpeed = 3f; Cheats.AirSpeed = 2f; });
            Do("check the air", 0.5f, () =>
            {
                Check("glide speed tripled", glide > 0f && Mathf.Abs(Player.Character.HoverLateralSpeed - glide * 3f) < 0.01f, $"{glide} -> {Player.Character.HoverLateralSpeed}");
                Check("air control doubled", air > 0f && Mathf.Abs(Player.Character.MaxAirMoveSpeed - air * 2f) < 0.01f, $"{air} -> {Player.Character.MaxAirMoveSpeed}");
                Cheats.GlideSpeed = 1f; Cheats.AirSpeed = 1f;
            });
            Do("check the air again", 0, () => Check("glide and air back", Mathf.Abs(Player.Character.HoverLateralSpeed - glide) < 0.01f && Mathf.Abs(Player.Character.MaxAirMoveSpeed - air) < 0.01f));

            // Hotkeys, with real keys: F6 no clip, F7 overlay, F8 HUD, F9 save the position, F10 fast forward.
            int saved = 0;
            Do("bind keys", 0.5f, () =>
            {
                Setting("Hotkeys", "NoClip").SetSerializedValue("F6"); Setting("Hotkeys", "Overlay").SetSerializedValue("F7"); Setting("Hotkeys", "HideHud").SetSerializedValue("F8");
                Setting("Hotkeys", "SavePosition").SetSerializedValue("F9"); Setting("Hotkeys", "FastForward").SetSerializedValue("F10");
                Unmasked.UnmaskedPlugin.OverlayVisible = false; saved = Setting("Travel", "SavedPosition").GetSerializedValue().Length;
            });
            Keys("press the hotkeys", "key --delay 200 F6 F7 F8 F9 F10", 6f);
            Do("check hotkeys", 1f, () =>
            {
                Check("hotkey: no clip", Cheats.NoClip);
                Check("hotkey: overlay", Unmasked.UnmaskedPlugin.OverlayVisible);
                Check("hotkey: HUD hidden", Unmasked.UnmaskedPlugin.HideHud && !Menus.HudVisible);
                Check("hotkey: position saved", Setting("Travel", "SavedPosition").GetSerializedValue().Length > saved, Setting("Travel", "SavedPosition").GetSerializedValue());
                Check("hotkey: fast forward", Mathf.Approximately(Time.timeScale, 4f), Time.timeScale.ToString());
            });
            Shot("hud-hidden");
            Keys("press them again", "key --delay 200 F6 F7 F8 F10", 2.5f);
            Do("check hotkeys off", 0, () => Check("hotkeys switch back", !Cheats.NoClip && !Unmasked.UnmaskedPlugin.OverlayVisible && Menus.HudVisible && Mathf.Approximately(Time.timeScale, 1f)));

            // Travel: to a fast travel point and back to where we were.
            Vector3 home = Vector3.zero, target = Vector3.zero;
            float height = 0f;
            Do("travel away", 4f, () =>
            {
                home = Player.Position;
                var points = Cheats.FastTravelPoints.OrderBy(d => d.name).ToList();
                var called = points.Select(d => Map.NameOf(d) ?? "?").ToArray();
                Log($"  {points.Count} destinations: {string.Join(", ", called)}");
                Check("destinations have proper names", called.All(n => n.Length > 1 && !n.EndsWith("icon", StringComparison.OrdinalIgnoreCase) && !n.Contains("_")));
                var far = points.OrderByDescending(d => (d.PlayerFastTravelPosition - home).magnitude).FirstOrDefault();
                if (far == null) { Check("destinations exist", false); return; }
                target = far.PlayerFastTravelPosition;
                Log($"  travelling to {far.name.Trim()} at {target} ({(target - home).magnitude:0} m away)");
                Check("fast travel accepted", Cheats.FastTravel(far));
            });
            Do("arrive", 4f, () => Game.InGameplay && !Cheats.TravelPending && Player.Exists && (Player.Position - target).magnitude < 60f);
            Do("settle", 4f, () => { height = Player.Position.y; Log($"  arrived at {Player.Position}, state {Player.MovementState}"); });
            Do("check arrival", 0, () =>
            {
                Check("arrived at the destination", (Player.Position - target).magnitude < 60f, $"{(Player.Position - target).magnitude:0.0} m from it");
                Check("standing, not falling through the world", Mathf.Abs(Player.Position.y - height) < 3f, $"y {height:0.0} -> {Player.Position.y:0.0}");
            });
            Shot("travelled");
            Do("travel home", 4f, () => Check("travel home accepted", Cheats.Travel(home)));
            Do("arrive home", 4f, () => Game.InGameplay && !Cheats.TravelPending && Player.Exists && (Player.Position - home).magnitude < 30f);
            Do("check home", 0, () => Check("back where we started", (Player.Position - home).magnitude < 30f, $"{(Player.Position - home).magnitude:0.0} m from it"));
            Shot("home");

            // Quests: skip one stage of an unfinished quest, then finish it.
            string quest = null;
            int reachedBefore = 0, stageCount = 0;
            Do("quests", 2f, () =>
            {
                var all = Quests.All.ToList();
                Log($"  {all.Count} quests, {Quests.Ink?.InkVariables?.Count ?? -1} story lists, tracked: {Quests.TrackedQuestName}");
                foreach (var q in all.Where(q => q.Status != QuestStatus.Completed).Take(10))
                    Log($"  quest \"{q.Name}\" list={q.InkListName} {q.Status}: {string.Join(", ", Quests.Stages(q.InkListName).Select(st => st.Name + (st.Reached ? "+" : "-")))}");
                var pick = all.FirstOrDefault(q => q.Status == QuestStatus.Active && Quests.Stages(q.InkListName).Count(st => !st.Reached) >= 2)
                           ?? all.FirstOrDefault(q => q.Status != QuestStatus.Completed && Quests.Stages(q.InkListName).Count(st => !st.Reached) >= 2);
                if (pick == null) { Check("an unfinished quest with stages exists", false); return; }
                quest = pick.InkListName;
                var stages = Quests.Stages(quest).ToList();
                stageCount = stages.Count; reachedBefore = stages.Count(st => st.Reached);
                Log($"  using \"{pick.Name}\" ({quest}): {reachedBefore} of {stageCount} reached, status {pick.Status}");
                var skipped = Quests.SkipStage(quest);
                Log("  skipped: " + skipped + " [scene " + (skipped?.Scene ?? "-") + "]");
                Check("skip stage accepted", skipped != null);
            });
            Shot("quest-stage-skipped");
            Do("check skip", 0, () =>
            {
                if (quest == null) return;
                int reached = Quests.Stages(quest).Count(st => st.Reached);
                Check("at least one more stage reached", reached > reachedBefore, $"{reachedBefore} -> {reached} of {stageCount}; status {Quests.Find(quest)?.Status}");
            });
            Do("finish quest", 2.5f, () =>
            {
                if (quest == null) return;
                foreach (var s in Quests.Complete(quest)) Log("  finishing: " + s + " [scene " + (s.Scene ?? "-") + (s.Assumed ? ", assumed" : "") + "]");
            });
            Do("check finish", 0, () =>
            {
                if (quest == null) return;
                int reached = Quests.Stages(quest).Count(st => st.Reached);
                Check("all stages reached", reached == stageCount, $"{reached} of {stageCount}");
                Check("quest log shows it completed", Quests.Find(quest)?.Status == QuestStatus.Completed, $"{Quests.Find(quest)?.Status}");
            });
            // What every stage's scene would do (nothing is changed), then one stage that hands something over.
            var names = new List<string>();
            var previews = new Dictionary<string, QuestSkip>();
            int at = 0, withScene = 0, withEffects = 0;
            float slowest = 0f; string slowestName = "";
            Do("list stages", 0, () =>
            {
                foreach (var q in Quests.All) foreach (var st in Quests.Stages(q.InkListName)) if (!names.Contains(st.Name)) names.Add(st.Name);
                Log($"  {names.Count} stages to preview");
            });
            Do("preview all stages", 0.2f, () =>
            {
                float until = Time.realtimeSinceStartup + 0.05f;
                while (at < names.Count && Time.realtimeSinceStartup < until)
                {
                    string name = names[at++];
                    float t0 = Time.realtimeSinceStartup;
                    QuestSkip p = null;
                    try { p = Quests.Preview(name); } catch (Exception e) { Log("  preview " + name + " threw " + e.Message); }
                    float ms = (Time.realtimeSinceStartup - t0) * 1000f;
                    if (ms > slowest) { slowest = ms; slowestName = name; }
                    if (p == null) continue;
                    previews[name] = p;
                    if (p.Scene != null) withScene++;
                    bool effects = p.Given.Count + p.Taken.Count + p.WorldEvents.Count + p.Variables.Count > 0 || p.Money != 0 || p.Stages.Count > 1;
                    if (effects) withEffects++;
                    if (p.Scene != null) Log($"  {ms,5:0} ms {p} [scene {p.Scene}{(p.Assumed ? ", assumed" : "")}]" + (p.Variables.Count > 0 ? " vars: " + string.Join(", ", p.Variables) : ""));
                }
                return at >= names.Count;
            });
            string giftQuest = null, giftItem = null; int giftBefore = 0;
            Do("preview summary", 2f, () =>
            {
                Check("stage scenes found in the story", withScene >= 100, $"{withScene} of {names.Count} stages have a scene, {withEffects} do something; slowest {slowest:0} ms ({slowestName})");
                foreach (var q in Quests.All.Where(q => q.Status != QuestStatus.Completed))
                {
                    var next = Quests.Stages(q.InkListName).FirstOrDefault(st => !st.Reached).Name;
                    if (next == null || !previews.TryGetValue(next, out var p) || p.Given.Count == 0) continue;
                    giftQuest = q.InkListName; giftItem = p.Given[0].Split(',')[0].Trim(); giftBefore = Inventory.Count(giftItem);
                    Log($"  skipping {next} of \"{q.Name}\": expecting {giftItem} (have {giftBefore})");
                    var done = Quests.SkipStage(giftQuest);
                    Log("  did: " + done + " [scene " + (done?.Scene ?? "-") + "]");
                    break;
                }
                if (giftQuest == null) Check("a next stage that hands over an item exists", false);
            });
            Do("check gift", 0, () =>
            {
                if (giftQuest == null) return;
                Check("the skipped stage handed over its item", Inventory.Count(giftItem) > giftBefore, $"{giftItem}: {giftBefore} -> {Inventory.Count(giftItem)}");
                Log("  world events waiting: " + string.Join(", ", WorldEvents.Waiting));
                var tags = InkContainer.TagHandlers; var commands = InkContainer.CommandTagHandlers;
                var keys = new List<string>(); if (tags != null) foreach (var kv in tags) keys.Add(kv.Key);
                var ckeys = new List<string>(); if (commands != null) foreach (var kv in commands) ckeys.Add(kv.Key);
                Log("  tag handlers here: " + string.Join(", ", keys));
                Log("  command handlers here: " + string.Join(", ", ckeys));
            });
            Do("maps", 1.5f, () =>
            {
                var maps = Cheats.Maps.ToList();
                Log("  maps: " + string.Join(", ", maps.Select(m => ItemDb.NameOf(m) + "=" + Inventory.Count(m))));
                int missing = maps.Count(m => Inventory.Count(m) <= 0);
                int given = Cheats.UnlockAllMaps();
                Check("region maps found", maps.Count >= 7, maps.Count + " maps");
                Check("every missing map given", given == missing && maps.All(m => Inventory.Count(m) > 0), $"{given} given, {missing} were missing");
            });
            Do("achievements", 0, () => Check("achievements still off after cheating", Achievements.BlockSteam && (Achievements.SteamBlockActive || !Achievements.SteamRunning)));

            Do("hide hud, speed 4x", 2.0f, () => { Unmasked.UnmaskedPlugin.HideHud = true; Unmasked.UnmaskedPlugin.GameSpeed = 4f; });
            Do("check speed", 0, () => Check("game speed applied while playing", Mathf.Approximately(Time.timeScale, 4f), Time.timeScale.ToString()));
            Do("restore", 1.5f, () =>
            {
                Unmasked.UnmaskedPlugin.HideHud = false; Unmasked.UnmaskedPlugin.GameSpeed = 1f;
                Unmasked.UnmaskedPlugin.OverlayVisible = false; DevTools.FpsCounter = false;
            });
            Do("check restore", 0, () =>
            {
                Check("game speed back to normal", Mathf.Approximately(Time.timeScale, 1f), Time.timeScale.ToString());
                Check("HUD visible again", Menus.HudVisible);
            });
            // The menu a second time: the game makes its settings objects anew on every opening (dead menu of 2026-12-25).
            int moneyThen = 0;
            Do("money", 0, () => moneyThen = Inventory.Money);
            OpenMods();
            Section("Player", () => { Goto("Cuts"); Press("right"); });
            Do("second opening", 0, () => Check("the page works after the menu was closed and opened again", Inventory.Money == moneyThen + 100, $"{moneyThen} -> {Inventory.Money}"));
            CloseMenu();
            // A travel started from the open menu, then the menu again (2026-12-27: the clothing page threw while opening,
            // the menu never appeared and the world stood still).
            ListenForUiErrors();
            TravelFromMenu(() => target, "menu-after-travel-0", () => uiErrors, () => uiError);
            TravelFromMenu(() => home, "menu-after-travel-1", () => uiErrors, () => uiError);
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

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
