# NPC Needs: migration guide for NPC Core

For Xyth. This lists what changes in `0-XNPCCore` and `1-XNPCVoiceControl` to take over NPC
Needs from this modlet, and to finish the parts SCore leaves to the NPC mod: complaints,
dismissal for neglect, and how an NPC reacts when it refuses a re-hire.

The file and line references are to the V3Mods tree as reviewed on 2026-11-29 (`953d338f4`).
Line numbers will drift; the method and element names won't.

**Needs SCore 3.4.35.936 or later.** Sections 8 and 9 list NPC Core code that SCore now makes
unnecessary (section 8 needs **3.4.35.1018**, section 9 needs **3.4.35.1041**). They can be cleaned
up on their own schedule, separate from the needs work.

---

## 1. What SCore now does (no work for you)

| Area | Behaviour |
|---|---|
| **Needs** | Hired NPCs (`Leader` cvar > 0) carry `npcFood` / `npcWater` (0-100) on the hidden buff `buffNPCNeeds`. Both decay with world time and start full on an NPC's first hire. |
| **Eating** | Any consumable an NPC uses goes into the needs (`$foodAmountAdd` / `$waterAmountAdd`). |
| **State buffs** | `buffNPCHungry`, `buffNPCThirsty` (at or below 30) and `buffNPCNeedsUnmet` (a need hit 0; cvar `npcNeedsUnmetSince` holds the world day). |
| **Dismissal** | Needs **pause**, they are not wiped. Food and water stay, `npcNeedsPausedAt` records the day. |
| **Re-hire** | Needs resume where they were, plus `RecoverPerDay` (100) per in-game day spent unhired. |
| **Re-hire cooldown** | For `RehireCooldownHours` after any dismissal, a paid hire is refused. The dialog's *Hire* response closes the conversation instead of opening the popup, shows "ask me again in N hours" with `ui_denied`, adds `buffNPCRehireRefused` to the NPC, and raises `NPCRehireCooldown.OnRehireRefused`. |
| **Crash fix** | `buffProcessConsumables` keeps `buffHealFood` / `buffHealWaterMax` for players only. NPCs have no `Stats.Food` / `Stats.Water`, and those buffs' `IsStatAtMax` check threw on them. |

The cooldown is not tied to needs. It also closes the salary loophole described in 3.2.

---

## 2. Moving this modlet into NPC Core

All of it can move as is. Keep every buff and cvar name: SCore's code refers to them.

| From (this modlet) | To (NPC Core) | Notes |
|---|---|---|
| `Config/blocks.xml` | `0-XNPCCore/Config/blocks.xml` | 8 `<set>` lines on `ConfigFeatureBlock`. `0-XNPCCore` sorts after `0-SCore`, so the target already exists. Set `Logging` back to `false`. |
| `Config/buffs.xml` | `0-XNPCCore/Config/buffs.xml` | `buffNPCNeeds`, the three state buffs, `buffNPCRehireRefused`. Append your effects to them there. |
| `Config/Localization.csv` | optional | Only the 0-Help Screens test guide uses it. Either drop it with `windows.xml`, or keep it as a player-facing page (it would need your column layout, see 3.5). |
| `Config/XUi_InGame/windows.xml` | optional | The help screen section. |

Then delete `Mods/SphereII NPC Needs`, so the buffs aren't defined twice.

Keep two things out of the move:

* **`buffOrderDismiss`:** don't make it remove `buffNPCNeeds` or the needs cvars. A dismissal has
  to reach SCore's pause (it runs within about 5 seconds of `Leader` going to 0). Wiping them first
  skips the pause and gives the NPC full needs again on re-hire, which is the loophole this fixed.
  Your existing `ClearStaleHires` append is fine.
* **SCore's `buffProcessConsumables` patch** stays in SCore. Don't copy it.

---

## 3. Required changes

### 3.1 Voice hire skips the dialog gate

`1-XNPCVoiceControl/NPCVoiceControl/Scripts/PhraseTriggerHandler.Movement.cs`, `Hire(...)` (~line 841).

The voice "hire" command opens `HireInformation` itself. That skips the `OpenDialogSDX` gate, so
the popup opens and the refusal only comes when the player confirms, while she has already said
"*opens hire menu*". Add a check next to the party-cap check:

