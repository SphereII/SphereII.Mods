using System;
using UnityEngine;

/// <summary>
/// Hunger and thirst for NPCs, held in cvars rather than EntityStats.
/// <para>
/// Non-player entities get the base EntityStats, whose Food and Water stats are null, and
/// which ticks and saves Health only. Cvars on the other hand are saved with the buffs and sync
/// to clients, so <see cref="FoodCVar"/> and <see cref="WaterCVar"/> carry the needs.
/// </para>
/// <para>
/// Lifecycle: <see cref="EnsureState"/> adds <see cref="NeedsBuff"/> when an NPC should have
/// needs (hired, feature on). When it stops qualifying (dismissed) the needs are paused, not
/// wiped: food and water stay, <see cref="PausedAtCVar"/> records when, and on the next hire they
/// resume, recovered by <see cref="RecoverPerDay"/> for every day spent unhired. So a dismiss and
/// re-hire is no free refill. <see cref="Reset"/> wipes everything, for the feature being
/// switched off and the console command. The buff's update
/// calls <see cref="Tick"/>, which decays the needs by elapsed world time and keeps the state
/// buffs current. Food and drink an NPC uses reach <see cref="Digest"/> through the
/// buffProcessConsumables patch in SCore's Config/buffs.xml.
/// </para>
/// <para>
/// SCore holds the code only. The buffs (<see cref="NeedsBuff"/> and the state markers), the
/// dismiss reset and the Enabled switch ship in the SphereII NPC Needs modlet.
/// </para>
/// <para>
/// What happens when needs go unmet is not decided here. SCore records when it started
/// (<see cref="UnmetSinceCVar"/>, <see cref="GetUnmetDays"/>) and flags it with
/// <see cref="UnmetBuff"/>; the NPC mod decides on complaints and dismissal.
/// </para>
/// </summary>
public static class NPCNeeds
{
    public const string FeatureClass = "NPCNeeds";

    public const string NeedsBuff = "buffNPCNeeds";
    public const string HungryBuff = "buffNPCHungry";
    public const string ThirstyBuff = "buffNPCThirsty";
    public const string UnmetBuff = "buffNPCNeedsUnmet";

    public const string FoodCVar = "npcFood";
    public const string WaterCVar = "npcWater";

    /// <summary>World day (fractional) on which a need first hit zero. Absent while needs are met.</summary>
    public const string UnmetSinceCVar = "npcNeedsUnmetSince";

    /// <summary>
    /// World day (fractional) the needs were paused by a dismissal. Its presence marks paused
    /// needs: npcFood / npcWater are then the values at dismissal, and a missing one means 0.
    /// </summary>
    public const string PausedAtCVar = "npcNeedsPausedAt";

    // The '.' prefix keeps this out of saves and network sync. After a load the first tick
    // only re-seeds it, so time spent unloaded is not charged to the NPC.
    public const string LastTickCVar = ".npcNeedsLastDay";

    // Vanilla consumables write these on the eater; Digest moves them into the needs.
    public const string FoodAddCVar = "$foodAmountAdd";
    public const string WaterAddCVar = "$waterAmountAdd";

    public const float MaxValue = 100f;

    private const double TicksPerDay = 24000.0;

    // Caps one tick's decay, so a settime jump cannot empty the needs in a single step.
    private const double MaxElapsedDays = 0.25;

    // EnsureState runs from OnUpdateLive every this many game ticks (20 per second).
    private const ulong CheckIntervalTicks = 100;

    private static bool _warnedMissingBuff;

    // ── Settings (Config/blocks.xml, ConfigFeatureBlock / NPCNeeds) ───────────────
    // Read at call time, never cached at patch or load time: the config XML loads after Harmony.

    public static bool IsEnabled() => Configuration.CheckFeatureStatus(FeatureClass, "Enabled");

    private static bool IsLogging() => Configuration.CheckFeatureStatus(FeatureClass, "Logging");

    private static float GetSetting(string name, float fallback)
    {
        var value = Configuration.GetPropertyValue(FeatureClass, name);
        return string.IsNullOrEmpty(value) ? fallback : StringParsers.ParseFloat(value);
    }

    public static float FoodPerDay => GetSetting("FoodPerDay", 50f);
    public static float WaterPerDay => GetSetting("WaterPerDay", 75f);
    public static float HungryThreshold => GetSetting("HungryThreshold", 30f);
    public static float ThirstyThreshold => GetSetting("ThirstyThreshold", 30f);

