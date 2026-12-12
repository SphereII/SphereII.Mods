using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The vehicle an NPC group can spawn with.
///
/// The vehicle is a normal, unowned EntityVehicle created the way ItemActionSpawnVehicle creates
/// one. It is tagged with its group id in its own item value's metadata (<see cref="MetaKey"/>),
/// which the vehicle saves with itself, so the link survives a reload without a separate save file.
///
/// Cleanup (server, checked every couple of seconds from the vehicle's update):
///   - a player has claimed it (it has an owner, which locking or placing from an item sets, or a
///     player is sitting in it): the tag is removed and the vehicle is the player's to keep;
///   - otherwise, once no living member of its group has been loaded for
///     <see cref="OrphanSeconds"/>, and no player is within <see cref="PlayerNearMetres"/>, the
///     vehicle is removed. It never vanishes in front of a player.
/// </summary>
public static class NPCGroupVehicles
{
    public const string MetaKey = "SCoreNPCGroup";

    private const string AdvFeatureClass = "AdvancedNPCFeatures";
    private const string Feature = "NPCGroups";

    private const float CheckIntervalSeconds = 2f;
    private const float OrphanSeconds = 120f;
    private const float PlayerNearMetres = 40f;
    private const int PlacementTries = 8;
    private const float MaxGroundStep = 1.25f;

    private static readonly Dictionary<int, float> NextCheck = new Dictionary<int, float>();
    private static readonly Dictionary<int, float> OrphanSince = new Dictionary<int, float>();

    public static void ClearForWorldUnload()
    {
        NextCheck.Clear();
        OrphanSince.Clear();
    }

    // ── Spawning ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Finds the vehicle entity class and its placeable item from either name: the item (for
    /// example vehicle4x4TruckPlaceable) or the vehicle entity class (vehicle4x4Truck).
    /// </summary>
    public static bool TryResolve(string name, out int entityClassId, out ItemClass item)
    {
        entityClassId = 0;
        item = null;
        if (string.IsNullOrEmpty(name)) return false;

        string entityName = null;
        var named = ItemClass.GetItemClass(name, true);
        var namedAction = SpawnAction(named);
        if (namedAction != null)
        {
            item = named;
            entityName = namedAction.entityToSpawn;
        }
        else
        {
            entityName = name;
            foreach (var candidate in ItemClass.list)
            {
                var action = SpawnAction(candidate);
                if (action == null || action.entityToSpawn != name) continue;
                item = candidate;
                break;
            }
        }

        if (item == null || string.IsNullOrEmpty(entityName)) return false;
        entityClassId = EntityClass.FromString(entityName);
        return EntityClass.list.ContainsKey(entityClassId);
    }

    private static ItemActionSpawnVehicle SpawnAction(ItemClass itemClass)
    {
        if (itemClass?.Actions == null) return null;
        foreach (var action in itemClass.Actions)
        {
            if (action is ItemActionSpawnVehicle spawn) return spawn;
        }

        return null;
    }

    /// <summary>Spawns the group's vehicle near the leader. Server only. Null when it could not.</summary>
    public static EntityVehicle Spawn(EntityAlive leader, int groupId, string vehicleName, Vector2 radius,
        Vector2 fuelFraction, Vector2 healthFraction)
    {
        var world = GameManager.Instance.World;
        if (world == null || leader == null) return null;

        if (!TryResolve(vehicleName, out var entityClassId, out var item))
        {
            Log.Warning($"[0-SCore] NPC group: '{vehicleName}' on {leader.EntityName} is not a vehicle or a vehicle item; no vehicle spawned.");
            return null;
        }

        // The game builds the vehicle's storage from its class's LootList while creating the
        // entity, and throws if that list is missing (a half-made vehicle is left ticking and
        // throwing every frame). Check it first.
        var vehicleClass = EntityClass.list[entityClassId];
        var lootList = vehicleClass.Properties.GetString(EntityClass.PropLootList);
        if (string.IsNullOrEmpty(lootList) || LootContainer.GetLootContainer(lootList) == null)
        {
            Log.Warning($"[0-SCore] NPC group: vehicle {vehicleClass.entityClassName} has no valid {EntityClass.PropLootList} ('{lootList}'); no vehicle spawned.");
            return null;
        }

        if (!VehicleManager.CanAddMoreVehicles()) return null;
        if (!TryFindSpot(world, leader.position, radius, out var spot)) return null;

        var yaw = Random.Range(0f, 360f);
        if (!(EntityFactory.CreateEntity(entityClassId, spot + Vector3.up * 0.25f, new Vector3(0f, yaw, 0f)) is EntityVehicle vehicle))
            return null;

        vehicle.SetSpawnerSource(EnumSpawnerSource.StaticSpawner);

        var itemValue = new ItemValue(item.Id, 1, 6, true);
        itemValue.SetMetadata(MetaKey, groupId);
        var parts = vehicle.GetVehicle();
        parts.SetItemValue(itemValue);

        // No SetOwner: an unowned vehicle anyone may take.
        // Health and fuel are also written into the item value (UseTimes / Meta, the fields the
        // vehicle saves them in), so re-applying the item value keeps them.
        var maxHealth = (int)vehicle.Stats.Health.BaseMax;
        var health = Mathf.Max(1, Mathf.RoundToInt(maxHealth * Mathf.Clamp01(Random.Range(healthFraction.x, healthFraction.y))));
        var fuel = parts.GetMaxFuelLevel() * Mathf.Clamp01(Random.Range(fuelFraction.x, fuelFraction.y));
        itemValue.UseTimes = maxHealth - health;
        itemValue.Meta = (int)(fuel * 50f);
        vehicle.Health = health;
        parts.SetFuelLevel(fuel);

        world.SpawnEntityInWorld(vehicle);
        AdvLogging.DisplayLog(AdvFeatureClass, Feature,
            $"Group {groupId}: spawned {vehicle.EntityName} ({vehicle.entityId}) at {spot}.");
        return vehicle;
    }

