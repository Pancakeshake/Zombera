// Auto-eat and auto-drink decisions: when to eat, and which bag or storage item is best.
using System;
using System.Collections.Generic;

namespace Zombera.Needs
{
    public struct FoodCandidate
    {
        public string ItemId;
        public float Kcal;
        public float WaterL;
        public bool Dirty;
        public bool InBag;
    }

    public static class AutoEatRules
    {
        public static bool WantsFood(BodyState s, RationPolicy r, BodyTuning t)
        {
            if (s == null || t == null || s.IntakeBudgetKcal <= 0f)
            {
                return false;
            }

            if (r != RationPolicy.Half && (r == RationPolicy.Plenty || s.BodyKg < s.HealthyKg))
            {
                return s.FedKcal < t.PlentyStopKcal;
            }

            return s.FedKcal < t.AutoEatStartKcal;
        }

        public static bool WantsWater(BodyState s, BodyTuning t)
        {
            if (s == null || t == null)
            {
                return false;
            }

            return s.Hydration < t.AutoDrinkHydration;
        }

        public static int PickFood(IReadOnlyList<FoodCandidate> c)
        {
            if (c == null)
            {
                return -1;
            }

            var best = -1;
            for (var i = 0; i < c.Count; i++)
            {
                if (c[i].Kcal <= 0f)
                {
                    continue;
                }

                if (best < 0 || IsBetterFood(c[i], c[best]))
                {
                    best = i;
                }
            }

            return best;
        }

        public static int PickWater(IReadOnlyList<FoodCandidate> c, float hydration)
        {
            if (c == null)
            {
                return -1;
            }

            var best = -1;
            for (var i = 0; i < c.Count; i++)
            {
                var candidate = c[i];
                if (candidate.WaterL <= 0f || (candidate.Dirty && hydration >= 25f))
                {
                    continue;
                }

                if (best < 0 || IsBetterWater(candidate, c[best]))
                {
                    best = i;
                }
            }

            return best;
        }

        private static bool IsBetterFood(in FoodCandidate candidate, in FoodCandidate best)
        {
            if (candidate.InBag != best.InBag)
            {
                return candidate.InBag;
            }

            if (candidate.Kcal != best.Kcal)
            {
                return candidate.Kcal > best.Kcal;
            }

            return string.CompareOrdinal(candidate.ItemId ?? string.Empty, best.ItemId ?? string.Empty) < 0;
        }

        private static bool IsBetterWater(in FoodCandidate candidate, in FoodCandidate best)
        {
            // Clean water always outranks dirty water, even when the dirty bottle is in the bag: a
            // tap ranks between the two, and this list only holds bag and storage items.
            if (candidate.Dirty != best.Dirty)
            {
                return !candidate.Dirty;
            }

            if (candidate.InBag != best.InBag)
            {
                return candidate.InBag;
            }

            if (candidate.WaterL != best.WaterL)
            {
                return candidate.WaterL > best.WaterL;
            }

            return string.CompareOrdinal(candidate.ItemId ?? string.Empty, best.ItemId ?? string.Empty) < 0;
        }
    }
}
