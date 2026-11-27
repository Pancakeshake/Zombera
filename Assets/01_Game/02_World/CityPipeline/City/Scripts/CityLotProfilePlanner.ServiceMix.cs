// CityLotProfilePlanner partial: extra services scaled to the settlement's size, each placed by its role (centre, edge or spread).
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityLotProfilePlanner
    {
        private enum ServicePlace
        {
            Centre,
            Edge,
            Spread
        }

        private readonly struct ServiceQuota
        {
            public readonly string Service;
            public readonly CitySiteType MinType;
            public readonly int PerBuilt;
            public readonly ServicePlace Place;

            public ServiceQuota(string service, CitySiteType minType, int perBuilt, ServicePlace place)
            {
                Service = service;
                MinType = minType;
                PerBuilt = perBuilt;
                Place = place;
            }
        }

        // PerBuilt 0 = exactly one; otherwise 1 + built / PerBuilt.
        private static readonly ServiceQuota[] ServiceQuotas =
        {
            new("pub", CitySiteType.Village, 800, ServicePlace.Centre),
            new("servo", CitySiteType.Village, 1200, ServicePlace.Edge),
            new("church", CitySiteType.Village, 900, ServicePlace.Spread),
            new("fire station", CitySiteType.Village, 3000, ServicePlace.Spread),
            new("post office", CitySiteType.Village, 0, ServicePlace.Centre),
            new("water tower", CitySiteType.Village, 0, ServicePlace.Edge),
            new("school", CitySiteType.SmallTown, 450, ServicePlace.Spread),
            new("police", CitySiteType.SmallTown, 3000, ServicePlace.Spread),
            new("clinic", CitySiteType.SmallTown, 1200, ServicePlace.Spread),
            new("pharmacy", CitySiteType.SmallTown, 1500, ServicePlace.Spread),
            new("supermarket", CitySiteType.SmallTown, 800, ServicePlace.Spread),
            new("hardware", CitySiteType.SmallTown, 4000, ServicePlace.Edge),
            new("town hall", CitySiteType.SmallTown, 0, ServicePlace.Centre),
            new("substation", CitySiteType.SmallTown, 5000, ServicePlace.Edge),
            new("library", CitySiteType.Town, 6000, ServicePlace.Centre),
            // A town uses the nearest city's hospital; its own medical care is the clinic (R100: all 30 towns had a hospital on a house lot).
            new("hospital", CitySiteType.City, 8000, ServicePlace.Spread)
        };

        public static void PlanServiceMix(IReadOnlyList<CityGroundLot> lots, int seed, CitySiteType siteType)
        {
            if (lots == null || lots.Count == 0)
                return;

            var built = 0;
            for (var i = 0; i < lots.Count; i++)
                if (HasBuilding(lots[i]))
                    built++;

            SettlementFrame(lots, out var centre, out var radius);
            FrontServo(lots, centre);
            for (var q = 0; q < ServiceQuotas.Length; q++)
            {
                var quota = ServiceQuotas[q];
                if (siteType < quota.MinType)
                    continue;

                var target = quota.PerBuilt == 0 ? 1 : 1 + built / quota.PerBuilt;
                var have = CountUse(lots, quota.Service);
                while (have < target)
                {
                    var pick = PickMixOrStack(lots, quota, centre, radius, have, out var stack);
                    if (pick < 0)
                        break;
                    SetService(lots[pick], quota.Service, seed, pick, 59 + have, stack);
                    have++;
                }
            }

            // After the quotas, so post offices and pharmacies take their main-road lots first.
            FrontShops(lots, centre, siteType);
            if (siteType < CitySiteType.City)
                return;
            SpreadCover(lots, seed, "supermarket", SupermarketReachMeters, SupermarketExtraMax, 120);
            // A suburban GP practice is often a converted house (R96: 3652 of 32175 city homes over 2 km from a clinic).
            SpreadCover(lots, seed, "clinic", ClinicReachMeters, ClinicExtraMax, 150);
            // Servos stand at the highway entries; a suburb on an arterial gets its own (R97: 11170 of 31994 city homes over 2 km from one).
            SpreadCover(lots, seed, "servo", ServoReachMeters, ServoExtraMax, 180);
            // PlanOpenSpaces runs next, so a new school still gets its playing field (R98: 2243 of 32424 city homes over 1.2 km from one).
            SpreadCover(lots, seed, "school", SchoolReachMeters, SchoolExtraMax, 210);
            // Emergency services answer within about 3 km (R99: 1843 city homes beyond a fire station, 2504 beyond a police station).
            SpreadCover(lots, seed, "fire station", EmergencyReachMeters, 1, 240);
            SpreadCover(lots, seed, "police", EmergencyReachMeters, 1, 250);
            SpreadCover(lots, seed, "store", CornerStoreReachMeters, CornerStoreMax, 90);
        }

        private const float CornerStoreReachMeters = 800f;
        private const int CornerStoreMax = 40;
        private const float SupermarketReachMeters = 1200f;
        private const int SupermarketExtraMax = 4;
        private const float ClinicReachMeters = 2000f;
        private const int ClinicExtraMax = 2;
        private const float ServoReachMeters = 2000f;
        private const int ServoExtraMax = 4;
        private const float SchoolReachMeters = 1200f;
        private const int SchoolExtraMax = 2;
        private const float EmergencyReachMeters = 3000f;

        // Commercial districts deal a city's shops in clusters (R88: 45% of city homes over 800 m from a store; R92: 25% over 1200 m from a supermarket):
        // the densest uncovered suburb gets one until every home has one near or the cap is reached.
        private static void SpreadCover(IReadOnlyList<CityGroundLot> lots, int seed, string service, float reach, int max, int salt)
        {
            var gap = new float[lots.Count];
            for (var i = 0; i < lots.Count; i++)
                gap[i] = lots[i]?.Use == "house" && HasBuilding(lots[i]) && CentreOf(lots[i], out _) ? float.MaxValue : -1f;
            for (var i = 0; i < lots.Count; i++)
                if (HasUse(lots[i], service))
                    CoverStore(lots, gap, i);
            for (var n = 0; n < max && lots.Count > 0; n++)
            {
                var far = DensestUncovered(lots, gap, reach);
                if (far < 0)
                    return;
                var site = service == "store" ? far : MainRoadNear(lots, far, reach, service == "servo");
                if (site >= 0)
                    SetService(lots[site], service, seed, site, salt + n, false);
                CoverStore(lots, gap, site >= 0 ? site : far);
            }
        }

        // Fronts the main road nearest the suburb when that road is within half the reach; otherwise it stands in the suburb,
        // except a servo (mustFront), which is not built off a main road: it takes the nearest main road within the full
        // reach (P12 R112b, s2 City_6 had none within half), and only past that is the suburb passed over (-1).
        private static int MainRoadNear(IReadOnlyList<CityGroundLot> lots, int home, float reach, bool mustFront)
        {
            CentreOf(lots[home], out var at);
            var road = PlainMainRoadLot(lots, at, -1f, true);
            var distance = road >= 0 && CentreOf(lots[road], out var p) ? Vector2.Distance(p, at) : float.MaxValue;
            if (distance <= 0.5f * reach)
                return road;
            if (!mustFront)
                return home;
            return distance <= reach ? road : -1;
        }

        // The uncovered home with the most uncovered homes within half the reach: a store mid-suburb, not at its last house (R90: 17 of 185 had <5 homes near).
        private static int DensestUncovered(IReadOnlyList<CityGroundLot> lots, float[] gap, float reach)
        {
            var far = new List<Vector2>();
            var index = new List<int>();
            for (var i = 0; i < lots.Count; i++)
            {
                if (gap[i] <= reach || !CentreOf(lots[i], out var p))
                    continue;
                far.Add(p);
                index.Add(i);
            }
            var best = -1;
            var bestCount = 0;
            for (var a = 0; a < far.Count; a++)
            {
                var count = 0;
                for (var b = 0; b < far.Count; b++)
                    if (Vector2.Distance(far[a], far[b]) < 0.5f * reach)
                        count++;
                if (count > bestCount)
                    (best, bestCount) = (index[a], count);
            }
            return best;
        }

        private static void CoverStore(IReadOnlyList<CityGroundLot> lots, float[] gap, int store)
        {
            if (!CentreOf(lots[store], out var at))
                return;
            for (var i = 0; i < lots.Count; i++)
                if (gap[i] >= 0f && CentreOf(lots[i], out var p))
                    gap[i] = Mathf.Min(gap[i], Vector2.Distance(p, at));
        }

        // A place with no plain lot left still gets its first one: it shares a building (the pub is the post office).
        private static int PickMixOrStack(IReadOnlyList<CityGroundLot> lots, ServiceQuota quota, Vector2 centre,
            float radius, int have, out bool stack)
        {
            stack = false;
            var pick = PickMixLot(lots, quota.Service, quota.Place, centre, radius, have, false);
            if (pick >= 0 || have > 0)
                return pick;
            stack = true;
            return PickMixLot(lots, quota.Service, quota.Place, centre, radius, have, true);
        }

        // A town with plain houses left gives a re-added service its own building; only a hamlet shares one.
        private static int FindPlainOrSharedLot(IReadOnlyList<CityGroundLot> lots, bool[] used, string service,
            out bool stack)
        {
            var pick = FindServiceLot(lots, used, service, false, true);
            stack = pick < 0;
            return stack ? FindServiceLot(lots, used, service, false) : pick;
        }

        private static int PickMixLot(IReadOnlyList<CityGroundLot> lots, string service, ServicePlace place,
            Vector2 centre, float radius, int have, bool stack)
        {
            Vector2[] served = null;
            var servedCount = 0;
            if (place == ServicePlace.Spread && have > 0)
            {
                served = new Vector2[have];
                for (var i = 0; i < lots.Count && servedCount < have; i++)
                {
                    if (!HasUse(lots[i], service) || !CentreOf(lots[i], out var p))
                        continue;
                    served[servedCount++] = p;
                }
            }

            var best = -1;
            var bestScore = float.MinValue;
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (!HasBuilding(lot) || !IsMixCandidate(lot, service, stack) || !CentreOf(lot, out var p))
                    continue;
                var score = ServiceScore(lot, service) +
                            PlaceScore(place, p, centre, radius, served, servedCount);
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = i;
            }

            return best;
        }

        private static bool IsMixCandidate(CityGroundLot lot, string service, bool stack) =>
            stack ? !HasUse(lot, service) : IsMixBase(lot.Use);

        private static bool IsMixBase(string use) => use is "house" or "office" or "warehouse";

        private static float PlaceScore(ServicePlace place, Vector2 point, Vector2 centre, float radius,
            Vector2[] served, int servedCount)
        {
            var t = Mathf.Clamp01(Vector2.Distance(point, centre) / radius);
            if (place == ServicePlace.Centre)
                return -60f * t;
            if (place == ServicePlace.Edge)
                return 60f * t;
            if (servedCount == 0)
                return 60f;

            var nearest = float.MaxValue;
            for (var i = 0; i < servedCount; i++)
                nearest = Mathf.Min(nearest, Vector2.Distance(point, served[i]));
            // Keep rising out to the full radius, so an outlying suburb outbids a lot just past half-way (R79: 40% of city homes still far).
            return 60f * Mathf.Min(2f, nearest / (0.5f * radius));
        }

        private static void SettlementFrame(IReadOnlyList<CityGroundLot> lots, out Vector2 centre, out float radius)
        {
            var builtOnly = AnyBuilt(lots);
            centre = FrameCentre(lots, builtOnly, out var count);
            if (count == 0 && builtOnly)
            {
                builtOnly = false;
                centre = FrameCentre(lots, false, out count);
            }

            radius = FrameRadius(lots, centre, builtOnly);
        }

        private static bool AnyBuilt(IReadOnlyList<CityGroundLot> lots)
        {
            for (var i = 0; i < lots.Count; i++)
                if (HasBuilding(lots[i]))
                    return true;
            return false;
        }

        private static Vector2 FrameCentre(IReadOnlyList<CityGroundLot> lots, bool builtOnly, out int count)
        {
            var sum = Vector2.zero;
            count = 0;
            for (var i = 0; i < lots.Count; i++)
            {
                if (builtOnly && !HasBuilding(lots[i]))
                    continue;
                if (!CentreOf(lots[i], out var point))
                    continue;
                sum += point;
                count++;
            }

            return count == 0 ? Vector2.zero : sum / count;
        }

        private static float FrameRadius(IReadOnlyList<CityGroundLot> lots, Vector2 centre, bool builtOnly)
        {
            var count = 0;
            for (var i = 0; i < lots.Count; i++)
                if ((!builtOnly || HasBuilding(lots[i])) && CentreOf(lots[i], out _))
                    count++;
            if (count == 0)
                return 50f;

            var distances = new float[count];
            var n = 0;
            for (var i = 0; i < lots.Count; i++)
            {
                if ((builtOnly && !HasBuilding(lots[i])) || !CentreOf(lots[i], out var point))
                    continue;
                distances[n++] = Vector2.Distance(point, centre);
            }

            System.Array.Sort(distances);
            var at = Mathf.Clamp(Mathf.CeilToInt(0.8f * count) - 1, 0, count - 1);
            return Mathf.Max(50f, distances[at]);
        }

        private static bool CentreOf(CityGroundLot lot, out Vector2 centre)
        {
            var bounds = lot?.Bounds;
            if (bounds == null || bounds.Length != 4)
            {
                centre = Vector2.zero;
                return false;
            }

            centre = new Vector2((bounds[0] + bounds[2]) * 0.5f, (bounds[1] + bounds[3]) * 0.5f);
            return true;
        }

        private static bool HasUse(CityGroundLot lot, string service)
        {
            var use = lot?.Use;
            if (string.IsNullOrEmpty(use))
                return false;
            foreach (var part in use.Split(','))
                if (part.Trim() == service)
                    return true;
            return false;
        }

        private static int CountUse(IReadOnlyList<CityGroundLot> lots, string service)
        {
            var count = 0;
            for (var i = 0; i < lots.Count; i++)
                if (HasUse(lots[i], service))
                    count++;
            return count;
        }

        // Below a Town the street layout still deals hospital and military blocks; a small place has a clinic and a works
        // depot, not a hospital precinct or a base, so those blocks become houses and sheds.
        private static CityGroundLot ScaleDistrict(CityGroundLot lot, CitySiteType siteType)
        {
            if (siteType >= CitySiteType.Town)
                return lot;
            if (lot.DistrictType == CityDistrictType.Hospital)
                lot.DistrictType = CityDistrictType.Residential;
            else if (lot.DistrictType == CityDistrictType.Military)
                lot.DistrictType = CityDistrictType.Industrial;
            return lot;
        }
    }
}
