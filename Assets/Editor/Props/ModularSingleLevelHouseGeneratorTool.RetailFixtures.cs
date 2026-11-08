#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Zombera.World.City;

namespace Zombera.Editor
{
    internal enum RetailFixtureAxis
    {
        X,
        Z
    }

    internal enum RetailFixtureWall
    {
        West,
        East,
        South,
        North
    }

    internal enum RetailFixtureZoneKind
    {
        WallRun,
        RunSet,
        Checkout,
        WallCounter,
        Seating
    }

    internal readonly struct RetailSpan
    {
        internal readonly float From;
        internal readonly float To;

        internal RetailSpan(float from, float to)
        {
            From = from;
            To = to;
        }
    }

    internal readonly struct RetailPrefab
    {
        internal readonly string Role;
        internal readonly string Name;
        internal readonly string Path;
        internal readonly string Guid;
        internal readonly float Width;
        internal readonly float Depth;
        internal readonly float Pitch;

        internal RetailPrefab(string role, string name, string path, string guid, float width, float depth,
            float pitch)
        {
            Role = role;
            Name = name;
            Path = path;
            Guid = guid;
            Width = width;
            Depth = depth;
            Pitch = pitch;
        }
    }

    /// <summary>Cell-edge bounds: x0/z0 are the first cell centre, x1/z1 its far face.</summary>
    internal readonly struct RetailRoomRect
    {
        internal readonly RoomType Type;
        internal readonly float X0;
        internal readonly float Z0;
        internal readonly float X1;
        internal readonly float Z1;

        internal RetailRoomRect(RoomType type, int ix0, int iz0, int ix1, int iz1)
            : this(type, ix0, iz0, ix1 - 0.5f, iz1 - 0.5f)
        {
        }

        internal RetailRoomRect(RoomType type, float x0, float z0, float x1, float z1)
        {
            Type = type;
            X0 = x0;
            Z0 = z0;
            X1 = x1;
            Z1 = z1;
        }

        internal float Width => X1 - X0;
        internal float Depth => Z1 - Z0;
    }

    internal readonly struct RetailSeatZone
    {
        internal readonly float[] TableCentres;
        internal readonly float Z;

        internal RetailSeatZone(float[] tableCentres, float z)
        {
            TableCentres = tableCentres;
            Z = z;
        }
    }

    internal readonly struct RetailFixturePlacement
    {
        internal readonly RetailPrefab Prefab;
        internal readonly RoomType RoomType;
        internal readonly float X;
        internal readonly float Z;
        internal readonly float Yaw;
        internal readonly float XMin;
        internal readonly float ZMin;
        internal readonly float XMax;
        internal readonly float ZMax;

        internal RetailFixturePlacement(RetailPrefab prefab, RoomType roomType,
            float xMin, float zMin, float xMax, float zMax)
        {
            Prefab = prefab;
            RoomType = roomType;
            XMin = xMin;
            ZMin = zMin;
            XMax = xMax;
            ZMax = zMax;
            X = (xMin + xMax) * 0.5f;
            Z = (zMin + zMax) * 0.5f;
            Yaw = 0f;
        }
    }

    internal sealed class RetailFixtureZone
    {
        internal string Role;
        internal RetailFixtureZoneKind Kind;
        internal float XMin;
        internal float XMax;
        internal float ZMin;
        internal float ZMax;
        internal float Anchor;
        internal float Tolerance;
        internal float MinCoverage;
        internal int Count;
        internal float[] Centres;
        internal RetailFixtureAxis Axis;
    }

