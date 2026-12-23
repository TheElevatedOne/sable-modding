using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Picnic;
using Scarf;
using UnityEngine;

namespace Unmasked
{
    // The Travel section: the game's fast travel points, the player's map markers, remembered positions, and getting unstuck.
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
                .Choice("Travel", "Map marker", "The markers set on the map.", Markers, () => marker, i => marker = i)
                .Button("Travel", "Travel to the marker", "Travels to the marker above and sets Sable down on the ground there.", () =>
                {
                    var m = Map.Markers.Skip(marker).FirstOrDefault();
                    if (m != null) UnmaskedPlugin.Cheat(() => Cheats.TravelToMap(m.MapLocation));
                })
                .Button("Travel", "Save this position", "Remembers where Sable stands (kept between sessions).", () => { Save(); page.Refresh(); })
                .Choice("Travel", "Saved position", "The remembered positions, named after the nearest place.", Places, () => place, i => place = i)
                .Button("Travel", "Return to the saved position", "Travels back to the position above.", Return)
                .Button("Travel", "Forget the saved position", "Removes the position above from the list.", () => { Forget(); page.Refresh(); })
                .Button("Travel", "Go to the bike", "Travels to where the bike is.", () =>
                {
                    if (Bike.Exists) UnmaskedPlugin.Cheat(() => Cheats.Travel(Bike.Position + new Vector3(2f, 1f, 0f), Vector3.zero, Bike.Position, Bike.Transform.eulerAngles));
                })
                .Button("Travel", "Unstuck", "Lifts Sable 10 metres straight up.", () =>
                {
                    if (Player.Exists) UnmaskedPlugin.Cheat(() => Player.Teleport(Player.Position + Vector3.up * 10f));
                })
                .Button("Travel", "Go to the nearest chum egg", "Of the eggs around Sable that aren't collected yet.", () =>
                {
                    var egg = Chums.Nearest;
                    if (egg != null) UnmaskedPlugin.Cheat(() => Player.Teleport(egg.transform.position + Vector3.up));
                });
        }

        private static string[] Markers()
        {
            var all = Map.Markers.Select((m, i) => $"{i + 1}: {Map.NameOf(Map.Nearest(new Vector3(m.MapLocation.x, 0f, m.MapLocation.y))) ?? "marker"}, {(m.MapLocation - Map.ToMap(Player.Position)).magnitude:0} m away").ToArray();
            marker = Mathf.Clamp(marker, 0, Math.Max(0, all.Length - 1));
            return all.Length > 0 ? all : new[] { "(no markers on the map)" };
        }

        private static int marker, place;

        // Read when the page is built: the destinations only exist once a save is loaded.
        private static string[] Destinations()
        {
            if (names.Length == 0)
            {
                try
                {
                    // By the names on the map. Several of the game's assets can stand for one place.
                    var all = new List<(string Name, string Label, Vector3 At)>();
                    foreach (var p in Cheats.FastTravelPoints)
                    {
                        string name = p.name.Trim(), label = Map.NameOf(p) ?? name;
                        if (!all.Exists(o => o.Name == name || (o.Label == label && Vector3.Distance(o.At, p.PlayerFastTravelPosition) < 100f)))
                            all.Add((name, label, p.PlayerFastTravelPosition));
                    }
                    all = all.OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
                    names = all.Select(o => o.Name).ToArray();
                    labels = all.Select((o, i) => all.Take(i).Count(x => x.Label == o.Label) is > 0 and var n ? $"{o.Label} ({n + 1})" : o.Label).ToArray();
                }
                catch (Exception e) { UnmaskedPlugin.Logger.LogError(e); }
            }
            return labels.Length > 0 ? labels : new[] { "(load a save first)" };
        }

        // Saved positions: "x y z name" separated by semicolons.
        private static List<(Vector3 At, string Name)> List()
        {
            var list = new List<(Vector3, string)>();
            foreach (var entry in (UnmaskedPlugin.SavedPosition.Value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = entry.Trim().Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3 && Number(parts[0], out float x) && Number(parts[1], out float y) && Number(parts[2], out float z))
                    list.Add((new Vector3(x, y, z), parts.Length > 3 ? parts[3] : ""));
            }
            return list;
        }

        private static bool Number(string s, out float v) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        private static void Store(List<(Vector3 At, string Name)> list) => UnmaskedPlugin.SavedPosition.Value = string.Join("; ",
            list.Select(p => string.Format(CultureInfo.InvariantCulture, "{0:0.00} {1:0.00} {2:0.00} {3}", p.At.x, p.At.y, p.At.z, p.Name).Trim()));

        private static string[] Places()
        {
            var all = List().Select((p, i) => $"{i + 1}: {(p.Name.Length > 0 ? p.Name + ", " : "")}{Overlay.Format(p.At)}").ToArray();
            place = Mathf.Clamp(place, 0, Math.Max(0, all.Length - 1));
            return all.Length > 0 ? all : new[] { "(none)" };
        }

        internal static void Save()
        {
            if (!Player.Exists) return;
            var list = List();
            var near = Map.Nearest(Player.Position);
            list.Add((Player.Position, (Map.NameOf(near) ?? "").Replace(';', ',')));
            Store(list);
            place = list.Count - 1;
        }

        internal static void Return()
        {
            var list = List();
            if (list.Count > 0) UnmaskedPlugin.Cheat(() => Cheats.Travel(list[Mathf.Clamp(place, 0, list.Count - 1)].At));
        }

        private static void Forget()
        {
            var list = List();
            if (place >= list.Count) return;
            list.RemoveAt(place);
            Store(list);
        }
    }
}