```csharp
// The party cap (3.4.06): ...
if (SdcsParty.WouldOverflow(player, npc))
{
    return SdcsParty.Refuse(npc, player, "Hire");
}

// Recently dismissed (SCore re-hire cooldown): turn it down before the popup opens.
// TryRefuse shows the tooltip, adds buffNPCRehireRefused and raises OnRehireRefused.
if (NPCRehireCooldown.TryRefuse(npc, player))
{
    return dialogText ?? "*I only just left your service. Ask me again later.*";
}
```

If you add the `rehire.refused` say-line (4.1), that line can be the return value too.

### 3.2 Dismissal for neglect

`1-XNPCVoiceControl/NPCVoiceControl/Scripts/NPCChatComponent.Social.cs`, `CheckBillingReactor()`
(~line 775). This is the agreed design: the same path as an unpaid week.

The reactor already runs on the server only, which is where the needs are ticked. Add a branch
after `if (!HasLeader()) return;` and before `if (!hasContract) return;`, so it also covers a
hire with no contract:

```csharp
// SCore NPC Needs: food or water at 0 for 2 in-game days, and she leaves, like an unpaid week.
// GetUnmetDays is 0 while the needs are met, and while NPC Needs is off.
if (NPCNeeds.GetUnmetDays(_npcEntity) >= 2f)
{
    Log.Out($"[BILLING] {_npcName} needs unmet for 2 days - dismissing");
    const string lineId = "needs.dismiss";
    SayLineTexts.TryGetLineText(lineId, out string line);
    ShowNpcSubtitle(SubtitleManager.SayLineCaption(_npcEntity, lineId, line), 25f);
    _audioPlayer?.SpeakStreaming(line, false, () => { }, null, true);

    if (GameManager.Instance?.World?.GetEntity(_leaderEntityId) is EntityPlayer leaderPlayer)
    {
        EntityUtilities.ExecuteCMD(_entityId, "Dismiss", leaderPlayer);
        if (hasContract)
            EndContract("needs unmet");
    }
    return;
}
```

* `ExecuteCMD "Dismiss"` starts the re-hire cooldown. The needs pause on their own.
* Add `{ "needs.dismiss", "I can't work like this. I'm going to find food." }` (or your
  wording) to `SayLineTexts.Lines`, with its translations.
* `2f` can come from your modconfig `<Billing>` (a `NeedsGraceDays` next to `GraceDays`).
  `GetUnmetDays` is fractional, so 2 means 48 in-game hours.
* Why not `buffOrderDismiss` alone: the reactor's existing dismiss uses `ExecuteCMD`, which also
  clears `Persist`, the companion list and `hired_<id>`. Using the same call keeps both paths
  alike.

### 3.3 The salary contract and a returning NPC

No code change is required, but this is the gap the cooldown exists for.
`SeedContract()` (~line 680) starts a fresh contract at week 1 on any hire with no live contract,
and on a fresh contract it also zeroes `vcRelTrustMod`, `vcRelAffinityMod` and `vcRelScar`. A
dismissal ends the contract (`EndContract` removes `RetainerLeader` with the rest). So until now,
a dismiss and re-hire reset the weekly price and wiped a scar.

With the cooldown on, that takes a day instead of a moment. If you also want a scar to survive a
re-hire by the same player, keep a leader id that `EndContract` doesn't remove (for example
`RetainerLastLeader`, like `RetainerEarnings`). Then skip the trust/scar reset in `SeedContract`
when the new leader matches it.

---

## 4. Recommended: reactions

### 4.1 The refusal line

SCore fires the refusal; NPC Core decides how she says it. Choose either option:

* **C#**: subscribe once, where the say-line bridge is wired (`XNPCCoreBridge`):

  ```csharp
  NPCRehireCooldown.OnRehireRefused += (npc, player, hoursLeft) => SdcsSayLine.Say(npc, "rehire.refused");
  ```

  Add `{ "rehire.refused", "I only just left your service. Give it a day." }` to
  `SayLineTexts.Lines`. The event fires on the refusing player's machine, which is where
  `party.full` is said too.
* **XML**: append to `buffNPCRehireRefused` (2 s, `stack_type replace`, so every refusal
  fires `onSelfBuffStart`), for example a sound or an animator trigger.

### 4.2 A written refusal in the dialog (optional)

