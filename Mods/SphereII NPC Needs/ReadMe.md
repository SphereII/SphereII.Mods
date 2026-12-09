# SphereII NPC Needs

Hired NPCs get hungry and thirsty, and recover by eating and drinking. This modlet switches on
SCore's NPC Needs feature and holds everything NPC-facing: the buffs, the settings (including a
re-hire cooldown), and a help-screen testing guide.

**Requires 0-SCore** (version 3.4.35 or later). XML only, no DLL, so it works with EAC as far as
this modlet goes. Install on the server for dedicated games; clients need it too for the help
screen and localization.

This is the first slice of the NPC "Maslow" plan: needs are tracked and reported, but NPCs do not
yet look for food themselves. That comes next (Phase 2: eat and drink from their own pack;
Phase 3: restock from owned containers inside the leader's land claim).

## What it does

| | |
|---|---|
| **Who** | Hired NPCs only: any NPC with a `Leader` cvar above 0, in any SCore NPC class. Unhired NPCs have no needs. |
| **State** | cvars `npcFood` and `npcWater`, 0-100, carried by the hidden buff `buffNPCNeeds`. Both start full on an NPC's first hire. |
| **Decay** | By in-game time: food empties in 2 days, water in about 1.3, scaled by the sandbox Hunger / Thirst multipliers. No decay while the NPC is unloaded. |
| **Eating** | Any consumable, vanilla or modded. What it gives a player (`$foodAmountAdd` / `$waterAmountAdd`), it gives the NPC, all at once. |
| **Hungry / thirsty** | `buffNPCHungry` / `buffNPCThirsty` at or below 30. |
| **Unmet** | `buffNPCNeedsUnmet` and cvar `npcNeedsUnmetSince` (world day) from when either need hits 0, until both are back above 30. |
| **Dismissal** | Within about 5 seconds the needs pause: the state buffs and the unmet clock go, food and water stay, and `npcNeedsPausedAt` records the day. An unhired NPC has no needs and no decay. |
| **Re-hire** | The needs resume where they were, plus `RecoverPerDay` (100) for each day spent unhired. A quick dismiss and re-hire is no refill; a day off is. |
| **Re-hire cooldown** | For `RehireCooldownHours` (24 here) after a dismissal, the NPC turns a hire down. Choosing *Hire* in its dialog ends the conversation instead of opening the hire popup, shows "ask me again in N hours" with the denied sound, and adds `buffNPCRehireRefused` to the NPC. This one is SCore-wide, not needs-only: it also stops a dismiss and re-hire resetting an NPC mod's salary contract or trust. |

## Files

| File | Contents |
|---|---|
| `Config/blocks.xml` | Turns `NPCNeeds/Enabled` on and the re-hire cooldown to 24 hours; the other settings at their SCore defaults, ready to tune. |
| `Config/buffs.xml` | `buffNPCNeeds`, the three state buffs, and `buffNPCRehireRefused`. No `buffOrderDismiss` patch: SCore pauses the needs itself, and wiping them on dismissal would undo that. |
| `Config/XUi_InGame/windows.xml` | The *NPC Needs* section for 0-Help Screens (ESC > Help), only if that modlet is installed. |
| `Config/Localization.csv` | The help text: overview, step-by-step test, commands, and the signals for NPC mods. |

SCore owns the code (`0-SCore/Features/NPCNeeds`) and one patch that stays there whether or not
this modlet is installed: `buffProcessConsumables` keeps `buffHealFood` / `buffHealWaterMax` for
players only and sends NPCs to the digest. Those two heal buffs read `Stats.Food` /
`Stats.Water`, which NPCs do not have, so before this an NPC eating vanilla food threw a
NullReferenceException on every buff update. The re-hire refusal text (`npcRehireCooldown`) is in
SCore's Localization.csv.

## Settings

In `Config/blocks.xml`:

| Setting | Default | Meaning |
|---|---|---|
| `Enabled` | `true` here (`false` in SCore) | Master switch. Off resets every hired NPC's needs at its next check. |
| `Logging` | `true` here, for testing (`false` in SCore) | Writes needs starting, pausing, resuming, resetting, digesting and going unmet to Player.log. Turn off for release. |
| `FoodPerDay` / `WaterPerDay` | `50` / `75` | Loss per in-game day at sandbox multiplier 1. |
| `HungryThreshold` / `ThirstyThreshold` | `30` / `30` | Where hungry / thirsty start, and the level both must pass to clear unmet. |
| `RecoverPerDay` | `100` | Food and water regained per in-game day while unhired, applied on the next hire. |
| `AdvancedNPCFeatures/RehireCooldownHours` | `24` here (`0`, off, in SCore) | In-game hours after a dismissal before the NPC takes a paid hire again (hire popup, `Hire` command). Rescue, RecallFarmer and spawners are not blocked. |

**Testing only:** the end of `Config/blocks.xml` also turns on four of SCore's opt-in NPC fixes:
`KeepClassSpeedOnHire`, `UseMeleeMaxRange`, `IgnoreSleepingEnemies` and `TargetBarShowsNPCName`.
`SaveHeldItem` is set off, because NPC Core 3.4.06 saves the held magazine itself and both together
restore the ammo twice. They have nothing to do with needs. Remove that block before release, or move
the ones wanted into NPC Core (MIGRATION.md section 9).

## Testing

ESC > Help > **NPC Needs** > *Testing* has the step-by-step walkthrough. In short:

```
npcneeds                          list NPCs with needs, or paused needs
npcneeds <id>                     show one
npcneeds <id> food|water <0-100>  set a need
npcneeds <id> eat foodCanChili    apply an item's effects (item not taken)
npcneeds <id> start | reset
npcneeds <id> rehire              end the re-hire cooldown now
```

The checks that matter most: `eat` raises food with no NullReferenceException in Player.log,
food 0 survives a save and reload (the game does not save cvars at 0), dismissal pauses the
needs and blocks a re-hire, and a re-hire resumes them recovered, not full.

## For NPC Core (review notes for Xyth)

Agreed split: SCore tracks and reports, NPC Core decides what neglect means.
**[MIGRATION.md](MIGRATION.md)** has the step-by-step changes for NPC Core and the voice mod, with
code. The points below are the summary.

* **Complaints:** react to `buffNPCHungry` / `buffNPCThirsty` (phrase triggers, idle chatter).
  The buffs have no effects; append effect_groups here or in NPC Core, or check them with
  `SelfHasBuff`.
* **Dismissal after 2 days:** in the same path as unpaid salary, check
  `NPCNeeds.GetUnmetDays(entity) >= 2` (or read `npcNeedsUnmetSince` against the world day),
  then add `buffOrderDismiss`. The needs pause with it, and as an unhired NPC it has none. The
  cooldown then stops an instant re-hire, and the needs come back recovered only for the time off.
* **Re-hire cooldown:** `NPCRehireCooldown` in SCore. It records the dismissal from
  `ExecuteCMD "Dismiss"`, and from the needs pause for paths that only add `buffOrderDismiss`.
  It covers the salary contract too, which today restarts at week 1, with trust and scar wiped,
  on a fresh hire. The refusal happens in two places: the `OpenDialogSDX` action (the dialog's
  *Hire* response, before the popup opens) and `EntityUtilities.Hire` (the popup, the `Hire`
  command). Ways to react to it:
  * `buffNPCRehireRefused` on the NPC: append a voice line, emote or sound to its `onSelfBuffStart`.
  * `NPCRehireCooldown.OnRehireRefused` (npc, player, hours left), a C# event on the player's
    machine, for the voice mod.
  * The dialog requirement `RehireCooldownSDX, SCore` is true while the NPC is cooling down (or
    with `value="not"`, while it is not). Use it to swap the *Hire* response for a refusal line in
    NPC Core's dialogs.xml. It's optional: without it the *Hire* response still refuses.
  * `NPCRehireCooldown.HoursLeft(entity)` for anything else.
* **Residents later:** who has needs is decided in one place, `NPCNeeds.ShouldHaveNeeds` in
  SCore. Unhired residents with a home bed and a POI-bounded range plug in there.
* **Once reviewed,** this modlet's XML can move into NPC Core as is. Keep the buff names: SCore's
  code refers to them.

Known limits in this build: removing a cvar on the server does not sync to clients, so a client
UI may show a stale value after a pause until the next full sync. If anything strips
`buffNPCNeeds` from a still-hired NPC, the needs restart full. With the feature switched off,
paused needs stay on unhired NPCs until `npcneeds <id> reset`; they are inert.
