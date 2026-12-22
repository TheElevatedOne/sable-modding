using System.Collections.Generic;
using GameTemplate;
using UnityEngine;

namespace Picnic
{
    // The game keeps its state and stats in named value assets (IntValue, FloatValue, BoolValue): stamina upgrades,
    // collected counts, tutorial flags, quest flags, money spent, ... These are saved with the game.
    //
    //   foreach (var name in Stats.Names) ...           every value the game knows
    //   Stats.GetInt("SomeCounter"); Stats.SetBool("SomeFlag", true);
    public static class Stats
    {
        private static Dictionary<string, ScriptableObject> byName;
        private static int builtFromCount = -1;

        // Every runtime value asset, by asset name.
        public static IReadOnlyDictionary<string, ScriptableObject> All
        {
            get { Build(); return byName; }
        }

        public static IEnumerable<string> Names => All.Keys;

        public static bool Exists(string name) => All.ContainsKey(name);

        // "Int", "Float", "Bool" or null when there is no such value.
        public static string TypeOf(string name)
        {
            if (!All.TryGetValue(name, out var so)) return null;
            if (so.TryCast<IntValue>() != null) return "Int";
            if (so.TryCast<FloatValue>() != null) return "Float";
            if (so.TryCast<BoolValue>() != null) return "Bool";
            return so.GetIl2CppType().Name;
        }

        public static IntValue Int(string name) => Find(name)?.TryCast<IntValue>();
        public static FloatValue Float(string name) => Find(name)?.TryCast<FloatValue>();
        public static BoolValue Bool(string name) => Find(name)?.TryCast<BoolValue>();

        public static int GetInt(string name, int fallback = 0) { var v = Int(name); return v != null ? v.Value : fallback; }
        public static float GetFloat(string name, float fallback = 0f) { var v = Float(name); return v != null ? v.Value : fallback; }
        public static bool GetBool(string name, bool fallback = false) { var v = Bool(name); return v != null ? v.Value : fallback; }

        public static bool SetInt(string name, int value) { var v = Int(name); if (v == null) return false; v.Value = value; return true; }
        public static bool SetFloat(string name, float value) { var v = Float(name); if (v == null) return false; v.Value = value; return true; }
        public static bool SetBool(string name, bool value) { var v = Bool(name); if (v == null) return false; v.Value = value; return true; }

        // Current value as text, whatever its type.
        public static string Describe(string name)
        {
            switch (TypeOf(name))
            {
                case "Int": return GetInt(name).ToString();
                case "Float": return GetFloat(name).ToString("0.###");
                case "Bool": return GetBool(name).ToString();
                case null: return null;
                default: return "(" + TypeOf(name) + ")";
            }
        }

        private static ScriptableObject Find(string name) => All.TryGetValue(name, out var so) ? so : null;

        private static void Build()
        {
            var list = SableGameManager.runtimeDataSOs;
            var saveList = Saves.Manager?.RuntimeDataToSave;
            int count = (list?.Cast<Il2CppSystem.Collections.Generic.ICollection<ScriptableObject>>().Count ?? 0) + (saveList?.Count ?? 0);
            if (byName != null && count == builtFromCount) return;
            builtFromCount = count;
            byName = new Dictionary<string, ScriptableObject>();
            if (saveList != null) foreach (var so in saveList) Add(so);
            if (list != null)
            {
                var asList = list.TryCast<Il2CppSystem.Collections.Generic.List<ScriptableObject>>();
                if (asList != null) foreach (var so in asList) Add(so);
                else
                {
                    var arr = list.TryCast<Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<ScriptableObject>>();
                    if (arr != null) foreach (var so in arr) Add(so);
                }
            }
        }

        private static void Add(ScriptableObject so)
        {
            if (so != null && !string.IsNullOrEmpty(so.name)) byName[so.name] = so;
        }
    }
}