Without this, *Hire* still refuses. With it, the menu says so before the player picks it.
`0-XNPCCore/Config/dialogs.xml` has three Hire responses, in `GenericNPC` (~line 82),
`GenericNPCAnimal` (~343) and `SdcsNPC` (~435). For each one:

```xml
<response id="Hire" text="SdcsNPC_Hire" ref_text="I am interested in hiring you.">
    <requirement type="HiredSDX, SCore" requirementtype="Hide" value="not" />
    <requirement type="RehireCooldownSDX, SCore" requirementtype="Hide" value="not" />
    <action type="OpenDialogSDX, SCore" id="Hire" />
</response>
<response id="HireRefused" text="SdcsNPC_HireRefused" ref_text="Will you work for me again?">
    <requirement type="HiredSDX, SCore" requirementtype="Hide" value="not" />
    <requirement type="RehireCooldownSDX, SCore" requirementtype="Hide" />
    <action type="OpenDialogSDX, SCore" id="Hire" />
</response>
```

Add `HireRefused` to the matching statement's `response_entry` list. The `HireRefused` response
keeps `OpenDialogSDX` on purpose: choosing it gives the refusal (tooltip, buff, event, line)
without a separate statement. If you'd rather answer in the dialog, point it at a statement
such as "Not yet. Give it a day." instead.

### 4.3 Complaints

`buffNPCHungry` and `buffNPCThirsty` come on at or below 30 and go off above it.
`buffNPCNeedsUnmet` comes on at 0. Two ways to make her complain:

* **XML**: append an `onSelfBuffStart` effect to each. It fires once, at the moment she becomes
  hungry or thirsty.
* **C#**: in the same reactor as 3.2, say `needs.hungry` / `needs.thirsty` at most once per
  in-game day while the buff is on. Keep a day-stamp cvar, as `RetainerPromptDay` does.

Read `NPCNeeds.GetFood(npc)` / `GetWater(npc)` for the values and `NPCNeeds.HasNeeds(npc)` to
check she has needs.

---

## 5. Things to know, no change needed

* **Your heals add `buffProcessConsumables` to NPCs** (`buffs.xml`: `IsHealing`, `SdcsHealApply`;
  `utilityai.xml`: `HealSDX`). Health healing is unchanged: `medicalRegHealthAmount` still feeds
  `buffHealHealth`. Only the food and water heals are skipped for NPCs. If you've seen
  NullReferenceExceptions from `IsStatAtMax` after an NPC heal, that was the cause, and it's
  fixed.
* **Who gets a cooldown:** every `ExecuteCMD "Dismiss"`: your talk-menu dismiss, voice
  `MutateDismiss`, the billing auto-dismiss, the companion window. Also a `buffOrderDismiss` on
  its own, once the needs pause catches it. `FarmHere` doesn't start a cooldown. `RecallFarmer`,
  rescue and spawners hire directly and are never blocked.
* **The cooldown is per NPC, not per player.** For its duration nobody can hire her, not just
  the player who dismissed her. That blocks handing her to a friend and taking her back.
* **The order of the gates on the hire popup:** your `SdcsPartyHirePopupPatch` prefix runs on the
  confirm first, then `EntityUtilities.Hire` checks the cooldown. With 3.1 in place the voice path
  checks both before the popup opens.
* **Pack to bag:** Phase 2 (NPCs eating from their own stock) has to find food in whatever
  inventory you keep it in. We'll agree the slot when that work starts.
* **Residents:** `NPCNeeds.ShouldHaveNeeds(entity)` is the single test for who has needs. That's
  where unhired residents with a home bed would be added.

---

## 6. Reference

### Settings (`ConfigFeatureBlock`)

| Property | SCore default | This modlet | Meaning |
|---|---|---|---|
| `NPCNeeds/Enabled` | `false` | `true` | Master switch. Off resets every hired NPC's needs. |
| `NPCNeeds/Logging` | `false` | `true` | `SCore NPCNeeds:` lines in Player.log. |
| `NPCNeeds/FoodPerDay` | `50` | `50` | Loss per in-game day at sandbox Hunger 1. |
| `NPCNeeds/WaterPerDay` | `75` | `75` | Loss per in-game day at sandbox Thirst 1. |
| `NPCNeeds/HungryThreshold` | `30` | `30` | `buffNPCHungry` at or below. |
| `NPCNeeds/ThirstyThreshold` | `30` | `30` | `buffNPCThirsty` at or below. |
| `NPCNeeds/RecoverPerDay` | `100` | `100` | Food and water regained per unhired day, applied on re-hire. |
| `AdvancedNPCFeatures/RehireCooldownHours` | `0` (off) | `24` | Hours after a dismissal before a paid hire is accepted. |

