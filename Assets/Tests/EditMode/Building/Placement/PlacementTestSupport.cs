// Shared fakes and assertions for the placement tests. No Unity, no wall clock.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    internal sealed class FakePlacementWorld : IPlacementWorld
    {
        public readonly List<string> Calls = new List<string>();

        public bool GameStatePlayingValue = true;
        public bool TileReadyValue = true;
        public float SlopeDegrees;
        public bool OverlapValue;
        public float HeightErrorValue;
        public bool ReachableValue = true;
        public bool BlocksEntranceValue;
        public bool OwnedValue;
        public int OwnedHouseId = 7;
        public bool InsideTileValue = true;

        public Vec3 LastTilePoint;
        public Vec2 LastSlopePoint;
        public Footprint2D LastFootprint;
        public int LastExcludeAnchorId = int.MinValue;
        public Vec3 LastReachablePoint;
        public Vec3 LastOwnedPoint;
        public Vec3 LastInsidePoint;

        public bool GameStatePlaying
        {
            get
            {
                Calls.Add("state");
                return GameStatePlayingValue;
            }
        }

        public bool TileReady(Vec3 position)
        {
            Calls.Add("tile");
            LastTilePoint = position;
            return TileReadyValue;
        }

        public float SlopeDegreesAt(float x, float z)
        {
            Calls.Add("slope");
            LastSlopePoint = new Vec2(x, z);
            return SlopeDegrees;
        }

        public float FootprintHeightError(Footprint2D footprint)
        {
            Calls.Add("height");
            LastFootprint = footprint;
            return HeightErrorValue;
        }

        public bool OverlapsBlocking(Footprint2D footprint, int excludeAnchorId)
        {
            Calls.Add("overlap");
            LastFootprint = footprint;
            LastExcludeAnchorId = excludeAnchorId;
            return OverlapValue;
        }

        public bool ReachableByBuilder(Vec3 position)
        {
            Calls.Add("reachable");
            LastReachablePoint = position;
            return ReachableValue;
        }

        public bool BlocksOnlyOccupiedEntrance(Footprint2D footprint)
        {
            Calls.Add("entrance");
            LastFootprint = footprint;
            return BlocksEntranceValue;
        }

        public bool OwnedByOther(Vec3 position, out int houseId)
        {
            Calls.Add("owned");
            LastOwnedPoint = position;
            houseId = OwnedHouseId;
            return OwnedValue;
        }

        public bool InsideResolvedTile(Vec3 position)
        {
            Calls.Add("inside");
            LastInsidePoint = position;
            return InsideTileValue;
        }
    }

    internal sealed class FakeMaterialQuery : IMaterialQuery
    {
        public bool HasValue = true;
        public int Calls;
        public ItemCost[] LastCost;

        public bool Has(ItemCost[] cost)
        {
            Calls++;
            LastCost = cost;
            return HasValue;
        }
    }

    internal static class PlacementTestAssert
    {
        public const float Tolerance = 1e-4f;

        public static void Near(float expected, float actual, string message = null)
        {
            Assert.That(actual, Is.EqualTo(expected).Within(Tolerance), message);
        }

        public static void PoseNear(PiecePose expected, PiecePose actual, string message = null)
        {
            Assert.That(
                Vec3.Distance(expected.Position, actual.Position),
                Is.LessThanOrEqualTo(Tolerance),
                message ?? "position");
            Assert.That(YawDelta(expected.YawDegrees, actual.YawDegrees), Is.LessThanOrEqualTo(Tolerance), message ?? "yaw");
        }

        /// <summary>Shortest absolute angular difference in degrees.</summary>
        public static float YawDelta(float a, float b)
        {
            var delta = MathF.Abs(a - b) % 360f;
            return delta > 180f ? 360f - delta : delta;
        }

        public static void Calls(FakePlacementWorld world, params string[] expected)
        {
            CollectionAssert.AreEqual(expected, world.Calls, "check order");
        }
    }
}
