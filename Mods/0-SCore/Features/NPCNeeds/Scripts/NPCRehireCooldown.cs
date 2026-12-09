using UnityEngine;

/// <summary>
/// After a dismissal an NPC will not take a paid hire again for a while
/// (ConfigFeatureBlock / AdvancedNPCFeatures / RehireCooldownHours; 0, the default, turns it off).
/// <para>
/// Dismissing and re-hiring at once would otherwise reset whatever a hire carries: NPC Needs
/// pauses and recovers its values for this reason, and an NPC mod's salary contract or trust
/// may start over. The cooldown closes the instant round trip for all of them.
/// </para>
/// <para>
/// The dismissal is recorded by ExecuteCMD "Dismiss" and, for dismissals that only went through
/// buffOrderDismiss, by NPC Needs when it pauses a dismissed NPC's needs. Only
/// <see cref="EntityUtilities.Hire"/> checks it: the paid hire, from the hire popup or the
/// "Hire" command. Rescue, RecallFarmer and spawners set the leader directly and are not blocked.
/// </para>
/// </summary>
public static class NPCRehireCooldown
{
    /// <summary>World day (fractional) of the last dismissal. Force-synced: the hire is checked on the hiring player's machine.</summary>
    public const string DismissedAtCVar = "npcDismissedAt";

    /// <summary>
    /// Added to the NPC each time it turns a hire down. Defined (effect-free) in the SphereII NPC
    /// Needs modlet; an NPC mod appends a voice line, an emote or a sound to it.
    /// </summary>
    public const string RefusedBuff = "buffNPCRehireRefused";

    /// <summary>
    /// Raised on the refusing player's machine when an NPC turns a hire down
    /// (npc, player, hours left). For NPC mods that react in code rather than XML.
    /// </summary>
    public static event System.Action<EntityAlive, EntityPlayer, float> OnRehireRefused;

    private const string FeatureClass = "AdvancedNPCFeatures";

    public static float CooldownHours
    {
        get
        {
            var value = Configuration.GetPropertyValue(FeatureClass, "RehireCooldownHours");
            return string.IsNullOrEmpty(value) ? 0f : StringParsers.ParseFloat(value);
        }
    }

    public static void RecordDismissal(EntityAlive entity)
    {
        if (entity?.Buffs == null || entity is EntityPlayer || CooldownHours <= 0f)
            return;
        entity.Buffs.SetCustomVar(DismissedAtCVar, (float)NPCNeeds.WorldDays(entity.world), true, CVarOperation.set, true);
    }

    /// <summary>In-game hours before the NPC can be hired again; 0 if it can be now.</summary>
    public static float HoursLeft(EntityAlive entity)
    {
        var hours = CooldownHours;
        if (hours <= 0f || entity?.Buffs == null || !entity.Buffs.HasCustomVar(DismissedAtCVar))
            return 0f;
        var since = (float)(NPCNeeds.WorldDays(entity.world) - entity.Buffs.GetCustomVar(DismissedAtCVar)) * 24f;
        // settime backwards: count from the new time, never more than one full cooldown.
        return Mathf.Clamp(hours - since, 0f, hours);
    }

    /// <summary>
    /// Turns the hire down if the NPC is still on its cooldown: the tooltip with the hours left
    /// and the denied sound, <see cref="RefusedBuff"/> on the NPC, <see cref="OnRehireRefused"/>,
    /// and a log line. Returns false, doing nothing, if the NPC can be hired.
    /// </summary>
    public static bool TryRefuse(EntityAlive npc, EntityPlayer player)
    {
        var hoursLeft = HoursLeft(npc);
        if (hoursLeft <= 0f)
            return false;

        var hours = Mathf.CeilToInt(hoursLeft);
        if (player is EntityPlayerLocal local)
            GameManager.ShowTooltip(local, string.Format(Localization.Get("npcRehireCooldown"), hours), "ui_denied");

        // Missing buff (modlet not installed) just fails to add.
        npc.Buffs.AddBuff(RefusedBuff);

        try
        {
            OnRehireRefused?.Invoke(npc, player, hoursLeft);
        }
        catch (System.Exception ex)
        {
            Log.Warning($"SCore NPCRehireCooldown: an OnRehireRefused handler threw: {ex}");
        }

        Log.Out($"SCore NPCRehireCooldown: {npc.EntityName} ({npc.entityId}) refused a hire by {player?.EntityName}: {hoursLeft:0.0} h left");
        return true;
    }

    /// <summary>Ends the cooldown now (console command, testing).</summary>
    public static void Clear(EntityAlive entity)
    {
        // A removal is not networked; an old day reads as expired on every machine.
        entity?.Buffs?.SetCustomVar(DismissedAtCVar, -1000f, true, CVarOperation.set, true);
    }
}
