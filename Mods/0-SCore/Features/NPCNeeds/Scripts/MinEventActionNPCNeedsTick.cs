//  <triggered_effect trigger="onSelfBuffUpdate" action="NPCNeedsTick, SCore"/>
//
// Decays an NPC's hunger and thirst and keeps its need buffs current. Lives on buffNPCNeeds.

public class MinEventActionNPCNeedsTick : MinEventActionTargetedBase
{
    public override void Execute(MinEventParams _params)
    {
        for (var i = 0; i < targets.Count; i++)
            NPCNeeds.Tick(targets[i]);
    }
}
