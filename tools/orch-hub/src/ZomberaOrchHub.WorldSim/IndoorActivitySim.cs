// IndoorActivitySim.cs — Pure-data multi-LOD building interior simulation built directly on
// Zombera's PopulationStore residents and NpcDayAgenda. At distance every building is pure
// lightweight state data ("in bed", "exercising", "eating", "two people talking", etc.);
// when zoomed close or inspected, returns exact room-mapped resident states for UMA materialization.

using System;
using System.Collections.Generic;
using Zombera.World.Population;

namespace ZomberaOrchHub.WorldSim
{
    public sealed partial class IndoorActivitySim
    {
        private static readonly string[] FirstNames =
        {
            "Maya", "Liam", "Chloe", "Noah", "Zara", "Jack", "Ava", "Ethan",
            "Ruby", "Lucas", "Sienna", "Owen", "Isla", "Leo", "Freya", "Mason",
            "Grace", "Oliver", "Hannah", "Caleb", "Nadia", "Sam", "Tessa", "Ben"
        };

        private static readonly string[] LastNames =
        {
            "Chen", "Mercer", "Patel", "Brooks", "Kowalski", "Vance", "Nguyen", "Hart",
            "Reed", "Silva", "Wallace", "Okafor", "Murphy", "Sato", "Byrne", "Costa"
        };

        private static readonly string[] ResidentialOccupations =
        {
            "Resident", "Mechanic", "Nurse", "Teacher", "Cook", "Clerk", "Electrician", "Driver"
        };

        private sealed class ResidentRef
        {
            public CityPopRuntime City;
            public int LocalIdx;
            public int PersonId;
            public int HouseholdId;
            public int HomeBuildingIdx;
            public int WorkBuildingIdx;
            public int BodyIdx;
            public bool Barricaded;
            public string Name;
            public string Sex;
            public string Occupation;
        }

        private readonly List<WorldSimBuildingMeta> _buildings;
        private readonly Dictionary<int, List<ResidentRef>> _homeMap = new();
        private readonly Dictionary<int, List<ResidentRef>> _workMap = new();
        private readonly List<ResidentRef> _allResidents = new();
        private readonly Dictionary<long, List<int>> _spatialGrid = new();
        private const float CellSize = 96f;

        public IndoorActivitySim(LoadedWorldSimScene scene, IndoorLayoutLibrary layouts = null)
        {
            _buildings = scene.Buildings;
            _layouts = layouts ?? IndoorLayoutLibrary.Shared;
            _buildingLayouts = new IndoorLayoutDef[_buildings.Count];
            IndexBuildings();
            MatchAllBuildingLayouts();
            IndexResidents(scene.Cities);
        }

        public static string NameForPerson(int personId)
        {
            var h = unchecked((uint)(personId * 2654435761u));
            var fn = FirstNames[h % (uint)FirstNames.Length];
            var ln = LastNames[(h >> 8) % (uint)LastNames.Length];
            return fn + " " + ln;
        }

        public static string SexForPerson(int personId)
        {
            var h = unchecked((uint)(personId * 2654435761u));
            return (h % (uint)FirstNames.Length) % 2u == 0u ? "female" : "male";
        }

        private void IndexBuildings()
        {
            for (var i = 0; i < _buildings.Count; i++)
            {
                var b = _buildings[i];
                var key = CellKey((int)MathF.Floor(b.X / CellSize), (int)MathF.Floor(b.Z / CellSize));
                if (!_spatialGrid.TryGetValue(key, out var list))
                {
                    list = new List<int>(8);
                    _spatialGrid[key] = list;
                }
                list.Add(i);
            }
        }