### Buffs and cvars on the NPC

| Name | Kind | Meaning |
|---|---|---|
| `buffNPCNeeds` | buff | Carries the needs; runs `NPCNeedsTick, SCore`. Added and removed by SCore only. |
| `buffNPCHungry` / `buffNPCThirsty` | buff | At or below the threshold. No effects; yours to add. |
| `buffNPCNeedsUnmet` | buff | A need hit 0, until both are above their thresholds again. |
| `buffNPCRehireRefused` | buff | 2 s, added on each refused hire. |
| `npcFood` / `npcWater` | cvar | 0-100. Missing means 0 when `buffNPCNeeds` or `npcNeedsPausedAt` is present (saves drop cvars at 0). |
| `npcNeedsUnmetSince` | cvar | World day the unmet clock started. |
| `npcNeedsPausedAt` | cvar | World day a dismissal paused the needs. |
| `npcDismissedAt` | cvar | World day of the last dismissal (force-synced to clients). |

### C# (SCore, global namespace)

| Member | Use |
|---|---|
| `NPCNeeds.HasNeeds(npc)` / `IsPaused(npc)` | Has needs now / has paused needs. |
| `NPCNeeds.GetFood(npc)` / `GetWater(npc)` | Current values. |
| `NPCNeeds.GetUnmetDays(npc)` | In-game days on the unmet clock; 0 while met. Server side. |
| `NPCNeeds.ShouldHaveNeeds(npc)` | Who has needs; the place to add residents. |
| `NPCRehireCooldown.HoursLeft(npc)` | Hours left on the cooldown; 0 if she can be hired. |
| `NPCRehireCooldown.TryRefuse(npc, player)` | Refuses if cooling down: tooltip, buff, event, log. Returns whether it refused. |
| `NPCRehireCooldown.OnRehireRefused` | `Action<EntityAlive, EntityPlayer, float>`, raised on the refusing player's machine. |

### Dialog

| Type | Use |
|---|---|
| `RehireCooldownSDX, SCore` (requirement) | True while cooling down; `value="not"` inverts it. |
| `OpenDialogSDX, SCore` (action) | Now refuses instead of opening the popup while cooling down. |

---

## 7. Test after migrating

Console (F1). `npcneeds <id>` shows the needs, paused needs and the cooldown.

1. Hire, then `npcneeds <id> food 0`. Within 5 seconds it shows unmet.
2. `settime` forward 2 days with her loaded. The 3.2 branch dismisses her with `needs.dismiss`.
3. Talk to her and choose *Hire*: the conversation closes, the tooltip shows, she says
   `rehire.refused` (4.1). With 4.2 the menu shows *HireRefused* instead.
4. Say "hire" by voice: refused before any popup opens (3.1).
5. `npcneeds <id> rehire`, then hire her. She comes back hungry, not full.
6. Check Player.log for `NPCRehireCooldown: ... refused a hire` lines, and that there are no
   exceptions.

---

## 8. SCore fixes: NPC Core code you can delete (SCore 3.4.35.1018)

Several NPC Core patches exist only because SCore had a bug and SCore couldn't be edited. These
are now fixed in SCore itself. NPC Core always loads with 0-SCore, so each patch below can go
once NPC Core requires 3.4.35.1018 or later.

Most of them are **safe to leave in place for a while**: the SCore fix and the patch agree, so
having both changes nothing. The exception is **8.6, the loot bag**: with both, a bandit drops two
bags. Remove that one in the same release that raises the SCore minimum.

### 8.1 `SdcsDeadSpawnPatch`: delete

*SCore fix (`EntityAliveSDXV4.cs`, `EntityAliveSDXV4.Lifecycle.cs`):* `PostInit` now marks
itself in progress. A `SetDead` that arrives before the components exist (a client sent an
already-dead NPC, killed inside `base.PostInit`) is recorded and replayed once `PostInit`
finishes, even if it threw. `SetDead`, `OnEntityUnload` and the `OnUpdateLive` component loop
also tolerate missing components.

