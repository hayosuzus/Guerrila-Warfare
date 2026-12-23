using System;
using HarmonyLib;
using UnityEngine;

namespace GuerillaWarfare
{
    [HarmonyPatch(typeof(MapDisplayFunctions), "BaseMapMode")]
    internal static class Patch_BaseMapMode
    {
        private static bool Prefix(FrameDisplayConfig config, LandTile t, ref Color __result)
        {
            try
            {
                if (GuerrillaCore.TryGetTint(config, t, out Color tinted))
                {
                    __result = tinted;
                    return false;
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Tint error: " + e);
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(LandTile), "ConquestThisTile")]
    internal static class Patch_ConquestThisTile
    {
        private static void Prefix(LandTile __instance, out Nation __state)
        {
            __state = __instance != null ? __instance.owner : null;
        }

        private static void Postfix(LandTile __instance, Nation attacker, Nation __state)
        {
            try
            {
                if (__instance != null && attacker != null && __instance.owner == attacker && __state != attacker)
                {
                    GuerrillaCore.OnTileConquered(__instance, __state, attacker);
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Conquest hook error: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(Events), "DestroyNation")]
    internal static class Patch_DestroyNation
    {
        private static void Postfix(object[] __args)
        {
            try
            {
                if (__args == null || __args.Length == 0)
                {
                    return;
                }
                Nation nation = __args[0] as Nation;
                Nation attacker = __args.Length > 1 ? __args[1] as Nation : null;
                GuerrillaCore.OnNationDestroyed(nation, attacker);
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] DestroyNation hook error: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(NationLogic), "TryToIntegrateOccupations")]
    internal static class Patch_BlockIntegration
    {
        private static bool Prefix(NationLogic __instance)
        {
            try
            {
                if (GuerrillaCore.ShouldBlockIntegration(__instance))
                {
                    return false;
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Integration hook error: " + e);
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Map), "CreateMapFromGameData")]
    internal static class Patch_ResetLoad
    {
        private static void Prefix()
        {
            GuerrillaCore.Reset();
        }
    }

    [HarmonyPatch(typeof(Map), "CreateEmptyMap")]
    internal static class Patch_ResetEmpty
    {
        private static void Prefix()
        {
            GuerrillaCore.Reset();
        }
    }
}
