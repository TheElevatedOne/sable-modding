using System;
using HarmonyLib;

namespace Picnic
{
    // See Cheats.AfterAnimatorMove. The hook is only installed once a walking speed is set.
    internal static class MoveSpeedPatch
    {
        private static bool tried;

        internal static void Install()
        {
            if (tried) return;
            tried = true;
            try
            {
                PicnicPlugin.Instance.Harmony.Patch(AccessTools.Method(typeof(SableCharacterController), nameof(SableCharacterController.OnAnimatorMove)),
                    postfix: new HarmonyMethod(typeof(MoveSpeedPatch), nameof(Postfix)));
            }
            catch (Exception e) { PicnicLog.Error("MoveSpeed: " + e.Message); }
        }

        private static void Postfix(SableCharacterController __instance) => Cheats.AfterAnimatorMove(__instance);
    }
}