    /// <summary>Food and water an unhired NPC regains per in-game day, applied when it is hired again.</summary>
    public static float RecoverPerDay => GetSetting("RecoverPerDay", 100f);

    // ── Who has needs ────────────────────────────────────────────────────────────

    /// <summary>
    /// The one test for whether an entity should be tracking needs. For now, hired NPCs only.
    /// This reads the Leader cvar rather than calling GetLeaderOrOwner, so an NPC whose leader is
    /// offline on a dedicated server keeps its needs instead of being reset. Residents (unhired,
    /// with a home bed and a range inside that bed's POI) plug in here later.
    /// </summary>
    public static bool ShouldHaveNeeds(EntityAlive entity)
    {
        if (entity == null || entity is EntityPlayer || entity.IsDead())
            return false;
        // An NPC group follower has a Leader cvar, but it is not a hire.
        if (NPCGroups.IsGroupMember(entity))
            return false;
        return entity.Buffs.GetCustomVar("Leader") > 0f;
    }

    /// <summary>
    /// Throttled <see cref="EnsureState"/> for NPC OnUpdateLive. Catches NPCs hired before
    /// this feature existed, and the feature being switched on or off mid-game. The entity id
    /// offset spreads NPCs across different ticks.
    /// </summary>
    public static void PeriodicCheck(EntityAlive entity)
    {
        if (entity == null || entity.isEntityRemote)
            return;
        if ((GameTimer.Instance.ticks + (ulong)entity.entityId) % CheckIntervalTicks != 0)
            return;
        EnsureState(entity);
    }

    /// <summary>
    /// Starts, pauses or resets needs to match <see cref="ShouldHaveNeeds"/>. Server side only.
    /// An NPC that stops qualifying while the feature is on (dismissed) is paused; with the
    /// feature off its needs are reset.
    /// </summary>
    public static void EnsureState(EntityAlive entity)
    {
        if (entity == null || entity.isEntityRemote || entity.Buffs == null)
            return;

        var enabled = IsEnabled();
        var wanted = enabled && ShouldHaveNeeds(entity);
        var has = entity.Buffs.HasBuff(NeedsBuff);
        if (wanted && !has)
            Start(entity);
        else if (!wanted && has)
            Stop(entity, enabled);
    }

    private static void Stop(EntityAlive entity, bool enabled)
    {
        if (enabled)
            Pause(entity);
        else
            Reset(entity);
    }

    private static void Start(EntityAlive entity)
    {
        var buffs = entity.Buffs;

        // Add the buff before touching the values: if it is missing (modlet not installed),
        // nothing is written and paused needs stay paused.
        var status = buffs.AddBuff(NeedsBuff);
        if (status != EntityBuffs.BuffStatus.Added)
        {
            if (!_warnedMissingBuff)
            {
                _warnedMissingBuff = true;
                Log.Warning($"SCore NPCNeeds: could not add {NeedsBuff} ({status}). The needs buffs ship in the SphereII NPC Needs modlet; is it installed?");
            }
            return;
        }

        var today = WorldDays(entity.world);
        buffs.RemoveCustomVar(UnmetSinceCVar);
        buffs.RemoveCustomVar(LastTickCVar);

        if (buffs.HasCustomVar(PausedAtCVar))
        {
            // Hired again: resume the needs it left with, plus what it recovered while unhired.
            // A missing npcFood here is 0 (saves drop cvars at 0), never "new".
            var days = Math.Max(0.0, today - buffs.GetCustomVar(PausedAtCVar));
            var recovered = (float)(RecoverPerDay * days);
            buffs.RemoveCustomVar(PausedAtCVar);
            AddNeed(buffs, FoodCVar, recovered);
            AddNeed(buffs, WaterCVar, recovered);
            Debug(entity, $"needs resumed after {days:0.00} days unhired (food {GetFood(entity):0.#}, water {GetWater(entity):0.#})");
        }
        else
        {
            // Seeding to full happens here only, for an NPC with no needs history.
            buffs.SetCustomVar(FoodCVar, MaxValue);
            buffs.SetCustomVar(WaterCVar, MaxValue);
            Debug(entity, "needs started");
        }

        UpdateStateBuffs(entity, today);
    }

