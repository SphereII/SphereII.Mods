using System;
using System.Reflection;
using HarmonyLib;
using Services.Analytics.Events;

namespace Harmony.Quests
{
    // 3.5 added quest turn-in analytics. XUiC_QuestTurnInRewardsWindow.BtnAccept_OnPress builds a
    // QuestRewardEventData from every reward on the quest *before* it calls RefreshQuestCompletion,
    // and QuestRewardEventData.BaseRewardToRewardData only knows the vanilla reward classes: anything
    // else - RewardGiveBuff, RewardGiveCvarDMT, RewardGiveNPCSDX, or another mod's reward - throws
    // ArgumentOutOfRangeException("reward"). The exception escapes the button handler, so the quest
    // can never be turned in.
    //
    // The analytics are TFP's, and modded rewards have no business in them. So rather than invent
    // a reward entry for their data, the event is dropped: the converter stops throwing and marks the
    // entry instead, and the send is skipped for any quest_reward event carrying the mark. The turn-in
    // itself then runs exactly as vanilla.
    public static class QuestRewardAnalytics
    {
        // Marks an entry built for a reward the vanilla converter does not know.
        public const string UnknownRewardMarker = "SCore_UnknownReward";

        public static bool HasUnknownReward(QuestRewardEventData data)
        {
            return Contains(data.Items) || Contains(data.AvailableRewards) || Contains(data.RewardsChosen);
        }

        private static bool Contains(object rewards)
        {
            if (rewards is not QuestRewardEventData.RewardData[] array) return false;
            foreach (var entry in array)
            {
                if (entry.reward_type == UnknownRewardMarker) return true;
            }

            return false;
        }
    }

    // A finalizer rather than a prefix, so vanilla rewards keep the original code path and a vanilla
    // reward class the converter misses is caught too.
    [HarmonyPatch(typeof(QuestRewardEventData))]
    [HarmonyPatch(nameof(QuestRewardEventData.BaseRewardToRewardData))]
    public class QuestRewardEventDataBaseRewardToRewardData
    {
        public static Exception Finalizer(Exception __exception, ref QuestRewardEventData.RewardData __result)
        {
            if (__exception is not ArgumentOutOfRangeException) return __exception;

            __result = new QuestRewardEventData.RewardData { reward_type = QuestRewardAnalytics.UnknownRewardMarker };
            return null;
        }
    }

    // Skip sending a quest_reward event that contains a modded reward. Resolved by name so SCore does
    // not need a reference to BhvrAnalytics.dll, and Prepare returns false if the class ever moves -
    // a missing target would otherwise throw inside PatchAll and silently drop every patch after it.
    [HarmonyPatch]
    public class KrakenAnalyticsLogEventQuestReward
    {
        private static MethodBase _target;

        public static bool Prepare()
        {
            // Assembly-qualified, so the lookup loads BhvrAnalytics if nothing has touched it yet;
            // AccessTools.TypeByName only searches assemblies that are already loaded.
            const string typeName = "BhvrAnalyticsServices.Services.KrakenAnalyticsMicroservice";
            var type = Type.GetType(typeName + ", BhvrAnalytics") ?? AccessTools.TypeByName(typeName);
            _target = type == null ? null : AccessTools.Method(type, "LogEvent");
            if (_target == null)
                Log.Warning("[SCore] Quest reward analytics: " + typeName + ".LogEvent not found; quest_reward events with modded rewards will not be filtered.");
            return _target != null;
        }

        public static MethodBase TargetMethod()
        {
            return _target;
        }

        public static bool Prefix(object analyticsEventData)
        {
            if (analyticsEventData is not QuestRewardEventData data) return true;
            return !QuestRewardAnalytics.HasUnknownReward(data);
        }
    }
}
