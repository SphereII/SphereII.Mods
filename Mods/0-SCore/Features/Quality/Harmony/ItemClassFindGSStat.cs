using System.Collections.Generic;
using HarmonyLib;

namespace SCore.Features.Quality.Harmony
{
    /// <summary>
    /// Makes an item's &lt;stats&gt; rolls work with extended quality ranges.
    /// <para>
    /// A &lt;stat name="X" value="quality,lootstage,chance,min,max"/&gt; row is rolled when loot, a
    /// trader or the creative menu creates the item (ItemClass.AddGSStats). Quality 0 rows give the
    /// base roll at any quality. The boosted roll comes from the rows whose quality equals the item's
    /// quality exactly (FindGSStat). Vanilla only has rows for 0-6, so with CustomQualityLevels a
    /// QL144 item matches nothing and never gets a boosted roll. Writing rows at 100, 200, ... 600
    /// does not help either, because 144 is not exactly 100 or 200.
    /// </para>
    /// <para>
    /// This changes the quality that FindGSStat looks for. It never touches the base roll
    /// (quality 0):
    /// <list type="bullet">
    /// <item>A row for the exact quality wins.</item>
    /// <item>A table that tops out at the highest colour tier or below (vanilla-style, rows 1-6) is
    /// looked up by colour tier (QualityUtils.CalculateTier), so QL144 rolls the Q1 row with the
    /// default QualityPerTier of 100. Quality in the grey band (tier 0) gets no boosted roll.</item>
    /// <item>A table written in raw quality uses the highest row at or below the item's quality, so
    /// a 100,200,...,600 table rolls the 100 row for QL144.</item>
    /// </list>
    /// </para>
    /// The rolled values are stored on the item, so nothing already rolled changes.
    /// </summary>
    [HarmonyPatch(typeof(ItemClass))]
    [HarmonyPatch("FindGSStat")]
    public class ItemClassFindGSStat
    {
        private static readonly string AdvFeatureClass = "AdvancedItemFeatures";
        private static readonly string Feature = "CustomQualityLevels";

        public static void Prefix(List<ItemClass.GSStat> _list, ref int _quality)
        {
            if (_quality <= 0 || _list == null || _list.Count == 0) return;
            if (!Configuration.CheckFeatureStatus(AdvFeatureClass, Feature)) return;

            _quality = MapQuality(_list, _quality);
        }

        public static int MapQuality(List<ItemClass.GSStat> list, int quality)
        {
            var maxRow = 0;
            var floorRow = 0;
            for (var i = 0; i < list.Count; i++)
            {
                int rowQuality = list[i].quality;
                if (rowQuality == quality) return quality;
                if (rowQuality > maxRow) maxRow = rowQuality;
                if (rowQuality > floorRow && rowQuality < quality) floorRow = rowQuality;
            }

            // No boosted rows at all: nothing to map to.
            if (maxRow <= 0) return quality;

            // Vanilla-style table, written in colour tiers.
            var maxColourTier = QualityInfo.qualityColors.Length - 1;
            if (maxRow <= maxColourTier)
            {
                var tier = QualityUtils.CalculateTier(quality);
                return tier > maxRow ? maxRow : tier;
            }

            // Raw-quality table: the highest row at or below the item's quality. Below the lowest
            // row there is no boosted roll, the same as vanilla for a quality with no row.
            return floorRow > 0 ? floorRow : quality;
        }
    }
}
