using HarmonyLib;
using SCore.Features.ItemDegradation.Utils;

namespace SCore.Features.ItemDegradation.Harmony.ItemStacks
{
    public class XUiCRecipeStackOutputStackPatches
    {
        // Degrades the tool's when a recipe is outputted, while the player is watching.
        [HarmonyPatch(typeof(XUiC_RecipeStack))]
        [HarmonyPatch(nameof(XUiC_RecipeStack.outputStack))]
        public class XUiCRecipeStackOutputStack
        {
            public static bool Prefix(ref bool __result, XUiC_RecipeStack __instance)
            {
                if (__instance.recipe == null) return true;
                var recipe = RecipeUtils.GetRecipe(__instance.recipe);
                
                var toolGrid = __instance.windowGroup.Controller.GetChildByType<XUiC_WorkstationToolGrid>();
                if (toolGrid == null) return true;
                var xuicslots = toolGrid.GetItemStackControllers();
                foreach (var slot in xuicslots)
                {
                    if (slot.itemStack.IsEmpty() || slot.itemStack.itemValue == null) continue;
                    var itemValue = slot.itemStack.itemValue;
                    // RecipeToolOnly: only the tool this recipe needs wears or blocks the craft.
                    if (!ItemDegradationHelpers.ToolCountsForRecipe(itemValue, __instance.recipe)) continue;
                    if (!ItemDegradationHelpers.CanDegrade(itemValue)) continue;
                    if (ItemDegradationHelpers.IsDegraded(itemValue))
                    {
                        // XUiC_RecipeStack.Update keeps subtracting from craftingTimeLeft while
                        // isCrafting is true, even when outputStack refuses. Left alone, the timer
                        // runs negative, and once the tool is fixed the debt pays out as a burst of
                        // instant crafts. Hold it at zero so the craft waits, then resumes normally.
                        __instance.craftingTimeLeft = 0f;
                        __result = false;
                        return false;
                    }
                    OnSelfItemDegrade.CheckForDegradation(slot.itemStack);
                    slot.IsDirty = true;
                }
                return true;
            }
        }
    }
}