    /// <summary>
    /// Dismissed: the state buffs and the unmet clock go, food and water stay, and the day is
    /// recorded so recovery can be worked out on the next hire. Also starts the re-hire
    /// cooldown, which catches dismissals that only went through buffOrderDismiss. A farmer
    /// (FarmHere) also loses its Leader but is not dismissed, so it gets no cooldown.
    /// </summary>
    private static void Pause(EntityAlive entity)
    {
        var buffs = entity.Buffs;
        buffs.RemoveBuff(NeedsBuff);
        buffs.RemoveBuff(HungryBuff);
        buffs.RemoveBuff(ThirstyBuff);
        buffs.RemoveBuff(UnmetBuff);
        buffs.RemoveCustomVar(UnmetSinceCVar);
        buffs.RemoveCustomVar(LastTickCVar);
        buffs.SetCustomVar(PausedAtCVar, (float)WorldDays(entity.world));

        if (!entity.IsDead() && buffs.GetCustomVar("FarmOwnerEntityId") <= 0f)
            NPCRehireCooldown.RecordDismissal(entity);

        Debug(entity, $"needs paused (food {GetFood(entity):0.#}, water {GetWater(entity):0.#})");
    }

    /// <summary>
    /// Clears every trace of needs, paused ones included: back to the default state of an NPC
    /// that has none. Called when the feature is switched off, and by the npcneeds console
    /// command. A dismissal pauses instead (<see cref="Pause"/>).
    /// </summary>
    public static void Reset(EntityAlive entity)
    {
        if (entity?.Buffs == null)
            return;

        var buffs = entity.Buffs;
        buffs.RemoveBuff(NeedsBuff);
        buffs.RemoveBuff(HungryBuff);
        buffs.RemoveBuff(ThirstyBuff);
        buffs.RemoveBuff(UnmetBuff);
        buffs.RemoveCustomVar(FoodCVar);
        buffs.RemoveCustomVar(WaterCVar);
        buffs.RemoveCustomVar(UnmetSinceCVar);
        buffs.RemoveCustomVar(LastTickCVar);
        buffs.RemoveCustomVar(PausedAtCVar);

        Debug(entity, "needs reset");
    }

    // ── Tick ─────────────────────────────────────────────────────────────────────

    /// <summary>Decays the needs by the world time since the last tick. Runs from <see cref="NeedsBuff"/>.</summary>
    public static void Tick(EntityAlive entity)
    {
        if (entity == null || entity.isEntityRemote || entity.IsDead() || entity.Buffs == null)
            return;

        var enabled = IsEnabled();
        if (!enabled || !ShouldHaveNeeds(entity))
        {
            Stop(entity, enabled);
            return;
        }

        var buffs = entity.Buffs;
        var today = WorldDays(entity.world);

        if (!buffs.HasCustomVar(LastTickCVar))
        {
            buffs.SetCustomVar(LastTickCVar, (float)today, false);
            UpdateStateBuffs(entity, today);
            return;
        }

        var elapsed = today - buffs.GetCustomVar(LastTickCVar);
        buffs.SetCustomVar(LastTickCVar, (float)today, false);

        // settime backwards: no decay, just carry on from the new time.
        if (elapsed > 0)
        {
            elapsed = Math.Min(elapsed, MaxElapsedDays);
            var hunger = SandboxOptions.SandboxOptionManager.GetFloat(SandboxOptions.SandboxOptions.HungerMultiplier);
            var thirst = SandboxOptions.SandboxOptionManager.GetFloat(SandboxOptions.SandboxOptions.ThirstMultiplier);

            AddNeed(buffs, FoodCVar, -(float)(FoodPerDay * hunger * elapsed));
            AddNeed(buffs, WaterCVar, -(float)(WaterPerDay * thirst * elapsed));
        }

        UpdateStateBuffs(entity, today);
    }

    /// <summary>
    /// Keeps the state buffs matching the needs. Hungry and thirsty follow their thresholds.
    /// The unmet clock starts when either need reaches 0, and stops only once both are back
    /// above their thresholds, so a bite of food at 0 does not restart it.
    /// </summary>
    private static void UpdateStateBuffs(EntityAlive entity, double today)
    {
        var buffs = entity.Buffs;
        var food = GetFood(entity);
        var water = GetWater(entity);
        var hungryAt = HungryThreshold;
        var thirstyAt = ThirstyThreshold;

        SetBuff(buffs, HungryBuff, food <= hungryAt);
        SetBuff(buffs, ThirstyBuff, water <= thirstyAt);

        if (food <= 0f || water <= 0f)
        {
            if (buffs.GetCustomVar(UnmetSinceCVar) <= 0f)
            {
                buffs.SetCustomVar(UnmetSinceCVar, (float)today);
                Debug(entity, $"needs unmet (food {food:0.#}, water {water:0.#})");
            }
            SetBuff(buffs, UnmetBuff, true);
        }
        else if (food > hungryAt && water > thirstyAt && buffs.HasCustomVar(UnmetSinceCVar))
        {
            buffs.RemoveCustomVar(UnmetSinceCVar);
            SetBuff(buffs, UnmetBuff, false);
            Debug(entity, "needs met again");
        }
    }

