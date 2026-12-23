using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Glider.Fixes
{
    // In every frame Unity's event system asks each piece of the user interface whether the mouse is over it, on foot and
    // on the bike as well, where there is nothing to click. While the mouse rests the answer stays the same, unless the
    // interface moves under it: ten looks a second are enough for that.
    public sealed class MouseRest : Optimization
    {
        public override string Category => "Systems";
        public override string Name => "LimitMouseChecks";
        public override string Description => "Look for the menu entry under the mouse ten times a second while the mouse rests, instead of every frame.";
        public override string Status => $"{skipped} looks saved";

        private const float Interval = 0.1f;

        private static bool active, pressed;
        private static int skipped;
        private static float last;
        private static Vector3 at;

        protected internal override void Apply(GliderPlugin plugin) =>
            plugin.Harmony.Patch(AccessTools.Method(typeof(StandaloneInputModule), "ProcessMouseEvent", new[] { typeof(int) }),
                                 new HarmonyMethod(typeof(MouseRest), nameof(Prefix)));

        protected override void Switched(bool on) { active = on; last = 0f; }

        private static bool Prefix()
        {
            if (!active) return true;
            float now = Engine.Now;
            var mouse = Engine.MousePosition;
            bool down = Engine.MouseButton(0) || Engine.MouseButton(1) || Engine.MouseButton(2);
            // The frame after a button was let go counts too: that is when a click happens.
            bool rests = mouse.x == at.x && mouse.y == at.y && !down && !pressed && !Engine.MouseScrolls && now - last < Interval;
            at = mouse;
            pressed = down;
            if (rests) { skipped++; return false; }
            last = now;
            return true;
        }
    }
}
