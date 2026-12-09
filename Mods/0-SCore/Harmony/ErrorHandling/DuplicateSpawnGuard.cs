using System;
using HarmonyLib;

namespace Harmony.ErrorHandling
{
    /// <summary>
    /// Multiplayer client fix for a base-game bug (AdvancedNPCFeatures / FixDuplicateSpawn,
    /// default on). Ported from NPC Core (DupSpawnPatches).
    /// <para>
    /// When an entity leaves a client's tracking range, the server sends a remove, and when it comes
    /// back, a spawn for the same id. If the client missed the remove, the old object is still in
    /// World.Entities, so SpawnEntityInWorld -> Entities.Add throws "An item with the same key has
    /// already been added". Nothing catches that in the client's packet loop: the new object is left
    /// frozen and half-built in the world, and the rest of the packet batch is dropped. A hired NPC
    /// riding along with a driving leader crosses other players' range again and again, leaving a
    /// ghost each time.
    /// </para>
    /// <para>
    /// The fix removes the stale object through the game's own client remove path (the one
    /// NetPackageEntityRemove uses, which cleans up the tick list, chunks, nav object and map icon),
    /// then lets the original register the new one. Only on a client, never for players (they have
    /// their own re-key path, and unloading one would unmap a connected player), and never when the
    /// same object comes in again. The lookup is Entities.dict.TryGetValue, never World.GetEntity,
    /// which would force-complete a pending creation in the middle of the packet loop.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(World), nameof(World.SpawnEntityInWorld), new[] { typeof(Entity) })]
    public static class DuplicateSpawnGuard
    {
        private static bool Prefix(World __instance, Entity _entity)
        {
            try
            {
                if (_entity == null || _entity is EntityPlayer || __instance?.Entities?.dict == null)
                    return true;
                if (!__instance.IsRemote())
                    return true; // on the server a same-id re-add is a real bug and should stay loud
                if (!__instance.Entities.dict.TryGetValue(_entity.entityId, out var stale) || stale == null)
                    return true;
                if (ReferenceEquals(stale, _entity) || !NPCFixSettings.FixDuplicateSpawn)
                    return true;

                __instance.RemoveEntity(_entity.entityId, EnumRemoveEntityReason.Unloaded);
                Log.Warning($"[0-SCore] Duplicate spawn of {EntityClass.GetEntityClassName(_entity.entityClass)} ({_entity.entityId}): " +
                            $"replaced the stale copy at {stale.position}.");
            }
            catch (Exception ex)
            {
                // Never throw out of the spawn path: the original runs as it always did.
                Log.Warning($"[0-SCore] DuplicateSpawnGuard failed (spawning continues): {ex.Message}");
            }

            // Always run the original: it registers the new object.
            return true;
        }
    }
}
