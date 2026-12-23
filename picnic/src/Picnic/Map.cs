using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Picnic
{
    // The map: the player's own markers and the places the game knows. To travel to a place see Cheats.FastTravel and
    // Cheats.Travel, to open the map see Menus.OpenMap.
    //
    // The game keeps map positions as world x and z (a Vector2); ToMap and ToWorld convert.
    public static class Map
    {
        // The game's marker system, or null before it is loaded.
        public static CustomMarkerManager Manager => Singletons.Get<CustomMarkerManager>();

        // The markers on the map and the compass.
        public static IEnumerable<CustomMarker> Markers
        {
            get
            {
                var list = Manager?.Markers;
                if (list == null) yield break;
                for (int i = 0; i < list.Count; i++) yield return list[i];
            }
        }

        // How many more markers fit. The game has a fixed set of marker symbols and every one can be used once.
        public static int FreeMarkers => Manager?.UnusedMarkerStylesCount ?? 0;

        // Puts a marker at a place in the world, with the next free symbol. Returns null if all of them are in use.
        public static CustomMarker AddMarker(Vector3 position)
        {
            var manager = Manager;
            if (manager == null || !manager.TryGetUnusedMarkerStyle(out int style)) return null;
            var marker = new CustomMarker { MapLocation = ToMap(position), StyleId = style };
            manager.AddMarker(marker);
            return marker;
        }

        public static void RemoveMarker(CustomMarker marker) { if (marker != null) Manager?.RemoveMarker(marker); }
        public static void ClearMarkers() => Manager?.ClearMarkers();

        // Every destination of the game: villages, ships, temples, camps and quest places, visited or not.
        public static IEnumerable<QuestDestinationData> Destinations => Resources.FindObjectsOfTypeAll<QuestDestinationData>();

        // The destination nearest to a place, ignoring height.
        public static QuestDestinationData Nearest(Vector3 position) =>
            Destinations.OrderBy(d => (d.MapLocation - ToMap(position)).sqrMagnitude).FirstOrDefault();

        // What the map calls a place, in the player's language.
        public static string NameOf(QuestDestinationData place) => GameText.Place(place?.LocationNameKey) ?? GameText.Readable(place?.name);

        public static Vector2 ToMap(Vector3 position) => new Vector2(position.x, position.z);

        // The point on the ground below or above a map position, or height 0 where nothing is loaded.
        public static Vector3 ToWorld(Vector2 map) => Ground(map, out var point) ? point : new Vector3(map.x, 0f, map.y);

        // The same, or false where nothing is loaded. Ground is whatever Sable can stand on, so also a roof or a bridge.
        public static bool Ground(Vector2 map, out Vector3 point)
        {
            int layers = Player.Exists ? Player.Character.GroundLayers.value : ~0;
            bool found = Physics.Raycast(new Vector3(map.x, 2000f, map.y), Vector3.down, out var hit, 4000f, layers, QueryTriggerInteraction.Ignore);
            point = found ? hit.point : default;
            return found;
        }

        // Ground distance in metres from Sable to a place.
        public static float Distance(Vector3 position) => (ToMap(position) - ToMap(Player.Position)).magnitude;
    }
}
