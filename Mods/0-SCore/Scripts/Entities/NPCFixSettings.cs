using UnityEngine;

/// <summary>
/// The switches for SCore's NPC behaviour fixes (ConfigFeatureBlock / AdvancedNPCFeatures). Each
/// one fixes a real problem but changes how every SCore NPC behaves, so each can be turned off
/// or on per mod. A missing property takes the default given here, so an older blocks.xml keeps
/// working.
/// <para>
/// Several of these are read every tick for every NPC, and Configuration walks the property list
/// on each call, so the values are cached and re-read every few seconds of real time. A changed
/// blocks.xml (a new game) takes effect at the next refresh.
/// </para>
/// </summary>
public static class NPCFixSettings
{
    private const string FeatureClass = "AdvancedNPCFeatures";
    private const float RefreshSeconds = 5f;

    private static float _nextRefresh = -1f;

    private static bool _skipTraderAreaCheck = true;
    private static bool _dropRootHitBox = true;
    private static bool _fixDuplicateSpawn = true;
    private static bool _keepClassSpeedOnHire;
    private static bool _useMeleeMaxRange;
    private static bool _ignoreSleepingEnemies;
    private static bool _targetBarShowsNPCName;
    private static bool _saveHeldItem;

    /// <summary>
    /// Skip the base game's trader-area check on SCore NPCs that keep no trader hours. The check
    /// deletes an NPC of the same class with a higher entity id standing within 10 m, once the NPC
    /// has been inside a trader area. Default on.
    /// </summary>
    public static bool SkipTraderAreaCheck { get { Refresh(); return _skipTraderAreaCheck; } }

    /// <summary>
    /// Turn off the oversized root box collider on SCore NPCs once their body-part colliders
    /// exist. The base trader tick turns it back on every tick, so hits land beside the body.
    /// Default on.
    /// </summary>
    public static bool DropRootHitBox { get { Refresh(); return _dropRootHitBox; } }

    /// <summary>
    /// On a client, replace an entity still registered under an id the server spawns again,
    /// instead of throwing and leaving a frozen copy. All entities except players. Default on.
    /// </summary>
    public static bool FixDuplicateSpawn { get { Refresh(); return _fixDuplicateSpawn; } }

    /// <summary>Keep an NPC's own class walk speed when hired, instead of copying the leader's. Default off.</summary>
    public static bool KeepClassSpeedOnHire { get { Refresh(); return _keepClassSpeedOnHire; } }

    /// <summary>
    /// InWeaponRange / NotInWeaponRange use a melee weapon's real reach (its MaxRange passive, the
    /// value the swing itself uses) instead of the shared action's Range field. Default off.
    /// </summary>
    public static bool UseMeleeMaxRange { get { Refresh(); return _useMeleeMaxRange; } }

    /// <summary>EnemyNotNear / EnemyNotNearV4 ignore enemies that are asleep. Default off.</summary>
    public static bool IgnoreSleepingEnemies { get { Refresh(); return _ignoreSleepingEnemies; } }

    /// <summary>The target health bar shows an SCore NPC's own name instead of its class name. Default off.</summary>
    public static bool TargetBarShowsNPCName { get { Refresh(); return _targetBarShowsNPCName; } }

    /// <summary>
    /// V4 NPCs save their held item whole (loaded rounds, quality, mods), not only its name.
    /// Default off.
    /// </summary>
    public static bool SaveHeldItem { get { Refresh(); return _saveHeldItem; } }

    private static void Refresh()
    {
        var now = Time.realtimeSinceStartup;
        if (now < _nextRefresh)
            return;
        _nextRefresh = now + RefreshSeconds;

        _skipTraderAreaCheck = Read("SkipTraderAreaCheck", true);
        _dropRootHitBox = Read("DropRootHitBox", true);
        _fixDuplicateSpawn = Read("FixDuplicateSpawn", true);
        _keepClassSpeedOnHire = Read("KeepClassSpeedOnHire", false);
        _useMeleeMaxRange = Read("UseMeleeMaxRange", false);
        _ignoreSleepingEnemies = Read("IgnoreSleepingEnemies", false);
        _targetBarShowsNPCName = Read("TargetBarShowsNPCName", false);
        _saveHeldItem = Read("SaveHeldItem", false);
    }

    private static bool Read(string name, bool fallback)
    {
        var value = Configuration.GetPropertyValue(FeatureClass, name);
        return string.IsNullOrEmpty(value) ? fallback : StringParsers.ParseBool(value);
    }
}
