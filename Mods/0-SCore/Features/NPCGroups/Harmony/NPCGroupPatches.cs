using System;
using HarmonyLib;

namespace SCore.Features.NPCGroups.Harmony
{
    // Builds an NPC group when its leader first enters the world (server only). Never throws out:
    // a spawn must not fail because a group could not be built.
    [HarmonyPatch(typeof(World))]
    [HarmonyPatch(nameof(World.SpawnEntityInWorld))]
    [HarmonyPatch(new[] { typeof(Entity) })]
    public class NPCGroupWorldSpawnEntityInWorld
    {
        private static bool _faultLogged;

        public static void Postfix(World __instance, Entity _entity)
        {
            try
            {
                if (!(_entity is EntityAlive)) return;
                var cm = SingletonMonoBehaviour<ConnectionManager>.Instance;
                if (cm == null || !cm.IsServer) return;
                NPCGroupSpawner.OnSpawned(__instance, _entity);
            }
            catch (Exception e)
            {
                if (_faultLogged) return;
                _faultLogged = true;
                Log.Warning($"[0-SCore] NPC group spawn failed (logged once): {e}");
            }
        }
    }

    // Removes a group's vehicle once its group is gone (see NPCGroupVehicles.Check).
    [HarmonyPatch(typeof(EntityVehicle))]
    [HarmonyPatch(nameof(EntityVehicle.Update))]
    public class NPCGroupEntityVehicleUpdate
    {
        private static bool _faultLogged;

        public static void Postfix(EntityVehicle __instance)
        {
            try
            {
                NPCGroupVehicles.Check(__instance);
            }
            catch (Exception e)
            {
                if (_faultLogged) return;
                _faultLogged = true;
                Log.Warning($"[0-SCore] NPC group vehicle check failed (logged once): {e}");
            }
        }
    }

    [HarmonyPatch(typeof(World))]
    [HarmonyPatch(nameof(World.UnloadWorld))]
    public class NPCGroupWorldUnloadWorld
    {
        public static void Postfix()
        {
            global::NPCGroups.ClearForWorldUnload();
        }
    }
}
