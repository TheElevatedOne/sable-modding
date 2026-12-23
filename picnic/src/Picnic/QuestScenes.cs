using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Story = Ink.Runtime.Story;

namespace Picnic
{
    // What reaching a quest stage through its story scene does (Quests.Preview) or did (Quests.SkipStage).
    public sealed class QuestSkip
    {
        // The stage that was asked for.
        public string Stage;
        // The story scene that was played through ("knot.stitch"), or null when no scene in the story script
        // reaches this stage (the world does: a pickup, a trigger, a machine).
        public string Scene;
        // True if the scene only gets to the stage when the player carries what it asks for, so it was played
        // as if they did.
        public bool Assumed;
        // Every stage the scene reaches, the asked one included.
        public List<string> Stages = new List<string>();
        // Items handed to the player, as the story writes them: "ClimbingBadge" or "ScrappersBadge, 2".
        public List<string> Given = new List<string>();
        // Items the scene takes from the player (only what they actually carry is taken).
        public List<string> Taken = new List<string>();
        // Money the scene pays out. Money a scene would charge is never taken.
        public int Money;
        // What the scene makes the world do (open a door, start a machine): the story's own event names. They
        // run when the object that listens for them is loaded, which can be later, near that place.
        public List<string> WorldEvents = new List<string>();
        // Story variables the scene sets, as name=value.
        public List<string> Variables = new List<string>();

        internal readonly List<(string Name, Il2CppSystem.Object Value)> VariableValues = new List<(string, Il2CppSystem.Object)>();

        public override string ToString()
        {
            var parts = new List<string>();
            if (Given.Count > 0) parts.Add("gave " + string.Join(" + ", Given));
            if (Taken.Count > 0) parts.Add("took " + string.Join(" + ", Taken));
            if (Money != 0) parts.Add("paid " + Money);
            if (WorldEvents.Count > 0) parts.Add("world: " + string.Join(" + ", WorldEvents));
            if (Stages.Count > 1) parts.Add("also reached " + string.Join(" + ", Stages.Where(s => s != Stage)));
            if (parts.Count == 0) parts.Add(Scene == null ? "no scene in the story, stage marked only" : "nothing to hand over");
            return Stage + ": " + string.Join("; ", parts);
        }
    }

    // Finds out what a quest stage's conversation does by playing it on a copy of the story.
    //
    // The game's quests live in one Ink story. A stage is reached by a line `activate(STAGE)` somewhere in a
    // conversation, and what the player gets there is written next to it as tags (#inventory_add: Item, #add_money,
    // #some_door). Which of several lines run depends on conditions and on the choices made. So instead of
    // guessing from the text, a second Story object is built from the same script, given the real story's state,
    // started at the scene that holds the activate line, and played with every choice tried until the stage is
    // reached. The tags met on that path are what the scene does.
    internal static class QuestScenes
    {
        private static Story sim, real;
        private static IntPtr simSource;
        private static Dictionary<string, List<string>> sites;      // stage -> scenes that can reach it
        private static Dictionary<string, List<string>> exact;      // stage -> the very places of its activate lines
        private static readonly List<string> globals = new List<string>();
        private static readonly HashSet<string> externals = new HashSet<string>();
        private static readonly List<object> keepAlive = new List<object>();
        private static bool assume;

        // Tags that only direct the conversation's presentation.
        private static readonly Regex Presentation = new Regex(
            @"^gesture|cam($|_)|_cam|Camera|\.mp3$|^PersonalReply|^Start|^Store|^message_|face_shot|^end_scene$|^tutorial_choice$|^cut_to_|" +
            @"_(angry|sad|happy|confused|ecstatic|explaining|dismissive|speaking|talking|greeting|shrug)$|" +
            @"^(status|stage|locations|name|items|hundred|sable_compass|chum_cutscene|mask_caster_cutscene)$|^gliding_stone", RegexOptions.Compiled);

