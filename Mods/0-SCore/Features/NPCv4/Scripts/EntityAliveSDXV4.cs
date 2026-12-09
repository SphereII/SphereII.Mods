/*
 * Class:       EntityAliveSDXV4
 * Author:      sphereii
 * Category:    Entity
 * Description:
 *      Refactored successor to EntityAliveSDX.  Behaviour is identical but the internal
 *      architecture applies several targeted performance improvements:
 *
 *      - Per-tick frame cache (NPCFrameCache) populated once at the top of OnUpdateLive.
 *        Every expensive lookup (GetLeaderOrOwner, GetAttackOrRevengeTarget) happens exactly
 *        once per tick regardless of how many methods consume that data.
 *
 *      - Feature components (NPCLeaderComponent, NPCPatrolComponent, NPCCombatComponent,
 *        NPCEffectsComponent) each own a single concern, carry their own state, and are
 *        updated via the shared frame cache.
 *
 *      - Patrol dedup uses a HashSet<Vector3> (O(1)) instead of List.Contains (O(n)).
 *
 *      - Block-radius effects are throttled to once every two seconds instead of every frame.
 *
 *      - Proximity/collision check is throttled to ProximityCheckInterval instead of every frame.
 *
 *      - Companion list management no longer calls IndexOf twice for the same element.
 *
 *      - Task string is lowercased once in SetupAutoPathingBlocks instead of four times.
 *
 *      - Patrol coordinate serialization uses string.Join instead of O(n²) concatenation.
 *
 *      - EntityName caches the localized display string; invalidated when the name changes.
 *
 * Usage:
 *      <property name="Class" value="EntityAliveSDXV4, SCore" />
 */

using Audio;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UAI;
using UnityEngine;
using UnityEngine.Serialization;
using Debug = UnityEngine.Debug;

// ReSharper disable once CheckNamespace
public partial class EntityAliveSDXV4 : EntityTrader, IEntityOrderReceiverSDX, IEntityAliveSDX
{
    // =========================================================================
    // Components & frame cache
    // =========================================================================

    private NPCLeaderComponent  _leaderComp;
    private NPCPatrolComponent  _patrolComp;
    private NPCCombatComponent  _combatComp;
    private NPCEffectsComponent _effectsComp;

    /// <summary>Flat array used for the component update loop — avoids virtual dispatch overhead.</summary>
    private INPCComponent[] _components;

    /// <summary>Populated once per OnUpdateLive tick; passed by ref to each component.</summary>
    private NPCFrameCache _frameCache;

    private void InitializeComponents()
    {
        _leaderComp  = new NPCLeaderComponent();
        _patrolComp  = new NPCPatrolComponent();
        _combatComp  = new NPCCombatComponent();
        _effectsComp = new NPCEffectsComponent();

        _leaderComp .Initialize(this);
        _patrolComp .Initialize(this);
        _combatComp .Initialize(this);
        _effectsComp.Initialize(this);

        _components = new INPCComponent[] { _leaderComp, _patrolComp, _combatComp, _effectsComp };
    }

    // =========================================================================
    // Public fields / state  (mirrors EntityAliveSDX public API)
    // =========================================================================

    public List<string> lstQuests   = new List<string>();
    public bool         isAlwaysAwake;

    // Patrol / guard — backed by NPCPatrolComponent
    [FormerlySerializedAs("PatrolCoordinates")]
    private List<Vector3> _patrolCoordinatesLegacy; // only used during Read() before components exist

    [FormerlySerializedAs("GuardPosition")]
    private Vector3 _guardPositionLegacy;

    [FormerlySerializedAs("GuardLookPosition")]
    private Vector3 _guardLookPositionLegacy;

    public bool   canCollideWithLeader = true;
    public bool   canJump              = true;
    public bool   isTeleporting        = false;
    public bool   isHirable            = true;
    public bool   IsHirable            => isHirable;   // IEntityAliveSDX
    public bool IsSleeping { get; set; }
    public bool   isQuestGiver         = true;
    public bool   bWentThroughDoor;
    public float  flEyeHeight          = -1f;

