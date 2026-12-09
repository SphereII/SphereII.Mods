using Audio;
using UnityEngine;

public partial class EntityAliveSDXV4
{
    // =========================================================================
    // Death / unload
    // =========================================================================

    public override void SetDead()
    {
        if (_components == null)
        {
            // Killed inside base.PostInit (a client sent an already-dead NPC): PostInit replays
            // this once the components exist. Outside PostInit, carry on without them.
            if (_inPostInit)
            {
                _deadDuringPostInit = true;
                return;
            }
        }
        else
        {
            for (int i = 0; i < _components.Length; i++)
                _components[i].OnDead();
        }

        var leader = EntityUtilities.GetLeaderOrOwner(entityId) as EntityPlayerLocal;
        if (leader != null)
        {
            leader.Buffs.RemoveCustomVar($"hired_{entityId}");
            // SetLeaderAndOwner(entityId, 0) resolves entity 0, finds nothing and writes
            // nothing. Zero the cvars the way the Dismiss order does, and evict the cache.
            Buffs.SetCustomVar("Leader", 0f);
            Buffs.SetCustomVar("Owner", 0f);
            SphereCache.LeaderCache.Remove(entityId);
            GameManager.ShowTooltip(leader, $"Oh no! {EntityName} has died. :(");

            if (lootContainer != null && !lootContainer.IsEmpty())
            {
                var bagPos   = new Vector3i(position + transform.up);
                var className = EntityClass.GetEntityClass("BackpackNPC".GetHashCode()) != null
                                ? "BackpackNPC" : "Backpack";
                var backpack  = EntityFactory.CreateEntity(className.GetHashCode(), bagPos) as EntityItem;
                Bag bag = null;
                if (lootContainer.items != null)
                {
                    // v3.3: Bag is grid-backed, so size it up front and copy through the grid -
                    // its ItemStacks are bound to their slots and must not be replaced wholesale.
                    bag = new Bag(new Vector2i(lootContainer.items.Length, 1),
                        XUiC_ItemStack.StackLocationTypes.LootContainer, null);
                    bag.ItemGrid.SetItems(lootContainer.items, false);
                }
                var creationData = new EntityCreationData(backpack)
                {
                    entityName = Localization.Get(EntityName),
                    id         = -1,
                    // v3.3: EntityCreationData carries the bag as a serialized blob, not a Bag instance.
                    bagData    = bag != null
                        ? StreamUtils.ToBlob(pbw => bag.Write(pbw, StreamModeWrite.ToClient))
                        : null
                };
                GameManager.Instance.RequestToSpawnEntityServer(creationData);
                backpack?.OnEntityUnload();
            }
        }

        // leader is EntityPlayerLocal which extends EntityPlayer — cast is always valid here
        leader?.Companions.Remove(this);

        bWillRespawn = false;
        if (NavObject != null)
        {
            NavObjectManager.Instance.UnRegisterNavObject(NavObject);
            NavObject = null;
        }

        SetupDebugNameHUD(false);
        lootContainer   = null;
        lootListAlive   = null;
        lootListOnDeath = null;
        isCollided      = false;
        nativeCollider  = null;
        physicsCapsuleCollider = null;

        foreach (var col in gameObject.GetComponentsInChildren<Collider>())
        {
            if (col.name.ToLower() == "gameobject")
                col.enabled = false;
        }

        base.SetDead();
    }

    public override void OnEntityUnload()
    {
        NPCTraderTickFixes.Forget(entityId);
        NPCMeleeReach.Forget(entityId);
        // Null when PostInit never completed (it threw on a half-built entity).
        if (_components != null)
        {
            for (int i = 0; i < _components.Length; i++)
                _components[i].OnUnload();
        }

        // Removing a companion refreshes the HUD list. On exit the HUD can already be gone, and an
        // exception here propagates into World.UnloadWorld and aborts the whole world unload
        // (seen as "Disconnecting failed" followed by a crash on exit). Never let it escape.
        try
        {
            var leader = EntityUtilities.GetLeaderOrOwner(entityId) as EntityPlayer;
            leader?.Companions.Remove(this);
        }
        catch (System.Exception e)
        {
            Log.Warning($"[SCore] {EntityName} ({entityId}) OnEntityUnload: companion removal failed, continuing unload: {e.Message}");
        }
        base.OnEntityUnload();
    }

