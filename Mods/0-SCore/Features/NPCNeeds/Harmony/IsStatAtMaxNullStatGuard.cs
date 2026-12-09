using HarmonyLib;

// Not "Harmony.NPCNeeds": that namespace would shadow the NPCNeeds class for code in Harmony.*.
namespace Harmony.NPCNeedsPatches
{
    /// <summary>
    /// IsStatAtMax reads target.Stats.Food / Water / Stamina without a null check. Only
    /// EntityPlayer creates PlayerEntityStats; every other EntityAlive gets the base EntityStats,
    /// where those stats are null (SCore adds Stamina for its own NPC classes only). Any buff that
    /// uses IsStatAtMax on such a stat, such as vanilla buffHealFood or buffHealWaterMax reaching
    /// an NPC, throws a NullReferenceException on every update.
    /// <para>
    /// The buffs.xml patch keeps the vanilla heal buffs off NPCs. This guard covers everything
    /// else: when the stat does not exist, the requirement fails, whether inverted or not, so the
    /// effect group is skipped. Players and existing stats run the vanilla method unchanged.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(IsStatAtMax))]
    [HarmonyPatch(nameof(IsStatAtMax.IsValid))]
    public class IsStatAtMaxNullStatGuard
    {
        private static bool Prefix(IsStatAtMax __instance, MinEventParams _params, ref bool __result)
        {
            var target = ResolveTarget(__instance, _params);
            var stats = target?.Stats;
            if (stats == null)
                return true; // No target: vanilla's base check already returns false.

            Stat stat;
            switch (__instance.stat)
            {
                case IsStatAtMax.StatTypes.Health:
                    stat = stats.Health;
                    break;
                case IsStatAtMax.StatTypes.Stamina:
                    stat = stats.Stamina;
                    break;
                case IsStatAtMax.StatTypes.Food:
                    stat = stats.Food;
                    break;
                case IsStatAtMax.StatTypes.Water:
                    stat = stats.Water;
                    break;
                default:
                    return true;
            }

            if (stat != null)
                return true;

            __result = false;
            return false;
        }

        // Mirrors TargetedCompareRequirementBase.IsValid, which only sets `target` once the
        // original runs.
        // global::, because SCore has a Harmony.EntityAlive namespace.
        private static global::EntityAlive ResolveTarget(IsStatAtMax requirement, MinEventParams _params)
        {
            if (_params == null)
                return null;
            switch (requirement.targetType)
            {
                case TargetedCompareRequirementBase.TargetTypes.other:
                    return _params.Other;
                case TargetedCompareRequirementBase.TargetTypes.instigator:
                    return _params.Instigator;
                default:
                    return _params.Self;
            }
        }
    }
}