    public EntityAlive Owner;

    public bool AddNPCToCompanion =
        Configuration.CheckFeatureStatus("AdvancedNPCFeatures", "DisplayCompanions");

    public string _currentWeapon = "";

    public QuestJournal questJournal = new QuestJournal();
    public string DialogWindow { get; set; }

    // =========================================================================
    // IEntityOrderReceiverSDX
    // =========================================================================

    /// <inheritdoc/>
    public List<Vector3> PatrolCoordinates => _patrolComp?.PatrolCoordinates ?? _patrolCoordinatesLegacy;

    /// <inheritdoc/>
    public Vector3 GuardPosition
    {
        get => _patrolComp != null ? _patrolComp.GuardPosition     : _guardPositionLegacy;
        set { if (_patrolComp != null) _patrolComp.GuardPosition     = value; else _guardPositionLegacy     = value; }
    }

    /// <inheritdoc/>
    public Vector3 GuardLookPosition
    {
        get => _patrolComp != null ? _patrolComp.GuardLookPosition  : _guardLookPositionLegacy;
        set { if (_patrolComp != null) _patrolComp.GuardLookPosition = value; else _guardLookPositionLegacy = value; }
    }

    /// <inheritdoc/>
    public Vector3 Position => position;

    // =========================================================================
    // Private fields
    // =========================================================================

    private string _strMyName       = string.Empty;
    private string _strTitle;
    private string _cachedDisplayName;
    private string _cachedDisplayNameKey;

    private string _defaultWeapon   = "";
    private int    _defaultTraderID;
    private float  _enemyDistanceToTalk = 10f;

    private Vector3 _scale;
    private ChunkCluster.OnChunkVisibleDelegate _chunkClusterVisibleDelegate;

    private TileEntityVendingMachine _tileEntityTrader;
    private TraderArea       _traderArea;

    public SCoreLootContainer lootContainer;

    public string lootListAlive;
    public string lootListOnDeath;

    private string _particleOnDestroy;
    private BlockValue _corpseBlockValue;
    private float  _corpseBlockChance;

    private readonly bool _blDisplayLog = false;
    private float _fallTime;
    private float _fallThresholdTime;
    private bool  _bLastAttackReleased;
    private int   _stuckCheckCounter;

    // =========================================================================
    // EntityName — cached to avoid repeated Localization.Get + string allocation
    // =========================================================================

    public override string EntityName
    {
        get
        {
            if (string.IsNullOrEmpty(_strMyName))
                return entityName;

            // Cache the localized display string; invalidate when the name key changes.
            var key = _strMyName + "\x00" + _strTitle;
            if (_cachedDisplayNameKey != key)
            {
                _cachedDisplayNameKey = key;
                _cachedDisplayName = string.IsNullOrEmpty(_strTitle)
                    ? Localization.Get(_strMyName)
                    : Localization.Get(_strMyName) + " the " + Localization.Get(_strTitle);
            }
            return _cachedDisplayName;
        }
    }

    public string FirstName
    {
        get => Localization.Get(_strMyName);
        set { _strMyName = value; _cachedDisplayNameKey = null; }
    }

