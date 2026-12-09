using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Inspect and drive NPC needs for testing. Runs on the server, where needs are ticked.
/// </summary>
public class ConsoleCmdNPCNeeds : ConsoleCmdAbstract
{
    public override string[] getCommands() => new[] { "npcneeds" };

    public override string getDescription() => "SCore: Shows or sets NPC hunger and thirst.";

    public override string getHelp() =>
        "npcneeds                         - list loaded NPCs that have, or qualify for, needs\n" +
        "npcneeds <id>                    - show one NPC\n" +
        "npcneeds <id> food|water <0-100> - set a need\n" +
        "npcneeds <id> eat <itemName>     - fire the item's eat effects on the NPC (item is not taken)\n" +
        "npcneeds <id> start              - start needs now if the NPC qualifies\n" +
        "npcneeds <id> reset              - clear all needs state from the NPC, paused needs included\n" +
        "npcneeds <id> rehire             - end the NPC's re-hire cooldown now";

    public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
    {
        var world = GameManager.Instance.World;
        if (world == null)
            return;

        if (_params.Count == 0)
        {
            Output($"NPCNeeds enabled: {NPCNeeds.IsEnabled()}");
            var count = 0;
            foreach (var e in world.Entities.list)
            {
                if (e is not EntityAlive alive || alive is EntityPlayer || alive.IsDead())
                    continue;
                if (!NPCNeeds.HasNeeds(alive) && !NPCNeeds.ShouldHaveNeeds(alive) && !NPCNeeds.IsPaused(alive))
                    continue;
                Output(Describe(alive));
                count++;
            }
            if (count == 0)
                Output("No loaded NPC has, or qualifies for, needs.");
            return;
        }

        if (!int.TryParse(_params[0], out var entityId) || world.GetEntity(entityId) is not EntityAlive entity || entity is EntityPlayer)
        {
            Output($"No NPC with id {_params[0]}.");
            return;
        }

        if (_params.Count == 1)
        {
            Output(Describe(entity));
            return;
        }

        switch (_params[1].ToLower())
        {
            case "food":
            case "water":
                if (_params.Count < 3)
                    break;
                if (!NPCNeeds.HasNeeds(entity))
                {
                    Output("That NPC has no needs. Try 'start' first.");
                    return;
                }
                var cvar = _params[1].ToLower() == "food" ? NPCNeeds.FoodCVar : NPCNeeds.WaterCVar;
                NPCNeeds.SetNeed(entity, cvar, StringParsers.ParseFloat(_params[2]));
                Output(Describe(entity));
                return;

            case "eat":
                if (_params.Count < 3)
                    break;
                var item = ItemClass.GetItem(_params[2]);
                if (item == null || item.IsEmpty())
                {
                    Output($"No item named {_params[2]}.");
                    return;
                }
                // Same events ItemActionEat fires on the eater; the buffProcessConsumables they add
                // then digests into the needs.
                entity.MinEventContext.ItemValue = item;
                item.FireEvent(MinEventTypes.onSelfPrimaryActionEnd, entity.MinEventContext);
                Output($"Fired {item.ItemClass.GetItemName()} eat effects. Needs update when buffProcessConsumables starts.");
                return;

            case "start":
                NPCNeeds.EnsureState(entity);
                Output(NPCNeeds.HasNeeds(entity) ? Describe(entity) : "NPC does not qualify (feature off, or not hired).");
                return;

            case "reset":
                NPCNeeds.Reset(entity);
                Output(Describe(entity));
                return;

            case "rehire":
                NPCRehireCooldown.Clear(entity);
                Output(Describe(entity));
                return;
        }

        Output(getHelp());
    }

    private static string Describe(EntityAlive e)
    {
        var cooldown = NPCRehireCooldown.HoursLeft(e);
        var rehire = cooldown > 0f ? $" [no re-hire for {cooldown:0.0} h]" : "";

        if (NPCNeeds.IsPaused(e) && !NPCNeeds.HasNeeds(e))
        {
            var days = NPCNeeds.GetPausedDays(e);
            var regain = NPCNeeds.RecoverPerDay * days;
            return $"{e.entityId} {e.EntityName}: paused {days:0.00} days at food {NPCNeeds.GetFood(e):0.0}, water {NPCNeeds.GetWater(e):0.0}" +
                   $" (on hire: food {Mathf.Min(NPCNeeds.MaxValue, NPCNeeds.GetFood(e) + regain):0.0}, water {Mathf.Min(NPCNeeds.MaxValue, NPCNeeds.GetWater(e) + regain):0.0}){rehire}";
        }

        if (!NPCNeeds.HasNeeds(e))
            return $"{e.entityId} {e.EntityName}: no needs (qualifies: {NPCNeeds.ShouldHaveNeeds(e)}){rehire}";

        var states = new List<string>();
        if (e.Buffs.HasBuff(NPCNeeds.HungryBuff)) states.Add("hungry");
        if (e.Buffs.HasBuff(NPCNeeds.ThirstyBuff)) states.Add("thirsty");
        if (e.Buffs.HasBuff(NPCNeeds.UnmetBuff)) states.Add($"unmet {NPCNeeds.GetUnmetDays(e):0.00} days");

        return $"{e.entityId} {e.EntityName}: food {NPCNeeds.GetFood(e):0.0}, water {NPCNeeds.GetWater(e):0.0}" +
               (states.Count > 0 ? $" [{string.Join(", ", states)}]" : "");
    }

    private static void Output(string line) => SingletonMonoBehaviour<SdtdConsole>.Instance.Output(line);
}
