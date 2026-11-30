// IndoorActivitySim.MultiFloor.cs — Real building layout matching, per-floor resident distribution,
// real room targeting, and multi-floor staircase navigation/climbing simulation for every floor.

using System;
using System.Collections.Generic;

namespace ZomberaOrchHub.WorldSim
{
    public sealed partial class IndoorActivitySim
    {
        private enum MovePhase
        {
            AtRoom = 0,
            WalkToStair = 1,
            ClimbingStair = 2,
            WalkToRoom = 3
        }

        private sealed class IndoorActorState
        {
            public int PersonId;
            public int BuildingIdx;
            public int HomeFloor;
            public int CurrentFloor;
            public int TargetFloor;
            public string TargetRoomId = "";
            public string TargetRoomLabel = "Room";
            public float Lx, Ly, Lz;
            public float DirX, DirZ = 1f;
            public float DestLx, DestLz;
            public float Speed;
            public MovePhase Phase;
            public IndoorStairDef ActiveStair;
            public float StairBaseY;
            public bool StairAscending;
            public float StairT;
            public int LastSlot = int.MinValue;
            public bool Initialized;
        }

        private readonly IndoorLayoutLibrary _layouts;
        private readonly IndoorLayoutDef[] _buildingLayouts;
        private readonly Dictionary<int, List<ResidentRef>> _extraFloorResidents = new();
        private readonly Dictionary<long, IndoorActorState> _actorStates = new();
        private readonly HashSet<int> _activeTrackedBuildings = new();

        public IndoorLayoutDef GetLayoutForBuilding(int buildingIdx)
        {
            if (buildingIdx < 0 || buildingIdx >= _buildingLayouts.Length) return null;
            return _buildingLayouts[buildingIdx];
        }

        private void MatchAllBuildingLayouts()
        {
            for (var i = 0; i < _buildings.Count; i++)
                _buildingLayouts[i] = _layouts.MatchForBuilding(_buildings[i]);
        }

        public void Step(float dt, float simHours, float outbreak)
        {
            if (dt <= 0f || _activeTrackedBuildings.Count == 0) return;
            var stepDt = Math.Clamp(dt, 0.01f, 0.25f);
            foreach (var bi in _activeTrackedBuildings)
            {
                if (bi < 0 || bi >= _buildings.Count) continue;
                var b = _buildings[bi];
                var layout = _buildingLayouts[bi];
                if (layout == null) continue;
                var occupants = CollectCurrentOccupants(bi, simHours, outbreak);
                var dtos = ResolveOccupantStates(occupants, b, layout, simHours, outbreak);
                AdvanceBuildingActors(bi, b, layout, dtos, simHours, stepDt);
            }
        }

        private List<ResidentRef> GetOrCreateFloorResidents(int buildingIdx, IndoorLayoutDef layout, int existingCount)
        {
            if (layout == null || layout.Storeys <= 1) return null;
            // Ensure multi-storey buildings simulate living occupants across EVERY floor (capped sensibly for towers)
            var wantMin = Math.Min(layout.Storeys * 2, 24);
            if (existingCount >= wantMin) return null;
            if (_extraFloorResidents.TryGetValue(buildingIdx, out var cached)) return cached;

            var need = wantMin - existingCount;
            var list = new List<ResidentRef>(need);
            for (var k = 0; k < need; k++)
            {
                var pid = 900_000_000 + buildingIdx * 64 + k;
                list.Add(new ResidentRef
                {
                    PersonId = pid,
                    HouseholdId = 500_000 + buildingIdx * 16 + (k / 2),
                    HomeBuildingIdx = buildingIdx,
                    WorkBuildingIdx = -1,
                    BodyIdx = (int)(unchecked((uint)pid) % 12u),
                    Barricaded = false,
                    Name = NameForPerson(pid),
                    Sex = SexForPerson(pid),
                    Occupation = ResidentialOccupations[unchecked((uint)pid) % (uint)ResidentialOccupations.Length]
                });
            }
            _extraFloorResidents[buildingIdx] = list;
            return list;
        }

