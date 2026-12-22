using HarmonyLib;

namespace SCore.Features.LearnByDoing.Harmony
{
    // The vanilla timed lockpick (the progress bar, used whenever AdvancedLocks is off). Its timer
    // calls EventData_Event when the lock opens and EventData_BreakEvent when a pick snaps. Neither
    // raised a MinEvent, so onSelfLockpickSuccess only ever fired from the Advanced Locks minigame
    // and lockpicking could not gain Learn By Doing XP in vanilla mode.
    //
    // With AdvancedLocks on, BlockSecureLootPatch opens the minigame instead and this timer never
    // starts, so the two paths cannot both fire for the same pick.
    public class TEFeatureLockPickableEvents
    {
        [HarmonyPatch(typeof(TEFeatureLockPickable))]
        [HarmonyPatch(nameof(TEFeatureLockPickable.EventData_Event))]
        public class LockPickSuccess
        {
            // Capture the block before DowngradeToUnlockedVariant swaps it, so requirements that test
            // the target block see the locked container that was actually picked.
            public static void Prefix(TEFeatureLockPickable __instance, out BlockValue __state)
            {
                __state = GameManager.Instance.World.GetBlock(__instance.ToWorldPos());
            }

            public static void Postfix(TimerEventData _timerData, BlockValue __state)
            {
                OnLootContainerPicked.onLootContainerPicked(__state, _timerData?.Data as EntityAlive);
            }
        }

        [HarmonyPatch(typeof(TEFeatureLockPickable))]
        [HarmonyPatch(nameof(TEFeatureLockPickable.EventData_BreakEvent))]
        public class LockPickBreak
        {
            public static void Postfix(TEFeatureLockPickable __instance, TimerEventData _timerData)
            {
                var block = GameManager.Instance.World.GetBlock(__instance.ToWorldPos());
                OnLootContainerPicked.onLockpickBroken(block, _timerData?.Data as EntityAlive);
            }
        }
    }
}
