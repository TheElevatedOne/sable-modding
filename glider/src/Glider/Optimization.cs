using System;
using BepInEx.Configuration;

namespace Glider
{
    // One independent optimization with its own config section and on/off switch, so a broken one can be turned off
    // without losing the rest. The switch works while the game runs, unless CanSwitchOff says otherwise.
    public abstract class Optimization
    {
        // Config section, e.g. "Rendering" or "Systems".
        public abstract string Category { get; }
        public abstract string Name { get; }
        public abstract string Description { get; }
        public virtual bool EnabledByDefault => true;

        // False if it changes something for good: switching it off then needs a restart.
        public virtual bool CanSwitchOff => true;

        // What it is doing right now, in a few words, for the settings page.
        public virtual string Status => "";

        public ConfigEntry<bool> Enabled { get; private set; }

        // Its own switch is on and so is Glider as a whole.
        public bool Wanted => Enabled.Value && Optimizations.On;

        // Its hooks are in place (they stay for the rest of the session).
        public bool Applied { get; private set; }

        // It is working right now.
        public bool Running { get; private set; }

        // Why it was stopped, or null.
        public string Error { get; private set; }

        private GliderPlugin plugin;

        internal void Bind(GliderPlugin plugin)
        {
            this.plugin = plugin;
            Enabled = plugin.Config.Bind(Category, Name, EnabledByDefault, Description + (CanSwitchOff ? "" : " (Switching it off needs a restart.)"));
            BindSettings(plugin.Config);
            Enabled.SettingChanged += (_, __) => Switch(Wanted);
        }

        // Extra config entries of this optimization.
        protected virtual void BindSettings(ConfigFile config) { }

        // Installs the hooks. Called once, the first time it is switched on.
        protected internal abstract void Apply(GliderPlugin plugin);

        // Called after it was switched on or off. Off has to put back everything it changed in the game.
        protected virtual void Switched(bool on) { }

        // Turns it on or off without touching the config (the setting does the same).
        public void Switch(bool on)
        {
            if (on == Running || (!on && !CanSwitchOff)) return;
            try
            {
                if (on && !Applied) { Apply(plugin); Applied = true; }
                Running = on;
                if (on) Error = null;
                Switched(on);
            }
            catch (Exception e) { Fail(e); }
        }

        // Stops it after an error: the game goes on without it.
        internal void Fail(Exception e)
        {
            if (Running && !CanSwitchOff)
            {
                // Something of the game depends on it by now.
                plugin.Log.LogError($"{Category}/{Name}: {e}");
                return;
            }
            Error = e.Message;
            plugin.Log.LogError($"{Category}/{Name} failed and was switched off: {e}");
            if (!Running) return;
            Running = false;
            try { Switched(false); }
            catch (Exception again) { plugin.Log.LogError($"{Category}/{Name} could not be undone: {again.Message}"); }
        }
    }
}
