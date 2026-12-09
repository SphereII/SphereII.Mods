using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A melee weapon's real reach, read the way the swing reads it (AdvancedNPCFeatures /
/// UseMeleeMaxRange). Ported from NPC Core (SdcsMeleeRange).
/// <para>
/// ItemActionDynamic sets its Range field from the MaxRange passive at every swing, and the
/// action object is shared by every entity holding that item class. So the field is 0 before
/// anyone has swung (SCore then used 1.5 m) and afterwards holds the last swinger's value, with
/// that entity's perks and buffs. The range gate then disagrees with the swing: out of reach in
/// the gate, a hit in the swing, or the other way round.
/// </para>
/// <para>
/// This reads EffectManager.GetValue(MaxRange, ...) for this holder, as the swing does. An
/// old-style ItemActionMelee swings with its own XML Range and never reads MaxRange (on SCore's
/// legacy NPC guns MaxRange is the gun's range), so it keeps that field. The value is cached per
/// NPC and re-read on a weapon change or every 2 s, since EffectManager walks the effect groups.
/// </para>
/// </summary>
public static class NPCMeleeReach
{
    private const float RefreshSeconds = 2f;

    private struct Entry
    {
        public ItemClass Item;
        public int ActionIndex;
        public float Reach;
        public float ReadAt;
    }

    private static readonly Dictionary<int, Entry> Cache = new Dictionary<int, Entry>();

    /// <summary>The held weapon's melee reach for this NPC, or <paramref name="fallback"/> if it has none.</summary>
    public static float Get(EntityAlive self, int actionIndex, float fallback)
    {
        var held = self?.inventory?.holdingItem;
        if (held?.Actions == null || actionIndex < 0 || actionIndex >= held.Actions.Length)
            return fallback;

        var now = Time.time;
        if (Cache.TryGetValue(self.entityId, out var entry) && entry.Item == held &&
            entry.ActionIndex == actionIndex && now - entry.ReadAt < RefreshSeconds)
            return entry.Reach;

        var reach = Read(self, held.Actions[actionIndex]);
        if (reach <= 0f)
            reach = fallback;
        Cache[self.entityId] = new Entry { Item = held, ActionIndex = actionIndex, Reach = reach, ReadAt = now };
        return reach;
    }

    public static void Forget(int entityId) => Cache.Remove(entityId);

    private static float Read(EntityAlive self, ItemAction action)
    {
        switch (action)
        {
            case ItemActionDynamic dynamic:
                return EffectManager.GetValue(PassiveEffects.MaxRange, self.inventory.holdingItemItemValue,
                    dynamic.RangeDefault, self, null, default(FastTags<TagGroup.Global>));
            case ItemActionMelee melee:
                return melee.Range;
            default:
                return 0f;
        }
    }
}
