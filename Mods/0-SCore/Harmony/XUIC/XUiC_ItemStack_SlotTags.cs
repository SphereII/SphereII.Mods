using System;
using System.Collections.Generic;
using System.Reflection;
using Audio;
using HarmonyLib;
using JetBrains.Annotations;
using UnityEngine;

namespace SCore.Harmony.TileEntities
{
    public class CheckItemsForContainers
    {
        private static bool IsStackAllowedInContainer(XUiC_ItemStack itemStack)
        {
            if (itemStack == null) return true;
            switch (itemStack.StackLocation)
            {
                case XUiC_ItemStack.StackLocationTypes.Backpack:
                case XUiC_ItemStack.StackLocationTypes.ToolBelt:

                    return true;
            }

            var currentStack = itemStack.xui.DragAndDropWindow?.CurrentStack;
            if (currentStack == null || currentStack.IsEmpty()) return true;

            // Check NoStorage before any container-specific guard so items like stored NPCs
            // are blocked from being dragged into any non-player-inventory slot, even when
            // the destination is an entity loot container that has no world block position.
            if (!CheckItemsForContainer(currentStack)) return false;

            // Only run tag-based checks on loot containers and their slots.
            if (itemStack.xui.LootContainer == null) return true;
            if (itemStack.StackLocation != XUiC_ItemStack.StackLocationTypes.LootContainer) return true;
            var blockValue = GameManager.Instance.World.GetBlock(itemStack.xui.LootContainer.ToWorldPos());
            var block = blockValue.Block;
            return CanPlaceItemInContainerViaTags(block, currentStack, true);
        }

        private static readonly FastTags<TagGroup.Global> NoStorageTag = FastTags<TagGroup.Global>.Parse("nostorage");

        // An item stays out of storage if its class has the nostorage tag, or if the stack
        // carries NoStorage metadata greater than 0 (stamped on every NPC pickup item).
        private static bool IsNoStorage(ItemStack itemStack)
        {
            if (itemStack == null || itemStack.IsEmpty()) return false;

            var itemClass = itemStack.itemValue.ItemClass;
            if (itemClass != null && itemClass.HasAnyTags(NoStorageTag)) return true;

            if (!itemStack.itemValue.HasMetadata("NoStorage")) return false;
            var noStorageString = itemStack.itemValue.GetMetadata("NoStorage")?.ToString();
            if (string.IsNullOrEmpty(noStorageString)) return false;
            return StringParsers.ParseSInt32(noStorageString) > 0;
        }

        private static bool CheckItemsForContainer(ItemStack itemStack)
        {
            if (!IsNoStorage(itemStack)) return true;

            DisplayToolTip(null, itemStack);
            return false;
        }

        private static bool CanPlaceItemInContainerViaTags(Block block, ItemStack itemStack, bool showToolTip = false)
        {
            if (CheckItemsForContainer(itemStack) == false) return false;

            if (block == null) return true;

            // If the tags don't exist, skip all the checks.
            if (!block.Properties.Contains("AllowTags") && !block.Properties.Contains("DisallowTags")) return true;

            var all = FastTags<TagGroup.Global>.Parse("all");
            if (block.Properties.Contains("AllowTags"))
            {
                var allowedTags = FastTags<TagGroup.Global>.Parse(block.Properties.GetString("AllowTags"));
                if (allowedTags.Test_AnySet(all)) return true;
                if (itemStack.itemValue.ItemClass.HasAnyTags(allowedTags)) return true;
            }

            if (block.Properties.Contains("DisallowTags"))
            {
                var blockedTags = FastTags<TagGroup.Global>.Parse(block.Properties.GetString("DisallowTags"));
                if (!itemStack.itemValue.ItemClass.HasAnyTags(blockedTags)) return true;
            }


            if (!showToolTip) return false;
            DisplayToolTip(block, itemStack);
            return false;
        }

