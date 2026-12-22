using System;
using System.Collections.Generic;
using System.Linq;
using Picnic;
using Scarf;

namespace Unmasked
{
    // The Quests section: pick a quest that isn't finished, skip its current stage or all of it.
    internal static class QuestSkipper
    {
        private static readonly List<string> lists = new List<string>();
        private static string[] labels = Array.Empty<string>();
        private static int chosen;

        private static string last = "-";
        private static string previewFor, preview = "-";

        internal static void AddTo(ModPage page)
        {
            page.Choice("Quests", "Quest", "Quests that aren't finished: the one you follow first, then the active ones, then those not started.",
                    () => Labels(), () => Math.Min(chosen, Math.Max(0, labels.Length - 1)), i => chosen = i)
                .Info("Quests", "Stage", "How far the chosen quest is.", Stage)
                .Info("Quests", "Skipping does", "What the next stage's scene hands over or sets off, read from the game's story.", Preview)
                .Button("Quests", "Skip this stage", "Reaches the quest's next stage and does what its conversation does: gives its items, takes the ones you hand in, pays its reward, opens its doors. Never charges money.", () =>
                {
                    if (chosen >= lists.Count) return;
                    UnmaskedPlugin.Cheat(() => { var done = Quests.SkipStage(lists[chosen]); if (done != null) last = Short(done); });
                    previewFor = null;
                })
                .Button("Quests", "Finish this quest", "Skips every remaining stage, one after the other, each with what its conversation does.", () =>
                {
                    if (chosen >= lists.Count) return;
                    UnmaskedPlugin.Cheat(() =>
                    {
                        var done = Quests.Complete(lists[chosen]);
                        var parts = done.Select(Short).Where(t => t != "stage reached").Distinct().ToList();
                        last = parts.Count > 0 ? string.Join("; ", parts) : done.Count + " stages reached";
                    });
                    chosen = 0; previewFor = null;
                    page.Refresh();
                })
                .Info("Quests", "Last skip", "What the last skip did. Doors and machines far away react when you get near them.", () => last);
        }

        private static string Short(QuestSkip s)
        {
            var parts = new List<string>();
            if (s.Given.Count > 0) parts.Add("gave " + string.Join(", ", s.Given));
            if (s.Taken.Count > 0) parts.Add("took " + string.Join(", ", s.Taken));
            if (s.Money != 0) parts.Add(s.Money + " cuts");
            if (s.WorldEvents.Count > 0) parts.Add(string.Join(", ", s.WorldEvents));
            return parts.Count > 0 ? string.Join("; ", parts) : "stage reached";
        }

        // Playing the scene takes a moment: only when the next stage changed.
        private static string Preview()
        {
            if (chosen >= lists.Count) return "-";
            string next = Quests.Stages(lists[chosen]).FirstOrDefault(s => !s.Reached).Name;
            if (next == null) return "-";
            if (next == previewFor) return preview;
            previewFor = next;
            try
            {
                var p = Quests.Preview(next);
                string text = Short(p);
                preview = text != "stage reached" ? text : p.Scene != null ? "nothing to hand over" : "only marks the stage";
            }
            catch (Exception e) { UnmaskedPlugin.Logger.LogError(e); preview = "-"; }
            return preview;
        }

        // Read when the page is built (and again after a quest was finished).
        private static string[] Labels()
        {
            lists.Clear();
            var names = new List<string>();
            try
            {
                string tracked = Quests.TrackedQuestName;
                foreach (var q in Quests.All.Where(q => q.Status != QuestStatus.Completed && !string.IsNullOrEmpty(q.InkListName))
                             .OrderBy(q => q.Name == tracked ? 0 : q.Status == QuestStatus.Active ? 1 : 2).ThenBy(q => q.Name, StringComparer.OrdinalIgnoreCase))
                {
                    lists.Add(q.InkListName);
                    names.Add(q.Status == QuestStatus.Active ? q.Name : q.Name + " (not started)");
                }
            }
            catch (Exception e) { UnmaskedPlugin.Logger.LogError(e); }
            labels = names.Count > 0 ? names.ToArray() : new[] { "(load a save first)" };
            return labels;
        }

        private static string Stage()
        {
            if (chosen >= lists.Count) return "-";
            var stages = Quests.Stages(lists[chosen]).ToList();
            if (stages.Count == 0) return "-";
            int reached = stages.Count(s => s.Reached);
            string next = stages.FirstOrDefault(s => !s.Reached).Name;
            return next == null ? $"{reached} of {stages.Count}, finished" : $"{reached} of {stages.Count}, next: {next}";
        }
    }
}
