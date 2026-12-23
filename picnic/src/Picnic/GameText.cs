using System.Text.RegularExpressions;
using Quadtree.TextProviders;
using TextProviders.Interface;

namespace Picnic
{
    // The game's own texts in the player's language. Keys are what the game's definitions hold, e.g.
    // QuestDestinationData.LocationNameKey or LocalisedText.LocalisationKey.
    public static class GameText
    {
        // The game's texts in its current language: one property per text, or null before they are loaded.
        public static ITextProvider Provider => TextProviderRetriever.Instance?.GetProvider();

        // Any text by key, or null if there is none.
        public static string Get(string key) => Look(key, p => p.GetText(key));

        // The name of a place by its key, or null if there is none.
        public static string Place(string key) => Look(key, p => p.GetLocationNameData(key));

        // Makes the name of one of the game's assets readable, for things that have no text of their own:
        // "AtomicCorePaletteData" -> "Atomic Core", "AtomicHeartMapIcon" -> "Atomic Heart".
        public static string Readable(string assetName)
        {
            if (string.IsNullOrEmpty(assetName)) return assetName;
            string s = Regex.Replace(assetName, @"\s*(PaletteData|Palette|Data|map ?icon|Destination|\(Clone\))\s*$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s.Replace('_', ' '), "(?<=[a-z0-9])(?=[A-Z])", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length == 0 ? assetName : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        private static string Look(string key, System.Func<ITextProvider, string> get)
        {
            if (string.IsNullOrEmpty(key)) return null;
            try { var text = Provider is { } p ? get(p) : null; return string.IsNullOrEmpty(text) ? null : text; }
            catch { return null; }      // the game's lookup throws for unknown keys
        }
    }
}
