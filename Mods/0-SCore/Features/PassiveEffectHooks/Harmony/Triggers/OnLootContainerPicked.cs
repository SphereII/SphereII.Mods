using HarmonyLib;
using UnityEngine;

public static class OnLootContainerPicked
{
    // Fires onSelfLockpickSuccess. Called by the Advanced Locks window (XUiC_PickLocking) and by the
    // vanilla timed lockpick (TEFeatureLockPickableEvents). Pass the picking player when it is known.
    public static void onLootContainerPicked(BlockValue blockValue, EntityAlive player = null)
    {
        Fire(blockValue, player, (MinEventTypes)SCoreMinEventTypes.onSelfLockpickSuccess);
    }

    // Fires onSelfLockpickBreak when a lock pick snaps, in either lockpicking mode.
    public static void onLockpickBroken(BlockValue blockValue, EntityAlive player = null)
    {
        Fire(blockValue, player, (MinEventTypes)SCoreMinEventTypes.onSelfLockpickBreak);
    }

    private static void Fire(BlockValue blockValue, EntityAlive player, MinEventTypes eventType)
    {
        var self = player != null ? player : GameManager.Instance.World?.GetPrimaryPlayer();
        if (self == null) return;

        var minEventParams = new MinEventParams {
            TileEntity = TraderUtils.GetCurrentTraderTileEntity(),
            Self = self,
            BlockValue = blockValue,
            Biome = self.biomeStandingOn
        };

        self.MinEventContext = minEventParams;
        self.FireEvent(eventType);
    }
}
