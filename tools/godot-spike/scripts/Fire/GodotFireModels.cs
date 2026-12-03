// GodotFireModels.cs — Milestone G33: Spatial fire-cell grid models, charred scorch decal
// ring record, arcing Molotov projectile state, extinguisher suppression stream state, and
// Tier-1 Zombera.Fire surface tuning presets (zero UnityEngine deps).

using System;
using Godot;
using Zombera.Fire;

namespace Zombera.GodotSpike.Fire
{
    public enum FireSurfaceType : byte
    {
        Grass,
        Wood,
        Structure,
        Asphalt
    }

    public sealed class FireCell
    {
        public long CellKey;
        public int Gx;
        public int Gz;
        public float WorldX;
        public float WorldY;
        public float WorldZ;
        public FireSurfaceType Surface;
        public FireState State;
        public FireTuning Tuning;
        public float Fuel01;
        public float Heat01;
        public float SpreadTimer;
        public float BuildingDamageAccum;
        public float SuppressAccum;
        public float SeedPhase;
        public int HazardId;
        public bool CharRecorded;
        public bool IsSpreadChild;
        internal float SpreadVisualStart = float.NegativeInfinity;
        internal float VisibleGrowth(float clock) => Mathf.SmoothStep(0.74f, 1.26f, clock - SpreadVisualStart);

        public bool IsAlive => State.Phase != FirePhase.Out;

        public float EffectiveIntensity =>
            Math.Clamp(State.Intensity01 * (0.35f + 0.65f * Fuel01), 0f, 1f);
    }

    public struct CharDecalRecord
    {
        public float X;
        public float Y;
        public float Z;
        public float Radius;
        public float YawRad;
        public float Alpha01;
        public float CoreGlow01;
        public float SmolderSec;
        public FireSurfaceType Surface;
        public bool Active;
    }

    public sealed class ActiveMolotov
    {
        public int Id;
        public Vector3 Origin;
        public Vector3 Target;
        public Vector3 Position;
        public Vector3 Velocity;
        public float FlightTime;
        public float TotalDuration;
        public float ImpactRadius;
        public bool Active;
    }

    public struct SuppressionStreamState
    {
        public Vector3 Origin;
        public Vector3 Forward;
        public float RangeMeters;
        public float ConeCos;
        public float RemainingSec;
        public bool Active;
    }

    public sealed record FireSelfTestResult(
        bool Ok, int IgnitedCells, int SpreadCells,
        bool BldgFireHitOk, bool RainDampenOk, bool ExtinguishOk, int CharDecals,
        bool FireSpreadExtinguishOk = true)
    {
        public string FormatSmokeLine() =>
            $"[FireVfx] SelfTest={(Ok ? "PASS" : "FAIL")} IgnitedCells={IgnitedCells} SpreadCells={SpreadCells} " +
            $"BldgFireHitOk={BldgFireHitOk} RainDampenOk={RainDampenOk} ExtinguishOk={ExtinguishOk} " +
            $"CharDecals={CharDecals} FireSpreadExtinguishOk={FireSpreadExtinguishOk}";
    }

    public static class FireSurfaceRules
    {
        public const float CellSizeMeters = 2.5f;

        private static readonly FireTuning GrassTuning = new()
        {
            Tier = FireTier.Small,
            TimedSeconds = 22f,
            IgniteSeconds = 0.7f,
            DyingSeconds = 1.6f,
            RainCanDouse = true,
            DouseGameMinutes = 3.5f,
            RainDimFactor = 0.65f,
            DamagePerSecond = 8f,
            ZoneRadius = 2.2f,
            BurnSecondsOnContact = 4f,
            LightRadius = 7f,
            LightIntensity01 = 0.7f,
            NoiseRadius = 5f
        };

        private static readonly FireTuning WoodTuning = new()
        {
            Tier = FireTier.Medium,
            TimedSeconds = 34f,
            IgniteSeconds = 0.6f,
            DyingSeconds = 2.0f,
            RainCanDouse = true,
            DouseGameMinutes = 5.0f,
            RainDimFactor = 0.60f,
            DamagePerSecond = 12f,
            ZoneRadius = 2.6f,
            BurnSecondsOnContact = 5.5f,
            LightRadius = 9f,
            LightIntensity01 = 0.85f,
            NoiseRadius = 7f
        };

        private static readonly FireTuning StructureTuning = new()
        {
            Tier = FireTier.Big,
            TimedSeconds = 48f,
            IgniteSeconds = 0.55f,
            DyingSeconds = 2.4f,
            RainCanDouse = true,
            DouseGameMinutes = 6.5f,
            RainDimFactor = 0.55f,
            DamagePerSecond = 16f,
            ZoneRadius = 3.0f,
            BurnSecondsOnContact = 6.0f,
            LightRadius = 11f,
            LightIntensity01 = 1.0f,
            NoiseRadius = 9f
        };

        public static long PackCellKey(int gx, int gz) => ((long)gx << 32) | (uint)gz;

        public static int WorldToGrid(float coord) => (int)MathF.Floor(coord / CellSizeMeters);

        public static float GridToWorldCenter(int g) => (g + 0.5f) * CellSizeMeters;

        public static float GetFlammability(FireSurfaceType surface) => surface switch
        {
            FireSurfaceType.Wood => 1.00f,
            FireSurfaceType.Structure => 0.92f,
            FireSurfaceType.Grass => 0.78f,
            _ => 0.25f
        };

        public static float GetInitialFuel(FireSurfaceType surface) => surface switch
        {
            FireSurfaceType.Structure => 1.00f,
            FireSurfaceType.Wood => 0.88f,
            FireSurfaceType.Grass => 0.62f,
            _ => 0.42f
        };

        public static FireTuning GetTuning(FireSurfaceType surface) => surface switch
        {
            FireSurfaceType.Structure => StructureTuning,
            FireSurfaceType.Wood => WoodTuning,
            FireSurfaceType.Grass => GrassTuning,
            _ => FireTuning.Molotov
        };
    }
}