        private void AdvanceBuildingActors(
            int buildingIdx, WorldSimBuildingMeta b, IndoorLayoutDef layout,
            List<WorldSimResidentDto> residents, float simHours, float dt)
        {
            var timeSlot = (int)MathF.Floor(simHours * 3f);
            var pairTargets = new Dictionary<long, (int Floor, IndoorRoomDef Room)>();

            // Assign target floor + real room for every resident, keeping talking partners on the same floor/room
            for (var i = 0; i < residents.Count; i++)
            {
                var dto = residents[i];
                var st = GetOrCreateActorState(buildingIdx, dto.PersonId, i, layout);
                var (targetFloor, targetRoom, spotX, spotZ, faceX, faceZ) =
                    ResolveRoomTarget(st, dto, i, layout, timeSlot, pairTargets);

                if (!st.Initialized)
                {
                    InitializeActorOnLayout(st, layout, targetFloor, targetRoom, spotX, spotZ, faceX, faceZ, i);
                }
                else
                {
                    if (st.TargetFloor != targetFloor || st.TargetRoomId != targetRoom.Id || st.LastSlot != timeSlot)
                    {
                        st.TargetFloor = targetFloor;
                        st.TargetRoomId = targetRoom.Id;
                        st.TargetRoomLabel = targetRoom.Label;
                        st.DestLx = spotX;
                        st.DestLz = spotZ;
                        st.LastSlot = timeSlot;
                        BeginRouteToTarget(st, layout);
                    }
                    if (dt > 0f) StepActorMotion(st, layout, dt, faceX, faceZ);
                }

                ApplyActorPoseToDto(st, b, layout, dto);
            }
        }

        private IndoorActorState GetOrCreateActorState(int buildingIdx, int personId, int ordinal, IndoorLayoutDef layout)
        {
            var key = ((long)buildingIdx << 32) | (uint)personId;
            if (_actorStates.TryGetValue(key, out var st)) return st;
            var storeys = Math.Max(1, layout.Storeys);
            // Distribute residents evenly across EVERY floor (0 .. storeys - 1)
            var homeFloor = ordinal % storeys;
            st = new IndoorActorState
            {
                PersonId = personId,
                BuildingIdx = buildingIdx,
                HomeFloor = homeFloor,
                CurrentFloor = homeFloor,
                TargetFloor = homeFloor
            };
            _actorStates[key] = st;
            return st;
        }