    public override void MarkToUnload()
    {
        GameManager.Instance.World.ChunkCache.OnChunkVisibleDelegates -= _chunkClusterVisibleDelegate;
        base.MarkToUnload();
    }

    public override bool IsSavedToFile()
    {
        if (Buffs.HasCustomVar("Leader"))  return true;
        if (Buffs.HasCustomVar("Persist")) return true;
        if (GetSpawnerSource() == EnumSpawnerSource.Dynamic) return false;
        if (GetSpawnerSource() == EnumSpawnerSource.Biome)   return false;
        return true;
    }

    // =========================================================================
    // Nav object — duplicate check removed
    // =========================================================================

    public override void HandleNavObject()
    {
        var navObjectName = EntityClass.list[entityClass].NavObject;
        if (string.IsNullOrEmpty(navObjectName)) return;

        if (LocalPlayerIsOwner() && Owner != null)
        {
            NavObject = NavObjectManager.Instance.RegisterNavObject(navObjectName, this, "");
            NavObject.UseOverrideColor = true;
            NavObject.OverrideColor    = Color.cyan;
            NavObject.name             = EntityName;
            return;
        }

        if (NavObject != null)
        {
            NavObjectManager.Instance.UnRegisterNavObject(NavObject);
            NavObject = null;
        }
    }

    public bool LocalPlayerIsOwner()
    {
        var leader = EntityUtilities.GetLeaderOrOwner(entityId);
        return leader != null && GameManager.Instance.World.IsLocalPlayer(leader.entityId);
    }

    // =========================================================================
    // Miscellaneous overrides (behaviour identical to EntityAliveSDX)
    // =========================================================================

    public override void SetModelLayer(int _layerId, bool _force = false, string[] excludeTags = null) { }

    public override void UpdateJump()
    {
        if (walkType == 4 && !isSwimming)
        {
            base.FaceJumpTo();
            jumpState = JumpState.Climb;
            if (!emodel.avatarController || !emodel.avatarController.IsAnimationJumpRunning())
                Jumping = false;
            if (jumpTicks == 0 && accumulatedRootMotion.y > 0.005f)
                jumpTicks = 30;
            return;
        }
        base.UpdateJump();
        if (!isSwimming) accumulatedRootMotion.y = 0f;
    }

    public override float getNextStepSoundDistance() => !IsRunning ? 0.5f : 0.25f;

    public override void PlayStepSound(string stepSound, float volume)
    {
        if (IsOnMission()) return;
        if (HasAnyTags(FastTags<TagGroup.Global>.Parse("floating"))) return;
        base.PlayStepSound(stepSound, volume);
    }

    public override void PlayOneShot(string clipName, bool sound_in_head = false, bool netsync = true,
        bool isUnique = false, AnimationEvent _animEvent = null, float volumeScale = 1f)
    {
        if (IsOnMission()) return;
        base.PlayOneShot(clipName, sound_in_head);
    }

    public override void AwardKill(EntityAlive killer)
    {
        if (killer != null && killer != this)
        {
            var ep = killer as EntityPlayer;
            if (ep != null && !ep.isEntityRemote)
                SCoreQuestEventManager.Instance.EntityAliveKilled(EntityClass.list[entityClass].entityClassName);
        }
        base.AwardKill(killer);
    }

    public override void OnEntityDeath()
    {
        Log.Out($"{entityName} ({entityId}) has died.");
        foreach (var buff in Buffs.ActiveBuffs) Log.Out($" > {buff.BuffName}");
        base.OnEntityDeath();
    }

    public override void dropItemOnDeath()
    {
        if (entityThatKilledMe)
            lootDropProb = EffectManager.GetValue(PassiveEffects.LootDropProb,
                entityThatKilledMe.inventory.holdingItemItemValue, lootDropProb, entityThatKilledMe);
        if (lootDropProb > rand.RandomFloat)
            GameManager.Instance.DropContentOfLootContainerServer(BlockValue.Air, new Vector3i(position), lootContainer);

        DropClassLootBag();
    }

    /// <summary>
    /// Raised on the authority when <see cref="DropClassLootBag"/> drops the class's loot bag,
    /// with the bag (null if it could not be found). For NPC mods that add to it, such as a
    /// bandit's weapon.
    /// </summary>
    public static event System.Action<EntityAliveSDXV4, EntityLootContainer> OnDeathLootBagDropped;

