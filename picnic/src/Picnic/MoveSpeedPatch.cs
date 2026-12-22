using HarmonyLib;

namespace Picnic
{
    // See Cheats.AfterAnimatorMove.
    [HarmonyPatch(typeof(SableCharacterController), nameof(SableCharacterController.OnAnimatorMove))]
    internal static class MoveSpeedPatch
    {
        private static void Postfix(SableCharacterController __instance) => Cheats.AfterAnimatorMove(__instance);
    }
}