        private (int Floor, IndoorRoomDef Room, float X, float Z, float FaceX, float FaceZ) ResolveRoomTarget(
            IndoorActorState st, WorldSimResidentDto dto, int idx, IndoorLayoutDef layout, int timeSlot,
            Dictionary<long, (int Floor, IndoorRoomDef Room)> pairTargets)
        {
            // Keep paired talkers in the exact same room on the exact same floor, facing each other
            if (dto.Activity == "talking" && dto.PartnerId >= 0)
            {
                var lo = Math.Min(dto.PersonId, dto.PartnerId);
                var hi = Math.Max(dto.PersonId, dto.PartnerId);
                var pKey = ((long)lo << 32) | (uint)hi;
                if (!pairTargets.TryGetValue(pKey, out var shared))
                {
                    var pairFloor = layout.Storeys > 1 ? (pairTargets.Count == 0 ? st.HomeFloor : pairTargets.Count % layout.Storeys) : 0;
                    var picked = PickRealRoom(layout, pairFloor, dto.RoomHint, lo, allowOtherFloor: false);
                    shared = (picked.Level, picked);
                    pairTargets[pKey] = shared;
                }
                var side = dto.PersonId < dto.PartnerId ? -1f : 1f;
                var sep = MathF.Min(0.62f, shared.Room.Width * 0.28f);
                return (shared.Floor, shared.Room, shared.Room.CenterX + side * sep, shared.Room.CenterZ, -side, 0f);
            }

            // Periodically visit another floor (e.g., ground Lobby / upper rooms) so stair traffic stays naturally alive
            var desiredFloor = st.HomeFloor;
            if (layout.Storeys > 1 && idx >= layout.Storeys && HashRoll(dto.PersonId, timeSlot + 19) < 28)
                desiredFloor = (st.HomeFloor + 1 + (HashRoll(dto.PersonId, timeSlot + 31) % Math.Max(1, layout.Storeys - 1))) % layout.Storeys;

            var crossFloor = idx >= layout.Storeys && (dto.Activity == "sleeping" || dto.Activity == "cooking");
            var room = PickRealRoom(layout, desiredFloor, dto.RoomHint, dto.PersonId, allowOtherFloor: crossFloor);
            var ang = ((idx * 2.13f) + (Math.Abs(dto.PersonId) % 11) * 0.57f) % (MathF.PI * 2f);
            var rad = dto.Activity == "sleeping" ? 0f : MathF.Min(room.Width, room.Depth) * 0.22f;
            var (rMinX, rMaxX) = room.BestMaxX > room.BestMinX ? (room.BestMinX, room.BestMaxX) : (room.MinX, room.MaxX);
            var (rMinZ, rMaxZ) = room.BestMaxZ > room.BestMinZ ? (room.BestMinZ, room.BestMaxZ) : (room.MinZ, room.MaxZ);
            var sx = Math.Clamp(room.CenterX + MathF.Cos(ang) * rad, rMinX + 0.35f, MathF.Max(rMinX + 0.35f, rMaxX - 0.35f));
            var sz = Math.Clamp(room.CenterZ + MathF.Sin(ang) * rad, rMinZ + 0.35f, MathF.Max(rMinZ + 0.35f, rMaxZ - 0.35f));
            return (room.Level, room, sx, sz, -MathF.Cos(ang), -MathF.Sin(ang));
        }

        private static IndoorRoomDef PickRealRoom(
            IndoorLayoutDef layout, int preferredFloor, string hint, int seed, bool allowOtherFloor)
        {
            var prefLvl = layout.GetLevel(preferredFloor);
            var hit = MatchRoomOnLevel(prefLvl, hint, seed);
            if (hit != null) return hit;

            // Search other floors for the real matching room (e.g., Bedroom upstairs, Kitchen downstairs in 2F houses!)
            if (allowOtherFloor && layout.Levels.Count > 1)
            {
                for (var offset = 1; offset < layout.Levels.Count; offset++)
                {
                    var up = preferredFloor + offset;
                    if (up < layout.Levels.Count)
                    {
                        var r = MatchRoomOnLevel(layout.Levels[up], hint, seed);
                        if (r != null) return r;
                    }
                    var dn = preferredFloor - offset;
                    if (dn >= 0)
                    {
                        var r = MatchRoomOnLevel(layout.Levels[dn], hint, seed);
                        if (r != null) return r;
                    }
                }
            }

            if (prefLvl != null && prefLvl.Rooms.Count > 0)
                return prefLvl.Rooms[Math.Abs(seed) % prefLvl.Rooms.Count];

            for (var i = 0; i < layout.Levels.Count; i++)
            {
                if (layout.Levels[i].Rooms.Count > 0)
                    return layout.Levels[i].Rooms[Math.Abs(seed) % layout.Levels[i].Rooms.Count];
            }

            return new IndoorRoomDef
            {
                Id = "fallback", Type = "Lounge", Label = "Main Room", Level = Math.Clamp(preferredFloor, 0, Math.Max(0, layout.Storeys - 1)),
                MinX = layout.MinX, MaxX = layout.MaxX, MinZ = layout.MinZ, MaxZ = layout.MaxZ,
                CenterX = layout.CenterX, CenterZ = layout.CenterZ, Width = layout.Width, Depth = layout.Depth
            };
        }

