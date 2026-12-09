//  <triggered_effect trigger="onSelfBuffStart" action="NPCNeedsDigest, SCore"/>
//
// Moves $foodAmountAdd / $waterAmountAdd from a consumable into an NPC's needs. Wired into
// buffProcessConsumables for non-players by Config/buffs.xml.

public class MinEventActionNPCNeedsDigest : MinEventActionTargetedBase
{
    public override void Execute(MinEventParams _params)
    {
        for (var i = 0; i < targets.Count; i++)
            NPCNeeds.Digest(targets[i]);
    }
}
