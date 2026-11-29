// Scope: F0 fire core - immutable spread tuning: radius, chance, wetness damping, step length, cap, flammability.
using Zombera.Building;

namespace Zombera.Fire
{
    /// <summary>
    /// Shared, never-mutated spread numbers, like <see cref="FireTuning"/>. Director default (Cody
    /// 2026-11-29 "continue with recommended"): only wood burns, so metal and brick stop a fire line.
    /// </summary>
    public sealed class FireSpreadTuning
    {
        /// <summary>Metres between a burning node's centre and a neighbour's centre.</summary>
        public float Radius { get; init; } = 3f;

        /// <summary>Ignition chance per spread step for a dry neighbour with flammability 1.</summary>
        public float BaseChance { get; init; } = 0.2f;

        /// <summary>Share of the chance a fully wet neighbour loses.</summary>
        public float WetnessDamping { get; init; } = 0.9f;

        /// <summary>Game hours per spread roll (0.05 = 3 game minutes).</summary>
        public double StepGameHours { get; init; } = 0.05;

        public int MaxIgnitionsPerStep { get; init; } = 4;

        public float WoodFlammability01 { get; init; } = 1f;

        public float ScrapMetalFlammability01 { get; init; } = 0f;

        public float SheetMetalFlammability01 { get; init; } = 0f;

        public float ConcreteBrickFlammability01 { get; init; } = 0f;

        public static FireSpreadTuning Default { get; } = new FireSpreadTuning();

        public float FlammabilityOf(MaterialClass material)
        {
            switch (material)
            {
                case MaterialClass.Wood: return WoodFlammability01;
                case MaterialClass.ScrapMetal: return ScrapMetalFlammability01;
                case MaterialClass.SheetMetal: return SheetMetalFlammability01;
                case MaterialClass.ConcreteBrick: return ConcreteBrickFlammability01;
                default: return 0f;
            }
        }
    }
}
