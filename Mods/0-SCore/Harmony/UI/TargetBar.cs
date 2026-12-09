using HarmonyLib;

namespace Harmony.UI
{
    /**
     * SCoreXuiC_TargetBar
     * 
     * This class includes a Harmony patch to reduce the fade time.
     */
    public class TargetBar
    {
        [HarmonyPatch(typeof(XUiC_TargetBar))]
        [HarmonyPatch(nameof(XUiC_TargetBar.Update))]
        public class TargetBarPrefix
        {
            public static bool Prefix(XUiC_TargetBar __instance, ref XUiView ___viewComponent, ref float ___noTargetFadeTimeMax)
            {
                ___noTargetFadeTimeMax = 0.1f;
                return true;
            }
        }

        /// <summary>
        /// The health bar names an SCore NPC by its own name (AdvancedNPCFeatures /
        /// TargetBarShowsNPCName, default off). The game shows an NPC's class name through
        /// Localization, so a class with no localization row shows the raw class name. A boss
        /// group, a player, and an NPC with no name of its own keep the game's text. Ported from NPC
        /// Core (SdcsTargetBarNamePatch).
        /// </summary>
        [HarmonyPatch(typeof(XUiC_TargetBar), nameof(XUiC_TargetBar.GetBindingValueInternal))]
        public class TargetBarNPCName
        {
            public static void Postfix(XUiC_TargetBar __instance, ref string value, string bindingName)
            {
                // Runs for every binding every frame the bar shows: the name compare comes first.
                if (bindingName != "name" || !NPCFixSettings.TargetBarShowsNPCName)
                    return;
                if (__instance.CurrentBossGroup != null)
                    return;
                var target = __instance.Target;
                if (target is not IEntityAliveSDX || target is EntityPlayer)
                    return;

                var name = target.EntityName;
                if (string.IsNullOrEmpty(name))
                    return;
                if (EntityClass.list.TryGetValue(target.entityClass, out var entityClass) &&
                    entityClass != null && name == entityClass.entityClassName)
                    return;
                value = name;
            }
        }
    }
}
