using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Picnic;
using ScarfProbe;
using UIComponents.Layout.Components;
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

        private void Downs(int n) { for (int i = 0; i < n; i++) Press("down", 0.35f); }

        // Moves the highlight to a row of the open page, wherever it is now (a mouse pointer resting over the
        // window highlights the row under it when a page opens).
        private void GoTo(int row)
        {
            int tries = 0;
            Do("go to row " + row, 0.4f, () =>
            {
                var m = System.Text.RegularExpressions.Regex.Match(Scarf.ScarfPlugin.DebugState(), @"\[SettingsScreen:[^\]]*listIndex=(\d+)");
                if (!m.Success || ++tries > 60) return true;
                int at = int.Parse(m.Groups[1].Value);
                if (at == row) return true;
                if (at < row) Menus.Down(); else Menus.Up();
                return false;
            });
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
            Downs(7);
            Press("select", 1.5f);
            // Mods by name: Glider, Picnic, Unmasked.
            Downs(2);
            Press("select", 1.5f);
        }

        private void CloseMenu()
        {
            Press("back", 1.2f); Press("back", 1.2f);
            Do("close pause menu", 2.5f, () => { Menus.ClosePauseMenu(); });
            Do("playing again", 1f, () => Game.InGameplay);
        }

        protected override void Plan(string mode)
        {
            int moneyBefore = 0;
            Do("before", 0, () =>
            {
                moneyBefore = Inventory.Money;
                Log($"  money={moneyBefore} noclip={Cheats.NoClip} time={World.TimeOfDay:0.00} dayLength={Cheats.DayLengthMinutes} blockActive={Achievements.SteamBlockActive}");
                Check("Steam block in place before any cheat", Achievements.SteamBlockActive);
            });

            // The page through the menu: Player starts with No clip, No clip speed, Endless stamina, Cuts.
            OpenMods();
            Shot("page-player");
            GoTo(0); Press("right");                          // No clip on
            GoTo(3); Press("right"); Press("right");          // Cuts +200
            for (int i = 1; i <= 6; i++) { Downs(6); Shot("page-" + i); }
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

            // Travel: to a fast travel point and back to where we were.
            Vector3 home = Vector3.zero, target = Vector3.zero;
            float height = 0f;
            Do("travel away", 4f, () =>
            {
                home = Player.Position;
                var points = Cheats.FastTravelPoints.OrderBy(d => d.name).ToList();
                Log($"  {points.Count} destinations: {string.Join(", ", points.Take(12).Select(d => d.name.Trim()))}...");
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
            Do("achievements", 0, () => Check("achievements still off after cheating", Achievements.BlockSteam && Achievements.SteamBlockActive));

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
