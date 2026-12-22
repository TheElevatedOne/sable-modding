using System;
using System.Globalization;
using System.Linq;
using Picnic;
using Scarf;
using UnityEngine;

namespace Unmasked
{
    // The Travel section: the game's fast travel points, one remembered position, and getting unstuck.
    internal static class Travel
    {
        private static string[] names = Array.Empty<string>();
        private static string[] labels = Array.Empty<string>();
        private static int chosen;

        internal static void AddTo(ModPage page)
        {
            page.Choice("Travel", "Destination", "Every place the map can fast travel to, visited or not.", Destinations, () => chosen, i => chosen = i)
                .Button("Travel", "Travel there", "Fast travels to the destination above, like the map does. Sable and the bike are moved.", () =>
                {
                    Destinations();
                    if (chosen < names.Length) UnmaskedPlugin.Cheat(() => Cheats.FastTravel(names[chosen]));
                })
                .Button("Travel", "Save this position", "Remembers where Sable stands (kept between sessions).", Save)
                .Button("Travel", "Return to the saved position", "Travels back to the remembered position.", Return)
                .Info("Travel", "Saved position", "Where Return to the saved position goes.", () => Saved(out var p) ? Overlay.Format(p) : "none")
                .Button("Travel", "Go to the bike", "Travels to where the bike is.", () =>
                {
                    if (Bike.Exists) UnmaskedPlugin.Cheat(() => Cheats.Travel(Bike.Position + new Vector3(2f, 1f, 0f), Vector3.zero, Bike.Position, Bike.Transform.eulerAngles));
                })
                .Button("Travel", "Unstuck", "Lifts Sable 10 metres straight up.", () =>
                {
                    if (Player.Exists) UnmaskedPlugin.Cheat(() => Player.Teleport(Player.Position + Vector3.up * 10f));
                });
        }

        // Read when the page is built: the destinations only exist once a save is loaded.
        private static string[] Destinations()
        {
            if (names.Length == 0)
            {
                try { names = Cheats.FastTravelDestinations.Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray(); }
                catch (Exception e) { UnmaskedPlugin.Logger.LogError(e); }
                labels = names.Select(Words).ToArray();
            }
            return labels.Length > 0 ? labels : new[] { "(load a save first)" };
        }

        // "BeetleCliffs_Destination" -> "Beetle cliffs".
        private static string Words(string name)
        {
            var sb = new System.Text.StringBuilder();
            string n = name.Replace("_Destination", "").Replace("Destination", "").Replace('_', ' ').Trim();
            for (int i = 0; i < n.Length; i++)
            {
                if (i > 0 && char.IsUpper(n[i]) && char.IsLower(n[i - 1])) sb.Append(' ');
                sb.Append(i > 0 && char.IsUpper(n[i]) && (char.IsLower(n[i - 1]) || n[i - 1] == ' ') && i + 1 < n.Length && char.IsLower(n[i + 1]) ? char.ToLowerInvariant(n[i]) : n[i]);
            }
            return sb.Length > 0 ? sb.ToString() : name;
        }

        internal static void Save()
        {
            if (!Player.Exists) return;
            var p = Player.Position;
            UnmaskedPlugin.SavedPosition.Value = string.Format(CultureInfo.InvariantCulture, "{0:0.00} {1:0.00} {2:0.00}", p.x, p.y, p.z);
        }

        internal static void Return()
        {
            if (Saved(out var p)) UnmaskedPlugin.Cheat(() => Cheats.Travel(p));
        }

        private static bool Saved(out Vector3 p)
        {
            p = Vector3.zero;
            var parts = (UnmaskedPlugin.SavedPosition.Value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 3
                && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out p.x)
                && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out p.y)
                && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out p.z);
        }
    }
}
