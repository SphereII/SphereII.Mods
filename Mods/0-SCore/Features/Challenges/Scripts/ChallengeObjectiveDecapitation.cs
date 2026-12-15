using System;
using System.Collections.Generic;
using System.Xml.Linq;
using HarmonyLib;
using Challenges;
using UnityEngine;

namespace Challenges {
    /*
     * A new challenge objective to monitor your Decapitation
     *
     * <!-- Kill two entities by removing their heads. -->
     * <objective type="Decapitation, SCore" count="2" />
     *
     * <!-- Also count kills where the killing blow takes off an arm or a leg. -->
     * <objective type="Decapitation, SCore" count="2" any_limb="true" />
     */
    public class ChallengeObjectiveDecapitation : ChallengeObjectiveKillWithItem {
        public override ChallengeObjectiveType ObjectiveType =>
            (ChallengeObjectiveType)ChallengeObjectiveTypeSCore.ChallengeObjectiveDecapitation;

        public string LocalizationKey = "challengeDecapZombies";
        public bool AnyLimb;
        private string _descriptionOverride;

        public override string DescriptionText {
            get {
                if (string.IsNullOrEmpty(_descriptionOverride))
                    return Localization.Get(LocalizationKey);
                return Localization.Get(_descriptionOverride);
            }
        }

        // Only the filter. The base class's KillEntity handler does the Current++ when this returns true;
        // incrementing here as well counted every decapitation twice.
        protected override bool Check_EntityKill(DamageResponse dmgResponse, EntityAlive entityDamaged) {
            if (!dmgResponse.Dismember) return false;
            if (entityDamaged.emodel?.avatarController is not AvatarZombieController controller) return false;
            // any_limb: an arm or leg coming off on the killing blow also counts. The limb is read from the
            // hit itself, not the controller's flags, which may not be set yet when the kill event fires.
            var limbHit = AnyLimb && (dmgResponse.HitBodyPart.IsArm() || dmgResponse.HitBodyPart.IsLeg());
            if (!controller.headDismembered && !limbHit) return false;

            // The item checks only look at what the player is holding, so a decapitation by someone else
            // (a companion, turret or another player) counted while the axe was in hand. Require that the
            // local player made the kill, unless it came from a trap named in item="".
            var player = GameManager.Instance.World.GetPrimaryPlayer();
            if (player == null) return false;
            if (dmgResponse.Source?.getEntityId() != player.entityId &&
                !SCoreChallengeUtils.IsKilledByTrap(dmgResponse, ItemClass)) return false;

            return base.Check_EntityKill(dmgResponse, entityDamaged);
        }

        public override void ParseElement(XElement e) {
            base.ParseElement(e);
            if (e.HasAttribute("description_key"))
                LocalizationKey = e.GetAttribute("description_key");
            if (e.HasAttribute("description_override"))
                _descriptionOverride = e.GetAttribute("description_override");
            if (e.HasAttribute("any_limb"))
                StringParsers.TryParseBool(e.GetAttribute("any_limb"), out AnyLimb);
        }
        
        public override BaseChallengeObjective Clone() {
            return new ChallengeObjectiveDecapitation {
                entityTag = entityTag,
                entityTags = entityTags,
                biome = biome,
                targetName = targetName,
                isTwitchSpawn = isTwitchSpawn,
                killerHasBuffTag = killerHasBuffTag,
                killedHasBuffTag = killedHasBuffTag,
                ItemClass = ItemClass,
                ItemTag = ItemTag,
                StealthCheck = StealthCheck,
                LocalizationKey = LocalizationKey,
                AnyLimb = AnyLimb,
                _descriptionOverride = _descriptionOverride
            };
        }

    }
}