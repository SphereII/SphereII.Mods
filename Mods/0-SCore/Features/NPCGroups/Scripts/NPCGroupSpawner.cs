using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>
/// Builds an NPC group when its leader is first spawned, from properties on the leader's entity
/// class. Nothing here runs for a class without NPCGroupFollowers or NPCGroupVehicle.
///
///   <property name="NPCGroupFollowers" value="npcBanditMates:2-4"/>
///       An entity group (or one entity class) and how many to roll from it, min-max (or one
///       number). A comma-separated list of entity classes spawns each of them once instead:
///       value="npcBanditA,npcBanditB".
///   <property name="NPCGroupSpawnRadius" value="2,6"/>       followers spawn this far from the leader (metres)
///   <property name="NPCGroupLeaderOrder" value="Wander"/>    optional order for the leader (Stay, Wander, Guard, Patrol)
///   <property name="NPCGroupVehicle" value="vehicle4x4Truck"/>  vehicle entity class or its placeable item
///   <property name="NPCGroupVehicleChance" value="0.5"/>     0-1, default 1
///   <property name="NPCGroupVehicleRadius" value="5,12"/>    metres from the leader
///   <property name="NPCGroupVehicleFuel" value="0.1,0.5"/>   fraction of a full tank, min,max
///   <property name="NPCGroupVehicleHealth" value="0.5,1"/>   fraction of full health, min,max
///
/// Followers need a follow task in their AI packages to actually follow: add the
/// NPCModGroupFollowV4 package (Config/utilityai.xml).
///
/// The group is built once: the leader and every follower carry the NPCGroup cvar, and a leader
/// restored from a save already has it, so a chunk reload never builds a second group.
/// </summary>
public static class NPCGroupSpawner
{
    public const string FollowersProperty = "NPCGroupFollowers";
    public const string SpawnRadiusProperty = "NPCGroupSpawnRadius";
    public const string LeaderOrderProperty = "NPCGroupLeaderOrder";
    public const string VehicleProperty = "NPCGroupVehicle";
    public const string VehicleChanceProperty = "NPCGroupVehicleChance";
    public const string VehicleRadiusProperty = "NPCGroupVehicleRadius";
    public const string VehicleFuelProperty = "NPCGroupVehicleFuel";
    public const string VehicleHealthProperty = "NPCGroupVehicleHealth";

    private const string AdvFeatureClass = "AdvancedNPCFeatures";
    private const string Feature = "NPCGroups";
    private const int MaxFollowers = 16;

    private static readonly HashSet<string> Warned = new HashSet<string>();

    /// <summary>Called after World.SpawnEntityInWorld on the server.</summary>
    public static void OnSpawned(World world, Entity entity)
    {
        if (!(entity is EntityAlive leader) || leader is EntityPlayer || leader is EntityVehicle) return;
        if (leader.Buffs == null || leader.IsDead()) return;
        if (NPCGroups.IsGroupMember(leader)) return; // a follower, or a leader restored from a save

        if (!EntityClass.list.TryGetValue(leader.entityClass, out var entityClass) || entityClass == null) return;
        var props = entityClass.Properties;
        var hasFollowers = props.Contains(FollowersProperty);
        var hasVehicle = props.Contains(VehicleProperty);
        if (!hasFollowers && !hasVehicle) return;

        // A sleeper volume sets its own population: its sleepers never bring a group.
        if (leader.IsSleeper) return;

        // The leader must save its cvars (SCore's NPC classes do; vanilla entities do not), or a
        // chunk reload would see no NPCGroup cvar and build a second group.
        if (!(leader is IEntityAliveSDX))
        {
            if (Warned.Add(entityClass.entityClassName + "/class"))
                Log.Warning($"[0-SCore] NPC group on {entityClass.entityClassName}: the leader must be an SCore NPC (EntityAliveSDXV4 or EntityAliveSDX); no group spawned.");
            return;
        }

        var groupId = leader.entityId;
        NPCGroups.JoinGroup(leader, groupId);

        var order = ReadOrder(props, entityClass.entityClassName);
        if (order != EntityUtilities.Orders.None)
        {
            leader.Buffs.SetCustomVar(NPCGroups.LeaderOrderCvar, (float)order);
            EntityUtilities.SetCurrentOrder(leader.entityId, order);
        }

        var followers = 0;
        if (hasFollowers)
        {
            var radius = ReadRange(props, SpawnRadiusProperty, new Vector2(2f, 6f));
            foreach (var classId in RollFollowers(props.GetString(FollowersProperty), entityClass.entityClassName))
            {
                if (SpawnFollower(world, leader, groupId, classId, radius, order)) followers++;
            }
        }

        EntityVehicle vehicle = null;
        if (hasVehicle)
        {
            var chance = props.Contains(VehicleChanceProperty)
                ? StringParsers.ParseFloat(props.GetString(VehicleChanceProperty))
                : 1f;
            if (UnityEngine.Random.value <= chance)
            {
                vehicle = NPCGroupVehicles.Spawn(leader, groupId, props.GetString(VehicleProperty),
                    ReadRange(props, VehicleRadiusProperty, new Vector2(5f, 12f)),
                    ReadRange(props, VehicleFuelProperty, new Vector2(0.1f, 0.5f)),
                    ReadRange(props, VehicleHealthProperty, new Vector2(0.5f, 1f)));
            }
        }

        AdvLogging.DisplayLog(AdvFeatureClass, Feature,
            $"Group {groupId}: {leader.EntityName} spawned with {followers} follower(s){(vehicle != null ? " and a " + vehicle.EntityName : "")}.");
    }

