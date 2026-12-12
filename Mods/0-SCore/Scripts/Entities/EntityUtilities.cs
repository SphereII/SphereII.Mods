// General Purpose Entity Utilities to centralize general checks.

using System;
using System.Collections.Generic;
using UnityEngine;

public static class EntityUtilities
{
    private static readonly bool blDisplayLog = false;
    private static readonly string AdvFeatureClass = "AdvancedNPCFeatures";

    public delegate bool OnHireNPC(int hiredId, int ownerId);
    public static event OnHireNPC OnHire;

    private static List<FastTags<TagGroup.Global>> _HumanTags = null;
    private static List<FastTags<TagGroup.Global>> _UseFactionsTags = null;

    // Control the need of the entity to help equip weapons or items to use.
    public enum Need
    {
        None = 0,
        Melee = 1,
        Health = 2,
        Hungry = 3,
        Thirsty = 4,
        Reset = 5,
        Ranged = 6
    }

    // These are the orders, used in cvars for the EAI Tasks. They are casted as floats.
    public enum Orders
    {
        None = 0,
        Follow = 1,
        Stay = 2,
        Wander = 3,
        SetPatrolPoint = 4,
        Patrol = 5,
        Hire = 6,
        Loot = 7,
        Task = 8,
        Guard = 9
    }

    public static void Traverse(GameObject obj)
    {
        var advFeatureClass = "AdvancedTroubleshootingFeatures";
        var feature = "ComponentMapper";
        if (obj == null)
        {
            AdvLogging.DisplayLog(advFeatureClass, feature, "Traversing a null object is not allowed.");
            AdvLogging.DisplayLog(advFeatureClass, feature, Environment.StackTrace);
            return;
        }

        AdvLogging.DisplayLog(advFeatureClass, feature, $"\t GameObject: {obj.name} Tag: {obj.tag}");
        foreach (Transform child in obj.transform)
        {
            foreach (Component component in child.GetComponents<Component>())
            {
                //   Debug.Log( $"\t\tComponent: {component} Tag: {component.tag}");
                AdvLogging.DisplayLog(advFeatureClass, feature, $"\t\tComponent: {component} Tag: {component.tag}");
            }

            foreach (var component in child.GetComponents<MonoBehaviour>())
            {
                // Debug.Log($"\t\tMonoBehaviour: {component} Tag: {component.tag}");
                AdvLogging.DisplayLog(advFeatureClass, feature, $"\t\tMonoBehaviour: {component} Tag: {component.tag}");
            }

            Traverse(child.gameObject);
        }
    }

    public static void DisplayLog(string strMessage)
    {
        if (blDisplayLog)
            Debug.Log(strMessage);
    }


    public static Vector3 CenterPosition(Vector3 position)
    {
        var temp = position;
        temp.x = 0.5f + Utils.Fastfloor(position.x);
        temp.z = 0.5f + Utils.Fastfloor(position.z);
        temp.y = Utils.Fastfloor(position.y);
        return temp;
    }

    public static bool IsHuman(int EntityID)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return false;

        if (_HumanTags == null)
            IntitializeHumanTags();

        foreach (var tag in _HumanTags)
        {
            if (myEntity.HasAnyTags(tag))
                return true;
        }