        private sealed class Run
        {
            public string Flow;
            public bool Assumed;
            public readonly List<string> Tags = new List<string>();
            public List<string> NewStages;
            public readonly List<(string, Il2CppSystem.Object, string)> Vars = new List<(string, Il2CppSystem.Object, string)>();
        }

        internal static bool Knows(string stage)
        {
            try { return Prepare() && sites.ContainsKey(stage); }
            catch (Exception e) { Note("looking up " + stage, e); return false; }
        }

        // The game's scripts contain dead ends that a real playthrough never reaches: running into one is normal here
        // and only worth a line when something is being looked for.
        private static void Note(string what, Exception e) => PicnicLog.Debug($"QuestScenes: {what}: {e.Message}");

        internal static QuestSkip Find(string stage)
        {
            try
            {
                if (!Prepare() || !sites.TryGetValue(stage, out var flows)) return null;
                string state = real.state.ToJson();
                Run best = null;
                foreach (bool pass in new[] { false, true })
                {
                    assume = pass;
                    foreach (var flow in flows)
                    {
                        var run = TryFlow(flow, stage, state);
                        if (run != null && (best == null || run.NewStages.Count < best.NewStages.Count)) best = run;
                        if (best != null && best.NewStages.Count == 1) break;
                    }
                    if (best != null) break;
                }
                // The scene does not get there from its start (its choices are closed as things stand, say because
                // earlier stages are missing too): play from the place of the activate line itself.
                if (best == null && exact.TryGetValue(stage, out var places))
                    foreach (var place in places)
                    {
                        var run = TryFlow(place, stage, state);
                        if (run != null && (best == null || run.NewStages.Count < best.NewStages.Count)) best = run;
                        if (best != null && best.NewStages.Count == 1) break;
                    }
                assume = false;
                return best == null ? null : Describe(best, stage);
            }
            catch (Exception e)
            {
                assume = false;
                PicnicLog.Warn("Quest scene for " + stage + " could not be played: " + e.Message);
                return null;
            }
        }

        private static Run TryFlow(string flow, string stage, string state)
        {
            try
            {
                sim.state.LoadJson(state);
                var before = Stages();
                var varsBefore = Variables();
                sim.ChoosePathString(flow, true, (Il2CppReferenceArray<Il2CppSystem.Object>)null);
                var run = new Run { Flow = flow, Assumed = assume };
                int budget = 150;
                if (!Search(run.Tags, stage, 0, ref budget, 0)) return null;
                run.NewStages = Stages().Where(s => !before.Contains(s)).ToList();
                if (!run.NewStages.Contains(stage)) return null;
                var varsAfter = Variables();
                for (int i = 0; i < globals.Count; i++)
                    if (varsAfter[i].Text != varsBefore[i].Text && varsAfter[i].Value != null) run.Vars.Add((globals[i], varsAfter[i].Value, varsAfter[i].Text));
                return run;
            }
            catch (Exception e)
            {
                PicnicLog.Debug("scene " + flow + ": " + e.Message);
                return null;
            }
        }

        // Plays on from the current point. At a choice every option is tried (depth first) until the stage is
        // reached; after that the scene is played to its end taking the first option.
        private static bool Search(List<string> tags, string stage, int depth, ref int budget, int after)
        {
            int steps = 0;
            while (true)
            {
                bool failed = false;
                while (steps++ < 400)
                {
                    try { if (!sim.canContinue) break; sim.Continue(); }
                    catch (Exception e) { Note("story", e); failed = true; break; }
                    Collect(tags);
                }
                try { if (sim.hasError) sim.ResetErrors(); } catch (Exception e) { Note("reset errors", e); }
                bool reached = Stages().Contains(stage);
                int n = 0;
                if (!failed && steps < 400) { try { n = sim.currentChoices?.Count ?? 0; } catch (Exception e) { Note("choices", e); } }
                if (n == 0) return reached;
                if (reached)
                {
                    if (after++ >= 4) return true;
                    try { sim.ChooseChoiceIndex(0); } catch (Exception e) { Note("first choice", e); return true; }
                    continue;
                }
                if (depth >= 6 || budget <= 0) return false;
                string saved = sim.state.ToJson();
                int mark = tags.Count;
                for (int i = 0; i < n; i++)
                {
                    if (budget-- <= 0) return false;
                    try
                    {
                        sim.ChooseChoiceIndex(i);
                        if (Search(tags, stage, depth + 1, ref budget, after)) return true;
                    }
                    catch (Exception e) { Note("choice " + i, e); }
                    sim.state.LoadJson(saved);
                    tags.RemoveRange(mark, tags.Count - mark);
                }
                return false;
            }
        }

