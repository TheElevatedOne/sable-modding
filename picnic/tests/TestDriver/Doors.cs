using System;
using System.Collections.Generic;
using System.Linq;
using Picnic;
using UnityEngine;

namespace PicnicTestDriver
{
    // World events of places that are not loaded (PICNIC_TEST_DOORS=1): visits a few places and notes which story events
    // something there listens for, goes home, skips a quest stage that causes one of them, and travels there again. The
    // event has to wait at home and run once the place is loaded.
    internal sealed partial class Runner
    {
        private readonly Dictionary<string, string> listenedAt = new Dictionary<string, string>();      // event -> destination
        private readonly List<QuestDestinationData> visited = new List<QuestDestinationData>();
        private HashSet<string> atHome;
        private string doorTag, doorStage, doorPlace;

        private static HashSet<string> Listening()
        {
            var set = new HashSet<string>();
            var handlers = InkContainer.TagHandlers;
            if (handlers != null) foreach (var pair in handlers) if (pair.Value != null) set.Add(pair.Key);
            return set;
        }

        private void PlanDoors()
        {
            Vector3 home = Vector3.zero;
            Do("doors: at home", 0, () => { home = Player.Position; atHome = Listening(); Note($"  {atHome.Count} story events listened for at home"); return true; });
            for (int i = 0; i < 7; i++)
            {
                Do($"doors: visit {i}", 9, () =>
                {
                    // Always the place farthest from all that were seen.
                    var next = Cheats.FastTravelPoints.Where(d => !visited.Any(v => v.Pointer == d.Pointer))
                        .OrderByDescending(d => visited.Select(v => (v.PlayerFastTravelPosition - d.PlayerFastTravelPosition).magnitude).Append((home - d.PlayerFastTravelPosition).magnitude).Min())
                        .FirstOrDefault();
                    if (next == null) return true;
                    visited.Add(next);
                    Cheats.FastTravel(next);
                    return true;
                });
                Do($"doors: look around {i}", 0, () =>
                {
                    if (!Game.InGameplay || Cheats.TravelPending || visited.Count == 0) return false;
                    var here = visited[visited.Count - 1];
                    var tags = Listening().Where(t => !atHome.Contains(t) && !listenedAt.ContainsKey(t)).ToArray();
                    foreach (var t in tags) listenedAt[t] = here.name.Trim();
                    Note($"  {here.name.Trim()}: {tags.Length} more: {string.Join(", ", tags.Take(12))}");
                    return true;
                });
            }
            Do("doors: home again", 12, () => Cheats.Travel(home));
            Do("doors: choose", 3, () =>
            {
                if (!Game.InGameplay || Cheats.TravelPending) return false;
                var now = Listening();
                foreach (var quest in Quests.All)
                    foreach (var (stage, reached) in Quests.Stages(quest.Name))
                    {
                        if (reached) continue;
                        var tag = Quests.Preview(stage).WorldEvents.FirstOrDefault(t => listenedAt.ContainsKey(t) && !now.Contains(t));
                        if (tag == null) continue;
                        doorTag = tag; doorStage = stage; doorPlace = listenedAt[tag];
                        Quests.ReachStage(stage);
                        Note($"  {quest.Name} / {stage} causes {tag}, listened for at {doorPlace}");
                        return true;
                    }
                Check("doors: a stage with an event elsewhere", false, $"{listenedAt.Count} events known elsewhere");
                return true;
            });
            Do("doors: waits at home", 0, () => { if (doorTag != null) Check("world event waits while its place is not loaded", WorldEvents.Waiting.Contains(doorTag), string.Join(", ", WorldEvents.Waiting)); return true; });
            Do("doors: travel there", 6, () => { if (doorPlace != null) Cheats.FastTravel(doorPlace); return true; });
            Do("doors: ran", 1, () =>
            {
                if (doorTag == null) return true;
                if (!Game.InGameplay || Cheats.TravelPending) return false;
                bool gone = !WorldEvents.Waiting.Contains(doorTag);
                if (!gone && Time.realtimeSinceStartup - stepStarted < 40f) return false;
                Check("world event ran once its place was loaded", gone, $"{doorTag} at {doorPlace}");
                return true;
            });
            Do("doors: picture", 1, () => Shot("doors"));
            Do("doors: no pause menu in a cutscene", 1, () =>
            {
                bool scene = Game.InScene, opens = Menus.OpenPauseMenu();
                Check("Menus.OpenPauseMenu refuses exactly during a scene", scene != opens, $"scene {scene}, opens {opens}");
                return true;
            });
        }
    }
}
