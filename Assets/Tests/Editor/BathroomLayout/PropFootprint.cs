using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.Tests.Editor.BathroomLayout
{
    /// <summary>
    ///     The room-local footprint of a placement, shared by the test suites that check where props landed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     ONE COPY ON PURPOSE. These suites exist to catch a prop that is sideways, sunk or inside a wall, and
    ///     every one of those checks reduces to this arithmetic — so a second, slightly different copy is how a
    ///     real breach measures as clean. The placer has the same derivation in <c>RoomPropPlacer.Spread</c>;
    ///     that one is production code and this one is its check, which is the only reason they are allowed to
    ///     be separate at all.
    ///     </para>
    ///     <para>
    ///     Measured over all four corners of the module's run x depth rectangle rather than at the pivot, which
    ///     is the whole point: a prop's pivot is not its centre (<c>Toilet02</c> reaches 0.324 m behind its
    ///     own). The corners are the extremes because every yaw here is a multiple of 90 degrees — and they are
    ///     NOT interchangeable, because the run and the depth swap world axes between a ±Z wall and a ±X wall.
    ///     Reading only one of the two spans is what once made a sideways prop measure as correctly seated.
    ///     </para>
    /// </remarks>
    internal static class PropFootprint
    {
        /// <summary>The placement's footprint in room-local XZ, as <c>x = X</c> and <c>y = Z</c>.</summary>
        internal static Rect Of(in RoomPropPlacement p, RoomPropModule module)
        {
            var rad = p.Yaw * Mathf.Deg2Rad;
            var cos = Mathf.Cos(rad);
            var sin = Mathf.Sin(rad);

            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;

            for (var corner = 0; corner < 4; corner++)
            {
                var lx = (corner & 1) == 0 ? module.MinAlongRun : module.MaxAlongRun;
                var lz = (corner & 2) == 0 ? module.MinDepth : module.MaxDepth;

                // Unity's yaw turns local +Z toward +X.
                var wx = p.Pivot.x + lx * cos + lz * sin;
                var wz = p.Pivot.z - lx * sin + lz * cos;

                minX = Mathf.Min(minX, wx);
                maxX = Mathf.Max(maxX, wx);
                minZ = Mathf.Min(minZ, wz);
                maxZ = Mathf.Max(maxZ, wz);
            }

            return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
        }

        /// <summary>The footprint of a placement, resolving its module from the bathroom catalog.</summary>
        internal static Rect Of(in RoomPropPlacement p)
        {
            var module = Find(p.Prefab);
            Assert.IsTrue(module.IsValid, $"the catalog has no entry for {p.Prefab}");
            return Of(p, module);
        }

        /// <summary>How close the placement's GEOMETRY comes to the nearest wall; negative once it is through.</summary>
        internal static float NearestWallGap(Rect room, in RoomPropPlacement p)
        {
            var b = Of(p);
            return Mathf.Min(
                Mathf.Min(b.xMin - room.xMin, room.xMax - b.xMax),
                Mathf.Min(b.yMin - room.yMin, room.yMax - b.yMax));
        }

        /// <summary>The catalog entry for a prefab name, or an invalid module when there is none.</summary>
        internal static RoomPropModule Find(string prefabName)
        {
            var all = BathroomModuleCatalog.All;
            for (var i = 0; i < all.Length; i++)
                if (string.Equals(all[i].Prefab, prefabName, System.StringComparison.Ordinal))
                    return all[i];

            return default;
        }
    }
}