        private static void Collect(List<string> tags)
        {
            var current = sim.currentTags;
            if (current == null) return;
            for (int i = 0; i < current.Count; i++)
            {
                string tag = current[i]?.Trim();
                if (string.IsNullOrEmpty(tag)) continue;
                // The Mask Caster's cutscene hands over the mask named in this variable.
                if (tag == "mask_caster_cutscene")
                {
                    string mask = sim.variablesState["mask_caster_cutscene_item"]?.ToString();
                    if (!string.IsNullOrEmpty(mask)) tags.Add("inventory_add: " + mask);
                }
                else tags.Add(tag);
            }
        }

        private static HashSet<string> Stages()
        {
            var set = new HashSet<string>();
            string text = sim.variablesState["AllQuestStates"]?.ToString();
            if (text != null) foreach (var s in text.Split(',')) { var t = s.Trim(); if (t.Length > 0) set.Add(t); }
            return set;
        }

        private static List<(Il2CppSystem.Object Value, string Text)> Variables()
        {
            var list = new List<(Il2CppSystem.Object, string)>(globals.Count);
            var vars = sim.variablesState;
            foreach (var name in globals)
            {
                Il2CppSystem.Object v = null;
                try { v = vars[name]; } catch (Exception e) { Note("variable " + name, e); }
                list.Add((v, v?.ToString()));
            }
            return list;
        }

