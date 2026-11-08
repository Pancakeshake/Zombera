#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    internal enum HospitalBayKind
    {
        Room,
        Cutout
    }

    internal enum HospitalWc
    {
        None,
        ExteriorCorner,
        CorridorCorner
    }

    internal sealed class HospitalRoomSpec
    {
        internal readonly RoomType Type;
        internal readonly string Name;
        internal readonly int Width;
        internal readonly int GrowPriority;
        internal readonly HospitalWc Wc;
        internal readonly int GapBefore;

        internal HospitalRoomSpec(RoomType type, string name, int width, int growPriority,
            HospitalWc wc = HospitalWc.None, int gapBefore = 0)
        {
            Type = type;
            Name = name;
            Width = width;
            GrowPriority = growPriority;
            Wc = wc;
            GapBefore = gapBefore;
        }

        internal int MinWidth => Wc == HospitalWc.None ? Mathf.Max(1, Width - 1) : Mathf.Max(3, Width - 1);
    }

    internal sealed class HospitalLevelForm
    {
        internal readonly string CorridorName;
        internal readonly List<HospitalRoomSpec> Front;
        internal readonly List<HospitalRoomSpec> Back;
        internal readonly int LiftAfter;

        internal HospitalLevelForm(string corridorName, HospitalRoomSpec[] front, HospitalRoomSpec[] back,
            int liftAfter)
        {
            CorridorName = corridorName;
            Front = new List<HospitalRoomSpec>(front);
            Back = new List<HospitalRoomSpec>(back);
            LiftAfter = liftAfter;
        }
    }

    internal sealed class HospitalForm
    {
        internal const int Depth = 5;
        internal const int MinWidth = 22;
        internal const int MaxWidth = 25;
        internal const int ReferenceWidth = 24;
        internal const int FrontZ0 = 0;
        internal const int FrontZ1 = 2;
        internal const int CorridorZ = 2;
        internal const int BackZ0 = 3;
        internal const int BackZ1 = 5;
        internal const int WestLobbyWidth = 2;
        internal const int EastLobbyWidth = 1;
        internal const int BayX0 = 0;
        internal const int BayX1 = 3;
        internal const int BayZ0 = 3;
        internal const int BayZ1 = 5;
        internal const int LiftWidth = 2;
        internal const int LiftZ0 = 3;
        internal const int LiftZ1 = 5;

        internal readonly HospitalBayKind BayKind;
        internal readonly HospitalLevelForm[] Levels;

        internal HospitalForm(HospitalBayKind bayKind, HospitalLevelForm[] levels)
        {
            BayKind = bayKind;
            Levels = levels;
        }

        internal int BandStart => 1 + WestLobbyWidth;
        internal int BandEnd(int width) => width - 1 - EastLobbyWidth;
        internal int LiftX(int width) => width / 2;
    }

    internal readonly struct HospitalPlacedRoom
    {
        internal readonly HospitalRoomSpec Spec;
        internal readonly int X0;
        internal readonly int X1;

        internal HospitalPlacedRoom(HospitalRoomSpec spec, int x0, int x1)
        {
            Spec = spec;
            X0 = x0;
            X1 = x1;
        }
    }

    internal sealed class HospitalFormLayout
    {
        internal readonly HospitalLevelForm Form;
        internal readonly List<HospitalPlacedRoom> Front;
        internal readonly List<HospitalPlacedRoom> BackWest;
        internal readonly List<HospitalPlacedRoom> BackEast;
        internal readonly int LiftX;

        internal HospitalFormLayout(HospitalLevelForm form, List<HospitalPlacedRoom> front,
            List<HospitalPlacedRoom> backWest, List<HospitalPlacedRoom> backEast, int liftX)
        {
            Form = form;
            Front = front;
            BackWest = backWest;
            BackEast = backEast;
            LiftX = liftX;
        }
    }

    internal static class HospitalForms
    {
        private static readonly HospitalForm V2 = BuildV2();

        internal static bool TryGet(int width, int depth, out HospitalForm form)
        {
            form = depth == HospitalForm.Depth && width >= HospitalForm.MinWidth &&
                   width <= HospitalForm.MaxWidth
                ? V2
                : null;
            return form != null;
        }

        internal static bool TryFit(HospitalForm form, int width, out List<HospitalFormLayout> levels)
        {
            levels = null;
            if (form == null || width < HospitalForm.MinWidth || width > HospitalForm.MaxWidth)
                return false;

            var liftX = form.LiftX(width);
            var frontWidth = width - 5;
            var westWidth = liftX - 3;
            var eastWidth = width - 2 - (liftX + 2);
            var fitted = new List<HospitalFormLayout>(form.Levels.Length);
            foreach (var level in form.Levels)
            {
                var front = FitRun(level.Front, 3, frontWidth);
                var westSpecs = level.Back.GetRange(0, level.LiftAfter);
                var eastSpecs = level.Back.GetRange(level.LiftAfter, level.Back.Count - level.LiftAfter);
                var west = FitRun(westSpecs, 3, westWidth);
                var east = FitRun(eastSpecs, liftX + 2, eastWidth);
                if (front == null || west == null || east == null)
                    return false;
                fitted.Add(new HospitalFormLayout(level, front, west, east, liftX));
            }

            levels = fitted;
            return true;
        }

        private static List<HospitalPlacedRoom> FitRun(List<HospitalRoomSpec> specs, int startX, int targetWidth)
        {
            var widths = new int[specs.Count];
            var occupied = 0;
            for (var i = 0; i < specs.Count; i++)
            {
                widths[i] = specs[i].Width;
                occupied += specs[i].GapBefore + specs[i].Width;
            }

            var delta = targetWidth - occupied;
            while (delta > 0)
            {
                var i = PickGrow(specs, widths);
                if (i < 0)
                    return null;
                widths[i]++;
                delta--;
            }

            while (delta < 0)
            {
                var i = PickShrink(specs, widths);
                if (i < 0)
                    return null;
                widths[i]--;
                delta++;
            }

            var placed = new List<HospitalPlacedRoom>(specs.Count);
            var x = startX;
            for (var i = 0; i < specs.Count; i++)
            {
                x += specs[i].GapBefore;
                placed.Add(new HospitalPlacedRoom(specs[i], x, x + widths[i]));
                x += widths[i];
            }

            return placed;
        }

        private static int PickGrow(List<HospitalRoomSpec> specs, int[] widths)
        {
            var best = -1;
            for (var i = 0; i < specs.Count; i++)
            {
                if (best < 0 || specs[i].GrowPriority > specs[best].GrowPriority ||
                    (specs[i].GrowPriority == specs[best].GrowPriority && widths[i] > widths[best]))
                    best = i;
            }

            return best;
        }

        private static int PickShrink(List<HospitalRoomSpec> specs, int[] widths)
        {
            var best = -1;
            for (var i = 0; i < specs.Count; i++)
            {
                if (widths[i] <= specs[i].MinWidth)
                    continue;
                if (best < 0 || specs[i].GrowPriority < specs[best].GrowPriority ||
                    (specs[i].GrowPriority == specs[best].GrowPriority && widths[i] > widths[best]))
                    best = i;
            }

            return best;
        }

        internal static List<(int ax, int az, int bx, int bz)> DoorsFor(HospitalForm form,
            HospitalFormLayout layout, int level)
        {
            var doors = new List<(int ax, int az, int bx, int bz)>();
            AddBandDoors(doors, layout.Front, 1, 2, true);
            AddBandDoors(doors, layout.BackWest, 2, 3, false);
            AddBandDoors(doors, layout.BackEast, 2, 3, false);
            doors.Add((layout.LiftX, 2, layout.LiftX, 3));
            if (level == 0 && form.BayKind == HospitalBayKind.Room)
            {
                var bayCenter = HospitalForm.BayX0 + (HospitalForm.BayX1 - HospitalForm.BayX0) / 2;
                doors.Add((bayCenter, HospitalForm.CorridorZ, bayCenter, HospitalForm.BayZ0));
            }
            return doors;
        }

        private static void AddBandDoors(List<(int ax, int az, int bx, int bz)> doors,
            List<HospitalPlacedRoom> placed, int corridorLowZ, int corridorHighZ, bool front)
        {
            foreach (var room in placed)
            {
                var mid = (room.X0 + room.X1 - 1) / 2;
                doors.Add((mid, corridorLowZ, mid, corridorHighZ));
                if (room.Spec.Wc == HospitalWc.None)
                    continue;
                var wcX = room.X1 - 1;
                var wcZ = front ? 0 : 3;
                doors.Add((wcX, wcZ, wcX, wcZ + 1));
            }
        }

        private static HospitalForm BuildV2()
        {
            var levels = new[]
            {
                new HospitalLevelForm("Corridor", Front0(), Back0(), 3),
                new HospitalLevelForm("Sterile corridor", Front1(), Back1(), 2),
                new HospitalLevelForm("Corridor", Front2(), Back2(), 2),
                new HospitalLevelForm("Corridor", Front3(), Back3(), 2)
            };
            return new HospitalForm(HospitalBayKind.Cutout, levels);
        }

        private static HospitalRoomSpec[] Front0() => new[]
        {
            R(RoomType.Storage, "Store", 1, 2),
            R(RoomType.Waiting, "Waiting", 7, 9),
            R(RoomType.Reception, "Reception", 4, 9),
            R(RoomType.Waiting, "Waiting", 2, 9),
            R(RoomType.ExamRoom, "Exam 1", 2, 3),
            R(RoomType.ExamRoom, "Exam 2", 3, 3)
        };

        private static HospitalRoomSpec[] Back0() => new[]
        {
            R(RoomType.Emergency, "Emergency", 3, 6),
            R(RoomType.Emergency, "Resus", 2, 4),
            R(RoomType.Imaging, "CT", 4, 3),
            R(RoomType.Imaging, "X-ray", 3, 4),
            R(RoomType.Bathroom, "WC", 1, 1),
            R(RoomType.Laboratory, "Lab", 2, 5),
            R(RoomType.Stockroom, "Stores", 2, 2)
        };

        private static HospitalRoomSpec[] Front1() => new[]
        {
            R(RoomType.Recovery, "Pre-op", 6, 4),
            R(RoomType.NurseStation, "Nurse", 3, 9, gapBefore: 1),
            R(RoomType.Recovery, "Recovery", 8, 4, gapBefore: 1)
        };

        private static HospitalRoomSpec[] Back1() => new[]
        {
            R(RoomType.Scrub, "Scrub", 3, 5),
            R(RoomType.OperatingTheatre, "Theatre 1", 6, 6),
            R(RoomType.OperatingTheatre, "Theatre 2", 4, 6),
            R(RoomType.CleanUtility, "Clean utility", 1, 3),
            R(RoomType.DirtyUtility, "Dirty utility", 1, 3),
            R(RoomType.ChangeRoom, "Changing", 2, 3)
        };

        private static HospitalRoomSpec[] Front2() => new[]
        {
            R(RoomType.Pharmacy, "Medication", 2, 5),
            R(RoomType.CleanUtility, "Clean utility", 2, 3),
            R(RoomType.DirtyUtility, "Dirty utility", 2, 3),
            R(RoomType.NurseStation, "Nurses", 3, 9, gapBefore: 1),
            R(RoomType.Ward, "Single", 3, 6, HospitalWc.ExteriorCorner, 1),
            R(RoomType.Ward, "Single", 3, 6, HospitalWc.ExteriorCorner),
            R(RoomType.Lounge, "Lounge", 2, 4)
        };

        private static HospitalRoomSpec[] Back2() => new[]
        {
            R(RoomType.Ward, "2-bed", 4, 7, HospitalWc.CorridorCorner),
            R(RoomType.Ward, "2-bed", 5, 8, HospitalWc.CorridorCorner),
            R(RoomType.Ward, "2-bed", 4, 7, HospitalWc.CorridorCorner),
            R(RoomType.Ward, "2-bed", 4, 7, HospitalWc.CorridorCorner)
        };

        private static HospitalRoomSpec[] Front3() => new[]
        {
            R(RoomType.StaffRoom, "Staff", 3, 4),
            R(RoomType.CleanUtility, "Clean utility", 2, 3),
            R(RoomType.DirtyUtility, "Dirty utility", 2, 3),
            R(RoomType.NurseStation, "Nurses", 3, 9),
            R(RoomType.Ward, "Single", 3, 6, HospitalWc.ExteriorCorner),
            R(RoomType.Ward, "Single", 3, 6, HospitalWc.ExteriorCorner),
            R(RoomType.Lounge, "Lounge", 3, 4)
        };

        private static HospitalRoomSpec[] Back3() => new[]
        {
            R(RoomType.Ward, "2-bed", 4, 7, HospitalWc.CorridorCorner),
            R(RoomType.Ward, "2-bed", 5, 8, HospitalWc.CorridorCorner),
            R(RoomType.Ward, "2-bed", 3, 6, HospitalWc.CorridorCorner),
            R(RoomType.Ward, "2-bed", 3, 6, HospitalWc.CorridorCorner),
            R(RoomType.Physio, "Physio", 2, 4)
        };

        private static HospitalRoomSpec R(RoomType type, string name, int width, int priority,
            HospitalWc wc = HospitalWc.None, int gapBefore = 0) =>
            new(type, name, width, priority, wc, gapBefore);
    }

    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>Places one v2 hospital floor from the form data. Null form means the caller falls back.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceHospitalFormRooms(
            GenerationContext context, int level, HospitalForm form)
        {
            var width = context.Plan.Width;
            var depth = context.Plan.Depth;
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (!HospitalForms.TryFit(form, width, out var levels) || level < 0 || level >= levels.Count)
                return (rooms, roomAt);
            var layout = levels[level];

            if (level == 0 && form.BayKind == HospitalBayKind.Room)
                AddLargeRoom(rooms, roomAt, HospitalForm.BayX0, HospitalForm.BayZ0,
                    HospitalForm.BayX1, HospitalForm.BayZ1, "Ambulance bay", RoomType.Garage);

            AddLargeRoom(rooms, roomAt, layout.LiftX, HospitalForm.LiftZ0,
                layout.LiftX + HospitalForm.LiftWidth, HospitalForm.LiftZ1, "Lift", RoomType.LiftShaft);

            PlaceHospitalBand(rooms, roomAt, layout.Front, HospitalForm.FrontZ0, HospitalForm.FrontZ1);
            PlaceHospitalBand(rooms, roomAt, layout.BackWest, HospitalForm.BackZ0, HospitalForm.BackZ1);
            PlaceHospitalBand(rooms, roomAt, layout.BackEast, HospitalForm.BackZ0, HospitalForm.BackZ1);

            var hall = rooms.Count;
            rooms.Add(new RoomRegion(0, 0, width, depth, layout.Form.CorridorName, RoomType.Hallway));
            ClaimHospitalHall(roomAt, hall, context, level, width, depth);
            return (rooms, roomAt);
        }

        private static void PlaceHospitalBand(List<RoomRegion> rooms, int[,] roomAt,
            List<HospitalPlacedRoom> placed, int z0, int z1)
        {
            foreach (var room in placed)
            {
                AddLargeRoom(rooms, roomAt, room.X0, z0, room.X1, z1, room.Spec.Name, room.Spec.Type);
                if (room.Spec.Wc == HospitalWc.None)
                    continue;
                var wcX = room.X1 - 1;
                var wc = rooms.Count;
                rooms.Add(new RoomRegion(wcX, z0, wcX + 1, z0 + 1, "WC", RoomType.Bathroom));
                roomAt[wcX, z0] = wc;
            }
        }

        private static void ClaimHospitalHall(int[,] roomAt, int hall, GenerationContext context,
            int level, int width, int depth)
        {
            var stairCells = new HashSet<(int ix, int iz)>();
            foreach (var tr in context.Plan.StairTransitions)
                if (tr.LowerLevel == level || tr.LowerLevel + 1 == level)
                    stairCells.Add((tr.Ix, tr.Iz));

            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
            {
                if (roomAt[x, z] >= 0 || stairCells.Contains((x, z)) ||
                    IsCut(context.Plan, level, x, z))
                    continue;
                roomAt[x, z] = hall;
            }
        }
    }
}
#endif
