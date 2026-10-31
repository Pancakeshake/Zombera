// XP scenario: km ridden at canter to reach Riding levels 10, 25, 50 and 100 through SkillXpCost.
using System;
using Zombera.Characters;
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal sealed partial class LabRunner
    {
        private ScenarioResult Xp(int level)
        {
            var result = New("xp", level);
            var tuning = HorseTuning.Default();
            var xp10 = SkillXpCost.CumulativeXp(10);
            var xp25 = SkillXpCost.CumulativeXp(25);
            var xp50 = SkillXpCost.CumulativeXp(50);
            var xp100 = SkillXpCost.CumulativeXp(100);

            var km10 = ToKm(xp10);
            var km25 = ToKm(xp25);
            var km50 = ToKm(xp50);
            var km100 = ToKm(xp100);

            var meter = new RidingXpMeter();
            meter.Advance(RidingXpMeter.MetersPerXp, tuning.CanterSpeed);
            var flushed = meter.TryFlush(out var bankedXp);

            result.Values["kmTo10"] = km10;
            result.Values["kmTo25"] = km25;
            result.Values["kmTo50"] = km50;
            result.Values["kmTo100"] = km100;
            result.Values["xpTo100"] = xp100;
            result.Values["canterEarnsXp"] = tuning.CanterSpeed >= RidingXpMeter.MinXpSpeed ? 1 : 0;

            Add(
                result,
                $"xp.level{level}.canter_banks_one_xp_per_fifty_metres",
                flushed && Math.Abs(bankedXp - 1f) <= 1e-5f,
                "50 m at canter banked " + LabMath.Fmt(bankedXp) + " XP");
            Add(
                result,
                $"xp.level{level}.km_increases_with_target_level",
                km10 < km25 && km25 < km50 && km50 < km100,
                LabMath.Fmt(km10) + " < " + LabMath.Fmt(km25) + " < " + LabMath.Fmt(km50)
                    + " < " + LabMath.Fmt(km100) + " km");
            Add(
                result,
                $"xp.level{level}.km_to_100_uses_the_shared_xp_cost",
                xp100 > 0 && Math.Abs(km100 - (xp100 * 50.0 / 1000.0)) <= 1e-9,
                LabMath.Fmt(km100) + " km for " + xp100 + " XP");
            return result;
        }

        private static double ToKm(int xp)
        {
            return xp * (double)RidingXpMeter.MetersPerXp / 1000.0;
        }
    }
}