        private static QuestSkip Describe(Run run, string stage)
        {
            var skip = new QuestSkip { Stage = stage, Scene = run.Flow, Assumed = run.Assumed, Stages = run.NewStages };
            foreach (var tag in run.Tags)
            {
                int colon = tag.IndexOf(':');
                string name = (colon < 0 ? tag : tag.Substring(0, colon)).Trim();
                string arg = colon < 0 ? "" : tag.Substring(colon + 1).Trim();
                switch (name)
                {
                    case "inventory_add": skip.Given.Add(arg); break;
                    case "inventory_remove": skip.Taken.Add(arg); break;
                    case "inventory_remove_all": skip.Taken.Add(arg + ", all"); break;
                    case "add_money": if (int.TryParse(arg, out int m)) skip.Money += m; break;
                    case "subtract_money": case "inventory_remove_money": break;
                    default:
                        if (!Presentation.IsMatch(name) && !skip.WorldEvents.Contains(tag)) skip.WorldEvents.Add(tag);
                        break;
                }
            }
            foreach (var (name, value, text) in run.Vars)
            {
                if (name == "AllQuestStates" || name == "SpeakerName" || name == "mask_caster_cutscene_item" || name.StartsWith("_") ||
                    name.IndexOf("debug", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                string type;
                try { type = value.GetIl2CppType().FullName; } catch (Exception e) { Note("type of " + name, e); continue; }
                if (type != "System.Int32" && type != "System.Single" && type != "System.Boolean" && type != "System.String") continue;
                // Played with made-up amounts, counters would be made up too: keep only switches.
                if (run.Assumed && text != "0" && text != "1" && text != "True" && text != "False") continue;
                skip.Variables.Add(name + "=" + text);
                skip.VariableValues.Add((name, value));
            }
            return skip;
        }

        // ---- setup

        private static bool Prepare()
        {
            real = InkContainer._story;
            var ink = Quests.Ink;
            var file = ink?.InkFile;
            if (real == null || file == null) return false;
            if (sim != null && simSource == real.Pointer) return true;

            string json = file.text;
            if (string.IsNullOrEmpty(json)) return false;
            json = json.TrimStart('﻿');
            Index(json);
            sim = new Story(json) { allowExternalFunctionFallbacks = true };
            simSource = real.Pointer;
            foreach (var name in externals)
            {
                string n = name;
                Func<Il2CppReferenceArray<Il2CppSystem.Object>, Il2CppSystem.Object> f = args => External(n, args);
                Story.ExternalFunction bound = f;
                keepAlive.Add(f); keepAlive.Add(bound);
                sim.BindExternalFunctionGeneral(n, bound);
            }
            PicnicLog.Info($"Quest scenes: {sites.Count} stages have a scene in the story, {externals.Count} game functions, {globals.Count} variables");
            return true;
        }

        // The story asks the game things (how many of an item, how much money). First pass: the game's own answers.
        // Second pass (assume): as if the player carried everything a scene asks for.
        private static Il2CppSystem.Object External(string name, Il2CppReferenceArray<Il2CppSystem.Object> args)
        {
            try
            {
                if (assume)
                {
                    switch (name)
                    {
                        case "inventory_get_quantity": case "fish_count": return Box(99);
                        case "inventory_get_money": return Box(99999);
                        case "has_bike_parts": case "player_has_delivered": case "player_has_fish_to_deliver":
                        case "player_has_butterflies_to_deliver": case "delivered_all_fish": case "delivered_all_butterflies": return Box(true);
                    }
                }
                var table = real?._externals;
                if (table != null && table.TryGetValue(name, out var f) && f != null) return f.Invoke(args);
            }
            catch (Exception e) { PicnicLog.Debug("story function " + name + ": " + e.Message); }
            return Box(0);
        }

        private static Il2CppSystem.Object Box(int v) => new Il2CppSystem.Int32 { m_value = v }.BoxIl2CppObject();
        private static Il2CppSystem.Object Box(bool v) => new Il2CppSystem.Boolean { m_value = v }.BoxIl2CppObject();

        // Reads the compiled story once: which scene holds `activate(STAGE)` for each stage, the global variables
        // and the functions the story expects from the game.
        private static void Index(string json)
        {
            var direct = new Dictionary<string, List<string>>();          // flow -> stages activated in it
            var calls = new Dictionary<string, HashSet<string>>();         // flow -> story functions it calls
            var order = new List<string>();
            globals.Clear(); externals.Clear();
            var stages = new HashSet<string>();
            exact = new Dictionary<string, List<string>>();
            void Place(string stage, string path)
            {
                if (stage == null || path == null || path.IndexOf('.') < 0) return;
                if (!exact.TryGetValue(stage, out var list)) exact[stage] = list = new List<string>();
                if (list.Contains(path)) return;
                // Whole containers first, single lines after them.
                if (char.IsDigit(path[path.Length - 1]) && path.Substring(path.LastIndexOf('.') + 1).All(char.IsDigit)) list.Add(path);
                else list.Insert(list.TakeWhile(x => !x.Substring(x.LastIndexOf('.') + 1).All(char.IsDigit)).Count(), path);
            }

            using (var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 1024 }))
            {
                var rootElement = doc.RootElement;
                if (rootElement.TryGetProperty("listDefs", out var lists))
                    foreach (var list in lists.EnumerateObject())
                        foreach (var item in list.Value.EnumerateObject()) stages.Add(item.Name);

                void Walk(JsonElement container, string flow, int depth, string path)
                {
                    int count = container.GetArrayLength();
                    JsonElement previous = default, beforePrevious = default;
                    int k = 0;
                    foreach (var e in container.EnumerateArray())
                    {
                        bool last = ++k == count;
                        if (last)
                        {
                            // A container ends with null or with its named parts (knots, stitches, choice bodies).
                            if (e.ValueKind != JsonValueKind.Object) break;
                            foreach (var part in e.EnumerateObject())
                            {
                                if (part.Value.ValueKind != JsonValueKind.Array) continue;
                                string next = flow;
                                if (depth == 0) next = part.Name;
                                else if (depth == 1 && !Regex.IsMatch(part.Name, @"^(c|g)-\d+$")) next = flow + "." + part.Name;
                                Walk(part.Value, next, depth + 1, path == null ? part.Name : path + "." + part.Name);
                            }
                            break;
                        }
                        // The line itself ("ev", stage, activate): past whatever guards the top of its container.
                        string Line() => path != null && beforePrevious.ValueKind == JsonValueKind.String && beforePrevious.GetString() == "ev" ? path + "." + (k - 3) : null;
                        if (e.ValueKind == JsonValueKind.Array) Walk(e, flow, depth < 2 ? 2 : depth + 1, path == null ? (k - 1).ToString() : path + "." + (k - 1));
                        else if (e.ValueKind == JsonValueKind.Object)
                        {
                            if (e.TryGetProperty("f()", out var fn))
                            {
                                string f = fn.GetString();
                                if (f == "activate" && previous.ValueKind == JsonValueKind.Object)
                                {
                                    if (previous.TryGetProperty("VAR?", out var one)) { Add(direct, order, flow, one.GetString()); Place(one.GetString(), path); Place(one.GetString(), Line()); }
                                    else if (previous.TryGetProperty("list", out var many) && many.ValueKind == JsonValueKind.Object)
                                        foreach (var item in many.EnumerateObject())
                                        {
                                            int dot = item.Name.IndexOf('.');
                                            Add(direct, order, flow, dot < 0 ? item.Name : item.Name.Substring(dot + 1));
                                            Place(dot < 0 ? item.Name : item.Name.Substring(dot + 1), path);
                                            Place(dot < 0 ? item.Name : item.Name.Substring(dot + 1), Line());
                                        }
                                }
                                else
                                {
                                    if (!calls.TryGetValue(flow ?? "", out var set)) calls[flow ?? ""] = set = new HashSet<string>();
                                    set.Add(f);
                                }
                            }
                            else if (e.TryGetProperty("x()", out var ext)) externals.Add(ext.GetString());
                            else if (flow == "global decl" && e.TryGetProperty("VAR=", out var decl)) globals.Add(decl.GetString());
                        }
                        beforePrevious = previous;
                        previous = e;
                    }
                }
                Walk(rootElement.GetProperty("root"), null, 0, null);
            }

            // An activate inside a story function belongs to the scenes that call the function.
            var functions = new HashSet<string>(calls.Values.SelectMany(s => s));
            sites = new Dictionary<string, List<string>>();
            foreach (var flow in order)
            {
                var starts = new List<string>();
                string knot = flow.Split('.')[0];
                if (functions.Contains(knot))
                {
                    foreach (var caller in calls) if (caller.Value.Contains(knot) && caller.Key.Length > 0 && !functions.Contains(caller.Key.Split('.')[0])) starts.Add(caller.Key);
                }
                else starts.Add(flow);
                foreach (var stage in direct[flow])
                {
                    if (!stages.Contains(stage)) continue;
                    if (!sites.TryGetValue(stage, out var list)) sites[stage] = list = new List<string>();
                    foreach (var s in starts) if (!list.Contains(s)) list.Add(s);
                }
            }
        }

        private static void Add(Dictionary<string, List<string>> direct, List<string> order, string flow, string stage)
        {
            if (flow == null || stage == null) return;
            if (!direct.TryGetValue(flow, out var list)) { direct[flow] = list = new List<string>(); order.Add(flow); }
            if (!list.Contains(stage)) list.Add(stage);
        }
    }
}
