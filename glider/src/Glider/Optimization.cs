using System;
using BepInEx.Configuration;

namespace Glider
{
    // One independent optimization with its own config section and on/off switch, so a broken one can be
    // turned off without losing the rest.
    public abstract class Optimization
    {
        // Config section, e.g. "Rendering" or "Systems".
        public abstract string Category { get; }
        public abstract string Name { get; }
        public abstract string Description { get; }
        public virtual bool EnabledByDefault => true;

        public ConfigEntry<bool> Enabled { get; private set; }
        public bool Applied { get; private set; }

        internal void Bind(ConfigFile config)
        {
            Enabled = config.Bind(Category, Name, EnabledByDefault, Description);
            BindSettings(config);
        }

        // Extra config entries of this optimization.
        protected virtual void BindSettings(ConfigFile config) { }

        protected internal abstract void Apply(GliderPlugin plugin);

        internal void TryApply(GliderPlugin plugin)
        {
            if (Applied || !Enabled.Value) return;
            try
            {
                Apply(plugin);
                Applied = true;
            }
            catch (Exception e)
            {
                plugin.Log.LogError($"{Category}/{Name} failed and was skipped: {e}");
            }
        }
    }
}