    private static bool SpawnFollower(World world, EntityAlive leader, int groupId, int classId, Vector2 radius,
        EntityUtilities.Orders leaderOrder)
    {
        var minRange = Mathf.Max(1, Mathf.RoundToInt(radius.x));
        var maxRange = Mathf.Max(minRange + 1, Mathf.RoundToInt(radius.y));
        if (!world.GetRandomSpawnPositionMinMaxToPosition(leader.position, minRange, maxRange, 0, false, out var pos))
            return false;

        if (!(EntityFactory.CreateEntity(classId, pos, new Vector3(0f, UnityEngine.Random.Range(0f, 360f), 0f)) is EntityAlive follower))
            return false;

        // Despawn the way the leader does: a biome group goes when the player leaves, as its leader does.
        follower.SetSpawnerSource(leader.GetSpawnerSource());

        // Marked before it enters the world, so this spawn hook skips it (no group of its own).
        follower.Buffs.SetCustomVar(NPCGroups.GroupCvar, groupId);
        if (leaderOrder != EntityUtilities.Orders.None)
            follower.Buffs.SetCustomVar(NPCGroups.LeaderOrderCvar, (float)leaderOrder);

        world.SpawnEntityInWorld(follower);
        NPCGroups.JoinGroup(follower, groupId);
        NPCGroups.SetGroupLeader(follower, leader);
        return true;
    }

    /// <summary>The entity class ids to spawn: "group:min-max", "group", or "classA,classB".</summary>
    private static List<int> RollFollowers(string value, string ownerClass)
    {
        var result = new List<int>();
        if (string.IsNullOrEmpty(value)) return result;

        if (value.Contains(","))
        {
            foreach (var name in value.Split(','))
            {
                var trimmed = name.Trim();
                if (trimmed.Length == 0) continue;
                var id = ClassIdOrWarn(trimmed, ownerClass);
                if (id != 0) result.Add(id);
            }

            return result;
        }

        var source = value.Trim();
        int min = 1, max = 1;
        var colon = source.LastIndexOf(':');
        if (colon > 0)
        {
            var count = source.Substring(colon + 1).Trim();
            source = source.Substring(0, colon).Trim();
            var dash = count.IndexOf('-');
            if (dash > 0)
            {
                int.TryParse(count.Substring(0, dash), NumberStyles.Integer, CultureInfo.InvariantCulture, out min);
                int.TryParse(count.Substring(dash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out max);
            }
            else
            {
                int.TryParse(count, NumberStyles.Integer, CultureInfo.InvariantCulture, out min);
                max = min;
            }
        }

        min = Mathf.Clamp(min, 0, MaxFollowers);
        max = Mathf.Clamp(Mathf.Max(min, max), 0, MaxFollowers);
        var total = UnityEngine.Random.Range(min, max + 1);

        var isGroup = EntityGroups.list.ContainsKey(source);
        var lastClassId = 0;
        for (var i = 0; i < total; i++)
        {
            var id = isGroup
                ? EntityGroups.GetRandomFromGroup(source, ref lastClassId)
                : ClassIdOrWarn(source, ownerClass);
            if (id == 0) break;
            result.Add(id);
        }

        return result;
    }

    private static int ClassIdOrWarn(string className, string ownerClass)
    {
        var id = EntityClass.FromString(className);
        if (EntityClass.list.ContainsKey(id)) return id;
        if (Warned.Add(ownerClass + "/" + className))
            Log.Warning($"[0-SCore] NPC group on {ownerClass}: '{className}' is not an entity group or entity class.");
        return 0;
    }

    private static EntityUtilities.Orders ReadOrder(DynamicProperties props, string ownerClass)
    {
        if (!props.Contains(LeaderOrderProperty)) return EntityUtilities.Orders.None;
        var value = props.GetString(LeaderOrderProperty);
        if (Enum.TryParse(value, true, out EntityUtilities.Orders order)) return order;
        if (Warned.Add(ownerClass + "/order"))
            Log.Warning($"[0-SCore] NPC group on {ownerClass}: '{value}' is not an order (Stay, Wander, Guard, Patrol).");
        return EntityUtilities.Orders.None;
    }

    /// <summary>"min,max" or one number; falls back to the default for anything unreadable.</summary>
    private static Vector2 ReadRange(DynamicProperties props, string name, Vector2 fallback)
    {
        if (!props.Contains(name)) return fallback;
        var parts = props.GetString(name).Split(',');
        if (!float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var min))
            return fallback;
        var max = min;
        if (parts.Length > 1 &&
            !float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out max))
            return fallback;
        return new Vector2(Mathf.Min(min, max), Mathf.Max(min, max));
    }
}