        private void IndexResidents(List<CityPopRuntime> cities)
        {
            for (var c = 0; c < cities.Count; c++)
            {
                var city = cities[c];
                var store = city.Store;
                for (var p = 0; p < store.PersonCount; p++)
                {
                    var homeH = store.HomeHouseId[p];
                    var workH = store.WorkHouse[p];
                    var homeB = (homeH >= 0 && homeH < city.BuildingIndices.Length) ? city.BuildingIndices[homeH] : -1;
                    var workB = (workH >= 0 && workH < city.BuildingIndices.Length) ? city.BuildingIndices[workH] : -1;
                    if (homeB < 0 && workB < 0) continue;

                    var pid = store.PersonId[p];
                    var occ = store.Occupation[p] == (byte)PersonOccupation.Police
                        ? "Police Officer"
                        : ResidentialOccupations[unchecked((uint)pid) % (uint)ResidentialOccupations.Length];

                    var r = new ResidentRef
                    {
                        City = city,
                        LocalIdx = p,
                        PersonId = pid,
                        HouseholdId = store.HouseholdId[p],
                        HomeBuildingIdx = homeB,
                        WorkBuildingIdx = workB,
                        BodyIdx = store.BodyId[p],
                        Barricaded = (store.Flags[p] & (int)PersonFlags.Barricaded) != 0,
                        Name = NameForPerson(pid),
                        Sex = SexForPerson(pid),
                        Occupation = occ
                    };
                    _allResidents.Add(r);
                    if (homeB >= 0) AddToMap(_homeMap, homeB, r);
                    if (workB >= 0) AddToMap(_workMap, workB, r);
                }
            }
        }

        private static void AddToMap(Dictionary<int, List<ResidentRef>> map, int bIdx, ResidentRef r)
        {
            if (!map.TryGetValue(bIdx, out var list))
            {
                list = new List<ResidentRef>(4);
                map[bIdx] = list;
            }
            list.Add(r);
        }

        public Dictionary<string, int> SampleGlobalActivityCounts(float simHours, float outbreak)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["sleeping"] = 0,
                ["eating"] = 0,
                ["exercising"] = 0,
                ["talking"] = 0,
                ["working"] = 0,
                ["relaxing"] = 0,
                ["sheltering"] = 0
            };
            var total = _allResidents.Count;
            if (total == 0) return counts;

            // Sample up to 600 residents deterministically and scale up so city-wide data stats stay <0.1ms.
            var stride = Math.Max(1, total / 600);
            var sampled = 0;
            var hourInt = ((int)MathF.Floor(simHours) % 24 + 24) % 24;
            var timeSlot = (int)MathF.Floor(simHours * 3f);

            for (var i = 0; i < total; i += stride)
            {
                var r = _allResidents[i];
                var place = NpcDayAgenda.PlaceAt(hourInt, r.HomeBuildingIdx >= 0, r.WorkBuildingIdx >= 0, r.Barricaded);
                var atWork = place == NpcAgendaPlace.Work && outbreak < 0.55f;
                var act = EvaluateActivityKey(r, simHours, timeSlot, atWork, outbreak, hasCompanion: true);
                if (counts.ContainsKey(act)) counts[act]++;
                else counts["relaxing"]++;
                sampled++;
            }

