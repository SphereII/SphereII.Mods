using HarmonyLib;

namespace SCore.Features.Quality.Harmony
{
    // Reopening a workstation loads its queue back into the UI from the tile entity, passing the
    // queue item's byte Quality and its StartingEntityId. For a quality above 255 the byte has
    // wrapped (400 becomes 144) and the real quality is packed into StartingEntityId. Left as is,
    // a craft that finishes with the window open comes out at the wrapped quality, and the packed
    // id never matches the player, so the craft is not credited to them.
    //
    // This unpacks both before the UI stores them. When the window closes again,
    // XUiCWorkstationWindowGroupSyncTEFromUI reads the real quality from the UI and packs it again.
    [HarmonyPatch(typeof(XUiC_CraftingQueue))]
    [HarmonyPatch(nameof(XUiC_CraftingQueue.AddRecipeToCraftAtIndex))]
    public class XUiCCraftingQueueAddRecipeToCraftAtIndex
    {
        public static void Prefix(ref int lastQuality, ref int startingEntityId)
        {
            if (startingEntityId < 0) return;

            var quality = QualityUtils.UnpackCraftQuality(startingEntityId, lastQuality, out var playerEntityId);
            if (playerEntityId == startingEntityId) return;

            lastQuality = quality;
            startingEntityId = playerEntityId;
        }
    }
}