        private static IndoorRoomDef MatchRoomOnLevel(IndoorLevelDef lvl, string hint, int seed)
        {
            if (lvl == null || lvl.Rooms.Count == 0) return null;
            var needle = (hint ?? "").Trim().ToLowerInvariant();
            if (needle.Length == 0) return null;
            List<IndoorRoomDef> matches = null;
            for (var i = 0; i < lvl.Rooms.Count; i++)
            {
                var rm = lvl.Rooms[i];
                var t = (rm.Type + " " + rm.Label).ToLowerInvariant();
                if (RoomMatchesHint(t, needle))
                {
                    matches ??= new List<IndoorRoomDef>(4);
                    matches.Add(rm);
                }
            }
            if (matches == null || matches.Count == 0) return null;
            return matches[Math.Abs(seed) % matches.Count];
        }

        private static bool RoomMatchesHint(string roomText, string needle)
        {
            if (roomText.Contains(needle)) return true;
            return needle switch
            {
                "bedroom" => roomText.Contains("bed") || roomText.Contains("master") || roomText.Contains("dorm") || roomText.Contains("ward"),
                "kitchen" => roomText.Contains("kitchen") || roomText.Contains("dining") || roomText.Contains("cafe") || roomText.Contains("break"),
                "lounge" => roomText.Contains("lounge") || roomText.Contains("living") || roomText.Contains("family") || roomText.Contains("lobby") || roomText.Contains("hall"),
                "bathroom" => roomText.Contains("bath") || roomText.Contains("wc") || roomText.Contains("toilet") || roomText.Contains("ensuite") || roomText.Contains("laundry"),
                "office" => roomText.Contains("office") || roomText.Contains("study") || roomText.Contains("shop") || roomText.Contains("retail") || roomText.Contains("work") || roomText.Contains("desk"),
                _ => false
            };
        }

        private static void InitializeActorOnLayout(
            IndoorActorState st, IndoorLayoutDef layout, int targetFloor, IndoorRoomDef targetRoom,
            float spotX, float spotZ, float faceX, float faceZ, int ordinal)
        {
            st.TargetFloor = targetFloor;
            st.TargetRoomId = targetRoom.Id;
            st.TargetRoomLabel = targetRoom.Label;
            st.DestLx = spotX;
            st.DestLz = spotZ;
            st.DirX = faceX;
            st.DirZ = faceZ;

            // Start ~20% of multi-storey residents actively climbing/descending stairs so stairs are visibly alive!
            if (layout.Storeys > 1 && ordinal >= layout.Storeys && ordinal % 5 == 2)
            {
                var otherFloor = targetFloor > 0 ? targetFloor - 1 : Math.Min(layout.Storeys - 1, targetFloor + 1);
                if (otherFloor != targetFloor)
                {
                    st.CurrentFloor = otherFloor;
                    var nextFloor = st.CurrentFloor + Math.Sign(targetFloor - st.CurrentFloor);
                    st.ActiveStair = layout.FindStair(st.CurrentFloor, nextFloor, out st.StairBaseY, out st.StairAscending);
                    st.Phase = MovePhase.ClimbingStair;
                    st.StairT = 0.25f + (Math.Abs(st.PersonId) % 5) * 0.12f;
                    st.ActiveStair.Evaluate(st.StairBaseY, st.StairAscending, st.StairT, out st.Lx, out st.Ly, out st.Lz, out st.DirX, out st.DirZ);
                    st.Speed = 0.9f;
                    st.Initialized = true;
                    return;
                }
            }

            st.CurrentFloor = targetFloor;
            var lvl = layout.GetLevel(targetFloor);
            st.Lx = spotX;
            st.Ly = lvl != null ? lvl.FloorY : targetFloor * layout.StoreyHeight;
            st.Lz = spotZ;
            st.Phase = MovePhase.AtRoom;
            st.Speed = 0f;
            st.Initialized = true;
        }

