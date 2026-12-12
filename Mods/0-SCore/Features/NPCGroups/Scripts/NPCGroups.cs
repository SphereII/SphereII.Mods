using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// NPC groups: a leader NPC that spawns with followers, and optionally a vehicle.
///
/// A group is set up from properties on the LEADER's entity class (see NPCGroupSpawner) when the
/// leader is first spawned. Every member carries the <see cref="GroupCvar"/> cvar holding the group
/// id (the leader's entity id at spawn time). Followers are linked to the leader with the same
/// Leader / Owner cvars a hire uses, so the existing follow tasks, leader component and ally rules
/// work unchanged - but a group member is NOT treated as a player's hire:
///   - it never teleports to its leader (EntityAliveSDXV4 / EntityAliveSDX.CanTeleportToPlayer,
///     PathingUtils / SCoreUtils.TeleportToLeader),
///   - it keeps the spawner source it was given, so it despawns like the leader does
///     (EntityUtilities.ApplySpawnerSourceOnPostInit),
///   - it stays out of NPC Needs (NPCNeeds.ShouldHaveNeeds),
///   - it is not kept alive across a chunk unload (bWillRespawn).
///
/// When the leader dies, or has been missing for <see cref="MissingLeaderSeconds"/>, the nearest
/// living member is promoted and the others follow it instead.
///
/// Server side only. Members register themselves once a second from their update; the registry is
/// in memory and rebuilds itself as members load.
/// </summary>
public static class NPCGroups
{
    public const string GroupCvar = "NPCGroup";
    public const string LeaderOrderCvar = "NPCGroupLeaderOrder";

    private const string AdvFeatureClass = "AdvancedNPCFeatures";
    private const string Feature = "NPCGroups";

    private const float CheckIntervalSeconds = 1f;
    private const float MissingLeaderSeconds = 30f;

    // group id -> member entity ids (living, loaded; pruned lazily).
    private static readonly Dictionary<int, HashSet<int>> Members = new Dictionary<int, HashSet<int>>();
    private static readonly Dictionary<int, float> NextCheck = new Dictionary<int, float>();
    private static readonly Dictionary<int, float> LeaderMissingSince = new Dictionary<int, float>();
    private static readonly List<int> Scratch = new List<int>();

    // ── Membership ────────────────────────────────────────────────────────────

    public static int GetGroupId(EntityAlive entity)
    {
        if (entity == null || entity.Buffs == null) return 0;
        return (int)entity.Buffs.GetCustomVar(GroupCvar);
    }

    public static bool IsGroupMember(EntityAlive entity) => GetGroupId(entity) > 0;

    public static bool IsGroupMember(int entityId) =>
        IsGroupMember(GameManager.Instance.World?.GetEntity(entityId) as EntityAlive);

    public static void JoinGroup(EntityAlive entity, int groupId)
    {
        if (entity == null || entity.Buffs == null || groupId <= 0) return;
        entity.Buffs.SetCustomVar(GroupCvar, groupId);
        Register(groupId, entity.entityId);
    }

    /// <summary>
    /// Links a follower to its group leader. Same cvars and cache entry as a hire, without the
    /// player-only parts of EntityUtilities.SetLeader (the hired_ cvar on the leader, NPC Needs,
    /// the StaticSpawner exemption).
    /// </summary>
    public static void SetGroupLeader(EntityAlive follower, EntityAlive leader)
    {
        if (follower == null || leader == null || follower.Buffs == null) return;

        follower.Buffs.SetCustomVar("Leader", leader.entityId);
        follower.Buffs.SetCustomVar("Owner", leader.entityId);
        SphereCache.LeaderCache[follower.entityId] = leader;
        EntityUtilities.SetCurrentOrder(follower.entityId, EntityUtilities.Orders.Follow);
    }

    /// <summary>Makes a member the group's leader: no leader of its own, back on its own orders.</summary>
    private static void MakeLeader(EntityAlive member)
    {
        member.Buffs.RemoveCustomVar("Leader");
        member.Buffs.RemoveCustomVar("Owner");
        SphereCache.LeaderCache.Remove(member.entityId);

        var order = member.Buffs.GetCustomVar(LeaderOrderCvar);
        if (order > 0f)
            EntityUtilities.SetCurrentOrder(member.entityId, (EntityUtilities.Orders)(int)order);
        else
            member.Buffs.RemoveCustomVar("CurrentOrder");
    }

    // ── Registry ──────────────────────────────────────────────────────────────

    private static void Register(int groupId, int entityId)
    {
        if (!Members.TryGetValue(groupId, out var set))
        {
            set = new HashSet<int>();
            Members[groupId] = set;
        }

        set.Add(entityId);
    }