        private static void DisplayToolTip(Block block, ItemStack itemStack)
        {
            var message = Localization.Get("ItemCannotBePlaced");
            if (block != null)
            {
                if (block.Properties.Contains("DisallowedKey"))
                {
                    message = Localization.Get(block.Properties.GetString("DisallowedKey"));
                }
            }

            if (itemStack.itemValue.ItemClass.Properties.Contains("DisallowedKey"))
            {
                message = Localization.Get(itemStack.itemValue.ItemClass.Properties.GetString("DisallowedKey"));
            }

            Manager.PlayInsidePlayerHead("ui_denied");
            var primaryPlayer = GameManager.Instance.World.GetPrimaryPlayer();
            XUiC_PopupToolTip.ClearTooltips(primaryPlayer.playerUI.xui);
            GameManager.ShowTooltip(primaryPlayer, message);
        }

        // For clicking and sending objects to the toolbelt/backpack/loot container
        public class TEFeatureStoragePatch
        {
            [HarmonyPatch(typeof(TEFeatureStorage))]
            [HarmonyPatch("TryStackItem")]
            public class TEFeatureStorageTryStackItem
            {
                public static bool Prefix(TEFeatureStorage __instance, ItemStack _itemStack)
                {
                    // v3.3: ITileEntityLootable is gone; __instance is already the storage feature.
                    if (__instance.GetChunk() != null)
                        return CanPlaceItemInContainerViaTags(__instance.blockValue.Block, _itemStack);
                    return CanPlaceItemInContainerViaTags(null, _itemStack);
                }
            }

            [HarmonyPatch(typeof(TEFeatureStorage))]
            [HarmonyPatch("AddItem")]
            public class TEFeatureStorageAddItem
            {
                public static bool Prefix(TEFeatureStorage __instance, ItemStack _itemStack)
                {
                    // v3.3: ITileEntityLootable is gone; __instance is already the storage feature.
                    return CanPlaceItemInContainerViaTags(__instance.blockValue.Block, _itemStack);
                }
            }
        }

        // public class TileEntityContainerStoragePatch
        // {
        //     [HarmonyPatch(typeof(TileEntityComposite))]
        //     [HarmonyPatch("TryStackItem")]
        //     public class TEFeatureStorageTryStackItem
        //     {
        //         public static bool Prefix(TileEntityComposite __instance, ItemStack _itemStack)
        //         {
        //             if (__instance is ITileEntityLootable tileEntityLootable)
        //             {
        //                 if (tileEntityLootable.GetChunk() != null)
        //                     return CanPlaceItemInContainerViaTags(tileEntityLootable.blockValue.Block, _itemStack);
        //                 return CanPlaceItemInContainerViaTags(null, _itemStack);
        //             }
        //
        //             return true;
        //         }
        //     }
        //
        //     [HarmonyPatch(typeof(TileEntityComposite))]
        //     [HarmonyPatch("AddItem")]
        //     public class TEFeatureStorageAddItem
        //     {
        //         public static bool Prefix(TileEntityComposite __instance, ItemStack _item)
        //         {
        //             if (__instance is ITileEntityLootable tileEntityLootable)
        //             {
        //                 if ( tileEntityLootable.GetChunk() != null )
        //                     return CanPlaceItemInContainerViaTags(tileEntityLootable.blockValue.Block, _item);
        //                 return CanPlaceItemInContainerViaTags(null, _item);
        //             }
        //
        //             return true;
        //         }
        //     }
        // }

        // For other methods, such as automatic stashing, dragging and dropping, etc.
        [HarmonyPatch]
        public class XUiC_ItemStack_SlotTags
        {
            [HarmonyTargetMethod]
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return typeof(XUiC_ItemStack).GetMethod("CanSwap");
                yield return typeof(XUiC_ItemStack).GetMethod("ForceSetItemStack");
                yield return typeof(XUiC_ItemStack).GetMethod("HandleDropOne");
                yield return typeof(XUiC_ItemStack).GetMethod("HandleMoveToPreferredLocation");
                yield return typeof(XUiC_ItemStack).GetMethod("HandlePartialStackPickup");
                yield return typeof(XUiC_ItemStack).GetMethod("HandleStackSwap");
                yield return typeof(XUiC_ItemStack).GetMethod("SwapItem");
            }

            public static bool Prefix(XUiC_ItemStack __instance)
            {
                return IsStackAllowedInContainer(__instance);
            }
        }