    // ── Eating and drinking ──────────────────────────────────────────────────────

    /// <summary>
    /// Moves what a consumable added to $foodAmountAdd / $waterAmountAdd into the needs, at
    /// once. Players fill Food and Water slowly through buffHealFood / buffHealWaterMax; those
    /// read Stats.Food / Stats.Water, which NPCs do not have, so the buffs.xml patch keeps
    /// them for players and sends NPCs here. Called for every NPC, needs or not, so the
    /// cvars never linger on an NPC.
    /// </summary>
    public static void Digest(EntityAlive entity)
    {
        if (entity == null || entity is EntityPlayer || entity.isEntityRemote || entity.Buffs == null)
            return;

        var buffs = entity.Buffs;
        var food = buffs.GetCustomVar(FoodAddCVar);
        var water = buffs.GetCustomVar(WaterAddCVar);
        buffs.RemoveCustomVar(FoodAddCVar);
        buffs.RemoveCustomVar(WaterAddCVar);

        if (!buffs.HasBuff(NeedsBuff))
            return;

        if (food != 0f)
            AddNeed(buffs, FoodCVar, food);
        if (water != 0f)
            AddNeed(buffs, WaterCVar, water);

        Debug(entity, $"digested food {food:0.#}, water {water:0.#}");
        UpdateStateBuffs(entity, WorldDays(entity.world));
    }

    // ── Queries ──────────────────────────────────────────────────────────────────

    public static bool HasNeeds(EntityAlive entity) => entity?.Buffs != null && entity.Buffs.HasBuff(NeedsBuff);

    /// <summary>Whether the NPC carries needs paused by a dismissal.</summary>
    public static bool IsPaused(EntityAlive entity) => entity?.Buffs != null && entity.Buffs.HasCustomVar(PausedAtCVar);

    /// <summary>In-game days since the needs were paused; 0 if they are not.</summary>
    public static float GetPausedDays(EntityAlive entity)
    {
        if (!IsPaused(entity))
            return 0f;
        return Mathf.Max(0f, (float)(WorldDays(entity.world) - entity.Buffs.GetCustomVar(PausedAtCVar)));
    }

    // A missing cvar reads as 0, which is right: saves drop cvars at 0.
    public static float GetFood(EntityAlive entity) => entity.Buffs.GetCustomVar(FoodCVar);
    public static float GetWater(EntityAlive entity) => entity.Buffs.GetCustomVar(WaterCVar);

    /// <summary>In-game days since a need first hit zero; 0 while needs are met.</summary>
    public static float GetUnmetDays(EntityAlive entity)
    {
        if (entity?.Buffs == null)
            return 0f;
        var since = entity.Buffs.GetCustomVar(UnmetSinceCVar);
        if (since <= 0f)
            return 0f;
        return Mathf.Max(0f, (float)(WorldDays(entity.world) - since));
    }

    /// <summary>Sets a need directly (console command / testing), then refreshes the state buffs.</summary>
    public static void SetNeed(EntityAlive entity, string cvar, float value)
    {
        entity.Buffs.SetCustomVar(cvar, Mathf.Clamp(value, 0f, MaxValue));
        UpdateStateBuffs(entity, WorldDays(entity.world));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    internal static double WorldDays(World world) => world.worldTime / TicksPerDay;

    private static void AddNeed(EntityBuffs buffs, string cvar, float delta)
    {
        buffs.SetCustomVar(cvar, Mathf.Clamp(buffs.GetCustomVar(cvar) + delta, 0f, MaxValue));
    }

    private static void SetBuff(EntityBuffs buffs, string buff, bool on)
    {
        var has = buffs.HasBuff(buff);
        if (on && !has)
            buffs.AddBuff(buff);
        else if (!on && has)
            buffs.RemoveBuff(buff);
    }

    private static void Debug(EntityAlive entity, string message)
    {
        if (IsLogging())
            Log.Out($"SCore NPCNeeds: {entity.EntityName} ({entity.entityId}): {message}");
    }
}