    private static void Unregister(int groupId, int entityId)
    {
        if (!Members.TryGetValue(groupId, out var set)) return;
        set.Remove(entityId);
        if (set.Count == 0) Members.Remove(groupId);
    }

    /// <summary>The group's living, loaded members (pruned as it goes).</summary>
    private static List<EntityAlive> LivingMembers(int groupId)
    {
        var result = new List<EntityAlive>();
        if (!Members.TryGetValue(groupId, out var set)) return result;

        var world = GameManager.Instance.World;
        Scratch.Clear();
        foreach (var id in set)
        {
            var member = world?.GetEntity(id) as EntityAlive;
            if (member == null || member.IsDead() || GetGroupId(member) != groupId)
                Scratch.Add(id);
            else
                result.Add(member);
        }

        foreach (var id in Scratch) set.Remove(id);
        if (set.Count == 0) Members.Remove(groupId);
        return result;
    }

    public static bool HasLivingMember(int groupId) => LivingMembers(groupId).Count > 0;

    public static void ClearForWorldUnload()
    {
        Members.Clear();
        NextCheck.Clear();
        LeaderMissingSince.Clear();
        NPCGroupVehicles.ClearForWorldUnload();
    }

    // ── Per-member tick ───────────────────────────────────────────────────────

    /// <summary>
    /// Called from a member's update (EntityAliveSDXV4's leader component, EntityAliveSDX). Cheap
    /// for non-members: one cvar read. Members check their leader once a second.
    /// </summary>
    public static void Tick(EntityAlive self)
    {
        if (self == null || self.isEntityRemote) return;
        var groupId = GetGroupId(self);
        if (groupId <= 0) return;

        if (self.IsDead())
        {
            Unregister(groupId, self.entityId);
            NextCheck.Remove(self.entityId);
            LeaderMissingSince.Remove(self.entityId);
            return;
        }

        var now = Time.time;
        if (NextCheck.TryGetValue(self.entityId, out var next) && now < next) return;
        NextCheck[self.entityId] = now + CheckIntervalSeconds;
        Register(groupId, self.entityId);

        var leaderId = (int)self.Buffs.GetCustomVar("Leader");
        if (leaderId <= 0) return; // the leader itself

        var leader = GameManager.Instance.World.GetEntity(leaderId) as EntityAlive;
        if (leader != null && !leader.IsDead())
        {
            LeaderMissingSince.Remove(self.entityId);
            return;
        }

        // A leader that is not loaded may only be in a chunk that has not loaded yet: give it time.
        if (leader == null)
        {
            if (!LeaderMissingSince.TryGetValue(self.entityId, out var since))
            {
                LeaderMissingSince[self.entityId] = now;
                return;
            }

            if (now - since < MissingLeaderSeconds) return;
        }

        LeaderMissingSince.Remove(self.entityId);
        ReplaceLeader(self, groupId, leaderId, leader != null ? leader.position : self.position);
    }

    /// <summary>
    /// The group lost its leader. If another member already leads (an earlier member promoted
    /// one), this member just follows it; otherwise the living member nearest the old leader is
    /// promoted and every member is re-pointed to it.
    /// </summary>
    private static void ReplaceLeader(EntityAlive self, int groupId, int oldLeaderId, Vector3 oldLeaderPos)
    {
        Unregister(groupId, oldLeaderId);
        var members = LivingMembers(groupId);

        EntityAlive newLeader = null;
        foreach (var member in members)
        {
            if (member.entityId == oldLeaderId) continue;
            if (member.Buffs.GetCustomVar("Leader") <= 0f)
            {
                newLeader = member; // already promoted
                break;
            }
        }

        if (newLeader == null)
        {
            var best = float.MaxValue;
            foreach (var member in members)
            {
                if (member.entityId == oldLeaderId) continue;
                var dist = (member.position - oldLeaderPos).sqrMagnitude;
                if (dist < best)
                {
                    best = dist;
                    newLeader = member;
                }
            }

            if (newLeader == null)
            {
                // Nobody left to lead: this member carries on alone.
                MakeLeader(self);
                return;
            }

            MakeLeader(newLeader);
            AdvLogging.DisplayLog(AdvFeatureClass, Feature,
                $"Group {groupId}: leader {oldLeaderId} lost; {newLeader.EntityName} ({newLeader.entityId}) now leads.");
        }

        foreach (var member in members)
        {
            if (member == newLeader) continue;
            if ((int)member.Buffs.GetCustomVar("Leader") == newLeader.entityId) continue;
            SetGroupLeader(member, newLeader);
        }

        if (self != newLeader && (int)self.Buffs.GetCustomVar("Leader") != newLeader.entityId)
            SetGroupLeader(self, newLeader);
    }
}
