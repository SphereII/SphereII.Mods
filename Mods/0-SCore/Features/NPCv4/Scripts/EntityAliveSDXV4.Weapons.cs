using System;
using UnityEngine;

public partial class EntityAliveSDXV4
{
    // =========================================================================
    // Weapon management
    // =========================================================================

    public void RefreshWeapon()
    {
        var item = ItemClass.GetItem(_currentWeapon);
        UpdateWeapon(item);
    }

    public void UpdateWeapon(string itemName = "")
    {
        if (string.IsNullOrEmpty(itemName))
            itemName = _currentWeapon;

        var item = ItemClass.GetItem(itemName);
        UpdateWeapon(item);
        EntityUtilities.UpdateHandItem(entityId, itemName);
    }

    /// <summary>
    /// Changes the NPC's held item and refreshes the animator's right-hand transform.
    /// Must be called after <see cref="SetupStartingItems"/> so <c>_defaultWeapon</c> is set.
    /// </summary>
    public void UpdateWeapon(ItemValue item, bool force = false)
    {
        if (item == null) return;
        if (item.GetItemId() < 0) return;
        _currentWeapon = item.ItemClass.GetItemName();

        // On a client copy (dedicated server) a miss proves nothing: a weapon handed over lives
        // only in the server's bag. Falling back to the default there showed the wrong weapon,
        // and the CurrentWeaponID write below then reached the server and overwrote its value.
        // So the client shows what it was told, and only the authority falls back.
        if (!isEntityRemote && !FindWeapon(_currentWeapon))
        {
            if (string.IsNullOrEmpty(_defaultWeapon)) return;
            item = ItemClass.GetItem(_defaultWeapon);
        }

        if (item.GetItemId() == inventory.holdingItemItemValue.GetItemId() && !force) return;

        _currentWeapon = item.ItemClass.GetItemName();
        // The server owns this cvar; a client's write would round-trip and overwrite it.
        if (!isEntityRemote)
            Buffs.SetCustomVar("CurrentWeaponID", item.GetItemId());
        inventory.SetItem(0, item, 1);

        foreach (var action in item.ItemClass.Actions)
        {
            if (action is ItemActionRanged ranged)
                ranged.AutoFire = new DataItem<bool>(true);
        }

        // Refresh the animator after the weapon switch so the right-hand transform is correct.
        var entityClassType = EntityClass.list[entityClass];
        var meshName2 = entityClassType.Properties.Values.ContainsKey("Mesh") ? entityClassType.Properties.Values["Mesh"] : entityClassType.entityClassName;
        emodel.avatarController.SwitchModelAndView(meshName2, emodel.IsFPV, IsMale);

        if (emodel.avatarController is AvatarZombieController zombieController)
            zombieController.rightHandT = zombieController.FindTransform(GetRightHandTransformName());

        // Item update must happen after SwitchModelAndView so the weapon attaches to the updated hand.
        inventory.ReconcileHeldItem();
        inventory.ReconcileHeldItem();
    }

    /// <summary>
    /// Returns true if <paramref name="weapon"/> is available to this NPC (enter-game items,
    /// current hand item, bare hand, bag, or accessible inventory).
    /// </summary>
    public bool FindWeapon(string weapon)
    {
        // Check starting items first — items like meleeNPCEmptyHand have no CompatibleWeapon property
        // but are always available because they're part of the NPC's base kit.
        for (int i = 0; i < itemsOnEnterGame.Count; i++)
        {
            if (itemsOnEnterGame[i].itemValue.ItemClass.GetItemName()
                    .Equals(weapon, StringComparison.InvariantCultureIgnoreCase))
                return true;
        }

        if (GetHandItem().ItemClass.GetItemName()
                .Equals(weapon, StringComparison.InvariantCultureIgnoreCase))
            return true;

        // The entity's own bare hand is always available. It is the character's default hand item
        // - the EntityClass "HandItem" property, or meleeHandPlayer when the class declares none -
        // not something the NPC has to own. Without this check a swap to empty hands fails the
        // ownership test and falls through to _defaultWeapon, silently re-arming the NPC with its
        // spawn weapon.
        //
        // Usually this is the same item GetHandItem() returns just above: EntityAlive's init sets
        // handItem and then hands it straight to Inventory.SetBareHandItem. The two can diverge,
        // though, because SetBareHandItem rewrites the bare hand without touching the entity's
        // handItem field - so check both rather than assuming they agree.
        var bareHand = inventory?.Hand.BareHandItem;
        if (bareHand != null &&
            bareHand.GetItemName().Equals(weapon, StringComparison.InvariantCultureIgnoreCase))
            return true;

        // For NPC weapons that map to a player-held counterpart (via CompatibleWeapon property),
        // verify the player version is present in the accessible inventory.
        var currentWeapon = ItemClass.GetItem(weapon);
        if (currentWeapon == null || currentWeapon.IsEmpty()) return false;

        // The NPC's own bag (BagItems) is an owned store.
        if (bag != null && bag.GetItemCount(currentWeapon) > 0)
            return true;

        // No CompatibleWeapon bridge: the item itself must be in the accessible inventory.
        // Covers player items handed over through the inventory window.
        if (!currentWeapon.ItemClass.Properties.Contains("CompatibleWeapon"))
        {
            if (this is EntityTrader && HarvestManager.Has(entityId))
                return HarvestManager.GetOrCreate(entityId).HasItem(currentWeapon);
            return lootContainer != null && lootContainer.HasItem(currentWeapon);
        }
        var playerWeapon = currentWeapon.ItemClass.Properties.GetString("CompatibleWeapon");
        if (string.IsNullOrEmpty(playerWeapon)) return false;
        var playerWeaponItem = ItemClass.GetItem(playerWeapon);
        if (playerWeaponItem == null) return false;

        // EntityTrader-based NPCs store their accessible inventory in HarvestManager.
        if (this is EntityTrader && HarvestManager.Has(entityId))
            return HarvestManager.GetOrCreate(entityId).HasItem(playerWeaponItem);

        return lootContainer != null && lootContainer.HasItem(playerWeaponItem);
    }