*Delete:* `Harmony/SdcsDeadSpawnPatch.cs` (both patch classes and `SdcsDeadSpawnDriver`),
`Core/Pure/DeadSpawnTracker.cs`, and their tests. Keep the `[SDCS-BAG]` HarvestManager work that
rides the same `SetDead` prefix: move it to its own small prefix, or to `SetDead` handling in
your controller. It is behaviour of yours, not the crash fix.

### 8.2 `SdcsDialogLeaderCachePatch`: delete

*SCore fix (`EntityUtilities.cs`):* `GetLeaderOrOwner` now trusts a cached leader only while
the NPC's `Leader` or `Owner` cvar still names it, and drops the entry otherwise. That covers
every machine and every dismissal path, including `buffOrderDismiss` alone and other clients.
`ExecuteCMD "Dismiss"` also evicts the entry directly.

*Delete:* `Harmony/SdcsDialogLeaderCachePatch.cs`. Your notes about LeaderCache going stale
after a dismissal (the `SdcsNpcRelation` header, DEBTS D13) no longer apply. D13, both hires
vanishing from the party UI, is worth a retest.

### 8.3 `SdcsCvarTextSavePatch` and `SdcsCvarIoPatches`: delete

*SCore fix (`EntitySyncUtils.GetNPCItemValue`):* pickup cvars are written with
`ToString("R", CultureInfo.InvariantCulture)`, the same as your `CvarTextRules.Format`. That
also fixes locales that write a comma decimal, which the restore's parse dropped.

*Delete:* `Harmony/SdcsCvarTextSavePatch.cs`, `Core/Pure/CvarTextRules.cs`, and the
diagnostics-only `Harmony/SdcsCvarIoPatches.cs` (plus the `[SDCS-CVARIO]` line in
`MinEventActionSdcsApplyLook` if you no longer want it).

### 8.4 `SdcsPhysicsHeightGuardPatch`: probably delete

*SCore fix:* the four stun `SetHeight` calls (SDX, V4, bandit, and the sleeper crouch patch) now
check `physicsCapsuleCollider != null`.

*Delete:* `Harmony/SdcsPhysicsHeightGuardPatch.cs`, **if** SCore's stun code was the only
caller you saw throwing. Your guard sits on `Entity.PhysicsSetHeight` itself, so it also covers
base-game callers. If any of those turned up in the field, keep it.

### 8.5 `SdcsTraderPackTitlePatch`: delete

*SCore fix (`EntityUtilities.OpenContainer`):* the window title is `Localization.Get` of the
loot list name, so `traderNPC` shows as "Backpack" in every language. SCore's own
Localization.csv already has the row.

*Delete:* `Harmony/SdcsTraderPackTitlePatch.cs`.

### 8.6 `SdcsLootBagPatch`: replace with an event (remove in the same release)

*SCore fix (`EntityAliveSDXV4.Lifecycle.cs`):* after the loot container drop, V4
`dropItemOnDeath` now drops the class's own bag (`LootDropEntityClass`) the game's way:
killer-adjusted `LootDropProb` × `LootContainer.LootBagChance`, none with `NoLoot`, and only
for a class that names a bag. It then raises:

```csharp
public static event Action<EntityAliveSDXV4, EntityLootContainer> OnDeathLootBagDropped;
```

on the authority, with the bag it dropped. SCore captures it from `World.EntityLoadedDelegates`
the same way your `BeginBagCapture` does. The bag is null if it could not be found.

*Replace:* delete `Harmony/SdcsLootBagPatch.cs` and `Core/Pure/LootBagRules.cs`, and subscribe
once at mod init:

```csharp
EntityAliveSDXV4.OnDeathLootBagDropped += (npc, bag) =>
{
    if (EntityClass.list.TryGetValue(npc.entityClass, out var ec))
        SdcsBanditLoot.OnBagDropped(npc, ec, bag);
};
```

`SdcsBanditLoot.BeginBagCapture` / `EndBagCapture` can go too, if nothing else uses them.

### 8.7 `SdcsRemoteUpdateWeaponPatch`: optional; `SdcsClientWritePatches`: delete