        private static void BeginRouteToTarget(IndoorActorState st, IndoorLayoutDef layout)
        {
            if (st.Phase == MovePhase.ClimbingStair) return; // finish active stair flight cleanly
            if (st.CurrentFloor != st.TargetFloor)
            {
                var nextFloor = st.CurrentFloor + Math.Sign(st.TargetFloor - st.CurrentFloor);
                st.ActiveStair = layout.FindStair(st.CurrentFloor, nextFloor, out st.StairBaseY, out st.StairAscending);
                st.Phase = MovePhase.WalkToStair;
                return;
            }
            var dist2 = (st.DestLx - st.Lx) * (st.DestLx - st.Lx) + (st.DestLz - st.Lz) * (st.DestLz - st.Lz);
            st.Phase = dist2 > 0.09f ? MovePhase.WalkToRoom : MovePhase.AtRoom;
        }

        private static void StepActorMotion(IndoorActorState st, IndoorLayoutDef layout, float dt, float faceX, float faceZ)
        {
            const float WalkSpeed = 1.25f;
            const float StairSpeed = 0.92f;

            if (st.Phase == MovePhase.WalkToStair)
            {
                if (st.ActiveStair == null) { BeginRouteToTarget(st, layout); return; }
                var gx = st.StairAscending ? st.ActiveStair.BottomX : st.ActiveStair.TopX;
                var gz = st.StairAscending ? st.ActiveStair.BottomZ : st.ActiveStair.TopZ;
                if (MoveTowardXZ(st, gx, gz, WalkSpeed * dt, out st.Speed))
                {
                    st.Phase = MovePhase.ClimbingStair;
                    st.StairT = 0f;
                }
                return;
            }

            if (st.Phase == MovePhase.ClimbingStair)
            {
                if (st.ActiveStair == null) { st.Phase = MovePhase.WalkToRoom; return; }
                var run = st.ActiveStair.RunLength;
                st.StairT += (StairSpeed * dt) / MathF.Max(1.2f, run);
                st.Speed = StairSpeed;
                if (st.StairT >= 1f)
                {
                    st.StairT = 1f;
                    st.ActiveStair.Evaluate(st.StairBaseY, st.StairAscending, 1f, out st.Lx, out st.Ly, out st.Lz, out st.DirX, out st.DirZ);
                    st.CurrentFloor += st.StairAscending ? 1 : -1;
                    st.CurrentFloor = Math.Clamp(st.CurrentFloor, 0, Math.Max(0, layout.Storeys - 1));
                    var curLvl = layout.GetLevel(st.CurrentFloor);
                    st.Ly = curLvl != null ? curLvl.FloorY : st.CurrentFloor * layout.StoreyHeight;
                    st.ActiveStair = null;
                    if (st.CurrentFloor != st.TargetFloor) BeginRouteToTarget(st, layout);
                    else st.Phase = MovePhase.WalkToRoom;
                }
                else
                {
                    st.ActiveStair.Evaluate(st.StairBaseY, st.StairAscending, st.StairT, out st.Lx, out st.Ly, out st.Lz, out st.DirX, out st.DirZ);
                }
                return;
            }

            if (st.Phase == MovePhase.WalkToRoom)
            {
                var curLvl = layout.GetLevel(st.CurrentFloor);
                st.Ly = curLvl != null ? curLvl.FloorY : st.CurrentFloor * layout.StoreyHeight;
                if (MoveTowardXZ(st, st.DestLx, st.DestLz, WalkSpeed * dt, out st.Speed))
                {
                    st.Phase = MovePhase.AtRoom;
                    st.Speed = 0f;
                    st.DirX = faceX;
                    st.DirZ = faceZ;
                }
                return;
            }

            st.Speed = 0f;
            st.DirX = faceX;
            st.DirZ = faceZ;
        }