    /// <summary>
    /// Harmony redirects <c>AvatarAnimator.GetRightHandTransformName()</c> to this method so
    /// that per-weapon hand-joint overrides work correctly on NPC entities.
    /// </summary>
    public new string GetRightHandTransformName()
    {
        var currentItemHand = inventory.holdingItem;
        if (currentItemHand.Properties.Contains(EntityClass.PropRightHandJointName))
            currentItemHand.Properties.ParseString(EntityClass.PropRightHandJointName, ref rightHandTransformName);
        else
        {
            rightHandTransformName = "Gunjoint";
            EntityClass.list[entityClass].Properties
                .ParseString(EntityClass.PropRightHandJointName, ref rightHandTransformName);
        }
        return rightHandTransformName;
    }

    // =========================================================================
    // Inventory setup
    // =========================================================================

    public override void SetupStartingItems()
    {
        // If InitialInventory is already set, this is a restored NPC. Skip overwriting their
        // inventory with the default XML starting items, but still set _defaultWeapon so
        // UpdateWeapon has a fallback when FindWeapon fails.
        if (Buffs.GetCustomVar("InitialInventory") > 0)
        {
            if (itemsOnEnterGame.Count > 0 && string.IsNullOrEmpty(_defaultWeapon))
                _defaultWeapon = ItemClass.GetForId(itemsOnEnterGame[0].itemValue.type).GetItemName();
            return;
        }

        for (int i = 0; i < itemsOnEnterGame.Count; i++)
        {
            var itemStack = itemsOnEnterGame[i];
            var forId     = ItemClass.GetForId(itemStack.itemValue.type);
            if (forId.HasQuality)
                itemStack.itemValue = new ItemValue(itemStack.itemValue.type, 1, 6, false, null, 1f);
            else
                itemStack.count = forId.Stacknumber.Value;

            if (i == 0) _defaultWeapon = forId.GetItemName();
            inventory.SetItem(i, itemStack);
        }
    }

    private void AddToInventory()
    {
        // Gate on a cvar so the initial inventory is only populated once per entity.
        if (Buffs.GetCustomVar("InitialInventory") > 0) return;
        Buffs.SetCustomVar("InitialInventory", 1);

        var ec = EntityClass.list[entityClass];
        if (!ec.Properties.Values.ContainsKey("StartingItems")) return;

        foreach (var item in ec.Properties.Values["StartingItems"].Split(','))
        {
            var itemStack = ItemStack.FromString(item.Trim());
            if (itemStack.itemValue.IsEmpty()) continue;
            var forId = ItemClass.GetForId(itemStack.itemValue.type);
            if (forId.HasQuality)
                itemStack.itemValue = new ItemValue(itemStack.itemValue.type, 1, 6, false, null, 1f);
            lootContainer.AddItem(itemStack);
        }
    }

    // =========================================================================
    // Quests
    // =========================================================================

    public void GiveQuest(string strQuest)
    {
        var questIdLower = strQuest.ToLower();
        foreach (var quest in questJournal.quests)
            if (quest.ID == questIdLower) return;   // no duplicates

        var newQuest = QuestClass.CreateQuest(strQuest);
        if (newQuest == null) return;

        newQuest.SharedOwnerID = entityId;
        newQuest.QuestGiverID  = -1;
        questJournal.AddQuest(newQuest, Quest.QuestSource.QuestSystem);
    }

    // =========================================================================
    // Trader ID toggling — temporarily zeroed during damage so NPCInfo
    // properties are evaluated correctly, then restored afterwards.
    // =========================================================================

    public void ToggleTraderID(bool restore)
    {
        if (NPCInfo == null) return;
        NPCInfo.TraderID = restore ? _defaultTraderID : 0;
    }

    // =========================================================================
    // Mission (hide/show NPC)
    // =========================================================================

    /// <summary>
    /// Hides the NPC and marks it as on a mission (<c>send = true</c>), or
    /// restores its visibility when the mission ends (<c>send = false</c>).
    /// </summary>
    public void SendOnMission(bool send)
    {
        if (send)
        {
            var enemy = GetRevengeTarget();
            if (enemy != null)
            {
                SetAttackTarget(null, 0);
                enemy.SetAttackTarget(null, 0);
                enemy.SetRevengeTarget(null);
                enemy.DoRagdoll(new DamageResponse());
                SetRevengeTarget(null);
            }

            isIgnoredByAI = true;
            transform.localScale = Vector3.zero;
            emodel.SetVisible(false, false);
            enabled = false;
            Buffs.AddCustomVar("onMission", 1f);

            if (NavObject != null) NavObject.IsActive = false;
            DebugNameInfo = "";
            emodel.enabled = false;
            SetupDebugNameHUD(false);
        }
        else
        {
            transform.localScale = _scale;
            emodel.SetVisible(true, true);
            enabled = true;
            Buffs.RemoveCustomVar("onMission");
            if (NavObject != null) NavObject.IsActive = true;
            isIgnoredByAI = false;
            emodel.enabled = true;
        }
    }
}