*SCore fix (`EntityAliveSDXV4.Weapons.cs`, `NetPackageWeaponSwap.cs`):*
* A client copy no longer falls back to the default weapon when it can't find the item. It
  can't see the server's bag, so it shows what it was told.
* A client copy no longer writes `CurrentWeaponID`, which used to round-trip and overwrite the
  server's value.
* The server now relays the weapon it **actually holds** after the swap, to every client
  including the requester, instead of echoing the requested name. A refused swap is corrected
  everywhere.

*Delete:* `Harmony/SdcsClientWritePatches.cs`. It was log-only, there to prove no client write
was left.

*Optional:* `Harmony/SdcsRemoteUpdateWeaponPatch.cs` (and
`HeldSyncRules.ShouldSkipClientUpdateWeapon`). The corruption it blocked is gone. Keep it if
your 0.5 s held-weapon sync (T2) should stay the only writer of an SDCS client's hand.
Otherwise SCore's client update now shows the right weapon.

### 8.8 `SdcsGatherKeepPlacePatch`: trim to the downed check

*Already in SCore:* both `EntityAliveSDX.CanTeleportToPlayer` and
`EntityAliveSDXV4.CanTeleportToPlayer` refuse Stay, Guard and Patrol, and Wander only when the
`CurrentOrder` cvar is really set, which is exactly your `GatherRules.KeepsHerPlace`.

*Trim:* keep the `SdcsDowned.IsDowned` refusal in both postfixes and the `TeleportNow` prefix.
Drop the order check and `GatherRules.KeepsHerPlace`.

### 8.9 Already upstream from DEBTS D10a

These items from your D10a list are in SCore: `NpcEatActionNullUI`, `FindWeapon` searching the
bag and bare hand, `MinEventActionConsumeItemByTagSDX`, `EntityUtilities.DecItemFromAnyStore`
and `ItemActionRangedHarvestAmmo`. If you still build or ship a patched SCore copy for any of
them, it can go.

**Not in SCore:** D10a #6, the hired-only gate on the starting-equipment refill. SCore's
`EntityAliveStartingEquipment` still refills every NPC's toolbelt to full stacks on `PostInit`.
If your supply loop depends on the gate, keep your copy, and tell us whether it should become
an SCore setting.

### 8.10 Not moved yet

| Your code | Why it stays for now |
|---|---|
| `SdcsPickupGuardPatch`, `SdcsPickupPackPatch` | On a dedicated server the pickup item is built on the picking client, which can't see the server's pack. That loses the pack for every NPC mod, not only yours. The real fix is for the server to build the item, a redesign of SCore's collect flow. Your "no pickup while the pack holds anything" rule is also a design choice: SCore deliberately carries the pack into the item. Planned with the Tier 2 work. |
| `SdcsHitBoxOffPatch`, `SdcsTraderAreaScanOffPatch`, `SdcsHirePacePatch`, `SdcsMagWritePatch`, the `InWeaponRange` / `EnemyNotNear` replacements, `NetPackageSdcsName`, `SdcsTargetBarNamePatch`, `DupSpawnPatches` | Now in SCore behind settings: see section 9. |
| `SdcsParty` and its gates, `SdcsNpcRelation` / `NpcRelation` | Features to move into SCore together with you (Tier 3), since both of your mods change with them. |

### Retest after cleaning up

1. Dedicated server: a client joins while a V4 NPC lies dead nearby. No exception, and the
   corpse behaves normally.
2. Dismiss a hire, then talk to her at once, on the host and on a second client. Both show the
   hire rows.
3. Pick up an NPC with a large hash cvar (an armor set) and place her back. Same outfit.
4. Stun a hired pet. No `PhysicsSetHeight` exception.
5. Open her pack. The title is "Backpack".
6. Kill a bandit whose class names a bag, several times. One bag at most each time, with her
   weapon in it when your drop chance hits.
7. Dedicated server: hand her a weapon through the pack and swap to it from a client. Every
   client shows it, and `CurrentWeaponID` on the server stays right.

---

## 9. SCore settings: more NPC Core code you can delete (SCore 3.4.35.1041)

These fixes change behaviour for every SCore NPC, so each one has a switch in
`ConfigFeatureBlock / AdvancedNPCFeatures` (code: `Scripts/Entities/NPCFixSettings.cs`). A
missing property takes the default, so older configs keep working.