    /// <summary>A spot in range whose ground is roughly level across the vehicle's footprint.</summary>
    private static bool TryFindSpot(World world, Vector3 near, Vector2 radius, out Vector3 spot)
    {
        spot = Vector3.zero;
        var minRange = Mathf.Max(1, Mathf.RoundToInt(radius.x));
        var maxRange = Mathf.Max(minRange + 1, Mathf.RoundToInt(radius.y));

        for (var i = 0; i < PlacementTries; i++)
        {
            if (!world.GetRandomSpawnPositionMinMaxToPosition(near, minRange, maxRange, 0, false, out var pos))
                continue;

            var low = float.MaxValue;
            var high = float.MinValue;
            for (var dx = -2; dx <= 2; dx += 2)
            {
                for (var dz = -2; dz <= 2; dz += 2)
                {
                    var h = world.GetHeightAt(pos.x + dx, pos.z + dz);
                    low = Mathf.Min(low, h);
                    high = Mathf.Max(high, h);
                }
            }

            if (high - low > MaxGroundStep) continue;
            spot = pos;
            return true;
        }

        return false;
    }

    // ── Cleanup ───────────────────────────────────────────────────────────────

    /// <summary>Called from EntityVehicle.Update. Cheap for an untagged vehicle.</summary>
    public static void Check(EntityVehicle vehicle)
    {
        if (vehicle == null || vehicle.isEntityRemote || vehicle.IsDead()) return;
        var itemValue = vehicle.GetVehicle()?.itemValue;
        if (itemValue?.Metadata == null || itemValue.Metadata.Count == 0) return;
        if (!itemValue.TryGetMetadata(MetaKey, out int groupId) || groupId <= 0) return;

        var cm = SingletonMonoBehaviour<ConnectionManager>.Instance;
        if (cm == null || !cm.IsServer) return;

        var now = Time.time;
        var id = vehicle.entityId;
        if (NextCheck.TryGetValue(id, out var next) && now < next) return;
        NextCheck[id] = now + CheckIntervalSeconds;

        if (vehicle.GetOwner() != null || PlayerAboard(vehicle))
        {
            itemValue.Metadata.Remove(MetaKey);
            Forget(id);
            AdvLogging.DisplayLog(AdvFeatureClass, Feature,
                $"Group {groupId}: {vehicle.EntityName} ({id}) claimed by a player; it is no longer cleaned up.");
            return;
        }

        if (NPCGroups.HasLivingMember(groupId))
        {
            OrphanSince.Remove(id);
            return;
        }

        if (!OrphanSince.TryGetValue(id, out var since))
        {
            OrphanSince[id] = now;
            return;
        }

        if (now - since < OrphanSeconds) return;

        var world = GameManager.Instance.World;
        if (world.GetClosestPlayer(vehicle.position, PlayerNearMetres, false) != null) return;
        if (AnyoneAboard(vehicle)) return;

        Forget(id);
        AdvLogging.DisplayLog(AdvFeatureClass, Feature,
            $"Group {groupId}: no members left; removing {vehicle.EntityName} ({id}).");
        world.RemoveEntity(id, EnumRemoveEntityReason.Despawned);
    }

    private static void Forget(int vehicleId)
    {
        NextCheck.Remove(vehicleId);
        OrphanSince.Remove(vehicleId);
    }

    private static bool PlayerAboard(EntityVehicle vehicle)
    {
        for (var i = 0; i < vehicle.GetAttachMaxCount(); i++)
        {
            if (vehicle.GetAttached(i) is EntityPlayer) return true;
        }

        return false;
    }

    private static bool AnyoneAboard(EntityVehicle vehicle)
    {
        for (var i = 0; i < vehicle.GetAttachMaxCount(); i++)
        {
            if (vehicle.GetAttached(i) != null) return true;
        }

        return false;
    }
}
