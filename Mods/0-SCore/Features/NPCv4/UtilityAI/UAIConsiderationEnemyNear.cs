using System.Collections.Generic;
using System.Globalization;

namespace UAI
{
    public class UAIConsiderationEnemyNotNearV4 : UAIConsiderationEnemyNearV4
    {
        public override float GetScore(Context context, object target)
        {
            // A sleeping zombie beside the NPC no longer blocks every non-combat action.
            return VisionUtils.IsEnemyNearby(context.Self, Distance, IgnoreSleepers) ? 0f : 1f;
        }
    }

    public class UAIConsiderationEnemyNearV4 : UAIConsiderationBase
    {
        protected float Distance = 20f;

        // ignore_sleepers="true|false" on the consideration; without it, IgnoreSleepingEnemies.
        private bool? _ignoreSleepers;
        protected bool IgnoreSleepers => _ignoreSleepers ?? NPCFixSettings.IgnoreSleepingEnemies;

        public override void Init(Dictionary<string, string> _parameters)
        {
            base.Init(_parameters);
            if (_parameters.ContainsKey("distance"))
                this.Distance = StringParsers.ParseFloat(_parameters["distance"], 0, -1, NumberStyles.Any);
            if (_parameters.ContainsKey("ignore_sleepers"))
                _ignoreSleepers = StringParsers.ParseBool(_parameters["ignore_sleepers"]);
        }

        public override float GetScore(Context context, object target)
        {
            return VisionUtils.IsEnemyNearby(context, Distance) ? 1f : 0f;
        }
    }
}