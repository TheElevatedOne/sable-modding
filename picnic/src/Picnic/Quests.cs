using System.Collections.Generic;

namespace Picnic
{
    public static class Quests
    {
        // The game's quest log, or null before a save is loaded.
        public static QuestLog Log => Singletons.Get<QuestLog>();

        public static int Completed => Log?.NumberCompleted ?? 0;
        public static string TrackedQuestName => Log?.TrackedQuestName;
        public static QuestDefinition TrackedQuest => Log?.TrackedQuest;

        public static IEnumerable<QuestDefinition> All
        {
            get
            {
                var defs = Log?.QuestDefinitions;
                if (defs == null) yield break;
                foreach (var d in defs) yield return d;
            }
        }

        // A quest by its name or by the name of its list in the game's story script.
        public static QuestDefinition Find(string quest)
        {
            foreach (var d in All)
                if (string.Equals(d.Name, quest, System.StringComparison.OrdinalIgnoreCase) || string.Equals(d.InkListName, quest, System.StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

        // ---- progress
        //
        // A quest is a list in the game's story script (Ink); each entry of the list is a stage, and the quest log
        // is rebuilt from which entries have been reached. The game keeps one switch per entry (it is what its own
        // developer menu flips), so reaching a stage here goes the same way as reaching it in a conversation,
        // including the quest notification.
        //
        // A stage is normally reached inside a conversation that also hands things over. That scene is played on
        // a copy of the story (QuestScenes) and what it does is done for real: items given and taken, money paid
        // out, other stages reached, story variables set, and the world events it fires (doors, machines).
        // Stages the world reaches by itself (a pickup, a trigger) have no scene: they are only marked.

        // The story script's container, or null before a save is loaded.
        public static InkContainer Ink => Singletons.Get<InkContainer>();

        // The stages of a quest in order: name and whether it has been reached.
        public static IEnumerable<(string Name, bool Reached)> Stages(string quest)
        {
            var list = StageList(quest);
            if (list?.InkListItems == null) yield break;
            foreach (var item in list.InkListItems) if (item != null) yield return (item.Name, item.Reached);
        }

        // What reaching this stage would do, without doing it.
        public static QuestSkip Preview(string stage) => QuestScenes.Find(stage) ?? new QuestSkip { Stage = stage, Stages = { stage } };

        // Reaches the quest's next stage and does what its scene does. Null if there is none left (or the quest
        // doesn't exist).
        public static QuestSkip SkipStage(string quest)
        {
            var list = StageList(quest);
            if (list?.InkListItems == null) return null;
            foreach (var item in list.InkListItems)
                if (item != null && !item.Reached) return ReachStage(item.Name);
            return null;
        }

        // Reaches every remaining stage of the quest, one after the other. Returns what each did.
        public static List<QuestSkip> Complete(string quest)
        {
            var done = new List<QuestSkip>();
            var list = StageList(quest);
            if (list?.InkListItems == null) return done;
            for (int guard = 0; guard < 64; guard++)
            {
                InkListItemContainer next = null;
                foreach (var item in list.InkListItems) if (item != null && !item.Reached) { next = item; break; }
                if (next == null) break;
                done.Add(ReachStage(next.Name));
                if (!next.Reached) Reach(next);
            }
            return done;
        }

        // Reaches one stage by its name (as Stages lists them) and does what its scene does.
        public static QuestSkip ReachStage(string stage)
        {
            var skip = Preview(stage);
            if (!skip.Stages.Contains(stage)) skip.Stages.Add(stage);
            Apply(skip);
            PicnicLog.Info("Quest stage " + skip + (skip.Scene != null ? "  [scene " + skip.Scene + (skip.Assumed ? ", assumed" : "") + "]" : ""));
            return skip;
        }

        private static void Apply(QuestSkip skip)
        {
            var ink = Ink;
            foreach (var name in skip.Stages)
            {
                var item = StageItem(name);
                if (item != null && !item.Reached) Reach(item);
            }
            if (ink == null) return;
            foreach (var given in skip.Given)
            {
                try { ink.HandleInventoryAdd(given); } catch (System.Exception e) { PicnicLog.Warn("give " + given + ": " + e.Message); }
            }
            foreach (var taken in skip.Taken)
            {
                try
                {
                    var parts = taken.Split(',');
                    string item = parts[0].Trim();
                    int have = Inventory.Count(item);
                    if (have <= 0) continue;
                    if (parts.Length > 1 && parts[1].Trim() == "all") ink.HandleInventoryRemoveAll(item);
                    else
                    {
                        int amount = parts.Length > 1 && int.TryParse(parts[1].Trim(), out int n) ? n : 1;
                        ink.HandleInventoryRemove(item + ", " + System.Math.Min(have, amount));
                    }
                }
                catch (System.Exception e) { PicnicLog.Warn("take " + taken + ": " + e.Message); }
            }
            if (skip.Money > 0) Inventory.AddMoney(skip.Money);
            var story = InkContainer._story;
            if (story != null)
                foreach (var (name, value) in skip.VariableValues)
                {
                    try { story.variablesState[name] = value; } catch (System.Exception e) { PicnicLog.Warn("set " + name + ": " + e.Message); }
                }
            foreach (var tag in skip.WorldEvents) WorldEvents.Add(tag);
        }

        private static InkListItemContainer StageItem(string stage)
        {
            var lists = Ink?.InkVariables;
            if (lists == null) return null;
            foreach (var l in lists)
            {
                if (l?.InkListItems == null) continue;
                foreach (var item in l.InkListItems) if (item != null && item.Name == stage) return item;
            }
            return null;
        }

        private static InkListContainer StageList(string quest)
        {
            var lists = Ink?.InkVariables;
            if (lists == null || quest == null) return null;
            string listName = Find(quest)?.InkListName ?? quest;
            foreach (var l in lists) if (l != null && string.Equals(l.Name, listName, System.StringComparison.OrdinalIgnoreCase)) return l;
            return null;
        }

        private static void Reach(InkListItemContainer item)
        {
            var value = item.BoolValue;
            if (value != null) value.Value = true;
            else { item.Reached = true; item.OnReachChanged(); }
        }
    }
}