            if (stride > 1 && sampled > 0)
            {
                var scale = (double)total / sampled;
                var keys = new List<string>(counts.Keys);
                foreach (var k in keys) counts[k] = (int)Math.Round(counts[k] * scale);
            }
            return counts;
        }

        public WorldSimBuildingSummaryDto BuildBuildingSnapshot(
            int buildingIdx, float simHours, float outbreak, float camX, float camZ, bool includeFullResidents, string mode)
        {
            if (buildingIdx < 0 || buildingIdx >= _buildings.Count) return null;
            var b = _buildings[buildingIdx];
            var layout = _buildingLayouts[buildingIdx];
            var storeys = layout != null ? layout.Storeys : Math.Max(1, (int)MathF.Round(b.Height / 3.0f));
            var storeyH = layout != null ? layout.StoreyHeight : 3.0f;
            var occupants = CollectCurrentOccupants(buildingIdx, simHours, outbreak);
            var dist = MathF.Sqrt((b.X - camX) * (b.X - camX) + (b.Z - camZ) * (b.Z - camZ));
            var residents = ResolveOccupantStates(occupants, b, layout, simHours, outbreak);

            if (layout != null && (includeFullResidents || storeys > 1))
                AdvanceBuildingActors(buildingIdx, b, layout, residents, simHours, 0f);

            var floorCounts = BuildFloorCounts(residents, storeys);

            return new WorldSimBuildingSummaryDto
            {
                BuildingIdx = b.BuildingIdx,
                X = MathF.Round(b.X, 2),
                Y = MathF.Round(b.Y, 2),
                Z = MathF.Round(b.Z, 2),
                Width = MathF.Round(b.Width, 2),
                Depth = MathF.Round(b.Depth, 2),
                Height = MathF.Round(b.Height, 2),
                Yaw = MathF.Round(b.YawRad, 4),
                Use = b.Use,
                LayoutName = layout != null ? layout.Name : "",
                Storeys = storeys,
                StoreyHeight = MathF.Round(storeyH, 2),
                FloorCounts = floorCounts,
                Settlement = b.SettlementName,
                Mode = mode,
                OccupantCount = residents.Count,
                Summary = FormatCompactSummary(residents),
                Dist = MathF.Round(dist, 1),
                Residents = includeFullResidents ? residents : null
            };
        }

        public void QueryBuildingsAround(
            float refX, float refZ, float camX, float camZ, float queryRadius, float peekDist,
            bool autoPeek, int? pinnedBuildingIdx, float simHours, float outbreak,
            List<WorldSimBuildingSummaryDto> nearbyOut, List<WorldSimBuildingSummaryDto> peekOut)
        {
            nearbyOut.Clear();
            peekOut.Clear();
            var r2 = queryRadius * queryRadius;
            var minGx = (int)MathF.Floor((refX - queryRadius) / CellSize);
            var maxGx = (int)MathF.Floor((refX + queryRadius) / CellSize);
            var minGz = (int)MathF.Floor((refZ - queryRadius) / CellSize);
            var maxGz = (int)MathF.Floor((refZ + queryRadius) / CellSize);

            var candidates = new List<(int Idx, float CamDist2)>(64);
            for (var gx = minGx; gx <= maxGx; gx++)
            {
                for (var gz = minGz; gz <= maxGz; gz++)
                {
                    if (!_spatialGrid.TryGetValue(CellKey(gx, gz), out var bucket)) continue;
                    for (var k = 0; k < bucket.Count; k++)
                    {
                        var bi = bucket[k];
                        var b = _buildings[bi];
                        var dRef2 = (b.X - refX) * (b.X - refX) + (b.Z - refZ) * (b.Z - refZ);
                        if (dRef2 > r2) continue;
                        var dCam2 = (b.X - camX) * (b.X - camX) + (b.Z - camZ) * (b.Z - camZ);
                        candidates.Add((bi, dCam2));
                    }
                }
            }

            candidates.Sort((a, b) => a.CamDist2.CompareTo(b.CamDist2));
            var peek2 = peekDist * peekDist;
            var addedPinned = false;

            if (pinnedBuildingIdx.HasValue && pinnedBuildingIdx.Value >= 0 && pinnedBuildingIdx.Value < _buildings.Count)
            {
                var snap = BuildBuildingSnapshot(pinnedBuildingIdx.Value, simHours, outbreak, camX, camZ, true, "interior");
                if (snap != null)
                {
                    peekOut.Add(snap);
                    nearbyOut.Add(snap);
                    addedPinned = true;
                }
            }

            _activeTrackedBuildings.Clear();
            if (addedPinned && pinnedBuildingIdx.HasValue) _activeTrackedBuildings.Add(pinnedBuildingIdx.Value);
            for (var i = 0; i < candidates.Count && nearbyOut.Count < 28; i++)
            {
                var (bi, dCam2) = candidates[i];
                if (addedPinned && pinnedBuildingIdx == bi) continue;

                var wantPeek = autoPeek && dCam2 <= peek2 && peekOut.Count < 5;
                var snap = BuildBuildingSnapshot(bi, simHours, outbreak, camX, camZ, wantPeek, wantPeek ? "interior" : "data");
                if (snap == null || (!wantPeek && snap.OccupantCount == 0)) continue;

                nearbyOut.Add(snap);
                if (wantPeek) { peekOut.Add(snap); _activeTrackedBuildings.Add(bi); }
            }
            if (_activeTrackedBuildings.Count < 8)
            {
                for (var i = 0; i < nearbyOut.Count && _activeTrackedBuildings.Count < 8; i++)
                    _activeTrackedBuildings.Add(nearbyOut[i].BuildingIdx);
            }
        }

        private List<(ResidentRef Ref, bool AtWork)> CollectCurrentOccupants(int buildingIdx, float simHours, float outbreak)
        {
            var layout = (buildingIdx >= 0 && buildingIdx < _buildingLayouts.Length) ? _buildingLayouts[buildingIdx] : null;
            var storeys = layout != null ? layout.Storeys : 1;
            var maxOcc = Math.Clamp(storeys * 3, 6, 32);
            var outList = new List<(ResidentRef, bool)>(maxOcc);
            var hourInt = ((int)MathF.Floor(simHours) % 24 + 24) % 24;

            if (_homeMap.TryGetValue(buildingIdx, out var homes))
            {
                for (var i = 0; i < homes.Count && outList.Count < maxOcc; i++)
                {
                    var r = homes[i];
                    var place = NpcDayAgenda.PlaceAt(hourInt, true, r.WorkBuildingIdx >= 0, r.Barricaded || outbreak >= 0.55f);
                    if (place == NpcAgendaPlace.Home) outList.Add((r, false));
                }
            }

            if (outbreak < 0.55f && _workMap.TryGetValue(buildingIdx, out var workers))
            {
                for (var i = 0; i < workers.Count && outList.Count < maxOcc; i++)
                {
                    var r = workers[i];
                    var place = NpcDayAgenda.PlaceAt(hourInt, r.HomeBuildingIdx >= 0, true, r.Barricaded);
                    if (place == NpcAgendaPlace.Work) outList.Add((r, true));
                }
            }

            // Populate multi-storey floors so every floor of houses/apartments has active living residents
            var extras = GetOrCreateFloorResidents(buildingIdx, layout, outList.Count);
            if (extras != null)
            {
                for (var i = 0; i < extras.Count && outList.Count < maxOcc; i++)
                    outList.Add((extras[i], false));
            }
            return outList;
        }

        private static List<WorldSimResidentDto> ResolveOccupantStates(
            List<(ResidentRef Ref, bool AtWork)> occupants, WorldSimBuildingMeta b, IndoorLayoutDef layout, float simHours, float outbreak)
        {
            var result = new List<WorldSimResidentDto>(occupants.Count);
            var timeSlot = (int)MathF.Floor(simHours * 3f); // transitions every ~20 sim minutes
            var hasCompanion = occupants.Count >= 2;
            var storeys = layout != null ? Math.Max(1, layout.Storeys) : 1;

            for (var i = 0; i < occupants.Count; i++)
            {
                var (r, atWork) = occupants[i];
                var act = EvaluateActivityKey(r, simHours, timeSlot, atWork, outbreak, hasCompanion);
                var (label, room) = ActivityPresentation(act, atWork, b.Use);
                var phase = ((simHours * 18f + (r.PersonId % 31) * 0.37f) % 6.28318f);

                result.Add(new WorldSimResidentDto
                {
                    PersonId = r.PersonId,
                    Name = r.Name,
                    Sex = string.IsNullOrEmpty(r.Sex) ? SexForPerson(r.PersonId) : r.Sex,
                    Occupation = r.Occupation,
                    BodyIdx = r.BodyIdx,
                    Activity = act,
                    Label = label,
                    RoomHint = room,
                    RoomLabel = room,
                    Floor = i % storeys,
                    TargetFloor = i % storeys,
                    PartnerId = -1,
                    PartnerName = "",
                    Phase = MathF.Round(phase, 3)
                });
            }

            // Pair up residents who want to talk into mutual 2-person conversations!
            PairConversingResidents(result, timeSlot, b.BuildingIdx);
            return result;
        }

        private static void PairConversingResidents(List<WorldSimResidentDto> residents, int timeSlot, int buildingIdx)
        {
            if (residents.Count < 2) return;
            var talkers = new List<int>(4);
            for (var i = 0; i < residents.Count; i++)
            {
                if (residents[i].Activity == "talking") talkers.Add(i);
            }

            // If exactly one wants to talk and another awake resident is relaxing/working, pull them into a conversation.
            if (talkers.Count == 1)
            {
                var other = FindAwakePartner(residents, talkers[0]);
                if (other >= 0) talkers.Add(other);
            }
            else if (talkers.Count == 0 && residents.Count >= 2 && ((timeSlot + buildingIdx) & 3) == 0)
            {
                var a = FindAwakePartner(residents, -1);
                var b = a >= 0 ? FindAwakePartner(residents, a) : -1;
                if (a >= 0 && b >= 0) { talkers.Add(a); talkers.Add(b); }
            }

            for (var k = 0; k + 1 < talkers.Count; k += 2)
            {
                var a = residents[talkers[k]];
                var b = residents[talkers[k + 1]];
                a.Activity = "talking";
                b.Activity = "talking";
                a.PartnerId = b.PersonId;
                b.PartnerId = a.PersonId;
                a.PartnerName = b.Name;
                b.PartnerName = a.Name;
                a.RoomHint = "Lounge";
                b.RoomHint = "Lounge";
                a.Label = "Talking with " + FirstNameOnly(b.Name);
                b.Label = "Talking with " + FirstNameOnly(a.Name);
            }

            // Any leftover odd talker relaxes instead of talking alone.
            if (talkers.Count % 2 == 1)
            {
                var solo = residents[talkers[talkers.Count - 1]];
                solo.Activity = "relaxing";
                solo.Label = "Relaxing";
                solo.RoomHint = "Lounge";
            }
        }

        private static int FindAwakePartner(List<WorldSimResidentDto> list, int skipIdx)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (i == skipIdx) continue;
                var a = list[i].Activity;
                if (a == "relaxing" || a == "eating" || a == "working" || a == "exercising") return i;
            }
            return -1;
        }

        private static string EvaluateActivityKey(
            ResidentRef r, float simHours, int timeSlot, bool atWork, float outbreak, bool hasCompanion)
        {
            if (r.Barricaded || outbreak >= 0.72f) return "sheltering";
            var h = ((simHours % 24f) + 24f) % 24f;
            var roll = HashRoll(r.PersonId, timeSlot);

            if (atWork)
            {
                if (h >= 12f && h < 13.5f && roll < 45) return "eating";
                if (hasCompanion && roll >= 74) return "talking";
                return "working";
            }

            if (h >= 22.5f || h < 6f) return roll < 86 ? "sleeping" : "relaxing";
            if (h >= 6f && h < 8.2f)
            {
                if (roll < 36) return "eating";
                if (roll < 62) return "exercising";
                if (roll < 80) return "freshening";
                return hasCompanion ? "talking" : "relaxing";
            }
            if ((h >= 12f && h < 13.8f) || (h >= 18f && h < 20f))
            {
                if (roll < 42) return "eating";
                if (roll < 60) return "cooking";
                if (hasCompanion && roll < 82) return "talking";
                return "relaxing";
            }
            if (roll < 22) return "exercising";
            if (hasCompanion && roll < 52) return "talking";
            if (roll < 68) return "eating";
            if (roll < 82) return "relaxing";
            return "freshening";
        }

        private static (string Label, string Room) ActivityPresentation(string act, bool atWork, string use) => act switch
        {
            "sleeping" => ("Sleeping in bed", "Bedroom"),
            "eating" => ("Eating", "Kitchen"),
            "cooking" => ("Cooking", "Kitchen"),
            "exercising" => ("Exercising", "Lounge"),
            "talking" => ("Talking", "Lounge"),
            "working" => (atWork ? "Working (" + use + ")" : "Working", "Office"),
            "freshening" => ("Freshening up", "Bathroom"),
            "sheltering" => ("Sheltering indoors", "Bedroom"),
            _ => ("Relaxing", "Lounge")
        };
    }
}
