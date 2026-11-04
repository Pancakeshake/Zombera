// Material rule and unit accounting: 1 m3 = 10 units, fractions carried per job so
// no partial unit is ever lost. Units are emitted with floor(carry + exact units).
using System;

namespace Zombera.Landscaping
{
    public enum SurfaceFamily
    {
        Soil,
        Rock,
        Sand,
        Other,
    }

    public enum MaterialKind
    {
        Dirt,
        Stone,
        Clay,
    }

    public readonly struct MaterialSplit
    {
        public readonly MaterialKind SoftMaterial;
        public readonly float StoneFraction;

        public MaterialSplit(MaterialKind softMaterial, float stoneFraction)
        {
            SoftMaterial = softMaterial;
            StoneFraction = stoneFraction < 0f ? 0f : (stoneFraction > 1f ? 1f : stoneFraction);
        }
    }

    public static class YieldModel
    {
        public const float StoneDepthThresholdMeters = 2f;
        public const float WaterClayDistanceMeters = 30f;

        /// <summary>
        /// Soil -> dirt; within 30 m of water clay replaces dirt. Rock or deeper than
        /// 2 m below baseline is 50% stone.
        /// </summary>
        public static MaterialSplit Resolve(SurfaceFamily family, float depthBelowBaseline,
                                            float distanceToWater)
        {
            MaterialKind soft = distanceToWater <= WaterClayDistanceMeters ? MaterialKind.Clay : MaterialKind.Dirt;
            float stone = family == SurfaceFamily.Rock || depthBelowBaseline > StoneDepthThresholdMeters
                ? 0.5f
                : 0f;
            return new MaterialSplit(soft, stone);
        }

        /// <summary>Dirt units a raise/berm must take from storage before its first commit.</summary>
        public static int RaiseDirtUnits(float fillCubicMetres)
        {
            if (fillCubicMetres <= 0f)
            {
                return 0;
            }

            return (int)Math.Round((double)fillCubicMetres * LandscapeConstants.DirtUnitsPerCubicMeter,
                                   MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>Per-job fractional-unit accumulator. Add() never allocates.</summary>
    public struct YieldAccumulator
    {
        private double _dirtCarry;
        private double _stoneCarry;
        private double _clayCarry;

        public int DirtUnits;
        public int StoneUnits;
        public int ClayUnits;

        public int TotalUnits => DirtUnits + StoneUnits + ClayUnits;

        public void GetCarry(out double dirt, out double stone, out double clay)
        {
            dirt = _dirtCarry;
            stone = _stoneCarry;
            clay = _clayCarry;
        }

        public void SetCarry(double dirt, double stone, double clay)
        {
            _dirtCarry = dirt;
            _stoneCarry = stone;
            _clayCarry = clay;
        }

        public void Add(float cubicMetres, in MaterialSplit split)
        {
            if (cubicMetres <= 0f)
            {
                return;
            }

            double units = (double)cubicMetres * LandscapeConstants.DirtUnitsPerCubicMeter;
            double stone = units * split.StoneFraction;
            double soft = units - stone;
            AddUnits(ref _stoneCarry, ref StoneUnits, stone);
            switch (split.SoftMaterial)
            {
                case MaterialKind.Clay:
                    AddUnits(ref _clayCarry, ref ClayUnits, soft);
                    break;
                case MaterialKind.Stone:
                    AddUnits(ref _stoneCarry, ref StoneUnits, soft);
                    break;
                default:
                    AddUnits(ref _dirtCarry, ref DirtUnits, soft);
                    break;
            }
        }

        public void Add(float cubicMetres, SurfaceFamily family, float depthBelowBaseline,
                        float distanceToWater)
        {
            MaterialSplit split = YieldModel.Resolve(family, depthBelowBaseline, distanceToWater);
            Add(cubicMetres, split);
        }

        private static void AddUnits(ref double carry, ref int whole, double units)
        {
            double total = carry + units;
            int emit = (int)Math.Floor(total + 1e-6);
            if (emit < 0)
            {
                emit = 0;
            }

            carry = total - emit;
            whole += emit;
        }
    }
}
