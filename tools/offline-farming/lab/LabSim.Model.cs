// Lab model types: scenario inputs, a person, a day snapshot and the simulation result.
using System;
using System.Collections.Generic;
using Zombera.Needs;

namespace Zombera.OfflineFarming.Lab
{
    internal sealed class FoodStock
    {
        public string ItemId = string.Empty;
        public double Quantity;
        public bool Unlimited;
    }

    internal sealed class ScenarioSpec
    {
        public string Name = string.Empty;
        public int People = 4;
        public string[] CropPlan = new string[0];
        public int FarmingLevel = 1;
        public BodyActivity Activity = BodyActivity.Average;
        public RationPolicy Ration = RationPolicy.Normal;
        public bool Watered = true;
        public bool Cook = true;
        public List<FoodStock> StartingFood = new List<FoodStock>();
        public bool UnlimitedWater = true;
        public int WaterItems;
        public int Days = 60;
        public bool HalfYield;
        public bool TrackSeeds;
        public int StartingSeeds = 4;
        public string WatchItem = string.Empty;
        public float HealthyKg = 75f;
    }

    internal sealed class PlotSlot
    {
        public long Id;
        public string CropId = string.Empty;
    }

    internal sealed class Person
    {
        public BodyState Body;
        public float Health = 1f;
        public double DeathDay = -1.0;

        public bool Alive
        {
            get { return DeathDay < 0.0; }
        }
    }

    internal sealed class DaySnapshot
    {
        public int Day;
        public float MeanHealthyPercent;
        public float MinHealthyPercent;
        public int Alive;
        public double WatchQuantity;
    }

    internal sealed class SimulationResult
    {
        public ScenarioSpec Spec;
        public List<Person> People = new List<Person>();
        public List<DaySnapshot> Days = new List<DaySnapshot>();
        public Dictionary<string, double> Store = new Dictionary<string, double>(StringComparer.Ordinal);
        public Dictionary<string, int> Seeds = new Dictionary<string, int>(StringComparer.Ordinal);
        public Dictionary<string, int> MinSeeds = new Dictionary<string, int>(StringComparer.Ordinal);
        public double CookedKcal;
        public double HarvestedRawKcal;

        public double MeanEndPercent()
        {
            if (People.Count == 0)
            {
                return 0f;
            }

            var sum = 0f;
            for (var i = 0; i < People.Count; i++)
            {
                sum += People[i].Alive ? BodyModel.PercentOfHealthy(People[i].Body) : 0f;
            }

            return sum / People.Count;
        }

        public double MeanEndKg()
        {
            if (People.Count == 0)
            {
                return 0f;
            }

            var sum = 0.0;
            for (var i = 0; i < People.Count; i++)
            {
                sum += People[i].Alive ? People[i].Body.BodyKg : 0f;
            }

            return sum / People.Count;
        }

        public int Deaths
        {
            get
            {
                var count = 0;
                for (var i = 0; i < People.Count; i++)
                {
                    if (!People[i].Alive)
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }
}
