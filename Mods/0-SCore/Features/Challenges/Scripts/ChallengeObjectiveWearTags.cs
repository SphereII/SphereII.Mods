﻿using System;
using System.Xml.Linq;

namespace Challenges {
    //             <objective type="WearTags,SCore" item_tags="armorHead"/>
    //             <objective type="WearTags,SCore" item_mod="modGunBarrelExtender"/>
    //             <objective type="WearTags,SCore" item_mod="modArmorBandolier,modArmorCoolingMesh"/>
    //             <objective type="WearTags,SCore" installable_tags="turretRanged"/>
    //             <objective type="WearTags,SCore" modifier_tags="barrelAttachment"/>
    //
    // installable_tags and modifier_tags both match an installed mod's Tags property, its
    // installable_tags and its modifier_tags. item_mod is a comma-separated list of mod names.
    // Progress is the number of matching worn items (item_tags) and installed mods currently
    // worn, re-counted whenever the player's equipment changes, including mods installed into
    // armor that is already being worn. Progress never goes down.

    public class ChallengeObjectiveWearTags : ChallengeObjectiveWear {
        public override ChallengeObjectiveType ObjectiveType =>
            (ChallengeObjectiveType)ChallengeObjectiveTypeSCore.ChallengeObjectiveWearTags;

        private string _itemTags;
        private string _itemMod;
        private string _installableTags;
        private string _modifierTags;
        private string _descriptionOverride;

        private Equipment _equipment;

        public override string DescriptionText {
            get {
                if (string.IsNullOrEmpty(_descriptionOverride))
                    return Localization.Get("challengeObjectiveWearTags", false) +
                           $" {_itemTags} {_installableTags} {_modifierTags} tags:";
                return Localization.Get(_descriptionOverride);
            }
        }

        public override void HandleAddHooks() {
            HandleRemoveHooks();

            // WearItem only fires when something is equipped; Equipment.OnChanged also fires
            // when a worn item's mods change.
            QuestEventManager.Current.WearItem += OnWearItem;
            _equipment = Owner?.Owner?.Player?.equipment;
            if (_equipment != null)
                _equipment.OnChanged += CheckItems;

            CheckItems();
        }

        public override void HandleRemoveHooks() {
            QuestEventManager.Current.WearItem -= OnWearItem;
            if (_equipment != null)
            {
                _equipment.OnChanged -= CheckItems;
                _equipment = null;
            }
        }

        private void OnWearItem(ItemValue itemValue) {
            CheckItems();
        }

        private void CheckItems() {
            if (Complete) return;

            // Biome and SCore challenge requirements (effect_group) live here. True means not met.
            if (CheckBaseRequirements()) return;

            var equipment = _equipment ?? Owner?.Owner?.Player?.equipment;
            if (equipment == null) return;

            var count = 0;
            for (var i = 0; i < equipment.GetSlotCount(); i++)
                count += CountMatches(equipment.GetSlotItem(i));

            if (count <= Current) return;
            Current = Math.Min(count, MaxCount);
            CheckObjectiveComplete();
        }

        private int CountMatches(ItemValue itemValue) {
            if (itemValue == null || itemValue.IsEmpty() || itemValue.ItemClass == null) return 0;

            var count = 0;
            if (!string.IsNullOrEmpty(_itemTags) &&
                itemValue.ItemClass.HasAnyTags(FastTags<TagGroup.Global>.Parse(_itemTags)))
                count++;

            // Both are null when the item has no mod / cosmetic slots.
            if (itemValue.modifications != null)
            {
                foreach (var mod in itemValue.modifications)
                    if (ModMatches(mod)) count++;
            }

            if (itemValue.cosmeticMods != null)
            {
                foreach (var mod in itemValue.cosmeticMods)
                    if (ModMatches(mod)) count++;
            }

            return count;
        }

        private bool ModMatches(ItemValue mod) {
            if (mod == null || mod.IsEmpty()) return false;
            if (mod.ItemClass is not ItemClassModifier modifier) return false;

            if (TagsMatch(modifier, _installableTags)) return true;
            if (TagsMatch(modifier, _modifierTags)) return true;

            if (string.IsNullOrEmpty(_itemMod)) return false;
            var name = modifier.GetItemName();
            foreach (var entry in _itemMod.Split(','))
            {
                if (string.Equals(entry.Trim(), name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool TagsMatch(ItemClassModifier modifier, string tag) {
            if (string.IsNullOrEmpty(tag)) return false;
            var tags = FastTags<TagGroup.Global>.Parse(tag);
            return modifier.ItemTags.Test_AnySet(tags)
                   || modifier.InstallableTags.Test_AnySet(tags)
                   || modifier.ModifierTags.Test_AnySet(tags);
        }

        public override void ParseElement(XElement e) {
            base.ParseElement(e);
            if (e.HasAttribute("item_tags"))
            {
                _itemTags = e.GetAttribute("item_tags");
            }

            if (e.HasAttribute("item_mod"))
            {
                _itemMod = e.GetAttribute("item_mod");
            }

            if (e.HasAttribute("installable_tags"))
            {
                _installableTags = e.GetAttribute("installable_tags");
            }

            if (e.HasAttribute("modifier_tags"))
            {
                _modifierTags = e.GetAttribute("modifier_tags");
            }

            if (e.HasAttribute("description_override"))
                _descriptionOverride = e.GetAttribute("description_override");
        }

        public override BaseChallengeObjective Clone() {
            return new ChallengeObjectiveWearTags() {
                itemClassID = itemClassID,
                expectedItem = expectedItem,
                expectedItemClass = expectedItemClass,
                _itemTags = _itemTags,
                _itemMod = _itemMod,
                _installableTags = _installableTags,
                _modifierTags = _modifierTags,
                _descriptionOverride = _descriptionOverride
            };
        }
    }
}