        return false;
    }

    public static bool UseFactions(EntityAlive entity)
    {
        if (entity == null)
            return false;

        if (_UseFactionsTags == null)
            IntitializeUseFactionsTags();

        foreach (var tag in _UseFactionsTags)
        {
            if (entity.HasAnyTags(tag))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Returns true if this entity should use faction targeting, according to feature settings,
    /// entity properties, or entity tags.
    /// </summary>
    /// <param name="entity"></param>
    /// <returns></returns>
    public static bool UseFactionTargeting(EntityAlive entity)
    {
        return
            // allow an override for the action stuff. If its set here, then use faction targeting.
            CheckProperty(entity.entityId, "AllEntitiesUseFactionTargeting") ||

            // New feature flag, specific to this feature.
            Configuration.CheckFeatureStatus(AdvFeatureClass, "AllEntitiesUseFactionTargeting") ||

            // Even if *all* entities don't use faction targeting rules, this entity should if it has
            // one of the UseFactions tags.
            UseFactions(entity);
    }

    public static void AddBuffToRadius(string strBuff, Vector3 position, int Radius)
    {
        // If there's no radius, pick 30 blocks.
        if (Radius <= 0)
            Radius = 30;

        var world = GameManager.Instance.World;
        var entitiesInBounds =
            GameManager.Instance.World.GetEntitiesInBounds(null, new Bounds(position, Vector3.one * Radius));
        if (entitiesInBounds.Count > 0)
            for (var i = 0; i < entitiesInBounds.Count; i++)
            {
                var entity = entitiesInBounds[i] as EntityAlive;
                if (entity != null)
                    if (!entity.Buffs.HasBuff(strBuff))
                        entity.Buffs.AddBuff(strBuff);
            }
    }

    public static void AddQuestToRadius(string strQuest, Vector3 position, int Radius)
    {
        // If there's no radius, pick 30 blocks.
        if (Radius <= 0)
            Radius = 30;

        var world = GameManager.Instance.World;
        var entitiesInBounds =
            GameManager.Instance.World.GetEntitiesInBounds(null, new Bounds(position, Vector3.one * Radius));
        if (entitiesInBounds.Count > 0)
            for (var i = 0; i < entitiesInBounds.Count; i++)
            {
                QuestJournal questJournal = null;
                if (entitiesInBounds[i] is EntityAliveSDX v3) questJournal = v3.questJournal;
                else if (entitiesInBounds[i] is EntityAliveSDXV4 v4) questJournal = v4.questJournal;
                questJournal?.AddQuest(QuestClass.CreateQuest(strQuest), Quest.QuestSource.QuestSystem);

                var player = entitiesInBounds[i] as EntityPlayerLocal;
                if (player != null)
                    player.QuestJournal.AddQuest(QuestClass.CreateQuest(strQuest), Quest.QuestSource.QuestSystem);
            }
    }

    public static int ChangeHandholdItem(int EntityID, Need myCurrentNeed, int Preferred = -1)
    {
        var index = 0;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return index;
        if (Preferred == -1)
            switch (myCurrentNeed)
            {
                // Ranged
                case Need.Ranged:
                    index = FindItemWithAction(EntityID, typeof(ItemActionRanged));
                    break;
                // Ranged
                case Need.Melee:
                    index = FindItemWithAction(EntityID, typeof(ItemActionMelee));
                    if (index == 0)
                        index = FindItemWithAction(EntityID, typeof(ItemActionDynamicMelee));
                    break;
                case Need.Health:
                    index = FindItemWithTag(EntityID, "medical");
                    break;
            }
        else
            index = Preferred;


        // If there's no change, don't do anything.
        if (myEntity.inventory.holdingItemIdx == index)
            return index;

        myEntity.inventory.SetHoldingItemIdxNoHolsterTime(index);

        //myEntity.inventory.SetHoldingItemIdx(index);
        myEntity.inventory.ReconcileHeldItem();
        //  myEntity.emodel.SwitchModelAndView(myEntity.emodel.IsFPV, myEntity.IsMale);
        return index;
    }

    public static bool CurrentHoldingItemType(int EntityID, Type CheckAction)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return false;

        var item = myEntity.inventory.holdingItem;
        if (item == null)
            return false;
        foreach (var action in item.Actions)
        {
            if (action == null)
                continue;
            var checkType = action.GetType();
            if (CheckAction == checkType || CheckAction.IsAssignableFrom(checkType))
                return true;
        }

        return false;
    }

    public static bool SameValue(float f1, float f2)
    {
        if (Math.Abs(f1 - f2) < 0.1)
            return true;
        return false;
    }

    public static ItemStack GetItemStackByProperty(int EntityID, string property)
    {
        var itemStack = ItemStack.Empty;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return itemStack;

        // Check for the items in the tool belt.
        foreach (var stack in myEntity.inventory.ItemGrid.items)
        {
            if (CheckItemStack(stack, property))
                return stack;
        }

        // Check for the items in the inventory.
        foreach (var stack in myEntity.bag.ItemGrid.items)
        {
            if (CheckItemStack(stack, property))
                return stack;
        }

        // if there's no loot container, don't check it.
        var sdxForProp = GetSDXLootContainer(myEntity);
        if (sdxForProp?.items == null) return itemStack;

        foreach (var stack in sdxForProp.items)
        {
            if (CheckItemStack(stack, property))
                return stack;
        }

        return itemStack;
    }

    public static ItemStack GetItemStackByAction(int EntityID, Type findAction)
    {
        var itemStack = ItemStack.Empty;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return itemStack;

        // Check for the items in the tool belt.
        foreach (var stack in myEntity.inventory.ItemGrid.items)
        {
            if (CheckItemStack(stack, findAction))
                return stack;
        }

        // Check for the items in the inventory.
        foreach (var stack in myEntity.bag.ItemGrid.items)
        {
            if (CheckItemStack(stack, findAction))
                return stack;
        }

        // if there's no loot container, don't check it.
        var sdxForAction = GetSDXLootContainer(myEntity);
        if (sdxForAction?.items == null) return itemStack;

        foreach (var stack in sdxForAction.items)
        {
            if (CheckItemStack(stack, findAction))
                return stack;
        }

        return itemStack;
    }

    public static ItemStack GetItemByName(int EntityID, string items)
    {
        var itemStack = ItemStack.Empty;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return itemStack;

        foreach (var ID in items.Split(','))
        {
            // Validate the the string is actually an Item.
            var item = ItemClass.GetItem(ID);
            if (item != null)
            {
                foreach (var stack in myEntity.inventory.ItemGrid.items)
                {
                    if (CheckItemStackByName(stack, ID))
                        return stack;
                }

                foreach (var stack in GetSDXLootContainer(myEntity)?.items ?? System.Array.Empty<ItemStack>())
                {
                    if (CheckItemStackByName(stack, ID))
                        return stack;
                }

                // Check for the items in the inventory.
                foreach (var stack in myEntity.bag.ItemGrid.items)
                {
                    if (CheckItemStackByName(stack, ID))
                        return stack;
                }
            }
        }

        return itemStack;
    }

    public enum ItemStoreKind
    {
        Toolbelt,
        Bag,
        LootContainer,
        Harvest
    }

    // One item store an entity can draw from. Stacks are the live slot arrays.
    public sealed class EntityItemStore
    {
        public readonly ItemStoreKind Kind;
        public readonly ItemStack[] Stacks;
        private readonly EntityAlive _entity;
        private readonly SCoreLootContainer _container;

        public EntityItemStore(ItemStoreKind kind, ItemStack[] stacks, EntityAlive entity, SCoreLootContainer container)
        {
            Kind = kind;
            Stacks = stacks;
            _entity = entity;
            _container = container;
        }

        public int DecItem(ItemValue itemValue, int count)
        {
            switch (Kind)
            {
                case ItemStoreKind.Toolbelt:
                    return _entity.inventory.DecItem(itemValue, count);
                case ItemStoreKind.Bag:
                    return _entity.bag.DecItem(itemValue, count);
                default:
                    return DecItemFromLootContainer(_container, itemValue, count);
            }
        }
    }

    // EntityAliveSDX and EntityAliveSDXV4 are siblings under EntityTrader, not parent and child,
    // so a cast to EntityAliveSDX alone silently skips every V4 NPC. These resolve the members
    // both classes carry but IEntityAliveSDX does not expose.
    public static SCoreLootContainer GetSDXLootContainer(Entity entity)
    {
        if (entity is EntityAliveSDX v3) return v3.lootContainer;
        if (entity is EntityAliveSDXV4 v4) return v4.lootContainer;
        return null;
    }

    public static QuestJournal GetSDXQuestJournal(Entity entity)
    {
        if (entity is EntityAliveSDX v3) return v3.questJournal;
        if (entity is EntityAliveSDXV4 v4) return v4.questJournal;
        return null;
    }

    // The entity's item stores, in the order items are found and consumed:
    // toolbelt, bag, the SDX loot container, then the player-facing harvest window.
    // Lookups and decrements must both walk this list, or an item can be found in one store
    // and "consumed" from another (the unlimited bandage bug).
    public static IEnumerable<EntityItemStore> GetItemStores(EntityAlive myEntity)
    {
        if (myEntity == null)
            yield break;

        if (myEntity.inventory != null)
            yield return new EntityItemStore(ItemStoreKind.Toolbelt, myEntity.inventory.ItemGrid.items, myEntity, null);

        // NPC bags are null unless the entity class has a LootList or BagItems.
        if (myEntity.bag != null)
            yield return new EntityItemStore(ItemStoreKind.Bag, myEntity.bag.ItemGrid.items, myEntity, null);

        var container = GetSDXLootContainer(myEntity);
        if (container?.items != null)
            yield return new EntityItemStore(ItemStoreKind.LootContainer, container.items, myEntity, container);

        // Has() first: GetOrCreate() would create an empty container for every entity we look at.
        if (HarvestManager.Has(myEntity.entityId))
        {
            var harvest = HarvestManager.GetOrCreate(myEntity.entityId);
            if (harvest?.items != null)
                yield return new EntityItemStore(ItemStoreKind.Harvest, harvest.items, myEntity, harvest);
        }
    }

    public static ItemStack FindItemStack(EntityAlive myEntity, Predicate<ItemStack> match)
    {
        if (myEntity == null || match == null)
            return ItemStack.Empty;

        foreach (var store in GetItemStores(myEntity))
        {
            foreach (var stack in store.Stacks)
            {
                if (match(stack))
                    return stack;
            }
        }

        return ItemStack.Empty;
    }

    // v3.3: Hand.SimulateActionExecution drives the transient hold slot from a live ItemStackGrid
    // plus an index, not a detached ItemStack, so callers that want to "use" an item have to say
    // which grid slot it really lives in. Only the toolbelt and bag are grid-backed; the loot and
    // harvest containers in GetItemStores are not, so they cannot be simulated from.
    public static bool TryFindItemGridSlot(EntityAlive myEntity, Predicate<ItemStack> match,
        out ItemStackGrid grid, out int index)
    {
        grid = null;
        index = -1;
        if (myEntity == null || match == null)
            return false;

        var candidates = new[] { myEntity.inventory?.ItemGrid, myEntity.bag?.ItemGrid };
        foreach (var candidate in candidates)
        {
            var stacks = candidate?.items;
            if (stacks == null)
                continue;

            for (var i = 0; i < stacks.Length; i++)
            {
                if (!match(stacks[i]))
                    continue;
                grid = candidate;
                index = i;
                return true;
            }
        }

        return false;
    }

    public static bool TryFindItemGridSlotByTag(int EntityID, string Tag, out ItemStackGrid grid, out int index)
    {
        grid = null;
        index = -1;

        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return false;

        var tag = FastTags<TagGroup.Global>.Parse(Tag);
        return TryFindItemGridSlot(myEntity, stack => CheckItemStack(stack, tag), out grid, out index);
    }

    public static bool MatchesItem(ItemStack stack, ItemValue itemValue)
    {
        if (stack == null || stack.IsEmpty() || stack.itemValue == null || itemValue == null)
            return false;
        return stack.itemValue.type == itemValue.type;
    }

    public static ItemStack GetItemStackByTag(int EntityID, string Tag)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return ItemStack.Empty;

        var tag = FastTags<TagGroup.Global>.Parse(Tag);
        return FindItemStack(myEntity, stack => CheckItemStack(stack, tag));
    }

    // Removes up to count of the item, walking the stores in GetItemStores order.
    // Returns the number actually removed. Inventory.DecItem skips the dummy slot, so the
    // temporary copy SimulateActionExecution places there is never consumed instead of the real item.
    public static int DecItemFromAnyStore(EntityAlive myEntity, ItemValue itemValue, int count)
    {
        if (myEntity == null || itemValue == null || itemValue.IsEmpty() || count <= 0)
            return 0;

        var removed = 0;
        foreach (var store in GetItemStores(myEntity))
        {
            if (removed >= count)
                break;
            removed += store.DecItem(itemValue, count - removed);
        }

        return removed;
    }

    // In-memory decrement for SCoreLootContainer stores; no SetModified, no network packet,
    // matching how HarvestManager.AddItem writes.
    public static int DecItemFromLootContainer(SCoreLootContainer container, ItemValue itemValue, int count)
    {
        if (container?.items == null || itemValue == null || count <= 0)
            return 0;

        var removed = 0;
        for (var i = 0; i < container.items.Length && removed < count; i++)
        {
            var stack = container.items[i];
            if (!MatchesItem(stack, itemValue))
                continue;

            var take = Math.Min(stack.count, count - removed);
            stack.count -= take;
            removed += take;
            container.UpdateSlot(i, stack.count <= 0 ? ItemStack.Empty.Clone() : stack);
        }

        return removed;
    }

    public static int FindItemWithTag(int EntityID, string Tag)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return -1;

        var tag = FastTags<TagGroup.Global>.Parse(Tag);
        var counter = -1;

        // Check for the items in the tool belt.
        foreach (var stack in myEntity.inventory.ItemGrid.items)
        {
            counter++;
            if (CheckItemStack(stack, tag))
                return counter;
        }

        // Reset counter.
        counter = -1;

        // Check for the items in the inventory.
        foreach (var stack in myEntity.bag.ItemGrid.items)
        {
            counter++;
            if (CheckItemStack(stack, tag))
                return counter;
        }

        // Reset counter.
        counter = -1;

        var sdxForFindTag = GetSDXLootContainer(myEntity);
        if (sdxForFindTag?.items != null)
        {
            foreach (var stack in sdxForFindTag.items)
            {
                counter++;
                if (CheckItemStack(stack, tag))
                    return counter;
            }
        }


        return -1;
    }

    private static bool CheckItemStack(ItemStack stack, Type findAction)
    {
        if (Equals(stack, ItemStack.Empty))
            return false;
        if (stack.itemValue?.ItemClass?.Actions == null)
            return false;
        foreach (var action in stack.itemValue.ItemClass.Actions)
        {
            if (action == null)
                continue;
            var checkType = action.GetType();

            if (findAction == checkType || findAction.IsAssignableFrom(checkType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CheckItemStack(ItemStack stack, string property)
    {
        if (Equals(stack, ItemStack.Empty))
            return false;
        if (stack.itemValue == null)
            return false;

        if (stack.itemValue.ItemClass.Properties.Contains(property))
            return true;
        return false;
    }

    private static bool CheckItemStackByName(ItemStack stack, string itemName)
    {
        if (Equals(stack, ItemStack.Empty))
            return false;
        if (stack.itemValue == null)
            return false;

        return stack.itemValue.ItemClass != null && stack.itemValue.ItemClass.GetItemName() == itemName;
    }

    private static bool CheckItemStack(ItemStack stack, FastTags<TagGroup.Global> tag)
    {
        if (Equals(stack, ItemStack.Empty))
            return false;
        if (stack.itemValue == null)
            return false;

        return stack.itemValue.ItemClass != null && stack.itemValue.ItemClass.HasAnyTags(tag);
    }

    //public static ItemStack GetItemWithAction(int EntityID, ItemAction action, string tags = "")
    //{
    //    var index = -1;
    //    var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
    //    if (myEntity == null)
    //        return null;

    //    index = FindItemWithAction(EntityID, action.GetType(), tags);
    //    if (index < 0)
    //        return null;

    //    return myEntity.inventory.GetItem(index);
    //}

    // Searches the entity, looking for a specific action
    public static int FindItemWithAction(int EntityID, Type findAction, string tags = "")
    {
        var index = -1;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return index;

        var fastTags = FastTags<TagGroup.Global>.none;
        if (!string.IsNullOrEmpty(tags))
            fastTags = FastTags<TagGroup.Global>.Parse(tags);

        var sdxForFindAction = GetSDXLootContainer(myEntity);
        var counter = -1;
        foreach (var stack in sdxForFindAction?.items ?? System.Array.Empty<ItemStack>())
        {
            counter++;
            if (Equals(stack, ItemStack.Empty))
                continue;
            if (stack.itemValue?.ItemClass?.Actions == null)
                continue;
            foreach (var action in stack.itemValue.ItemClass.Actions)
            {
                if (action == null)
                    continue;
                var checkType = action.GetType();

                if (findAction == checkType || findAction.IsAssignableFrom(checkType))
                {
                    if (string.IsNullOrEmpty(tags))
                        return counter;

                    if (CheckItemStack(stack, fastTags))
                        return counter;
                }
            }
        }

        return index;
    }


    // Returns false if its not within AI Range
    public static bool CheckAIRange(int EntityID, int targetEntity)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return false;
        var myTarget = GameManager.Instance.World.GetEntity(targetEntity) as EntityAlive;
        if (myTarget == null)
            return false;

        // Find the max range for the weapon
        // Example Range:  50
        //   Hold Ground Distance between 20 to 50 
        //   Retreat distance is 20%, so 20
        var MaxRangeForWeapon = EffectManager.GetValue(PassiveEffects.MaxRange, myEntity.inventory.holdingItemItemValue,
            60f, myEntity, null, myEntity.inventory.holdingItem.ItemTags);

        MaxRangeForWeapon = MaxRangeForWeapon * 2;
        var HoldGroundDistance = MaxRangeForWeapon * 0.80f; // minimum range to hold ground 
        var RetreatDistance = MaxRangeForWeapon * 0.30f; // start retreating at this distance.
        var distanceSq = myTarget.GetDistanceSq(myEntity);

        var MinMeleeRange = GetFloatValue(EntityID, "MinimumMeleeRange");
        if (MinMeleeRange == -1)
            MinMeleeRange = 2;

        DisplayLog(myEntity.EntityName + " Max Range: " + MaxRangeForWeapon + " Hold Ground: " + HoldGroundDistance +
                   " Retreatdistance: " + RetreatDistance + " Entity Distance: " + distanceSq);


        // if they are too close, switch to melee
        if (distanceSq <= MinMeleeRange)
            return false;


        // Hold your ground
        if (distanceSq > RetreatDistance &&
            distanceSq <= HoldGroundDistance) // distance greater than 20%  of the range of the weapon
        {
            DisplayLog(myEntity.EntityName + " Stopping: Retreat: " + (distanceSq > RetreatDistance) + " Hold: " +
                       (distanceSq <= HoldGroundDistance));
            Stop(EntityID);
        }

        // Back away!
        if (distanceSq > MinMeleeRange && distanceSq <= RetreatDistance)
            BackupHelper(EntityID, myTarget.position, 40);


        // if we can't see the target, move closer rather than staying at range.
        if (!myEntity.CanSee(myTarget))
        {
            DisplayLog(myEntity.EntityName + " I cannot see my target.");
            return false;
        }


        // if the entity is half the distance away, approach
        if (distanceSq > 200)
            return false;

        return true;
    }

    public static void Stop(int entityID, bool full = false)
    {
        var myEntity = GameManager.Instance.World.GetEntity(entityID) as EntityAlive;
        if (myEntity == null)
            return;

        myEntity.navigator?.clearPath();
        myEntity.moveHelper?.Stop();

        // StopMove skips resetting the walk input while the entity is jumping (a step up counts),
        // and nothing resets it later while the helper is off, so a task that stops once and then
        // waits on a buff (looting, farming) let the NPC run off in its last direction. Reset it here.
        myEntity.SetMoveForward(0f);

        // clearPath() leaves a finished-but-undelivered path in the pathfinder thread. The next
        // updateTasks tick hands it to the navigator, which re-arms the move helper and makes the
        // NPC twitch its yaw. Discard it so the stop sticks.
        if (myEntity is EntityAliveSDXV4)
            GamePath.PathFinderThread.Instance?.RemovePathsFor(entityID);

        myEntity.speedForward = 0;
        myEntity.speedStrafe = 0;

        if (!full) return;

        // This seems to prevent the shuffling of feet.
        myEntity.emodel.avatarController.UpdateFloat(AvatarController.forwardHash, 0, false);
        myEntity.emodel.avatarController.UpdateFloat(AvatarController.strafeHash, 0, false);
    }

    public static void BackupHelper(int EntityID, Vector3 awayFrom, int distance)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return;

        if (myEntity.moveHelper == null)
            return;

        var dirV = myEntity.position - awayFrom;
        var vector = Vector3.zero;

        vector = myEntity.position + -new Vector3(awayFrom.x, 0f, awayFrom.z) * distance;

        // If you are blocked, try to go to another side.
        //vector = RandomPositionGenerator.CalcAway(myEntity, distance, distance,distance, awayFrom);
        myEntity.moveHelper.SetMoveTo(vector, false);

        myEntity.SetInvestigatePosition(vector, 200);


        // Move away at a hard coded speed of -4 to make them go backwards
        //  myEntity.speedForward = -4f;// Mathf.SmoothStep(myEntity.speedForward, -0.25f, 2 * Time.deltaTime);

        // Keep them facing the spot
        myEntity.SetLookPosition(awayFrom);
        myEntity.RotateTo(awayFrom.x, awayFrom.y, awayFrom.z, 30f, 30f);
    }

    public static bool CheckProperty(int EntityID, string Property)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return false;

        var entityClass = EntityClass.list[myEntity.entityClass];
        if (entityClass.Properties.Values.ContainsKey(Property))
            return true;

        if (entityClass.Properties.Classes.ContainsKey(Property))
            return true;

        return false;
    }

    public static string GetPropertyValues(int EntityID, string Property)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return String.Empty;

        var entityClass = EntityClass.list[myEntity.entityClass];
        if (entityClass.Properties.Values.ContainsKey(Property))
            return entityClass.Properties.Values[Property];

        return String.Empty;
    }

    public static void ProcessConsumables(int EntityID)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAliveSDX;
        if (myEntity == null)
            return;

        var foodAmount = GetCVarValue(EntityID, "$foodAmountAdd");
        if (foodAmount > 0.5f)
        {
            myEntity.Health += Utils.Fastfloor(foodAmount);
            foodAmount -= 0.5f;
        }

        if (myEntity.Health > myEntity.GetMaxHealth())
            myEntity.Health = myEntity.GetMaxHealth();
    }

    public static bool HasTask(int EntityID, string strTask)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity != null)
        {
            if (EntityClass.list[myEntity.entityClass].UseAIPackages)
                return false;

            foreach (var task in myEntity.aiManager.GetTasks<EAIBase>())
                if (task.GetTypeName().Contains(strTask))
                    return true;
        }

        return false;
    }

    public static bool Hire(int EntityID, EntityPlayerLocal _player)
    {
        var result = false;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as IEntityAliveSDX;
        if (myEntity == null)
            return result;

        // Recently dismissed: no paid re-hire until the cooldown runs out (RehireCooldownHours).
        if (myEntity is EntityAlive hireTarget && NPCRehireCooldown.TryRefuse(hireTarget, _player))
            return false;

        var uiforPlayer = LocalPlayerUI.GetUIForPrimaryPlayer();
        if (uiforPlayer)
        {
            if (uiforPlayer.xui.PlayerInventory.GetItemCount(GetHireCurrency(EntityID)) >= GetHireCost(EntityID))
            {
                OnHire?.Invoke(EntityID, _player.entityId);
                // Create the stack of currency
                var stack = new ItemStack(GetHireCurrency(EntityID), GetHireCost(EntityID));
                DisplayLog(" Removing Item: " + stack);
                uiforPlayer.xui.PlayerInventory.RemoveItems(new[] {stack});

                // Add the stack of currency to the NPC, and set its orders.
                //myEntity.bag.AddItem(stack);
                SetLeaderAndOwner(EntityID, _player.entityId);

                // If we're going to hire them, they need to wake up.
                if (myEntity.IsSleeping)
                    myEntity.ConditionalTriggerSleeperWakeUp();

                CheckForDanglingHires(_player.entityId);
                return true;
            }

            GameManager.ShowTooltip(_player,
                "You cannot afford me. I want " + GetHireCost(EntityID) + " " + GetHireCurrency(EntityID), "ui_denied");
        }

        return false;
    }


    // Returns the leader of the passed in entity ID.
    public static Entity GetLeader(int EntityID)
    {
        Entity leader = null;
        var currentEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (currentEntity)
        {
            if (currentEntity.Buffs.HasCustomVar("Leader"))
            {
                int leaderId = (int) currentEntity.Buffs.GetCustomVar("Leader");
                // This is a guard against some code, somewhere, getting the cvar value without
                // checking to see if it exists first. If so, the cvar exists with a value of 0.
                if (leaderId > 0)
                    leader = GameManager.Instance.World.GetEntity(leaderId);

                // A leader we cannot resolve is not the same as no leader. The player may
                // still be loading in, or on a dedicated server may simply be offline, and
                // GetEntity returns null in both cases. Clearing the cvar here made that
                // permanent: the NPC half of the link is what re-stamps the player half in
                // LeaderUpdate, so once it was gone there was nothing left to reconcile
                // against and the hire could not heal itself. Leave it and try again next tick.
                //
                // A zero or negative id is different - that is a dismissed hire, which is real
                // evidence - so it is still cleared.
                if (leader == null && leaderId <= 0)
                    currentEntity.Buffs.RemoveCustomVar("Leader");
            }
        }

        return leader;
    }

    public static bool isEntityHungry(int EntityID)
    {
        var result = false;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAliveSDX;
        if (myEntity)
        {
            var lstBuffs = ConfigureEntityClass(EntityID, "HungryBuffs");
            if (lstBuffs.Count == 0)
                lstBuffs.AddRange(new[] {"buffStatusHungry2", "buffStatusHungry1"});

            result = CheckIncentive(EntityID, lstBuffs, null);
        }

        if (result)
            DisplayLog(" Is Entity hungry? " + result);
        return result;
    }

    public static bool isEntityHurt(int EntityID)
    {
        var result = false;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAliveSDX;
        if (myEntity)
        {
            var lstBuffs = new List<string>();
            lstBuffs.Add("buffStatusWounded");
            lstBuffs.Add("buffInjuryBleeding");


            result = CheckIncentive(EntityID, lstBuffs, null);

            if (result == false)
                if (myEntity.Health < myEntity.GetMaxHealth() * 0.75)
                {
                    DisplayLog(" Entity's Health is less than 35%");
                    result = true;
                }
        }

        if (result)
            DisplayLog(" Is Entity Hurt? ");
        return result;
    }

    // This will search for a mother entity to see it can satisfy its thirst from its mother, rather than a traditional water block.
    public static float GetEntityWater(int EntityID)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAliveSDX;
        if (myEntity)
            if (myEntity.Buffs.HasCustomVar("Mother"))
            {
                var MotherID = myEntity.Buffs.GetCustomVar("Mother");
                var MotherEntity = myEntity.world.GetEntity((int) MotherID) as EntityAliveSDX;
                if (MotherEntity)
                {
                    DisplayLog(" My Mother is: " + MotherEntity.EntityName);
                    if (MotherEntity.Buffs.HasCustomVar("MilkLevel"))
                    {
                        DisplayLog("Heading to mommy");
                        var MilkLevel = MotherEntity.Buffs.GetCustomVar("MilkLevel");
                        myEntity.SetInvestigatePosition(myEntity.world.GetEntity((int) MotherID).position, 60);
                        return MilkLevel;
                    }
                }
            }

        return 0f;
    }

    public static bool isEntityThirsty(int EntityID)
    {
        var result = false;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAliveSDX;
        if (myEntity)
        {
            var lstBuffs = ConfigureEntityClass(EntityID, "ThirstyBuffs");
            if (lstBuffs.Count == 0)
                lstBuffs.AddRange(new[] {"buffStatusThirsty2", "buffStatusThirsty1"});

            result = CheckIncentive(EntityID, lstBuffs, null);
        }

        if (result) // Really spammy if its false
            DisplayLog(" Is Entity Thirsty? " + result);
        return result;
    }

    // Owner can be different than the current leader
    public static Entity GetOwner(int EntityID)
    {
        Entity leader = null;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null) return null;

        if (myEntity.Buffs.HasCustomVar("Owner"))
        {
            int leaderId = (int) myEntity.Buffs.GetCustomVar("Owner");
            // This is a guard against some code, somewhere, getting the cvar value without
            // checking to see if it exists first. If so, the cvar exists with a value of 0.
            if (leaderId > 0)
                leader = GameManager.Instance.World.GetEntity(leaderId);
        }

        return leader;
    }

    public static bool IsHired(int EntityID)
    {
        if (EntityUtilities.GetLeaderOrOwner(EntityID) == null) return false;
        return true;
    }

    public static void CheckForDanglingHires(int leaderID)
    {
        var leader = GameManager.Instance.World.GetEntity(leaderID) as EntityAlive;
        if (leader == null) return;

        var totalHired = 0;
        var totalCleared = 0;
        var removeList = new List<string>();
        foreach (var cvar in leader.Buffs.CVars)
        {
            if (!cvar.Key.StartsWith("hired_")) continue;

            // Dismiss zeroes the entry rather than removing it, so a non-positive id really is
            // a dead link.
            if ((int) cvar.Value <= 0)
            {
                totalCleared++;
                removeList.Add(cvar.Key);
                continue;
            }

            var entity = GameManager.Instance.World.GetEntity((int) cvar.Value) as EntityAlive;
            if (entity == null)
            {
                // Not loaded is not the same as not hired. A saved NPC lives in its chunk file,
                // so GetEntity returns null for a perfectly good hire whose chunk simply is not
                // loaded right now. Pruning on that deleted real companions on login, on
                // dismounting a vehicle, and on every hire. Count it and leave the link alone.
                totalHired++;
                continue;
            }

            var leader2 = EntityUtilities.GetLeaderOrOwner(entity.entityId);
            if (leader2 && leader2.entityId == leaderID)
            {
                totalHired++;
                // Still hired.
                continue;
            }

            // The NPC is loaded and does not name this player as its leader. That is positive
            // evidence, so this entry really is dangling.
            totalCleared++;
            removeList.Add(cvar.Key);
            Log.Out(
                $"SCore: pruning stale hire {cvar.Key} from player {leaderID} - entity {entity.entityId} is loaded but its leader is " +
                (leader2 == null ? "none." : $"{leader2.entityId}."));
        }

        leader.Buffs.AddCustomVar("CurrentHireCount", totalHired);
        
        foreach (var cvar in removeList)
            leader.Buffs.CVars.Remove(cvar);

        // Only drop the redundant EntityID cvar when no hires remain. Comparing the two
        // counters cleared it whenever they happened to coincide - two valid hires alongside
        // two stale entries removed it while the player still had companions.
        if (totalHired == 0)
            leader.Buffs.RemoveCustomVar("EntityID");
    }

    public static void Despawn(int leaderID)
    {
        var leader = GameManager.Instance.World.GetEntity(leaderID) as EntityAlive;
        if (leader == null) return;

        var removeList = new List<string>();
        foreach (var cvar in leader.Buffs.CVars)
        {
            if (cvar.Key.StartsWith("hired_"))
            {
                var entity = GameManager.Instance.World.GetEntity((int) cvar.Value) as EntityAlive;
                if (entity)
                {
                    if (entity.IsDead()) // Are they dead? Don't teleport their dead bodies
                    {
                        removeList.Add(cvar.Key);
                        continue;
                    }

                    entity.ForceDespawn();
                }

                // No else. An entity that is not loaded has nothing to despawn, and its absence
                // says nothing about whether the hire is valid - it is saved in its chunk.
            }
        }

        foreach (var cvar in removeList)
            leader.Buffs.CVars.Remove(cvar);
    }

    public static void Respawn(int leaderID, RespawnType _respawnReason)
    {
        var leader = GameManager.Instance.World.GetEntity(leaderID) as EntityPlayer;
        if (leader == null) return;

        var removeList = new List<string>();
        foreach (var cvar in leader.Buffs.CVars)
        {
            if (cvar.Key.StartsWith("hired_"))
            {
                if (cvar.Value == -1f)
                {
                    removeList.Add(cvar.Key);
                    continue;
                }
                // Both EntityAliveSDX and EntityAliveSDXV4 implement IEntityAliveSDX, but V4
                // derives from EntityTrader rather than EntityAliveSDX - so the old cast to the
                // concrete V1 class silently skipped every V4 hire.
                var entity = GameManager.Instance.World.GetEntity((int) cvar.Value) as EntityAlive;
                if (entity != null && entity is IEntityAliveSDX sdx)
                {
                    if (entity.IsDead()) // Are they dead? Don't teleport their dead bodies
                    {
                        removeList.Add(cvar.Key);
                        continue;
                    }

                    bool canRespawn = entity.Buffs.HasCustomVar("respawn") && entity.Buffs.GetCustomVar("respawn") > 0;
                    if (_respawnReason == RespawnType.Died && !canRespawn)
                    {
                        continue;
                    }

                    // Ask before acting. TeleportToPlayer refuses for a Stay, Guard, Patrol or explicit-Wander NPC, for one
                    // already within 20m, and for one mid-teleport - and this used to pull the
                    // entity out of its chunk first regardless. That left it live and belonging to
                    // no chunk, which is never a valid state: Chunk.write persists only the
                    // entities in a chunk's own list, and entity stubs read from disk are never
                    // written back, so a save in that window drops the NPC from the region file
                    // permanently. Stay is exactly the order players use to park a companion
                    // somewhere, which is the reported symptom.
                    if (!sdx.CanTeleportToPlayer(leader))
                    {
                        if (entity.addedToChunk)
                            Log.Out(
                                $"SCore: Respawn skipping {entity.EntityName} ({entity.entityId}) - it would not " +
                                $"teleport, so it keeps its chunk. Order: {GetCurrentOrder(entity.entityId)}.");
                        continue;
                    }

                    if (entity.addedToChunk)
                    {
                        Chunk chunk = (Chunk)GameManager.Instance.World.GetChunkSync(entity.chunkPosAddedEntityTo.x,
                            entity.chunkPosAddedEntityTo.z);
                        chunk?.RemoveEntityFromChunk(entity);
                    }

                    sdx.TeleportToPlayer(leader, true);
                }

                // No else. Respawn's job is to gather hires to the player; one whose chunk is
                // not loaded simply does not gather this time, which is correct. Deleting the
                // link instead was how dismounting a vehicle, or logging in while chunks were
                // still streaming, silently cost the player a companion.
            }
        }

        foreach (var cvar in removeList)
            leader.Buffs.CVars.Remove(cvar);
    }

    public static Entity GetLeaderOrOwner(int EntityID)
    {
        if (SphereCache.LeaderCache.TryGetValue(EntityID, out var cacheLeader) && cacheLeader != null)
        {
            // The cache outlives a dismissal on every machine that did not run it, and on a
            // dismissal by buffOrderDismiss alone. Trust it only while the Leader or Owner cvar
            // still names it (one entity lookup, two cvar reads).
            if (CachedLeaderStillValid(EntityID, cacheLeader))
                return cacheLeader;
            SphereCache.LeaderCache.Remove(EntityID);
        }

        var leader = GetLeader(EntityID);
        if (leader == null)
            leader = GetOwner(EntityID);

        // If we acquired a leader again, cache it.
        if (leader != null)
        {
            if (SphereCache.LeaderCache.ContainsKey((int) EntityID))
                SphereCache.LeaderCache[EntityID] = leader;
            else
                SphereCache.LeaderCache.Add((int) EntityID, leader);
        }

        return leader;
    }

    private static bool CachedLeaderStillValid(int entityId, Entity cachedLeader)
    {
        if (GameManager.Instance.World?.GetEntity(entityId) is not EntityAlive entity || entity.Buffs == null)
            return true; // nothing to check against; keep the old behaviour
        var id = (float)cachedLeader.entityId;
        return entity.Buffs.GetCustomVar("Leader") == id || entity.Buffs.GetCustomVar("Owner") == id;
    }

    public static void SetLeader(int EntityID, int LeaderID, bool defaultFollow = true)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        var leaderEntity = GameManager.Instance.World.GetEntity(LeaderID) as EntityAlive;
        if (myEntity == null || leaderEntity == null) return;

        // Set up a link from the hired NPC to the player.
        leaderEntity.Buffs.SetCustomVar($"hired_{EntityID}", (float) EntityID);
        myEntity.Buffs.SetCustomVar("Leader", LeaderID);
        leaderEntity.Buffs.SetCustomVar("EntityID", LeaderID);

        // Cache the leader.
        if (SphereCache.LeaderCache.ContainsKey(EntityID))
            SphereCache.LeaderCache[EntityID] = leaderEntity;
        else
            SphereCache.LeaderCache.Add(EntityID, leaderEntity);

        // KeepClassSpeedOnHire: the NPC keeps its own class walk speed (the player's legacy
        // moveSpeed is the default 1.0, so a faster class slowed down the moment it was hired).
        if (!NPCFixSettings.KeepClassSpeedOnHire)
        {
            myEntity.moveSpeed = leaderEntity.moveSpeed;
            myEntity.moveSpeedAggro = leaderEntity.moveSpeedAggro;
        }
        myEntity.SetSpawnerSource(EnumSpawnerSource.StaticSpawner);
        if (defaultFollow)
            SetCurrentOrder(EntityID, Orders.Follow);

        // Start hunger and thirst now that the NPC has a leader (no-op if NPCNeeds is off).
        NPCNeeds.EnsureState(myEntity);

        //  leaderEntity.AddOwnedEntity(myEntity);
    }

    /// <summary>
    /// Supplies a spawner source for a freshly created entity without trampling one that has
    /// already been set. Call this from PostInit instead of assigning a source directly.
    /// <para>
    /// PostInit runs on every entity creation, including every restore from a chunk file, and it
    /// runs immediately after EntityCreationData.ApplyToEntity has restored the saved spawner
    /// source. Assigning Biome there unconditionally threw that value away, which put hired NPCs
    /// back on the Biome branch of EntityAlive's despawn switch - the branch that despawns an
    /// entity once the player has been more than 128m away for 100 ticks, or 1800 ticks at any
    /// distance. StaticSpawner is the only case that switch exempts, and SetLeader is what sets
    /// it, so a hire lost its protection on every world load.
    /// </para>
    /// </summary>
    public static void ApplySpawnerSourceOnPostInit(EntityAlive entity)
    {
        if (entity == null) return;

        // Everything below is wrapped because of where it runs. EntityFactory assigns the create
        // operation's output only AFTER PostInit returns:
        //
        //     entity.PostInit();
        //     this.entity = entity;
        //
        // so anything thrown in here leaves the operation with no entity at all. The chunk's
        // pending spawn never drains and a saved NPC silently fails to come back - no entity, no
        // error. Losing the despawn exemption is recoverable; losing the entity is not, so this
        // fails open and says so loudly.
        try
        {
            if (entity.Buffs == null)
            {
                Log.Warning(
                    $"SCore: ApplySpawnerSourceOnPostInit: entity {entity.entityId} has no Buffs yet; leaving its spawner source alone.");
                return;
            }

            // An NPC group member has a Leader cvar but is not a hire: it keeps the spawner source
            // it was given, so the group despawns the way its leader does.
            if (NPCGroups.IsGroupMember(entity))
                return;

            // Still hired: re-assert the exemption rather than trusting the restored value.
            // Dismiss leaves the Leader cvar in place with a value of zero, so the value is what
            // matters here, not whether the cvar exists.
            if (entity.Buffs.GetCustomVar("Leader") > 0 || entity.Buffs.GetCustomVar("Owner") > 0)
            {
                entity.SetSpawnerSource(EnumSpawnerSource.StaticSpawner);
                AdvLogging.DisplayLog(AdvFeatureClass,
                    $"ApplySpawnerSourceOnPostInit: {entity.entityId} is hired; StaticSpawner re-asserted.");
                return;
            }

            // Anything already claimed - by a spawner block, a quest, or a restore - is left
            // alone. Only supply the Biome default when nothing has claimed the entity.
            if (entity.GetSpawnerSource() == EnumSpawnerSource.Unknown)
                entity.SetSpawnerSource(EnumSpawnerSource.Biome);
        }
        catch (Exception e)
        {
            Log.Error(
                $"SCore: ApplySpawnerSourceOnPostInit failed for entity {entity.entityId}. The entity is kept and its " +
                $"spawner source left as restored. {e}");
        }
    }

    public static void SetOwner(int EntityID, int LeaderID)
    {
        // IEntityAliveSDX, not EntityAliveSDX: this is the only writer of Owner, and a V4 NPC
        // without it drops out of "hired" the moment Leader is cleared (the Loot order).
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        var leaderEntity = GameManager.Instance.World.GetEntity(LeaderID) as EntityAlive;
        if (myEntity is IEntityAliveSDX && leaderEntity != null)
        {
            myEntity.Buffs.SetCustomVar("Owner", LeaderID);
            leaderEntity.Buffs.SetCustomVar("EntityID", LeaderID);
        }
    }

    public static void SetLeaderAndOwner(int EntityID, int LeaderID, bool defaultOrder = true)
    {
        SetLeader(EntityID, LeaderID, defaultOrder);
        SetOwner(EntityID, LeaderID);
    }

    public static bool IsAnAlly(int EntityID, int AttackingID)
    {
        var result = false;

        // Let you hurt yourself.
        if (EntityID == AttackingID)
            return false;

        var myLeader = GetLeaderOrOwner(EntityID);

        // If my attacker is my leader, forgive him.
        if (myLeader)
            if (AttackingID == myLeader.entityId)
                return true;

        var theirLeader = GetLeaderOrOwner(AttackingID);
        if (myLeader && theirLeader && myLeader.entityId == theirLeader.entityId)
            result = true;

        // An NPC group leader is an ally of its own followers (the reverse of the rule above).
        // Only for groups: a player and their hires keep the existing rules.
        if (theirLeader && theirLeader.entityId == EntityID && NPCGroups.IsGroupMember(AttackingID))
            return true;

        // Don't fight vehicles.
        var entity = GameManager.Instance.World.GetEntity(AttackingID);
        if (entity != null && entity is EntityVehicle)
            return true;

        return result;
    }

    public static void ClearAttackTargets(int entityId)
    {
        var myEntity = GameManager.Instance.World?.GetEntity(entityId) as EntityAlive;
        if (myEntity == null) return;
        myEntity.SetAttackTarget(null, 50);
        myEntity.SetRevengeTarget(null);
    }

    public static bool GetAttackAndRevengeTarget(int entityId, ref EntityAlive attackTarget,
        ref EntityAlive revengeTarget)
    {
        var myEntity = GameManager.Instance.World?.GetEntity(entityId) as EntityAlive;
        if (myEntity == null) return false;
        attackTarget = myEntity.GetAttackTarget();
        revengeTarget = myEntity.GetRevengeTarget();
        return true;
    }

    public static Entity GetAttackOrRevengeTarget(int entityID)
    {
        var myEntity = GameManager.Instance.World?.GetEntity(entityID) as EntityAlive;
        if (myEntity == null) return null;

        var target = myEntity.GetAttackTarget();
        if (target != null) return target;

        target = myEntity.GetRevengeTarget();
        if (target != null) return target;

        return null;
    }

    public static bool isTame(int EntityID, EntityAlive _player)
    {
        var myLeader = GetLeaderOrOwner(EntityID);
        if (myLeader)
            if (myLeader.entityId == _player.entityId)
                return true;
        return false;
    }

    public static void SetCurrentOrder(int EntityID, Orders order)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity)
        {
            switch (order)
            {
                case Orders.Follow:
                    myEntity.Buffs.AddBuff("buffOrderFollow");
                    break;
                case Orders.Stay:
                    myEntity.Buffs.AddBuff("buffOrderStay");
                    break;

                case Orders.Loot:
                    myEntity.Buffs.AddBuff("buffOrderLoot");
                    break;

                case Orders.Patrol:
                    myEntity.Buffs.AddBuff("buffOrderPatrol");
                    break;
            }
        }
    }

    public static void RevertPreviousOrder(int EntityID)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity)
        {
            var previous = -1f;
            if (myEntity.Buffs.HasCustomVar("PreviousOrder"))
                previous = myEntity.Buffs.GetCustomVar("PreviousOrder");
            else
                previous = (float) Orders.Wander;

            var current = myEntity.Buffs.GetCustomVar("CurrentOrder");
            myEntity.Buffs.SetCustomVar("PreviousOrder", current);
            myEntity.Buffs.SetCustomVar("CurrentOrder", previous);
        }
    }

    public static Orders GetCurrentOrder(int EntityID)
    {
        var currentOrder = Orders.Wander;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity)
        {
            DisplayLog(" GetCurrentOrder(): This is an Entity AliveSDX");
            if (myEntity.Buffs.HasCustomVar("CurrentOrder"))
            {
                DisplayLog("GetCurrentOrder(): Entity has an Order: " +
                           (Orders) myEntity.Buffs.GetCustomVar("CurrentOrder"));
                currentOrder = (Orders) myEntity.Buffs.GetCustomVar("CurrentOrder");
            }
            else
            {
                DisplayLog("GetCurrentOrder(): This entity has no order.");
            }
        }

        return currentOrder;
    }

    public static bool ExecuteCMD(int EntityID, string strCommand, EntityPlayer player)
    {
        var strDisplay = "ExecuteCMD( " + strCommand + " ) to " + EntityID + " From " + player.DebugNameInfo;
        AdvLogging.DisplayLog(AdvFeatureClass, strDisplay);

        // Accept both EntityAliveSDX (V3) and EntityAliveSDXV4 (V4) via shared interfaces.
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as IEntityAliveSDX;
        if (myEntity == null)
            return false;

        var orderReceiver = myEntity as IEntityOrderReceiverSDX; // guard/patrol positions
        var entityAlive   = myEntity as EntityAlive;              // moveSpeed, moveHelper, lootContainer, Buffs, etc.

        var uiforPlayer = LocalPlayerUI.GetUIForPrimaryPlayer();
        var position = entityAlive.position;

        // Restore walk speed to default.
        myEntity.RestoreSpeed();

        switch (strCommand)
        {
            case "TellMe":
                GameManager.ShowTooltip(player as EntityPlayerLocal, myEntity + "\n\n\n\n\n", "ui_denied");
                AdvLogging.DisplayLog(AdvFeatureClass, "\n\nBuffs:");
                foreach (var Buff in entityAlive.Buffs.ActiveBuffs)
                {
                    Debug.Log("Buff: " + Buff.BuffName + " ");
                    AdvLogging.DisplayLog(AdvFeatureClass, "\t" + Buff.BuffName);
                }

                var wvar = 0;
                entityAlive.emodel.avatarController.TryGetInt("WVar", out wvar);
                Debug.Log("WVar: " + wvar);
                Debug.Log("CVar Human Walk Types: " + entityAlive.Buffs.GetCustomVar("HumanWalkTypes"));
                entityAlive.emodel.avatarController.TryGetInt("IsHuman", out wvar);
                Debug.Log("IsHuman: " + wvar);

                var temp = 0f;
                entityAlive.emodel.avatarController.TryGetFloat("IVar", out temp);
                Debug.Log("Ivar: " + temp);
                AdvLogging.DisplayLog(AdvFeatureClass, myEntity.ToString());

                // bodyDamage is V3-only — skip gracefully on V4.
                var v3Entity = myEntity as EntityAliveSDX;
                if (v3Entity != null)
                {
                    AdvLogging.DisplayLog(AdvFeatureClass, "Body Damage: ");
                    AdvLogging.DisplayLog(AdvFeatureClass, "\t Has Right Leg? " + v3Entity.bodyDamage.HasRightLeg);
                    AdvLogging.DisplayLog(AdvFeatureClass, "\t Has Left Leg? " + v3Entity.bodyDamage.HasLeftLeg);
                    AdvLogging.DisplayLog(AdvFeatureClass, "\t Has Limbs? " + v3Entity.bodyDamage.HasLimbs);
                    AdvLogging.DisplayLog(AdvFeatureClass, "\t Arm or Leg missing? " + v3Entity.bodyDamage.IsAnyArmOrLegMissing);
                    AdvLogging.DisplayLog(AdvFeatureClass, "\t Has any leg missing? " + v3Entity.bodyDamage.IsAnyLegMissing);
                    var LegDamageTrigger = false;
                    v3Entity.emodel.avatarController.TryGetTrigger("LegDamageTrigger", out LegDamageTrigger);
                    AdvLogging.DisplayLog(AdvFeatureClass, "\t Leg Damage Trigger? " + LegDamageTrigger);
                }
                break;

            case "ShowAffection":
                GameManager.ShowTooltip(player as EntityPlayerLocal,
                    "You gentle scratch and stroke the side of the animal.", "");
                break;

            case "FollowMe":
                // If the NPC is in FarmHere mode, only the registered owner may pull it back.
                if (entityAlive.Buffs.HasCustomVar("FarmOwnerEntityId") &&
                    entityAlive.Buffs.GetCustomVar("FarmOwnerEntityId") > 0 &&
                    (int)entityAlive.Buffs.GetCustomVar("FarmOwnerEntityId") != player.entityId)
                {
                    AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " FollowMe blocked: player is not the farm owner.");
                    return false;
                }
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Leader");
                SetLeader(EntityID, player.entityId);
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Order");
                SetCurrentOrder(EntityID, Orders.Follow);
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Adjusting Speeds");
                if (!NPCFixSettings.KeepClassSpeedOnHire)
                {
                    entityAlive.moveSpeed = player.moveSpeed;
                    entityAlive.moveSpeedAggro = player.moveSpeedAggro;
                }
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Done with Order");
                break;

            case "StayHere":
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Order");
                SetCurrentOrder(EntityID, Orders.Stay);
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Position");
                if (orderReceiver != null) orderReceiver.GuardPosition = position;
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Stopping Move Helper()");
                if (entityAlive.moveHelper != null) // No move helper on the client when on Dedi
                {
                    entityAlive.moveHelper.Stop();
                    entityAlive.SetMoveForward(0f); // StopMove leaves it set mid-jump
                }
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Done with Order");
                break;

            case "GuardHere":
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Order");
                SetCurrentOrder(EntityID, Orders.Stay);
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Look Direction");
                entityAlive.SetLookPosition(player.GetLookVector());
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Position");
                if (orderReceiver != null)
                {
                    orderReceiver.GuardPosition = position;
                    AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Stopping Move Helper()");
                    if (entityAlive.moveHelper != null) // No move helper on the client when on Dedi
                    {
                        entityAlive.moveHelper.Stop();
                        entityAlive.SetMoveForward(0f); // StopMove leaves it set mid-jump
                    }
                    AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Guard Look");
                    orderReceiver.GuardLookPosition = player.GetLookVector();
                }
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Done with Order");
                break;

            case "Wander":
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Order");
                SetCurrentOrder(EntityID, Orders.Wander);
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Done with Order");
                break;

            case "SetPatrol":
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Order");
                SetLeader(EntityID, player.entityId);
                SetCurrentOrder(EntityID, Orders.SetPatrolPoint);
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Move Speed");
                if (!NPCFixSettings.KeepClassSpeedOnHire)
                {
                    entityAlive.moveSpeed = player.moveSpeed;
                    entityAlive.moveSpeedAggro = player.moveSpeedAggro;
                }
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Resetting Patrol Points");
                orderReceiver?.PatrolCoordinates.Clear();
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Done with Order");
                break;

            case "Patrol":
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Order");
                SetCurrentOrder(EntityID, Orders.Patrol);
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Done with Order");
                break;

            case "Hire":
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Opening Hire ");
                Hire(EntityID, player as EntityPlayerLocal);
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Done with Hire");
                break;

            case "OpenInventory":
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Setting Order Open Inventory");
                if (entityAlive is EntityTrader)
                {
                    // Trader-type entities (e.g. EntityAliveSDXV4) store harvested crops in
                    // HarvestManager — a plain TileEntityComposite that is never attached to
                    // the world TES, so SetModified() is never called during harvest and
                    // TraderData serialisation is never corrupted.
                    //
                    // On a listen server the HarvestManager dictionary is local, so we can open
                    // the container directly. On a dedicated server the dictionary lives on the
                    // server process while this dialog action runs on the client, so we send a
                    // request packet and let the server respond with the item data.
                    //
                    // IsServer alone isn't enough to tell "listen-server host with a UI to open"
                    // apart from "dedicated server with none": this action type (AddBuff) is
                    // replayed authoritatively on the server, including on a headless dedicated
                    // server, where 'player' is a plain (non-local) EntityPlayer proxy for the
                    // remote client and there is no EntityPlayerLocal/UI to open at all. Guard
                    // on the player actually being local so that replay is a safe no-op instead
                    // of NREing inside OpenContainer -> LocalPlayerUI.GetUIForPrimaryPlayer().
                    if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
                    {
                        if (player is EntityPlayerLocal playerLocal)
                        {
                            // A remote player has a copy out; editing the live container now
                            // would race with their close.
                            if (HarvestManager.HasRemoteSession(entityAlive.entityId))
                            {
                                GameManager.ShowTooltip(playerLocal, Localization.Get("ttNoInteractItem"), string.Empty, "ui_denied");
                            }
                            else
                            {
                                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Opening HarvestManager container (listen server)");
                                var harvestContainer = HarvestManager.GetOrCreate(entityAlive.entityId);
                                OpenContainer(playerLocal, harvestContainer);
                            }
                        }
                        else
                        {
                            AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Server-side replay for a remote player, no local UI to open - skipping");
                        }
                    }
                    else
                    {
                        AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Requesting HarvestManager container from server (dedicated server)");
                        SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(
                            NetPackageManager.GetPackage<NetPackageHarvestInventoryRequest>()
                                .Setup(entityAlive.entityId, player.entityId));
                    }
                }
                else
                {
                    var entitySDX = entityAlive as EntityAliveSDX;
                    if (entitySDX?.lootContainer == null)
                    {
                        AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Loot Container is null");
                    }
                    else
                    {
                        AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Loot Container: " + entitySDX.lootContainer);
                        if (string.IsNullOrEmpty(entitySDX.lootContainer.lootListName))
                            entitySDX.lootContainer.lootListName = "traderNPC";
                        AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " Opening Loot Container");
                        lootContainerOpened(entitySDX.lootContainer, uiforPlayer, player.entityId);
                    }
                }
                break;

            case "Loot":
                SetCurrentOrder(EntityID, Orders.Loot);

                // DELIBERATE, and it looks like a bug twice over - it differs from Dismiss just
                // below, which zeroes this cvar rather than removing it, and it appears to
                // un-hire an NPC that is still meant to be hired. It is neither. Do not
                // "correct" it to SetCustomVar("Leader", 0f) and do not delete it.
                //
                // The two cvars carry different meanings. Owner means hired; Leader means
                // actively following. Hire sets both through SetLeaderAndOwner, so removing
                // Leader alone leaves the NPC hired - GetLeaderOrOwner still resolves the player
                // through Owner - while the follow behaviours stop, because
                // EAIApproachAndFollowTargetSDX and EAIRunawayFromEntitySDX read this cvar
                // directly rather than through GetLeaderOrOwner. That is the whole point of the
                // order: the NPC stays with you and stays hired, but goes and loots nearby
                // containers instead of tailing you.
                //
                // Anything that needs to know "is this NPC hired" must therefore test Owner, not
                // Leader. DialogRequirementHiredSDX already does - it falls back to Owner, and to
                // FarmOwnerEntityId for the FarmHere case - so a looting NPC still reads as hired
                // in dialog. RewardReassignNPCSDX matches on Leader alone, so a looting NPC is
                // skipped by reassignment; that is the one known rough edge.
                entityAlive.Buffs.RemoveCustomVar("Leader");
                break;

            case "Dismiss":
                SetCurrentOrder(EntityID, Orders.Wander);
                entityAlive.Buffs.SetCustomVar("Leader", 0f);
                entityAlive.Buffs.SetCustomVar("Owner", 0f);
                // flag to disable respawning on server reload.
                entityAlive.Buffs.SetCustomVar("Persist", 0f);
                // Hand them back to ordinary despawn rules. SetLeader made this NPC a
                // StaticSpawner, which the despawn switch exempts outright, so leaving it there
                // would strand every dismissed companion in the world for good. FarmHere
                // deliberately does not do this - a farmer is meant to stay put.
                entityAlive.SetSpawnerSource(EnumSpawnerSource.Biome);
                player.Companions?.Remove(entityAlive);
                player.Buffs.SetCustomVar($"hired_{EntityID}", 0f);
                CheckForDanglingHires(player.entityId);
                // Evict the leader cache so the zeroed cvars are seen at once (a dialog opened
                // straight after the dismissal would otherwise still offer the leader's rows).
                SphereCache.LeaderCache.Remove(EntityID);
                // Starts the re-hire cooldown (no-op while RehireCooldownHours is 0).
                NPCRehireCooldown.RecordDismissal(entityAlive);
                break;

            case "FarmHere":
                // Detach from the active party so the NPC never TPs to the player, but
                // record the player's entity ID so the farming task can still restrict
                // plot access to plots inside this player's land claim.
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " FarmHere: storing owner, detaching from party");

                // Persist the issuing player's entity ID for land-claim lookups.
                entityAlive.Buffs.SetCustomVar("FarmOwnerEntityId", (float)player.entityId);

                // Zero out both Leader and Owner so GetLeaderOrOwner returns null →
                // NPCLeaderComponent stops re-stamping hired_X and never queues a TP.
                entityAlive.Buffs.SetCustomVar("Leader", 0f);
                entityAlive.Buffs.SetCustomVar("Owner", 0f);

                // Remove from party tracking on both sides.
                player.Companions?.Remove(entityAlive);
                player.Buffs.SetCustomVar($"hired_{EntityID}", 0f);
                CheckForDanglingHires(player.entityId);

                // Evict from the leader cache so the zeroed cvars are seen immediately.
                SphereCache.LeaderCache.Remove(EntityID);

                // Stay at current position — same as the existing StayHere command.
                SetCurrentOrder(EntityID, Orders.Stay);
                if (orderReceiver != null) orderReceiver.GuardPosition = position;
                if (entityAlive.moveHelper != null)
                {
                    entityAlive.moveHelper.Stop();
                    entityAlive.SetMoveForward(0f); // StopMove leaves it set mid-jump
                }

                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " FarmHere: done");
                break;

            case "RecallFarmer":
                // Only the original owner may recall a farmer assigned via FarmHere.
                if (entityAlive.Buffs.HasCustomVar("FarmOwnerEntityId") &&
                    entityAlive.Buffs.GetCustomVar("FarmOwnerEntityId") > 0 &&
                    (int)entityAlive.Buffs.GetCustomVar("FarmOwnerEntityId") != player.entityId)
                {
                    AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " RecallFarmer blocked: player is not the farm owner.");
                    return false;
                }
                // Reverse FarmHere: re-hire the NPC and set it to follow the player again.
                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " RecallFarmer: re-hiring NPC");

                entityAlive.Buffs.RemoveCustomVar("FarmOwnerEntityId");

                // Re-establish the full leader + owner relationship and set Follow order.
                SetLeaderAndOwner(EntityID, player.entityId);
                if (!NPCFixSettings.KeepClassSpeedOnHire)
                {
                    entityAlive.moveSpeed = player.moveSpeed;
                    entityAlive.moveSpeedAggro = player.moveSpeedAggro;
                }

                AdvLogging.DisplayLog(AdvFeatureClass, strDisplay + " RecallFarmer: done");
                break;
        }

        return true;
    }

    public static bool TeleportNow(int EntityID, EntityAlive target, int maxRange = 50)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null || !(myEntity is IEntityAliveSDX)) return false;
        var magnitude = (myEntity.GetPosition() - target.GetPosition()).magnitude;
        if (magnitude > maxRange ) return false;

        if (myEntity.Buffs.HasBuff("buffTeleportCooldown"))
        {
            if (target is not EntityPlayerLocal player) return false;
            
            var display = $"{myEntity.EntityName}: {Localization.Get("xuiSCoreTeleportCoolDown")}";
            GameManager.ShowTooltip(player, display);
            return false;
        }
        
        myEntity.Buffs.AddBuff("buffOrderFollow");
        var dirV = Vector3.forward;
        Vector3 destination;
        var i = 0;
        do
        {
            destination = RandomPositionGenerator.CalcPositionInDirection(target, target.position, dirV, 2, 0f);
            i++;
            if (i > 5)
            {
                destination = target.position;
            }

        } while (destination == Vector3.zero);
        
        myEntity.SetPosition(destination, true);
        myEntity.Buffs.AddBuff("buffTeleportCooldown");

        return true;
    }
    public static bool CanExecuteTask(int EntityID, Orders order)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity)
        {
            if (GetCurrentOrder(EntityID) != order)
            {
                DisplayLog("CanExecuteTask(): Current Order does not match passed in Order: " +
                           GetCurrentOrder(EntityID));
                return false;
            }

            var leader = GetLeader(EntityID);
            var Distance = 0f;
            if (leader)
                Distance = myEntity.GetDistance(leader);

            // If we have an attack or revenge target, don't execute task
            if (myEntity.GetAttackTarget() != null && myEntity.GetAttackTarget().IsAlive())
            {
                // If we have a leader and they are far away, abandon the fight and go after your leader.
                if (Distance > 20)
                {
                    DisplayLog("CanExecuteTask(): I have an Attack Target but my Leader is too far away.");
                    myEntity.SetAttackTarget(null, 0);
                    return true;
                }

                // I have an attack target, so don't keep doing your current task
                DisplayLog("CanExecuteTask(): I have an Attack Target: " + myEntity.GetAttackTarget());
                return false;
            }

            if (myEntity.GetRevengeTarget() != null && myEntity.GetRevengeTarget().IsAlive())
            {
                if (Distance > 20)
                {
                    DisplayLog("CanExecuteTask(): I have a Revenge Target, but my leader is too far way.");
                    myEntity.SetRevengeTarget(null);
                    return true;
                }

                DisplayLog("CanExecuteTask(): I have a Revenge Target: " + myEntity.GetRevengeTarget());
                return false;
            }

            if (GetCurrentOrder(EntityID) == Orders.Follow)
            {
                DisplayLog("My Current Order is Follow");
                if (Distance < 2)
                {
                    if (myEntity.moveHelper != null)
                    {
                        myEntity.moveHelper.Stop();
                        DisplayLog(" Too Close to leader. Moving to Look Vector");
                        myEntity.moveHelper.SetMoveTo((leader as EntityAlive).GetLookVector(), false);
                    }

                    return false;
                }
            }

            return true;
        }

        return true;
    }

    public static Vector3 SetCloseSpawnPoint(int EntityID, Vector3 centralPosition)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAliveSDX;
        if (myEntity)
        {
            int x, y, z;
            GameManager.Instance.World.FindRandomSpawnPointNearPositionUnderground(centralPosition, 15, out x, out y,
                out z, new Vector3(3, 3, 3));
            return new Vector3(x, y, z);
        }

        return Vector3.zero;
    }

    public static int GetHireCost(int EntityID)
    {
        var result = -1;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity is IEntityAliveSDX)
            result = GetIntValue(EntityID, "HireCost");

        if (result == -1)
            result = 1000;
        return result;
    }

    public static ItemValue GetHireCurrency(int EntityID)
    {
        var result = ItemClass.GetItem("casinoCoin");
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity is IEntityAliveSDX)
            result = GetItemValue(EntityID, "HireCurrency");

        if (result.IsEmpty())
            result = ItemClass.GetItem("casinoCoin", true);
        return result;
    }

    public static ItemValue GetItemValue(int EntityID, string strProperty)
    {
        var result = ItemClass.GetItem("casinoCoin");
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity is IEntityAliveSDX)
        {
            var entityClass = EntityClass.list[myEntity.entityClass];
            if (entityClass.Properties.Values.ContainsKey(strProperty))
                result = ItemClass.GetItem(entityClass.Properties.Values[strProperty]);
            if (result.IsEmpty())
                result = ItemClass.GetItem("casinoCoin");
        }

        return result;
    }

    public static int GetIntValue(int EntityID, string strProperty)
    {
        var result = -1;

        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity is IEntityAliveSDX)
        {
            var entityClass = EntityClass.list[myEntity.entityClass];
            if (entityClass.Properties.Values.ContainsKey(strProperty))
                result = int.Parse(entityClass.Properties.Values[strProperty]);
        }

        return result;
    }

    public static Vector3 GetNewPositon(int EntityID, bool Random = false)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return Vector3.zero;


        var result = Vector3.zero;
        var Paths = SphereCache.GetPaths(EntityID);
        if (Paths == null || Paths.Count == 0)
        {
            //  Grab a list of blocks that are configured for this class.
            //    <property name="PathingBlocks" value="PathingCube" />
            var Blocks = ConfigureEntityClass(EntityID, "PathingBlocks");
            if (Blocks.Count == 0)
                Blocks.Add("PathingCube");

            //Scan for the blocks in the area
            var PathingVectors =
                ModGeneralUtilities.ScanForTileEntityInChunksListHelper(myEntity.position, Blocks, EntityID);
            if (PathingVectors == null || PathingVectors.Count == 0)
                return result;

            //Add to the cache
            SphereCache.AddPaths(EntityID, PathingVectors);
        }

        // Finds the closet block we matched with.
        var tMin = new Vector3();
        if (Random)
        {
            tMin = SphereCache.GetRandomPath(EntityID);
        }
        else
        {
            tMin = ModGeneralUtilities.FindNearestBlock(myEntity.position, SphereCache.GetPaths(EntityID));
            if (tMin == Vector3.zero)
                return tMin;
        }

        // Remove it from the cache.
        // SphereCache.RemovePath(EntityID, tMin);
        return tMin;
        //result = GameManager.Instance.World.FindSupportingBlockPos(tMin);
        //// Center the pathing position.
        //result.x = Utils.Fastfloor(result.x) + 0.5f;
        //result.y = Utils.Fastfloor(result.y) + 0.5f;
        //result.z = Utils.Fastfloor(result.z) + 0.5f;
        //return result;
    }

    /// <summary>
    /// Returns the door feature for the block at <paramref name="blockPos"/>, or <c>null</c> when
    /// the block is not a composite door.
    /// <para>
    /// Current doors are <c>BlockCompositeTileEntity</c> and hold their open state in a
    /// <see cref="TEFeatureDoor"/>. Only the legacy <c>BlockPoweredDoor</c> blocks - the powered
    /// garage doors - still track it in bit 0 of the block meta, so that test survives here purely
    /// as the fallback for those and must not be used as a general "is this door open" check.
    /// </para>
    /// </summary>
    public static TEFeatureDoor GetDoorFeature(Vector3i blockPos)
    {
        var doorComposite = GameManager.Instance.World.GetTileEntity(blockPos) as TileEntityComposite;
        return doorComposite?.GetFeature<TEFeatureDoor>();
    }

    private static void UnlockDoor(Vector3i blockPos)
    {
        var doorComposite = GameManager.Instance.World.GetTileEntity(blockPos) as TileEntityComposite;
        doorComposite?.GetFeature<TEFeatureLockable>()?.SetLocked(false);
    }

    public static void OpenDoor(int EntityID, Vector3i blockPos, bool forceLock = false)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (!myEntity)
            return;

        var block = myEntity.world.GetBlock(blockPos);
        if (!Block.list[block.type].HasTag(BlockTags.Door))
            return;

        var door = GetDoorFeature(blockPos);
        if (door != null)
        {
            if (door.IsOpen())
                return;

            if (forceLock)
                UnlockDoor(blockPos);

            // Matches vanilla EntityMoveHelper.CheckForDoorAndOpen. The OnBlockActivated call this
            // replaces reached Block's four-argument default, which is the block pickup handler,
            // and no door block sets CanPickup - so it opened nothing and returned false.
            door.SetOpen(true, true);
            return;
        }

        // Legacy BlockPoweredDoor: bit 0 of the meta is the open state, and its own
        // OnBlockActivated override toggles it.
        if ((block.meta & 1) != 0)
            return;

        if (forceLock)
            UnlockDoor(blockPos);

        block.Block.OnBlockActivated(myEntity.world, blockPos, block, myEntity as EntityPlayerLocal);
    }

    public static void CloseDoor(int EntityID, Vector3i blockPos)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (!myEntity)
            return;

        var block = myEntity.world.GetBlock(blockPos);
        if (!Block.list[block.type].HasTag(BlockTags.Door))
            return;

        var door = GetDoorFeature(blockPos);
        if (door != null)
        {
            if (door.IsOpen())
                door.SetOpen(false, true);
            return;
        }

        // Legacy BlockPoweredDoor.
        if ((block.meta & 1) != 0)
            block.Block.OnBlockActivated(myEntity.world, blockPos, block, null);
    }


    public static bool GetBoolValue(int EntityID, string strProperty)
    {
        var result = false;

        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity)
        {
            var entityClass = EntityClass.list[myEntity.entityClass];
            if (entityClass.Properties.Values.ContainsKey(strProperty))
                result = bool.Parse(entityClass.Properties.Values[strProperty]);
        }

        return result;
    }

    public static float GetFloatValue(int EntityID, string strProperty)
    {
        float result = -1;

        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity)
        {
            var entityClass = EntityClass.list[myEntity.entityClass];
            if (entityClass.Properties.Values.ContainsKey(strProperty))
                result = StringParsers.ParseFloat(entityClass.Properties.Values[strProperty]);
        }

        return result;
    }

    public static string GetStringValue(int EntityID, string strProperty)
    {
        var result = string.Empty;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity)
        {
            var entityClass = EntityClass.list[myEntity.entityClass];
            if (entityClass.Properties.Values.ContainsKey(strProperty))
                return entityClass.Properties.Values[strProperty];
        }

        return result;
    }

    public static float GetCVarValue(int EntityID, string strCvarName)
    {
        var value = 0f;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity)
            if (myEntity.Buffs.HasCustomVar(strCvarName))
                value = myEntity.Buffs.GetCustomVar(strCvarName);
        return value;
    }

    public static List<string> ConfigureEntityClass(int EntityID, string strKey)
    {
        // Only usable once the entity is in the world; callers that run during spawn
        // (PostInit, spawn cubes) must use the EntityAlive overload below instead.
        return ConfigureEntityClass(GameManager.Instance.World.GetEntity(EntityID) as EntityAlive, strKey);
    }

    public static List<string> ConfigureEntityClass(EntityAlive myEntity, string strKey)
    {
        var TempList = new List<string>();
        if (myEntity == null)
            return TempList;

        var entityClass = EntityClass.list[myEntity.entityClass];
        if (entityClass.Properties.Values.ContainsKey(strKey))
        {
            var strTemp = entityClass.Properties.Values[strKey];
            var array = strTemp.Split(',');
            for (var i = 0; i < array.Length; i++)
            {
                if (TempList.Contains(array[i]))
                    continue;

                TempList.Add(array[i]);
            }
        }

        return TempList;
    }

    private static void lootContainerOpened(SCoreLootContainer _te, LocalPlayerUI _playerUI,
        int _entityIdThatOpenedIt)
    {
        // GameManager.lootContainerOpened and TileEntityComposite.entityId were removed in new game version.
        // Container opening is handled via OpenContainer().
    }

    public static void OpenContainer(EntityPlayerLocal playerLocal, SCoreLootContainer _te)
    {
        LocalPlayerUI uiforPlayer = LocalPlayerUI.GetUIForPrimaryPlayer();
        uiforPlayer.windowManager.CloseAllOpenModalWindows();
        GUIWindow window = uiforPlayer.windowManager.GetWindow("looting");
        // 3.0: OpenLooting() defers the tile-entity binding behind a scavenge timer for
        // untouched containers and returns immediately. Forcing Open("looting") afterward
        // then opened the loot window before 'te' was bound, so XUiC_ContainerStandardControls
        // .OnOpen -> get_LockedSlots (and later XUiC_LootWindow.OnClose) NRE on a null te.
        // 3.3: the timer is now gated on the _firstTimeTouched argument instead of the
        // container's touched flag, so pass false to route straight through openContainer(),
        // which binds te on both the group and the loot window and opens the window itself.
        // The first argument is the window title: localize it the way the game does for its own
        // containers ("traderNPC" -> "Backpack"), instead of showing the raw loot list name.
        ((XUiC_LootWindowGroup)((XUiWindowGroup)window).Controller).OpenLooting(Localization.Get(_te.lootListName), _te, false);
    }
    public static bool CheckFaction(int EntityID, EntityAlive entity)
    {
        var result = false;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return result;

        // same faction
        if (myEntity.factionId == entity.factionId)
            return true;

        var revengeTarget = myEntity.GetRevengeTarget();
        if (revengeTarget != null)
        {
            return false;
        }

        var myRelationship = GetFactionRelationship(myEntity, entity);
        DisplayLog(" CheckFactionForEnemy: " + myRelationship);
        if (myRelationship < (float) FactionManager.Relationship.Dislike)
        {
            DisplayLog(" I hate this entity: " + entity);
            return false;
        }

        DisplayLog(" My relationship with this " + entity + " is: " + myRelationship);
        return true;
    }

    /// <summary>
    /// Reliably gets the faction relationship between yourself and a target.
    /// </summary>
    /// <param name="self"></param>
    /// <param name="target"></param>
    /// <returns></returns>
    public static float GetFactionRelationship(EntityAlive self, EntityAlive target)
    {
        // Player does not have a full faction, so the return freom GetRelationshpValue is a 400, which is default.
        // However, the self does have a full faction, with a relationship with the player faction id, even if the faction does not exist.
        var relationship = 400f;
        var selfFaction = FactionManager.Instance.GetFaction(self.factionId);
        if (selfFaction != null && !selfFaction.IsPlayerFaction)
        {
            relationship = FactionManager.Instance.GetRelationshipValue(self, target);
        }
        else
        {
            // The self is an entity without a faction property in its entity class XML, or it's a player. Let's flip it.
            selfFaction = FactionManager.Instance.GetFaction(target.factionId);
            if (selfFaction != null)
                relationship = selfFaction.GetRelationship(self.factionId);
        }

        return relationship;

        //var selfCheckTarget = FactionManager.Instance.GetRelationshipValue(self, target);
        //// This is needed because if you don't have a faction entry in npcs.xml, the vanilla code
        //// will return "neutral." In this case, we assume the target does have a faction entry,
        //// and check ourselves against their entry.
        //if (selfCheckTarget != (float)FactionManager.Relationship.Neutral)
        //{
        //    return selfCheckTarget;
        //}

        //return FactionManager.Instance.GetRelationshipValue(target, self);
    }

    public static bool CheckForBuff(int EntityID, string strBuff)
    {
        var result = false;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAliveSDX;
        if (myEntity == null)
            return result;
        if (myEntity.Buffs.HasBuff(strBuff))
            result = true;

        return result;
    }

    public static bool CheckIncentive(int EntityID, List<string> lstIncentives, EntityAlive entity)
    {
        var result = false;
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity == null)
            return result;

        foreach (var strIncentive in lstIncentives)
        {
            DisplayLog("CheckIncentive(): Incentive: " + strIncentive);
            // Check if the entity that is looking at us has the right buff for us to follow.
            if (myEntity.Buffs.HasBuff(strIncentive))
                return true;

            if (entity)
            {
                // Check if there's a cvar for that incentive, such as $Mother or $Leader.
                if (myEntity.Buffs.HasCustomVar(strIncentive))
                {
                    DisplayLog(" Incentive: " + strIncentive + " Value: " + myEntity.Buffs.GetCustomVar(strIncentive));
                    if ((int) myEntity.Buffs.GetCustomVar(strIncentive) == entity.entityId)
                        return true;
                }

                // Then we check if the control mechanism is an item being held.
                if (entity.inventory.holdingItem.Name == strIncentive)
                    return true;
            }
        }

        return result;
    }

    public static string DisplayEntityStats(int EntityID)
    {
        var myEntity = GameManager.Instance.World.GetEntity(EntityID) as EntityAlive;
        if (myEntity is not IEntityAliveSDX)
            return "";

        // NPCs have no Food or Water stat (only players get PlayerEntityStats): reading them threw.
        // Hunger and thirst come from NPC Needs; Stamina exists only on SCore's own NPC classes.
        var stamina = myEntity.Stats.Stamina != null ? Mathf.RoundToInt(myEntity.Stats.Stamina.Value).ToString() : "n/a";
        var FoodAmount = NPCNeeds.HasNeeds(myEntity) ? Mathf.RoundToInt(NPCNeeds.GetFood(myEntity)).ToString() : "n/a";
        var WaterAmount = NPCNeeds.HasNeeds(myEntity) ? Mathf.RoundToInt(NPCNeeds.GetWater(myEntity)).ToString() : "n/a";

        // string strOutput = myEntity.EntityName + " - ID: " + myEntity.entityId + " Health: " + myEntity.Stats.Health.Value;
        var strOutput = myEntity.EntityName + " - ID: " + myEntity.entityId + " Health: " + myEntity.Health + "/" +
                        myEntity.GetMaxHealth();
        strOutput += " Stamina: " + stamina + " Food: " + FoodAmount + " Water: " + WaterAmount;
        strOutput += " Sanitation: " + GetCVarValue(EntityID, "solidWasteAmount");
        // Read the Food items configured.
        var strFoodItems = GetStringValue(EntityID, "FoodItems");
        if (strFoodItems == string.Empty)
            strFoodItems = "All Food Items";
        strOutput += "\n Food Items: " + strFoodItems;
        // Read the Water Items
        var strWaterItems = GetStringValue(EntityID, "WaterItems");
        if (strWaterItems == string.Empty)
            strWaterItems = "All Water Items";
        strOutput += "\n Water Items: " + strWaterItems;
        strOutput += "\n Food Bins: " + GetStringValue(EntityID, "FoodBins");
        strOutput += "\n Water Bins: " + GetStringValue(EntityID, "WaterBins");
        if (myEntity.Buffs.HasCustomVar("CurrentOrder"))
            strOutput += "\n Current Order: " + GetCurrentOrder(EntityID);
        if (myEntity.Buffs.HasCustomVar("Leader"))
        {
            var leader = GetLeader(EntityID);
            if (leader)
                strOutput += "\n Current Leader: " + leader.entityId;
        }

        strOutput += "\n Active Buffs: ";
        foreach (var buff in myEntity.Buffs.ActiveBuffs)
            strOutput += "\n\t" + buff.BuffName + " ( Seconds: " + buff.DurationInSeconds + " Ticks: " +
                         buff.DurationInTicks + " )";
        strOutput += "\n Active CVars: ";
        foreach (var myCvar in myEntity.Buffs.CVars)
            strOutput += "\n\t" + myCvar.Key + " : " + myCvar.Value;
        strOutput += "\n Active Quests: ";
        foreach (var quest in GetSDXQuestJournal(myEntity)?.quests ?? new List<Quest>())
            strOutput += "\n\t" + quest.ID + " Current State: " + quest.CurrentState + " Current Phase: " +
                         quest.CurrentPhase;
        strOutput += "\n Patrol Points: ";
        foreach (var vec in (myEntity as IEntityOrderReceiverSDX)?.PatrolCoordinates ?? new List<Vector3>())
            strOutput += "\n\t" + vec;
        strOutput += "\n\nCurrency: " + GetHireCurrency(EntityID) + " Faction: " + myEntity.factionId;

        DisplayLog(strOutput);

        return strOutput;
    }

    private static void IntitializeHumanTags()
    {
        _HumanTags = new List<FastTags<TagGroup.Global>>();

        var tags = Configuration.GetPropertyValue("AdvancedNPCFeatures", "HumanTags").Split(',');

        for (var i = 0; i < tags.Length; i++)
        {
            _HumanTags.Add(FastTags<TagGroup.Global>.Parse(tags[i]));
        }
    }

    private static void IntitializeUseFactionsTags()
    {
        _UseFactionsTags = new List<FastTags<TagGroup.Global>>();

        var tags = Configuration.GetPropertyValue("AdvancedNPCFeatures", "UseFactionsTags").Split(',');

        for (var i = 0; i < tags.Length; i++)
        {
            _UseFactionsTags.Add(FastTags<TagGroup.Global>.Parse(tags[i]));
        }
    }

  

    public static void UpdateBlockRadiusEffects(EntityAlive entityAlive) {
        var blockPosition = entityAlive.GetBlockPosition();
        var num = World.toChunkXZ(blockPosition.x);
        var num2 = World.toChunkXZ(blockPosition.z);
        for (var i = -1; i < 2; i++)
        {
            for (var j = -1; j < 2; j++)
            {
                var chunk = (Chunk)entityAlive.world.GetChunkSync(num + j, num2 + i);
                if (chunk == null) continue;

                var tileEntities = chunk.GetTileEntities();
                for (var k = 0; k < tileEntities.list.Count; k++)
                {
                    var tileEntity = tileEntities.list[k];

                    if (!tileEntity.IsActive(entityAlive.world)) continue;

                    var block = entityAlive.world.GetBlock(tileEntity.ToWorldPos());
                    var block2 = Block.list[block.type];
                    if (block2.RadiusEffects == null) continue;


                    var distanceSq = entityAlive.GetDistanceSq(tileEntity.ToWorldPos().ToVector3());
                    for (var l = 0; l < block2.RadiusEffects.Length; l++)
                    {
                        var blockRadiusEffect = block2.RadiusEffects[l];
                        if (distanceSq <= blockRadiusEffect.radiusSq &&
                            !entityAlive.Buffs.HasBuff(blockRadiusEffect.variable))
                            entityAlive.Buffs.AddBuff(blockRadiusEffect.variable);
                    }
                }
            }
        }
    }
    public static void UpdateHandItem(int entityId, string item)
    {
        var entity = GameManager.Instance.World.GetEntity(entityId) as EntityAlive;
        if (entity is not IEntityAliveSDX)
        {
            return;
        }

        if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
        {
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(NetPackageManager.GetPackage<NetPackageWeaponSwap>().Setup(entity, item), false);
        }
        else
        {
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageWeaponSwap>().Setup(entity, item), false);
        }
       
      
    }
}