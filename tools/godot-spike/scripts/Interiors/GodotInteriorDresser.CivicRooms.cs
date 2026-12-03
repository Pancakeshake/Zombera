// Site-specific furniture groups in authored civic rooms. Genuine door and stair clearances
// are applied by the same fitter as the rest of the active cutaway.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private static readonly Vector3 BookStackSize = new(1.66f, 1.72f, .60f);
        private static readonly Vector3 CarrelSize = new(1.20f, 1.07f, 1.06f);
        private static readonly Vector3 CouchSize = new(1.91f, .88f, .85f);
        private static readonly Vector3 CartSize = new(.58f, .962f, .39f);
        private static readonly Vector3 CafePairSize = new(.80f, .855f, 1.51f);
        private static readonly Vector3 ActivitySize = new(1.10f, .59f, 1.20f);
        private static readonly Vector3 ScreenSize = new(5.60f, 2.48f, .34f);
        private static readonly Vector3 CinemaRowSize = new(2.31f, .96f, .58f);
        private delegate bool PlaceCivicAt(string key, Vector3 size, float x, float z, float yaw);

        private string PlaceCivicRoom(CutawayRoomInfo room, Basis rot, Vector3 origin,
            float maxX, float maxZ)
        {
            if (_activeBuildingIsResidential) return null;
            bool Wall(string key, Vector3 size, int side = 0, float baseY = 0f) =>
                TryPlaceFixtureInRoom(key, size, side, baseY, room, rot, origin, maxX, maxZ);
            bool At(string key, Vector3 size, float x, float z, float yaw) =>
                TryEmitRealPropInRoom(key, rot, origin, x, 0f, z, yaw, size, room.CenterX, room.CenterZ,
                    room.Width, room.Depth, maxX, maxZ, exactPosition: true);
            return (_authoredKitId, room.Role) switch
            {
                ("library", "Library") => FitLibrary(room, At, Wall),
                ("clinic", "ExamRoom") => FitExamBay(Wall),
                ("cafe", "Dining") => FitCivicTables(room, At, "civic-cafe-pair", CafePairSize, 1.05f),
                ("twin-cinema", "Auditorium") => FitAuditorium(room, At),
                ("kindergarten", "Classroom") => FitCivicTables(room, At, "civic-activity-table", ActivitySize, 1.15f),
                _ => FitPublicProgram(room, At, Wall)
            };
        }

        private static string FitExamBay(PlaceFixture wall)
        {
            if (!wall("civic-exam-couch", CouchSize)) return null;
            wall("civic-instrument-cart", CartSize, 2);
            return "civic-exam-couch";
        }

        private static string FitLibrary(CutawayRoomInfo room, PlaceCivicAt at, PlaceFixture wall)
        {
            bool reading = room.RoomId.Contains("quiet_reading", StringComparison.Ordinal);
            string key = reading ? "civic-reading-carrel" : "civic-book-stack";
            var size = reading ? CarrelSize : BookStackSize;
            var placed = FitCivicTables(room, at, key, size, 1.22f);
            if (placed == null && wall(key, size)) placed = key;
            if (placed == null) return null;
            string other = reading ? "civic-book-stack" : "civic-reading-carrel";
            wall(other, reading ? BookStackSize : CarrelSize, 2);
            return key;
        }

        // Center both axes as a group. Access gaps are measured from the full seated/shelf envelope.
        private static string FitCivicTables(CutawayRoomInfo room, PlaceCivicAt at, string key, Vector3 size, float aisle)
        {
            float pitchX = size.X + aisle, pitchZ = size.Z + aisle;
            int columns = Mathf.Clamp(Mathf.FloorToInt((room.Width - .85f) / pitchX), 1, 6);
            int rows = Mathf.Clamp(Mathf.FloorToInt((room.Depth - .85f) / pitchZ), 1, 6);
            int count = 0;
            for (int row = 0; row < rows; row++)
            for (int col = 0; col < columns; col++)
            {
                float x = room.CenterX + (col - (columns - 1) * .5f) * pitchX;
                float z = room.CenterZ + (row - (rows - 1) * .5f) * pitchZ;
                if (at(key, size, x, z, row % 2 * 180f)) count++;
            }
            return count > 0 ? key : null;
        }

        private string FitAuditorium(CutawayRoomInfo room, PlaceCivicAt at)
        {
            float entryZ = 0;
            int entries = 0;
            foreach (var door in _activeInteriorDoors)
            {
                if (!room.Contains(door.LocalX, door.LocalZ, .35f)) continue;
                entryZ += door.LocalZ;
                entries++;
            }
            float back = entries == 0 || entryZ >= room.CenterZ * entries ? 1f : -1f;
            if (!TryFitScreen(room, at, back))
            {
                back = -back;
                if (!TryFitScreen(room, at, back)) return null;
            }
            float yaw = back > 0f ? 0f : 180f;
            const float rowPitch = 1.62f;
            int rows = Mathf.Clamp(Mathf.FloorToInt((room.Depth - 4.7f) / rowPitch), 1, 8);
            int banks = Mathf.Clamp(Mathf.FloorToInt((room.Width * .5f - 1.5f) / (CinemaRowSize.X + 1.02f)), 1, 3);
            for (int row = 0; row < rows; row++)
            {
                float z = room.CenterZ + back * (room.Depth * -.5f + 3.5f + row * rowPitch);
                FitCinemaRow(room, at, banks, z, yaw);
            }
            return "civic-cinema-screen";
        }

        private static bool TryFitScreen(CutawayRoomInfo room, PlaceCivicAt at, float back)
        {
            var z = room.CenterZ - back * (room.Depth * .5f - .72f);
            return at("civic-cinema-screen", ScreenSize, room.CenterX, z, back > 0f ? 0f : 180f);
        }

        private static void FitCinemaRow(CutawayRoomInfo room, PlaceCivicAt at, int banks, float z, float yaw)
        {
            for (int side = -1; side <= 1; side += 2)
            for (int bank = 0; bank < banks; bank++)
            {
                float edge = .76f + bank * (CinemaRowSize.X + 1.02f);
                float x = room.CenterX + side * (edge + CinemaRowSize.X * .5f);
                at("civic-cinema-row", CinemaRowSize, x, z, yaw);
            }
        }
    }
}
