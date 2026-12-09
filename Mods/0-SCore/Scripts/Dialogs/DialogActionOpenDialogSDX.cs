public class DialogActionOpenDialogSDX : DialogActionAddBuff
{
    public override void PerformAction(EntityPlayer player)
    {
        var uiforPlayer = LocalPlayerUI.GetUIForPrimaryPlayer();

        // An NPC still on its re-hire cooldown turns the hire down here, before the popup
        // opens: the conversation ends and NPCRehireCooldown.TryRefuse says why.
        var entityId = player.Buffs.HasCustomVar("CurrentNPC") ? (int)player.Buffs.GetCustomVar("CurrentNPC") : 0;
        if (entityId != 0 && GameManager.Instance.World.GetEntity(entityId) is EntityAlive npc &&
            NPCRehireCooldown.HoursLeft(npc) > 0f)
        {
            uiforPlayer.windowManager.Close("dialog");
            NPCRehireCooldown.TryRefuse(npc, player);
            return;
        }

        uiforPlayer.windowManager.Open("HireInformation", true, true);
    }
}

public class DialogActionOpenWindowSDX : DialogActionAddBuff
{
    public override void PerformAction(EntityPlayer player)
    {
        var uiforPlayer = LocalPlayerUI.GetUIForPrimaryPlayer();
        uiforPlayer.windowManager.Open(ID, true, true);
    }

}