        public class XUiM_LootContainerItemStackPatch
        {
            [HarmonyPatch(typeof(XUiM_LootContainer))]
            [HarmonyPatch("AddItem")]
            public class XUiMLootContainerItemStackPatchAddItem
            {
                public static bool Prefix(ItemStack _itemStack, XUi _xui)
                {
                    if (_xui.LootContainer == null) return true;
                    var blockValue = GameManager.Instance.World.GetBlock(_xui.LootContainer.ToWorldPos());
                    var block = blockValue.Block;
                    return CanPlaceItemInContainerViaTags(block, _itemStack, true);
                }
            }
        }

        // Vehicle and drone bags. Shift-clicking from the backpack adds through
        // XUiC_BagContainer.AddItem, which none of the patches above see. Bag.AddItem itself is
        // left alone: the death backpack fills through it, and a refused item would be lost.
        [HarmonyPatch(typeof(XUiC_BagContainer))]
        [HarmonyPatch(nameof(XUiC_BagContainer.AddItem))]
        public class XUiCBagContainerAddItem
        {
            public static bool Prefix(ItemStack _itemStack)
            {
                return CheckItemsForContainer(_itemStack);
            }
        }

        // The container window's stash buttons (move all, fill stacks, smart stash). Slots holding
        // an item that can't be stored are added to the ignored slots, so the stash skips them
        // without a tooltip for each one. Moves into the player's own inventory are untouched.
        [HarmonyPatch(typeof(XUiM_LootContainer))]
        [HarmonyPatch(nameof(XUiM_LootContainer.StashItems))]
        public class XUiMLootContainerStashItems
        {
            public static void Prefix(XUiC_ItemStackGrid _srcGrid, IInventory _dstInventory, ref PackedBoolArray _ignoredSlots)
            {
                if (_srcGrid == null || _dstInventory == null || _dstInventory is XUiM_PlayerInventory) return;

                var stacks = _srcGrid.GetItemStackControllers();
                if (stacks == null) return;

                PackedBoolArray ignored = null;
                for (var i = 0; i < stacks.Length; i++)
                {
                    if (stacks[i] == null || !IsNoStorage(stacks[i].ItemStack)) continue;
                    if (ignored == null)
                    {
                        // Copy, so the window's own locked-slot state is not changed.
                        ignored = _ignoredSlots != null ? _ignoredSlots.Clone() : new PackedBoolArray();
                        if (ignored.Length < stacks.Length) ignored.Length = stacks.Length;
                    }

                    ignored[i] = true;
                }

                if (ignored != null) _ignoredSlots = ignored;
            }
        }

        // public class TileEntityLootContainerItemStackPatch {
        //     [HarmonyPatch(typeof(TileEntityComposite))]
        //     [HarmonyPatch("AddItem")]
        //     public class XTileEntityLootContainerItemStackPatchItemStackPatchAddItem {
        //         public static bool Prefix(TileEntityComposite __instance, ItemStack _item) {
        //             var block = __instance?.blockValue.Block;
        //             if ( block == null ) return true;
        //             return CanPlaceItemInContainerViaTags(block, _item, true);
        //         }
        //     }
        // }

        public class XUICLootContainerCheckItemsForContainers
        {
            [HarmonyPatch(typeof(XUiC_LootWindow))]
            [HarmonyPatch("SetTileEntityChest")]
            public class XUiCLootWindowSetTileEntityChest
            {
                public static void Postfix(XUiC_LootWindow __instance, string _lootContainerName)
                {
                    if (__instance.te == null) return;
                    var blockValue = GameManager.Instance.World.GetBlock(__instance.te.ToWorldPos());
                    if (blockValue.isair) return;
                    var block = blockValue.Block;
                    if (block.Properties.Contains("AllowTags"))
                    {
                        var display = block.Properties.GetString("AllowTags");
                        __instance.lootContainerName = $"{_lootContainerName} ( Tag Limited: {display} )";
                        __instance.RefreshBindings();
                        return;
                    }

                    if (block.Properties.Contains("DisallowTags"))
                    {
                        var display = block.Properties.GetString("DisallowTags");
                        __instance.lootContainerName = $"{_lootContainerName} ( Blocked Tags: {display} )";
                        __instance.RefreshBindings();
                    }
                }
            }
        }
    }
}