    internal sealed class RetailFixturePlan
    {
        internal readonly List<RetailFixturePlacement> Placements = new();
        internal readonly List<RetailFixtureZone> Zones = new();
    }

    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>One opted-in building kind: its stable name, lot type, window rule and floor layout.</summary>
        private readonly struct RetailKind
        {
            internal readonly string Kind;
            internal readonly CityDistrictType LotType;
            internal readonly RetailWindowRule Windows;
            internal readonly Func<IReadOnlyList<RetailRoomRect>, RetailFixturePlan> Layout;

            internal RetailKind(string kind, CityDistrictType lotType, RetailWindowRule windows,
                Func<IReadOnlyList<RetailRoomRect>, RetailFixturePlan> layout)
            {
                Kind = kind;
                LotType = lotType;
                Windows = windows;
                Layout = layout;
            }
        }
    }

    /// <summary>Maps a perimeter ring segment to the wall it lies on and the cell just inside it.</summary>
    internal static class RetailPerimeter
    {
        internal static bool TryCellAt(int segmentIndex, int levelWidth, int levelDepth,
            out RetailFixtureWall side, out int ix, out int iz)
        {
            ix = -1;
            iz = -1;
            side = default;
            if (levelWidth <= 0 || levelDepth <= 0 || segmentIndex < 0)
                return false;

            if (segmentIndex < levelWidth)
            {
                side = RetailFixtureWall.South;
                ix = segmentIndex;
                iz = 0;
                return true;
            }

            segmentIndex -= levelWidth;
            if (segmentIndex < levelWidth)
            {
                side = RetailFixtureWall.North;
                ix = segmentIndex;
                iz = levelDepth - 1;
                return true;
            }

            segmentIndex -= levelWidth;
            if (segmentIndex < levelDepth)
            {
                side = RetailFixtureWall.West;
                ix = 0;
                iz = segmentIndex;
                return true;
            }

            segmentIndex -= levelDepth;
            if (segmentIndex >= levelDepth)
                return false;
            side = RetailFixtureWall.East;
            ix = levelWidth - 1;
            iz = segmentIndex;
            return true;
        }
    }

    internal sealed partial class RetailFixtureBuilder
    {
        /// <summary>World units per grid cell; room rects are in cells, placements in world units.</summary>
        internal const float CellSize = 3f;

        private readonly RetailPrefab _gondola;
        private readonly RetailPrefab _table;
        private readonly RetailPrefab _chair;

        internal RetailFixtureBuilder(RetailPrefab gondola, RetailPrefab table, RetailPrefab chair)
        {
            _gondola = gondola;
            _table = table;
            _chair = chair;
        }

        internal List<RetailFixturePlacement> PlaceGondolaRuns(RetailRoomRect room, int count,
            float runLength, RetailFixtureAxis axis, float[] centres)
        {
            var result = new List<RetailFixturePlacement>(count);
            var used = Math.Min(count, centres?.Length ?? 0);
            for (var i = 0; i < used; i++)
            {
                if (axis == RetailFixtureAxis.Z)
                {
                    var x = centres[i];
                    var x0 = x - _gondola.Width * 0.5f;
                    result.Add(Add(_gondola, room.Type, x0, room.Z0, x0 + _gondola.Width,
                        room.Z0 + runLength));
                }
                else
                {
                    var z = centres[i];
                    var z0 = z - _gondola.Width * 0.5f;
                    result.Add(Add(_gondola, room.Type, room.X0, z0, room.X0 + runLength,
                        z0 + _gondola.Width));
                }
            }

            return result;
        }

        internal List<RetailFixturePlacement> PlaceWallCases(RetailRoomRect room, RetailFixtureWall side,
            float from, float to, RetailPrefab prefab)
        {
            var stride = prefab.Pitch > 0f ? prefab.Pitch : prefab.Width;
            var count = stride > 0f ? (int)Math.Round((to - from) / stride) : 1;
            count = Math.Max(1, count);
            var result = new List<RetailFixturePlacement>(count);
            for (var i = 0; i < count; i++)
            {
                var a = from + i * stride;
                var b = a + prefab.Width;
                if (b > to + 0.001f)
                    break;
                AddWall(result, prefab, room, side, a, b);
            }

            return result;
        }

        internal List<RetailFixturePlacement> PlaceCheckouts(RetailRoomRect room, int count,
            RetailFixtureWall front, float from, float to, RetailPrefab prefab)
        {
            count = Math.Max(1, count);
            var width = (to - from) / count;
            var result = new List<RetailFixturePlacement>(count);
            for (var i = 0; i < count; i++)
            {
                var a = from + i * width;
                var b = a + width;
                if (front == RetailFixtureWall.South)
                    result.Add(Add(prefab, room.Type, a, room.Z0, b, room.Z0 + prefab.Depth));
                else
                    result.Add(Add(prefab, room.Type, a, room.Z1 - prefab.Depth, b, room.Z1));
            }

            return result;
        }

        internal List<RetailFixturePlacement> PlaceWallCounter(RetailRoomRect room,
            RetailFixtureWall side, RetailSpan span, RetailPrefab prefab)
        {
            var stride = prefab.Pitch > 0f ? prefab.Pitch : prefab.Depth;
            var count = stride > 0f ? (int)Math.Round((span.To - span.From) / stride) : 1;
            count = Math.Max(1, count);
            var result = new List<RetailFixturePlacement>(count);
            for (var i = 0; i < count; i++)
            {
                var a = span.From + i * stride;
                var b = a + stride;
                if (b > span.To + 0.001f)
                    break;
                if (side == RetailFixtureWall.West)
                    result.Add(Add(prefab, room.Type, room.X0, a, room.X0 + prefab.Width, b));
                else
                    result.Add(Add(prefab, room.Type, room.X1 - prefab.Width, a, room.X1, b));
            }

            return result;
        }

        internal List<RetailFixturePlacement> PlaceSeating(RetailRoomRect room, int tables,
            int chairsPerTable, RetailSeatZone zone)
        {
            var result = new List<RetailFixturePlacement>();
            var used = Math.Min(tables, zone.TableCentres?.Length ?? 0);
            for (var t = 0; t < used; t++)
            {
                var centre = zone.TableCentres[t];
                var tableX0 = centre - _table.Width * 0.5f;
                var tableZ0 = zone.Z - _table.Depth * 0.5f;
                result.Add(Add(_table, room.Type, tableX0, tableZ0,
                    tableX0 + _table.Width, tableZ0 + _table.Depth));

                for (var c = 0; c < chairsPerTable; c++)
                {
                    AddChair(result, room, centre, zone.Z, c);
                }
            }

            return result;
        }

        private void AddChair(List<RetailFixturePlacement> result, RetailRoomRect room, float centreX,
            float centreZ, int index)
        {
            var gap = 0.05f;
            if (index == 0)
            {
                var x0 = centreX - _table.Width * 0.5f - gap - _chair.Width;
                result.Add(Add(_chair, room.Type, x0, centreZ - _chair.Depth * 0.5f,
                    x0 + _chair.Width, centreZ + _chair.Depth * 0.5f));
                return;
            }

            if (index == 1)
            {
                var x0 = centreX + _table.Width * 0.5f + gap;
                result.Add(Add(_chair, room.Type, x0, centreZ - _chair.Depth * 0.5f,
                    x0 + _chair.Width, centreZ + _chair.Depth * 0.5f));
                return;
            }

            var z0 = index == 2
                ? centreZ - _table.Depth * 0.5f - gap - _chair.Depth
                : centreZ + _table.Depth * 0.5f + gap;
            result.Add(Add(_chair, room.Type, centreX - _chair.Width * 0.5f, z0,
                centreX + _chair.Width * 0.5f, z0 + _chair.Depth));
        }

        private static void AddWall(List<RetailFixturePlacement> result, RetailPrefab prefab,
            RetailRoomRect room, RetailFixtureWall side, float a, float b)
        {
            const float gap = 0.02f;
            switch (side)
            {
                case RetailFixtureWall.North:
                    result.Add(Add(prefab, room.Type, a, room.Z1 - gap - prefab.Depth, b, room.Z1 - gap));
                    break;
                case RetailFixtureWall.South:
                    result.Add(Add(prefab, room.Type, a, room.Z0 + gap, b, room.Z0 + gap + prefab.Depth));
                    break;
                case RetailFixtureWall.West:
                    result.Add(Add(prefab, room.Type, room.X0 + gap, a, room.X0 + gap + prefab.Depth, b));
                    break;
                default:
                    result.Add(Add(prefab, room.Type, room.X1 - gap - prefab.Depth, a, room.X1 - gap, b));
                    break;
            }
        }

        private static RetailFixturePlacement Add(RetailPrefab prefab, RoomType type,
            float x0, float z0, float x1, float z1)
        {
            return new RetailFixturePlacement(prefab, type, x0 * CellSize, z0 * CellSize,
                x1 * CellSize, z1 * CellSize);
        }
    }
}
#endif