    public string Title
    {
        get => Localization.Get(_strTitle);
        set { _strTitle = value; _cachedDisplayNameKey = null; }
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    public void DisplayLog(string msg)
    {
        if (_blDisplayLog && !IsDead())
            Debug.Log(entityName + ": " + msg);
    }

    /// <summary>
    /// Logs a warning for any AIPackage name declared on this entity class that is not
    /// registered in <see cref="UAI.UAIBase.AIPackages"/>.  Called once from
    /// <see cref="PostInit"/> so problems are visible immediately on spawn rather than
    /// silently failing every UAI tick.
    /// </summary>
    private void LogMissingAIPackages()
    {
        if (AIPackages == null || AIPackages.Count == 0)
        {
            Log.Warning($"[SCore] {EntityName} ({entityId}): AIPackages list is empty. Add an AIPackages property to the entity class in entityclasses.xml.");
            return;
        }

        var missing = new System.Collections.Generic.List<string>();
        var found   = new System.Collections.Generic.List<string>();
        foreach (var pkg in AIPackages)
        {
            if (UAI.UAIBase.AIPackages.ContainsKey(pkg))
                found.Add(pkg);
            else
                missing.Add(pkg);
        }

        if (missing.Count > 0)
            Log.Warning($"[SCore] {EntityName} ({entityId}): {missing.Count} AIPackage(s) not registered – UAI tasks will be skipped for them: {string.Join(", ", missing)}");

        Log.Out($"[SCore] {EntityName} ({entityId}): AIPackages loaded ({found.Count}/{AIPackages.Count}): {string.Join(", ", found)}");
    }

    public override string ToString() => entityName;

    public override bool CanEntityJump() => canJump;

    public bool IsAvailable() => !IsOnMission();

    public bool IsOnMission()
    {
        return Buffs.HasCustomVar("onMission") && Buffs.GetCustomVar("onMission") == 1f;
    }

    // =========================================================================
    // Initialization
    // =========================================================================

    public override void CopyPropertiesFromEntityClass()
    {
        base.CopyPropertiesFromEntityClass();
        var ec = EntityClass.list[entityClass];

        if (ec.Properties.Values.ContainsKey("Hirable"))
            isHirable = StringParsers.ParseBool(ec.Properties.Values["Hirable"], 0, -1, true);

        if (ec.Properties.Values.ContainsKey("IsQuestGiver"))
            isQuestGiver = StringParsers.ParseBool(ec.Properties.Values["IsQuestGiver"], 0, -1, true);

        flEyeHeight = EntityUtilities.GetFloatValue(entityId, "EyeHeight");

        if (ec.Properties.Values.ContainsKey("Names"))
        {
            var names = ec.Properties.Values["Names"].Split(',');
            _strMyName = names[UnityEngine.Random.Range(0, names.Length)];
            _cachedDisplayNameKey = null;
        }

        DialogWindow = "dialog";
        if (ec.Properties.Values.ContainsKey("dialogWindow"))
            DialogWindow = ec.Properties.Values["dialogWindow"];

        if (ec.Properties.Values.ContainsKey("CanCollideWithLeader"))
            canCollideWithLeader = StringParsers.ParseBool(ec.Properties.Values["CanCollideWithLeader"], 0, -1, true);

        isAlwaysAwake = false;
        if (ec.Properties.Values.ContainsKey("SleeperInstantAwake"))
            isAlwaysAwake = StringParsers.ParseBool(ec.Properties.Values["SleeperInstantAwake"], 0, -1, true);
        if (ec.Properties.Values.ContainsKey("IsAlwaysAwake"))
            isAlwaysAwake = StringParsers.ParseBool(ec.Properties.Values["IsAlwaysAwake"], 0, -1, true);

        if (ec.Properties.Values.ContainsKey("Titles"))
        {
            var titles = ec.Properties.Values["Titles"].Split(',');
            _strTitle = titles[UnityEngine.Random.Range(0, titles.Length)];
            _cachedDisplayNameKey = null;
        }

        var collider = gameObject.GetComponent<BoxCollider>();
        if (ec.Properties.Classes.ContainsKey("Boundary"))
        {
            var strBox    = "0,0,0";
            var strCenter = "0,0,0";
            var dynProps  = ec.Properties.Classes["Boundary"];
            foreach (var kvp in dynProps.Values)
            {
                if (kvp.Key == "BoundaryBox") strBox    = dynProps.Values[kvp.Key];
                if (kvp.Key == "Center")      strCenter = dynProps.Values[kvp.Key];
            }
            ConfigureBoundaryBox(StringParsers.ParseVector3(strBox), StringParsers.ParseVector3(strCenter));
        }

        // NOTE: BagItems population moved to PostInit() / SetupBagItems().
    }

    // Populate the NPC's bag from the "BagItems" entityclass property.
    // Runs from PostInit (post-Awake) so bag/Buffs/inventory are all initialized.
    private void SetupBagItems()
    {
        var ec = EntityClass.list[entityClass];
        if (!ec.Properties.Values.ContainsKey("BagItems")) return;

        // NPC bag is null by default: only EntityPlayer initializes its bag (with
        // CarryCapacity); EntityNPC/EntityTrader never do. Construct WITH a slot count --
        // new Bag() leaves items null and Bag.AddItem -> AddToItemStackArray(items) NREs.
        const int npcBagSlots = 45;
        if (bag == null)
            bag = new Bag(new Vector2i(npcBagSlots, 1), XUiC_ItemStack.StackLocationTypes.Backpack, this);

        // A restored NPC already has its saved bag; adding BagItems again would refill
        // stackable items on every load.
        if (Buffs.GetCustomVar("InitialInventory") > 0) return;

        foreach (var item in ec.Properties.Values["BagItems"].Split(","))
        {
            var name  = item;
            var count = 1;
            if (item.Contains("="))
            {
                var parts = item.Split('=');
                name  = parts[0];
                count = StringParsers.ParseSInt32(parts[1]);
            }
            var iv = ItemClass.GetItem(name);
            if (!iv.Equals(ItemValue.None))
                bag.AddItem(new ItemStack(iv, count));
        }
    }

    // Seed the player-facing harvest window (the HarvestManager container behind the
    // "show me your inventory" dialog) from the "HarvestItems" entityclass property.
    // Hired-NPC stock belongs in this window rather than the toolbelt: the window's contents
    // ride with the NPC on pickup (EntitySyncUtils.GetNPCItemValue serialises them into the
    // item's Bag metadata before HarvestManager.Remove runs, and SetNPCItemValue restores them
    // under the new entity id on deploy), while the toolbelt is not saved at all - V4
    // persistence keeps only the held weapon's name.
    //
    // "name=count" entries seed at the given count; a bare "name" seeds a full stack.
    // The one-shot marker makes the stock a once-per-NPC-lifetime grant: the window is
    // persisted, so re-seeding on each PostInit would pile stock on top of whatever the player
    // has left. The marker rides along with the NPC on pickup, so a redeployed NPC keeps the
    // window it had instead of being seeded again. The marker value is 1, not 0, because a
    // cvar valued 0 is not written to the save.
    private void SetupHarvestItems()
    {
        var ec = EntityClass.list[entityClass];
        if (!ec.Properties.Values.ContainsKey("HarvestItems")) return;

        // Server-only, and before the marker is set: HarvestManager.GetOrCreate has no server
        // check, so a client would build a stray local container - which also flips
        // HarvestManager.Has() true there, and both FindWeapon and the reload gate consult it.
        if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;

        if (Buffs.GetCustomVar("SdcsHarvestSeeded") > 0) return;
        Buffs.SetCustomVar("SdcsHarvestSeeded", 1);

        foreach (var item in ec.Properties.Values["HarvestItems"].Split(","))
        {
            var name     = item;
            var count    = 0;
            var hasCount = false;
            if (item.Contains("="))
            {
                var parts = item.Split('=');
                name     = parts[0];
                count    = StringParsers.ParseSInt32(parts[1]);
                hasCount = true;
            }

            var iv = ItemClass.GetItem(name);
            if (iv.Equals(ItemValue.None)) continue;

            if (!hasCount)
                count = ItemClass.GetForId(iv.type).Stacknumber.Value;

            // A full window means the class declares more stacks than it holds - a config error.
            if (!HarvestManager.AddItem(entityId, new ItemStack(iv, count)))
                Log.Warning($"[0-SCore] {EntityName} ({entityId}): HarvestItems entry {name} x{count} did not fit - the harvest window is full. Check the class's HarvestItems against the window size.");
        }
    }

    // A client sent an NPC that is already dead (a corpse inside its stay-after-death window)
    // kills it inside base.PostInit (ApplySpawnState -> ClientKill -> SetDead), before
    // InitializeComponents has run. SetDead then records the death here instead of touching the
    // missing components, and PostInit replays it once the entity is fully built.
    private bool _inPostInit;
    private bool _deadDuringPostInit;

    public override void PostInit()
    {
        _inPostInit = true;
        try
        {
            PostInitBody();
        }
        finally
        {
            _inPostInit = false;
            if (_deadDuringPostInit)
            {
                _deadDuringPostInit = false;
                SetDead();
            }
        }
    }

    private void PostInitBody()
    {
        base.PostInit();

        InitializeComponents();

        IsGodMode.Value = false;

        if (NPCInfo != null)
            _defaultTraderID = NPCInfo.TraderID;

        if (lootContainer == null)
        {
            // TileEntity.get_blockValue() dereferences this.chunk; a null chunk throws a
            // NullReferenceException when the looting window opens. Resolve the entity's
            // current chunk so blockValue returns a valid (if irrelevant) block.
            Chunk chunk = world?.GetChunkSync(
                World.toChunkXZ((int)position.x),
                World.toChunkXZ((int)position.z)) as Chunk;
            lootContainer = new SCoreLootContainer(chunk) { EntityId = entityId };
            lootContainer.SetContainerSize(string.IsNullOrEmpty(GetLootList())
                ? new Vector2i(8, 6)
                : LootContainer.GetLootContainer(GetLootList()).size);
        }

        // Flush any patrol data read before components were ready.
        if (_patrolCoordinatesLegacy != null)
        {
            foreach (var pt in _patrolCoordinatesLegacy)
                _patrolComp.AddPatrolPoint(pt);
            _patrolCoordinatesLegacy = null;
        }
        _patrolComp.GuardPosition     = _guardPositionLegacy;
        _patrolComp.GuardLookPosition = _guardLookPositionLegacy;

        Buffs.SetCustomVar("$waterStaminaRegenAmount", 0, false);
        SetupStartingItems();
        SetupBagItems();
        SetupHarvestItems();
        if (!string.IsNullOrEmpty(_currentWeapon))
            UpdateWeapon(_currentWeapon);
        RestoreSavedHeldItem();

        SetupAutoPathingBlocks();
        LogMissingAIPackages();

        _scale = transform.localScale;
        PhysicsTransform.gameObject.SetActive(true);
        EntityUtilities.ApplySpawnerSourceOnPostInit(this);
        _enemyDistanceToTalk = StringParsers.ParseFloat(
            Configuration.GetPropertyValue("AdvancedNPCFeatures", "EnemyDistanceToTalk"));

        SanitizeTraderData();
    }

    private void SanitizeTraderData()
    {
        if (_tileEntityTrader?.TraderData == null) return;
        var inv = _tileEntityTrader.TraderData.PrimaryInventory;
        if (inv == null || inv.Count > 200)
        {
            Log.Warning($"[0-SCore] Corrupt TraderData on {EntityName} ({entityId}). Resetting.");
            _tileEntityTrader = new TileEntityVendingMachine(null);
            _tileEntityTrader.TraderData.TraderID = NPCInfo != null ? NPCInfo.TraderID : 1;
        }
    }

    public override void OnAddedToWorld()
    {
        if (isAlwaysAwake)
            IsSleeping = false;

        _chunkClusterVisibleDelegate = OnChunkDisplayed;
        GameManager.Instance.World.ChunkCache.OnChunkVisibleDelegates += _chunkClusterVisibleDelegate;
        base.OnAddedToWorld();
        AddToInventory();
        RepairMissingOwner();
    }

    /// <summary>
    /// One-time repair for V4 NPCs hired before EntityUtilities.SetOwner accepted V4. Hire never
    /// wrote Owner for them, so the Loot order (which removes Leader and relies on Owner to keep
    /// the NPC hired) un-hired them. Owner and Leader are the same player at hire, so a
    /// following NPC with no Owner gets its Leader copied across. Runs once per load and is a
    /// no-op once Owner is set; dismissed and FarmHere NPCs have Leader zeroed, so they are left
    /// alone.
    /// </summary>
    private void RepairMissingOwner()
    {
        if (isEntityRemote) return;
        if (Buffs.GetCustomVar("Owner") > 0) return;

        var leaderId = Buffs.GetCustomVar("Leader");
        if (leaderId <= 0) return;

        Buffs.SetCustomVar("Owner", leaderId);
        Log.Out($"[0-SCore] {EntityName} ({entityId}): restored missing Owner cvar from Leader ({(int)leaderId}).");
    }

    public void OnChunkDisplayed(long _key, bool _bDisplayed)
    {
        if (emodel == null) return;
        var modelTransform = emodel.GetModelTransform();
        if (modelTransform == null) return;
        foreach (var rb in modelTransform.GetComponentsInChildren<Rigidbody>())
            rb.useGravity = _bDisplayed;
    }

    public override void InitLocation(Vector3 _pos, Vector3 _rot)
    {
        base.InitLocation(_pos, _rot);
        PhysicsTransform.gameObject.SetActive(true);
    }

    // =========================================================================
    // OnUpdateLive — the hot path
    // =========================================================================

    public override void OnUpdateLive()
    {
        // ── 1. Populate the frame cache once ─────────────────────────────────
        _frameCache.Populate(this);

        // ── 2. Tick all components via the shared cache ───────────────────────
        if (_components != null)
        {
            for (int i = 0; i < _components.Length; i++)
                _components[i].OnUpdateLive(ref _frameCache);
        }

        NPCNeeds.PeriodicCheck(this);

        // ── 3. Always-awake wake-up ────────────────────────────────────────────
        if (!sleepingOrWakingUp && isAlwaysAwake)
        {
            IsSleeping = true;
            ConditionalTriggerSleeperWakeUp();
        }

        Buffs.RemoveBuff("buffnewbiecoat");
        Stats.Health.MaxModifier = Stats.Health.Max;

        // ── 4. Animation state ────────────────────────────────────────────────
        if (emodel != null && emodel.avatarController != null)
        {
            emodel.avatarController.UpdateBool("CanFall",
                !emodel.IsRagdollActive && bodyDamage.CurrentStun == EnumEntityStunType.None && !isSwimming);
            emodel.avatarController.UpdateBool("IsOnGround", onGround || isSwimming);
        }

        // ── 5. Base update ─────────────────────────────────────────────────────
        try
        {
            // The trader tick turns the root hitbox back on and may delete this NPC near a trader.
            NPCTraderTickFixes.BeforeTraderTick(this);
            base.OnUpdateLive();
            if (IsDead()) return;
            // physicsCapsuleCollider is null on models without an upright capsule (four-legged pets),
            // and PhysicsSetHeight dereferences it.
            if (physicsCapsuleCollider != null && bodyDamage.CurrentStun is EnumEntityStunType.Getup or EnumEntityStunType.Prone)
                SetHeight(physicsBaseHeight);
        }
        catch (Exception ex)
        {
            Debug.Log($"Entity Exception {entityId}: {ex}");
        }

        // ── 6. Stuck check ─────────────────────────────────────────────────────
        CheckStuck();

        // ── 7. TileEntityTrader lazy init ──────────────────────────────────────
        if (NPCInfo == null) return;

        if (_tileEntityTrader == null)
        {
            Chunk chunk = null;
            _tileEntityTrader = new TileEntityVendingMachine(chunk);
            _tileEntityTrader.TraderData.TraderID = NPCInfo.TraderID;
        }

        if (isEntityRemote) return;
        if (!emodel)        return;

        var avatarController = emodel.avatarController;
        if (!avatarController) return;

        // ── 8. Fall state ──────────────────────────────────────────────────────
        var onStableGround = onGround || isSwimming || bInElevator;
        if (onStableGround)
        {
            _fallTime = 0f;
            _fallThresholdTime = 0f;
            if (bInElevator) _fallThresholdTime = 0.6f;
        }
        else
        {
            if (_fallThresholdTime == 0f)
                _fallThresholdTime = 0.1f + rand.RandomFloat * 0.3f;
            _fallTime += 0.05f;
        }

        var canFall = !emodel.IsRagdollActive
                      && bodyDamage.CurrentStun == EnumEntityStunType.None
                      && !isSwimming && !bInElevator
                      && jumpState == JumpState.Off
                      && !IsDead()
                      && _fallTime > _fallThresholdTime;

        avatarController.SetFallAndGround(canFall, onStableGround);
    }

    // =========================================================================
    // Patrol
    // =========================================================================

    /// <inheritdoc/>
    public virtual void UpdatePatrolPoints(Vector3 position)
    {
        _patrolComp.AddPatrolPoint(position);
    }

    // =========================================================================
    // Auto-pathing setup
    // =========================================================================

    /// <inheritdoc/>
    public void SetupAutoPathingBlocks()
    {
        if (Buffs.HasCustomVar("PathingCode"))
        {
            var pc = Buffs.GetCustomVar("PathingCode");
            if (pc < 0 || pc > 0) return;
        }

        // Pass the entity, not its id: this runs from PostInit and from the spawn cubes, both
        // before the entity is in the world, so an id lookup would come back null and silently
        // fall through to the default list.
        var blocks = EntityUtilities.ConfigureEntityClass(this, "PathingBlocks");
        if (blocks.Count == 0)
            blocks = new List<string> { "PathingCube", "PathingCube2" };

        var pathingVectors = ModGeneralUtilities.ScanAutoConfigurationBlocks(position, blocks, 2);
        if (pathingVectors == null || pathingVectors.Count == 0) return;

        var target = ModGeneralUtilities.FindNearestBlock(position, pathingVectors);
        var composite = GameManager.Instance.World.GetTileEntity(new Vector3i(target)) as TileEntityComposite;
        var sign   = composite?.GetFeature<TEFeatureSignable>();
        if (sign == null) return;

        var text = sign.signText?.Text;

        // Bail before writing anything if the cube has no text yet. Otherwise the PathingCode
        // set below latches at -1, and the guard at the top of this method then blocks every
        // later re-scan - permanently, since the cvar is saved with the entity. A cube can
        // legitimately read empty here: its text may not have synced to a client yet, or it
        // may predate the composite tile entity and have lost its text entirely.
        if (string.IsNullOrEmpty(text)) return;

        // ── Task ── cache ToLower() once instead of calling it 4 times
        var task = PathingCubeParser.GetValue(text, "task");
        if (!string.IsNullOrEmpty(task))
        {
            Log.Out($"SetupAutoPathingBlocks for: {entityName} ({entityId}) Task: {task}");
            var taskLower = task.ToLower();
            if      (taskLower == "stay")   Buffs.AddBuff("buffOrderStay",   -1, false);
            else if (taskLower == "wander") Buffs.AddBuff("buffOrderWander", -1, false);
            else if (taskLower == "guard")  Buffs.AddBuff("buffOrderGuard",  -1, false);
            else if (taskLower == "follow") Buffs.AddBuff("buffOrderFollow", -1, false);
            else Log.Out($"    Entity: {entityName} ({entityId}) Cannot perform task: {task}");
        }

        foreach (var buff in PathingCubeParser.GetValue(text, "buff").Split(','))
            Buffs.AddBuff(buff, -1, false);

        Buffs.SetCustomVar("PathingCode", -1f);
        var pathingCode = PathingCubeParser.GetValue(text, "pc");
        if (StringParsers.TryParseFloat(pathingCode, out var code))
            Buffs.SetCustomVar("PathingCode", code);
    }
}
