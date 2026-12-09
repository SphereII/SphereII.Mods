# NPC Needs

Hunger and thirst for hired NPCs. SCore holds the code; the buffs and the
`Enabled` switch ship in the **SphereII NPC Needs** modlet (`Mods/SphereII NPC Needs`), which
also documents the design, the signals for NPC mods, and how to test.

Without that modlet the feature stays off (`NPCNeeds/Enabled` defaults to `false`). If it is
switched on without the modlet, SCore logs one warning that `buffNPCNeeds` is missing and does
nothing else.

| Setting (`ConfigFeatureBlock` / `NPCNeeds`) | Default | Meaning |
|---|---|---|
| `Enabled` | `false` | Master switch. Switching it off resets every NPC's needs at its next check. |
| `Logging` | `false` | Logs needs starting, pausing, resuming, resetting, digesting and going unmet. |
| `RecoverPerDay` | `100` | Food and water regained per in-game day while unhired (dismissed), applied on the next hire. |
| `FoodPerDay` / `WaterPerDay` | `50` / `75` | Loss per in-game day, at sandbox Hunger / Thirst multiplier 1. |
| `HungryThreshold` / `ThirstyThreshold` | `30` / `30` | At or below these, `buffNPCHungry` / `buffNPCThirsty` are on. |

Dismissal pauses the needs rather than wiping them: `npcNeedsPausedAt` records the day, food and
water stay, and the next hire resumes them plus `RecoverPerDay` per day away. A dismiss and instant
re-hire is therefore no refill.

Related, but SCore-wide: `AdvancedNPCFeatures/RehireCooldownHours` (default `0`, off; the modlet
sets 24) makes an NPC refuse a paid hire (`EntityUtilities.Hire`) for that many in-game hours after
a dismissal. `Scripts/NPCRehireCooldown.cs`; the dismissal is recorded from `ExecuteCMD "Dismiss"`
and from the needs pause, in the force-synced cvar `npcDismissedAt`.

## What lives in SCore

| File | Role |
|---|---|
| `Scripts/NPCNeeds.cs` | State, decay, digest, pause and resume, reset, `GetUnmetDays`. `ShouldHaveNeeds` is the one test for who has needs. |
| `Scripts/MinEventActionNPCNeedsTick.cs` | `NPCNeedsTick, SCore`, run by `buffNPCNeeds`. |
| `Scripts/MinEventActionNPCNeedsDigest.cs` | `NPCNeedsDigest, SCore`, run by `buffProcessConsumables` for non-players. |
| `Scripts/ConsoleCmdNPCNeeds.cs` | The `npcneeds` console command. |
| `Scripts/NPCRehireCooldown.cs` | The re-hire cooldown, checked in `EntityUtilities.Hire`. |
| `Harmony/IsStatAtMaxNullStatGuard.cs` | Fails `IsStatAtMax` when the stat does not exist, instead of throwing. |
| `Config/buffs.xml` (SCore) | Keeps `buffHealFood` / `buffHealWaterMax` for players; sends NPCs to the digest. |

Hooks: `EntityUtilities.SetLeader` starts needs on hire, and `NPCNeeds.PeriodicCheck` in the
`OnUpdateLive` of `EntityAliveSDX`, `EntityAliveSDXV4` and `EntityNPCBandit` catches NPCs hired
before the feature was on.

### Why cvars

Only `EntityPlayer` creates `PlayerEntityStats`. Every other `EntityAlive` gets the base
`EntityStats`, whose `Food` and `Water` are null, and which ticks and saves Health only. The
vanilla requirement `IsStatAtMax` reads those stats without a null check, so a food heal buff
on an NPC threw on every update. A save also drops cvars whose value is 0, so a missing
`npcFood` on an NPC that has `buffNPCNeeds` means empty; needs are seeded to full only when that
buff is first added.