**One difference from your patches matters throughout:** yours were gated to your own NPCs (the
`AvatarSdcsNpcController` check). SCore's apply to **every SCore NPC** with the switch on, which in
your pack includes the legacy NPCMod classes.

### What to set in NPC Core's blocks.xml

To keep your current behaviour once your patches are gone:

```xml
<set xpath="/blocks/block[@name='ConfigFeatureBlock']/property[@class='AdvancedNPCFeatures']/property[@name='KeepClassSpeedOnHire']/@value">true</set>
<set xpath="/blocks/block[@name='ConfigFeatureBlock']/property[@class='AdvancedNPCFeatures']/property[@name='UseMeleeMaxRange']/@value">true</set>
<set xpath="/blocks/block[@name='ConfigFeatureBlock']/property[@class='AdvancedNPCFeatures']/property[@name='IgnoreSleepingEnemies']/@value">true</set>
<set xpath="/blocks/block[@name='ConfigFeatureBlock']/property[@class='AdvancedNPCFeatures']/property[@name='TargetBarShowsNPCName']/@value">true</set>
```

`SkipTraderAreaCheck`, `DropRootHitBox` and `FixDuplicateSpawn` are on by default. Leave
`SaveHeldItem` off while your magazine table is in use (see 9.8).

Every item below is safe to have twice (yours and SCore's), except 9.8, which you must not turn
on alongside your own.

### 9.1 `SdcsTraderAreaScanOffPatch`: delete (`SkipTraderAreaCheck`, default on)

The same fix: the trader-area block's timer (`updateTime`) is parked, except for an NPC whose
`TraderInfo.UseOpenHours` is set. It runs from `NPCTraderTickFixes.BeforeTraderTick`, called in
`EntityAliveSDX` and `EntityAliveSDXV4` `OnUpdateLive` just before `base.OnUpdateLive`.

*Delete:* `Harmony/SdcsTraderAreaScanOffPatch.cs`, `TraderAreaRules`, the `<TraderAreaScanOff>`
setting in Settings.xml, and its line in `Core/SdcsEntityForget.cs`.

### 9.2 `SdcsHitBoxOffPatch`: delete (`DropRootHitBox`, default on)

The same fix and the same safety rule: the box is disabled and the reference dropped once,
only after an enabled `E_BP_` body-part collider shows up (up to 5 checks, 2 s apart, otherwise
the box is kept). Whichever runs first drops it; the other then finds nothing.

*Delete:* `Harmony/SdcsHitBoxOffPatch.cs`, `HitBoxFixRules`, the `<HitBoxFix>` setting in
Settings.xml, and its line in `Core/SdcsEntityForget.cs`.

### 9.3 `DupSpawnPatches`: delete (`FixDuplicateSpawn`, default on)

Ported as is (`Harmony/ErrorHandling/DuplicateSpawnGuard.cs`): client only, never players, never
the same object, `Entities.dict.TryGetValue` and never `GetEntity`, eviction through
`World.RemoveEntity(id, Unloaded)`, and the original always runs. The log line is now
`[0-SCore] Duplicate spawn of <class> (<id>): replaced the stale copy at <pos>.`, so update any
grep for `[DupSpawn]`.

*Delete:* `Harmony/DupSpawnPatches.cs`, `DupSpawnRules` and its tests.

### 9.4 `NetPackageSdcsName`: replace with SCore's sync data (no setting)

V4 sync data now carries the NPC's first name (`_strMyName`) after the display name, and the
client sets `FirstName` from it. When the pickup restore sets a name on the server, it sends the
sync data on. The network format changed, so there is no setting: the client and server must
run the same SCore, as they already must.

*Replace:* the send in `SdcsReplacePatches` (~line 181) is no longer needed for restored names.
For a name you set yourself after the spawn (a custom character), call `npc.SendSyncData()` on
the server instead of sending `NetPackageSdcsName`. Then delete `NetPackageSdcsName.cs` and
`ReplaceSyncRules.NameSendable` if nothing else uses them.

### 9.5 `SdcsHirePacePatch`: delete, and set `KeepClassSpeedOnHire` true

With the switch on, `SetLeader` and the FollowMe, SetPatrol and RecallFarmer orders no longer
copy the player's `moveSpeed` / `moveSpeedAggro`, so the class speed stays. Yours restored the
class pace after the copy, and only for SDCS models. SCore's skips the copy for every SCore NPC,
legacy ones included.

*Delete:* `Harmony/SdcsHirePacePatch.cs`, `SdcsPaceRules.RestoreClassPace`, and the
`SdcsHirePaceRestore` line in `Core/SdcsEntityForget.cs`. The `[SDCS-RESTORE] class pace
restored` proof line goes with it.

### 9.6 `UAIConsiderationSdcsInWeaponRange` / `SdcsNotInWeaponRange`: replace, and set `UseMeleeMaxRange` true

With the switch on, SCore's `InWeaponRange`, `NotInWeaponRange` and the V4 pair read a melee
action's reach through `NPCMeleeReach.Get`:
* `EffectManager.GetValue(MaxRange, held item, RangeDefault, holder)` for an `ItemActionDynamic`;
* its own `Range` for an old-style `ItemActionMelee`;
* cached per NPC, refreshed on a weapon change or every 2 s.

That is your `SdcsMeleeRange.ReadMaxRange`. Ranged actions score exactly as before.

*Replace:* point your utilityai.xml back at `InWeaponRange, SCore` / `NotInWeaponRange, SCore`
(or the V4 names) and delete the two consideration classes. **Keep `SdcsMeleeRange`**: your swing
gate, unreachable watch, weapon swap and aim point read it too. One difference: SCore's fallback
with no reach is 1.5 m, not your `SdcsMeleeReachFallback`.

### 9.7 `UAIConsiderationSdcsEnemyNotNear`: optional

With `IgnoreSleepingEnemies` on, or `ignore_sleepers="true"` on the consideration itself,
SCore's `EnemyNotNear` and `EnemyNotNearV4` skip enemies that are still asleep. That is the
first of your two rules. Your second rule, that a wild survivor is blocked only by an enemy
`WildThreatRules` says she would fight, is not in SCore.

*Option:* use `EnemyNotNear, SCore` with `ignore_sleepers="true"` wherever the wild rule doesn't
matter (hired-only actions), and keep yours where it does. The public scans gained overloads,
`SCoreUtils.IsEnemyNearby(self, distance, ignoreSleepers)` and
`VisionUtils.IsEnemyNearby(self, distance, ignoreSleepers)`. The old signatures are unchanged.

### 9.8 `SdcsMagWritePatch`: keep for now (`SaveHeldItem`, default off)

With `SaveHeldItem` on, V4 `Write` adds a save component (id 7) holding the held item whole:
loaded rounds, quality and mods. After `PostInit` equips the weapon by name, the hand gets that
item back if the type matches. Older SCore builds skip the component.

**Don't turn it on while `SdcsMagWritePatch` and your magazine table are active.** Both would
put the rounds back, and the NPC would get the magazine twice, the free-ammo case your finalizer
guards against. SCore also doesn't rebuild a launcher's loaded projectiles the way
`SdcsLauncherBuildProjectiles` does. Your table also covers weapons that aren't in the hand, which
SCore's doesn't.

So: keep yours, leave `SaveHeldItem` off, and revisit if you ever retire the table.

### 9.9 `SdcsTargetBarNamePatch`: delete, and set `TargetBarShowsNPCName` true

The same rule: not for a boss group or a player, and only when the NPC's name isn't empty and
isn't its class name. It lives as a second postfix in SCore's `Harmony/UI/TargetBar.cs`.

*Delete:* `Harmony/SdcsTargetBarNamePatch.cs` and `TargetBarNameRules`.

### Retest after this cleanup

1. Two hires of one class near a trader for a few minutes: both stay. A real trader still opens
   its compound and greets you.
2. Hit a survivor with melee and a gun. Blood lands on the body, and E works at normal range.
3. Dedicated server, two players: drive with a hire aboard in and out of the other player's
   range several times. No frozen copies, and a `Duplicate spawn` warning if one was caught.
4. Pick up and place back a named NPC on a dedicated server. A second client shows the right
   name, and a pickup from that client keeps it.
5. Hire a survivor whose class walks faster than 1.0. She keeps her pace following you.
6. Give a hire a spear and a knife in turn. She closes to each weapon's real reach before
   swinging, and doesn't swing at the air.
7. A wild survivor next to a sleeping zombie keeps doing her normal actions.
8. Target a survivor. The health bar shows her name.
