using HarmonyLib;

namespace SimpleAutoFish
{
    [HarmonyPatch(typeof(SendClientInputSystem), "OnUpdate")]
    internal static class SendClientInputSystemPatch
    {
        [HarmonyPrefix]
        private static void Prefix(SendClientInputSystem __instance)
        {
            AutoFishController.BeginInputSample(__instance);
        }

        [HarmonyFinalizer]
        private static void Finalizer(SendClientInputSystem __instance)
        {
            AutoFishController.EndInputSample(__instance);
        }
    }

    [HarmonyPatch(typeof(MenuManager), "ApplicationFocusChanged")]
    internal static class MenuManagerFocusPatch
    {
        [HarmonyPrefix]
        private static bool Prefix()
        {
            if (AutoFishMod.Enabled
                && AutoFishMod.KeepFishingInBackground
                && AutoFishController.IsPlayerCurrentlyFishing())
            {
                return false;
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerInput))]
    internal static class PlayerInputPatches
    {
        [HarmonyPatch(nameof(PlayerInput.IsButtonCurrentlyDown))]
        [HarmonyPostfix]
        private static void IsButtonCurrentlyDownPostfix(PlayerInput.InputType inputType, ref bool __result)
        {
            if (!AutoFishController.InSendClientInput || inputType != PlayerInput.InputType.SECOND_INTERACT)
                return;

            if (AutoFishController.VirtualDown)
                __result = true;
            else if (AutoFishController.ForceRelease)
                __result = false;
        }

        [HarmonyPatch(nameof(PlayerInput.WasButtonPressedDownThisFrame))]
        [HarmonyPostfix]
        private static void WasButtonPressedDownThisFramePostfix(PlayerInput.InputType inputType, ref bool __result)
        {
            if (!AutoFishController.InSendClientInput || inputType != PlayerInput.InputType.SECOND_INTERACT)
                return;

            if (AutoFishController.VirtualPressedThisFrame)
                __result = true;
            else if (AutoFishController.ForceRelease)
                __result = false;
        }

        [HarmonyPatch(nameof(PlayerInput.WasButtonReleasedThisFrame))]
        [HarmonyPostfix]
        private static void WasButtonReleasedThisFramePostfix(PlayerInput.InputType inputType, ref bool __result)
        {
            if (!AutoFishController.InSendClientInput || inputType != PlayerInput.InputType.SECOND_INTERACT)
                return;

            if (AutoFishController.VirtualReleasedThisFrame)
                __result = true;
        }
    }
}
