/// <summary>
/// True while the NPC being talked to is on its re-hire cooldown (NPCRehireCooldown); value="not"
/// inverts it. Lets a dialog swap its Hire response for a refusal line:
/// <code>
/// &lt;response id="Hire" ...&gt;
///     &lt;requirement type="RehireCooldownSDX, SCore" requirementtype="Hide" value="not"/&gt;
/// &lt;/response&gt;
/// &lt;response id="HireRefused" text="..."&gt;
///     &lt;requirement type="RehireCooldownSDX, SCore" requirementtype="Hide"/&gt;
/// &lt;/response&gt;
/// </code>
/// Without it the Hire response still works: OpenDialogSDX refuses the hire itself.
/// </summary>
public class DialogRequirementRehireCooldownSDX : BaseDialogRequirement
{
    public override bool CheckRequirement(EntityPlayer player, EntityNPC talkingTo)
    {
        var entityId = player.Buffs.HasCustomVar("CurrentNPC") ? (int)player.Buffs.GetCustomVar("CurrentNPC") : 0;
        var npc = entityId == 0 ? null : GameManager.Instance.World.GetEntity(entityId) as EntityAlive;
        var cooling = npc != null && NPCRehireCooldown.HoursLeft(npc) > 0f;

        return base.Value.EqualsCaseInsensitive("not") ? !cooling : cooling;
    }
}
