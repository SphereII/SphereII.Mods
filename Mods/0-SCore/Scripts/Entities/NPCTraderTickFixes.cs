using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Fixes for what the base game's EntityTrader.OnUpdateLive does to every SCore NPC (they all
/// derive from EntityTrader). <see cref="BeforeTraderTick"/> runs in EntityAliveSDX and
/// EntityAliveSDXV4 OnUpdateLive, just before base.OnUpdateLive.
/// <para>
/// 1. The trader-area check (<see cref="NPCFixSettings.SkipTraderAreaCheck"/>): once an NPC has
/// stood inside a trader area, the trader tick scans 10 m every second and deletes the NPC if
/// another NPC of the same class with a lower entity id is in range. Two hired NPCs of one class
/// near a trader lose one. The fix parks the block's own timer (updateTime) so it never runs.
/// The same block holds the trader greeting and the compound's opening hours, so an NPC that
/// keeps trader hours (TraderInfo.UseOpenHours: a real trader) is never parked.
/// </para>
/// <para>
/// 2. The root hitbox (<see cref="NPCFixSettings.DropRootHitBox"/>): the game disables the
/// entity's root BoxCollider for NPCs with body-part colliders, but the trader tick turns it back
/// on every tick. It is bigger than the body, so hits land beside it and the interact ray sees a
/// box. The fix disables it once and drops the cached reference, as SCore already does at death,
/// so the trader tick finds nothing to re-enable. Only once the model shows an enabled E_BP_
/// body-part collider: a model without them keeps the box (checked up to 5 times, 2 s apart).
/// </para>
/// Ported from NPC Core (SdcsTraderAreaScanOffPatch, SdcsHitBoxOffPatch).
/// </summary>
public static class NPCTraderTickFixes
{
    private const float Parked = float.MaxValue;
    private const int MaxBodyPartChecks = 5;
    private const float BodyPartCheckSeconds = 2f;

    private sealed class BodyPartWatch
    {
        public int Checks;
        public float NextAt;
        public bool Kept;
    }

    private static readonly Dictionary<int, BodyPartWatch> Watches = new Dictionary<int, BodyPartWatch>();
    private static readonly List<Collider> Scan = new List<Collider>();

    public static void BeforeTraderTick(EntityTrader npc)
    {
        if (npc == null)
            return;
        try
        {
            ParkTraderAreaCheck(npc);
            DropRootHitBox(npc);
        }
        catch (Exception ex)
        {
            // Never let a fix stop the entity's update.
            Log.Warning($"[0-SCore] NPCTraderTickFixes failed for {npc.EntityName} ({npc.entityId}): {ex.Message}");
        }
    }

    /// <summary>Forget an entity's hitbox watch (it unloaded).</summary>
    public static void Forget(int entityId) => Watches.Remove(entityId);

    private static void ParkTraderAreaCheck(EntityTrader npc)
    {
        if (npc.updateTime == Parked || !NPCFixSettings.SkipTraderAreaCheck)
            return;
        if (npc.TraderInfo != null && npc.TraderInfo.UseOpenHours)
            return;
        npc.updateTime = Parked;
    }

    private static void DropRootHitBox(EntityTrader npc)
    {
        if (npc.nativeCollider == null || !NPCFixSettings.DropRootHitBox)
            return;

        var id = npc.entityId;
        if (!Watches.TryGetValue(id, out var watch))
        {
            watch = new BodyPartWatch();
            Watches[id] = watch;
        }

        var now = Time.time;
        if (watch.Kept || now < watch.NextAt)
            return;
        watch.Checks++;
        watch.NextAt = now + BodyPartCheckSeconds;

        if (CountBodyPartColliders(npc) == 0)
        {
            // Nothing else to hit, bump or talk to: keep the game's box.
            if (watch.Checks >= MaxBodyPartChecks)
                watch.Kept = true;
            return;
        }

        Watches.Remove(id);
        npc.nativeCollider.enabled = false;
        npc.nativeCollider = null;
    }

    private static int CountBodyPartColliders(EntityTrader npc)
    {
        Scan.Clear();
        npc.transform.GetComponentsInChildren(true, Scan);
        var count = 0;
        foreach (var collider in Scan)
        {
            if (collider == null || collider == npc.nativeCollider || collider is CharacterController)
                continue;
            if (collider.enabled && collider.gameObject.activeInHierarchy &&
                collider.tag.StartsWith("E_BP_", StringComparison.Ordinal))
                count++;
        }
        Scan.Clear();
        return count;
    }
}