    /// <summary>
    /// The class's own loot bag (LootDropEntityClass, e.g. a bandit's zombie bag), rolled the
    /// way the game rolls it for any entity: the killer-adjusted LootDropProb times the world's
    /// loot bag chance, none with NoLoot. V4 replaced the game's dropItemOnDeath with a drop of
    /// its loot container, so a class that names a bag never got it.
    /// Only for a class that names one: without it, DropBagServer would drop the NPC's own bag,
    /// which holds its weapons.
    /// </summary>
    private void DropClassLootBag()
    {
        if (isEntityRemote || LootContainer.NoLoot) return;
        if (!EntityClass.list.TryGetValue(entityClass, out var entityClassDef) ||
            entityClassDef?.lootDrops == null || entityClassDef.lootDrops.Count == 0) return;
        if (!(lootDropProb * LootContainer.LootBagChance > rand.RandomFloat)) return;

        // DropBagServer returns nothing; the bag is the first loot container the world loads
        // during the call.
        EntityLootContainer bag = null;
        World.OnEntityLoadedDelegate capture = loaded =>
        {
            if (bag == null) bag = loaded as EntityLootContainer;
        };
        world.EntityLoadedDelegates += capture;
        try
        {
            DropBagServer();
        }
        finally
        {
            world.EntityLoadedDelegates -= capture;
        }

        try
        {
            OnDeathLootBagDropped?.Invoke(this, bag);
        }
        catch (System.Exception ex)
        {
            Log.Warning($"[0-SCore] OnDeathLootBagDropped handler threw for {EntityName} ({entityId}): {ex}");
        }
    }

    public override void OnDeathUpdate()
    {
        if (deathUpdateTime < timeStayAfterDeath) deathUpdateTime++;

        int deadBodyHP = EntityClass.list[entityClass].DeadBodyHitPoints;
        if (deadBodyHP > 0 && DeathHealth <= -deadBodyHP)
            deathUpdateTime = timeStayAfterDeath;

        if (deathUpdateTime != timeStayAfterDeath) return;

        if (!isEntityRemote && !markedForUnload)
        {
            dropCorpseBlock();
            if (!string.IsNullOrEmpty(_particleOnDestroy))
            {
                float lightBrightness = world.GetLightBrightness(GetBlockPosition());
                world.GetGameManager().SpawnParticleEffectServer(
                    new ParticleEffect(_particleOnDestroy, getHeadPosition(), lightBrightness, Color.white, null, null, false),
                    entityId);
            }
        }
    }

    public Vector3i dropCorpseBlock()
    {
        if (lootContainer != null && StorageLockUtils.IsOpenInLocalLootWindow(lootContainer)) return Vector3i.zero;
        if (_corpseBlockValue.isair)                                   return Vector3i.zero;
        if (rand.RandomFloat > _corpseBlockChance)                     return Vector3i.zero;

        var pos = World.worldToBlockPos(position);
        while (pos.y < 254 && (float)pos.y - position.y < 3f &&
               !_corpseBlockValue.Block.CanPlaceBlockAt(world, pos, _corpseBlockValue, false))
            pos += Vector3i.up;

        if (pos.y >= 254 || (float)pos.y - position.y >= 2.1f) return Vector3i.zero;

        world.SetBlockRPC(pos, _corpseBlockValue);
        if (pos == Vector3i.zero) return Vector3i.zero;

        if (world.GetTileEntity(pos) is not TileEntityComposite te) return Vector3i.zero;
        var storage = te.GetFeature<TEFeatureStorage>();
        if (lootContainer != null && storage != null)
        {
            var srcItems = lootContainer.items;
            if (srcItems != null)
            {
                storage.ItemGrid.Resize(new Vector2i(srcItems.Length, 1));
                for (int i = 0; i < srcItems.Length && storage.ItemGrid.items != null && i < storage.ItemGrid.items.Length; i++)
                    storage.UpdateSlot(i, srcItems[i]);
            }
        }
        else if (storage != null)
        {
            storage.lootListName = lootListOnDeath;
            storage.ItemGrid.Resize(LootContainer.GetLootContainer(lootListOnDeath).size);
            storage.ItemGrid.Clear();
        }
        te.SetModified();
        return pos;
    }
}