        private static bool MoveTowardXZ(IndoorActorState st, float gx, float gz, float maxStep, out float speedOut)
        {
            var dx = gx - st.Lx;
            var dz = gz - st.Lz;
            var dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist <= maxStep + 0.04f)
            {
                st.Lx = gx; st.Lz = gz;
                speedOut = dist > 1e-4f ? 1.1f : 0f;
                return true;
            }
            var nx = dx / dist; var nz = dz / dist;
            st.Lx += nx * maxStep;
            st.Lz += nz * maxStep;
            st.DirX = nx; st.DirZ = nz;
            speedOut = 1.25f;
            return false;
        }

        private static void ApplyActorPoseToDto(
            IndoorActorState st, WorldSimBuildingMeta b, IndoorLayoutDef layout, WorldSimResidentDto dto)
        {
            layout.ToBuildingLocal(b, st.Lx, st.Ly, st.Lz, st.DirX, st.DirZ,
                out var bx, out var by, out var bz, out var byaw);
            dto.Floor = st.CurrentFloor;
            dto.TargetFloor = st.TargetFloor;
            dto.RoomId = st.TargetRoomId;
            dto.RoomLabel = st.TargetRoomLabel;
            dto.OnStairs = st.Phase == MovePhase.ClimbingStair;
            dto.LocalX = MathF.Round(bx, 3);
            dto.LocalY = MathF.Round(by, 3);
            dto.LocalZ = MathF.Round(bz, 3);
            dto.LocalYaw = MathF.Round(byaw, 4);
            dto.Speed = MathF.Round(st.Speed, 2);

            if (dto.OnStairs)
            {
                dto.Label = (st.StairAscending ? "Climbing stairs -> F" : "Descending stairs -> F") + (st.TargetFloor + 1);
                dto.RoomLabel = "Stairwell";
            }
            else if (st.Phase == MovePhase.WalkToStair)
            {
                dto.Label = "Heading to stairs -> F" + (st.TargetFloor + 1);
            }
            else if (st.Phase == MovePhase.WalkToRoom)
            {
                dto.Label = "Walking to " + st.TargetRoomLabel;
            }
        }

        private static List<int> BuildFloorCounts(List<WorldSimResidentDto> residents, int storeys)
        {
            var counts = new List<int>(Math.Max(1, storeys));
            for (var f = 0; f < Math.Max(1, storeys); f++) counts.Add(0);
            for (var i = 0; i < residents.Count; i++)
            {
                var f = Math.Clamp(residents[i].Floor, 0, counts.Count - 1);
                counts[f]++;
            }
            return counts;
        }

        private static string FormatCompactSummary(List<WorldSimResidentDto> residents)
        {
            if (residents.Count == 0) return "Empty";
            var parts = new List<string>(3);
            var seenPair = new HashSet<int>();
            for (var i = 0; i < residents.Count && parts.Count < 3; i++)
            {
                var r = residents[i];
                if (seenPair.Contains(r.PersonId)) continue;
                if (r.Activity == "talking" && r.PartnerId >= 0)
                {
                    seenPair.Add(r.PersonId);
                    seenPair.Add(r.PartnerId);
                    parts.Add(FirstNameOnly(r.Name) + " & " + FirstNameOnly(r.PartnerName) + ": Talking");
                }
                else
                {
                    parts.Add(FirstNameOnly(r.Name) + ": " + r.Label);
                }
            }
            return string.Join(" · ", parts);
        }

        private static string FirstNameOnly(string full)
        {
            var sp = full.IndexOf(' ');
            return sp > 0 ? full[..sp] : full;
        }

        private static int HashRoll(int personId, int slot)
        {
            unchecked
            {
                uint x = (uint)personId * 747796405u ^ (uint)slot * 2891336453u;
                x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737u;
                x = (x >> 22) ^ x;
                return (int)(x % 100u);
            }
        }

        private static long CellKey(int gx, int gz) => ((long)gx << 32) | (uint)gz;
    }
}
