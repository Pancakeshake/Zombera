// HouseRegistryPopulationSource.cs — STAGED (tools/offline/population-apply/Runtime → A:\Zombera).
// Scope: the ONE file in the population host that touches the house layer. It lives outside the worktree's Assets/
// because the worktree has no Zombera.Interiors / Zombera.World.City.Interiors; everything else talks to
// IPopulationHouseSource, so the rest of Runtime/ compiles without the house layer. At apply time this file and
// PopulationHouseSourceRegistration.cs are copied into Assets/01_Game/02_World/Population/Scripts/Runtime/.
// The read pattern is the one AgentScripts/ExportCityHouses.cs proved in a live session: exactly one
// FindObjectsByType<HouseIdentity>, then one registry lookup per identity.
//
// It also resolves named sites in three tiers — runtime WorldBuildArtifacts sites, then the built road network
// the loaded scene actually kept, then the authored CityRegionAsset — so the host and the offline export agree on
// the cities. The authored region is last because in the shipped world it still holds only its two template sites.

using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City.Interiors;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.Population
{
    /// <summary>Registered houses and named city sites for the population host.</summary>
    public sealed class HouseRegistryPopulationSource : IPopulationHouseSource, IPopulationBedroomSource
    {
        private const int QueryCapacity = 16;
        private const float QueryRadiusMeters = 4f;
        private const float MinimumHalfExtentMeters = 50f;
        private const string BedroomToken = "Bedroom";

        /// <summary>
        ///     Stride the regional city builder adds to a road id per site (<c>RenumberRoads(site, i * 100000)</c>),
        ///     so the road ids a LOADED world kept in the scene still say which site built each road.
        /// </summary>
        private const int SiteStrideInRoadIds = 100000;

        /// <summary>Adopted authored name when a built site's centre is this close to an authored region site.</summary>
        private const float AuthoredNameMatchMeters = 150f;

        /// <summary>
        ///     A site's roads span about this share of its preset rectangle (measured across the 13 live sites:
        ///     0.78 on average, 0.72-0.91 per axis), so the size class is the preset whose average share is
        ///     closest to this. Picking the nearest preset by raw size misclassifies a Metropolis as a City and a
        ///     Town as a SmallTown, because the fabric is always smaller than the site it fills.
        /// </summary>
        private const float RoadFabricToSiteRatio = 0.78f;

        private readonly List<HouseRecord> _houses = new(4600);
        private readonly List<SettlementRecord> _settlements = new(16);
        private readonly HouseBedroomTable _bedrooms = new();
        private readonly HouseHandle[] _query = new HouseHandle[QueryCapacity];
        private bool _loaded;

        public int HouseCount => HouseRegistry.HouseCount;
        public IReadOnlyList<HouseRecord> Houses => _houses;
        public IReadOnlyList<SettlementRecord> Settlements => _settlements;
        public HouseBedroomTable Bedrooms => _bedrooms;

        public void Load()
        {
            if (_loaded) return;
            _loaded = true;
            _settlements.Clear();
            _houses.Clear();
            CollectSettlements();
            CollectHouses();
        }

        private void CollectSettlements()
        {
            if (CollectRuntimeSites()) return;
            if (CollectBuiltCitySites()) return;
            CollectRegionSites();
        }

        /// <summary>Sites of a world build that ran this session; the only source carrying a stable site id.</summary>
        private bool CollectRuntimeSites()
        {
            var service = Object.FindFirstObjectByType<WorldBuilderService>(FindObjectsInactive.Include);
            var sites = service != null ? service.Artifacts?.Sites?.CitySites : null;
            if (sites == null) return false;
            for (var s = 0; s < sites.Count; s++) AddWorldSite(sites[s], s);
            return _settlements.Count > 0;
        }

        /// <summary>
        ///     Sites of the world that is LOADED from its saved scene. A shipped world is built by the editor
        ///     pipeline and only loaded at runtime, so <see cref="WorldBuilderService.Artifacts" /> is empty and
        ///     the authored <see cref="CityRegionAsset" /> still holds its two template sites - not the resolved
        ///     thirteen (the builder persists the resolved region only when it is a real asset, and the build runs
        ///     from a <c>HideAndDontSave</c> session clone). What the scene DOES keep is the regional city builder's
        ///     road polylines, whose ids the builder offsets by <c>siteIndex * 100000</c>; grouping them recovers
        ///     every built site. Its id is the pipeline's site ordinal, the same index the builder encodes into the
        ///     roads, which is stable for the same world seed and site plan.
        /// </summary>
        private bool CollectBuiltCitySites()
        {
            var builder = FindRichestCityBuilder();
            var roads = builder != null ? builder.CachedPolylines : null;
            if (roads == null || roads.Count == 0) return false;

            var boundsBySite = new SortedDictionary<int, RoadBounds>();
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road == null || road.roadClass == RoadClass.Highway) continue;
                if (road.pointsXZ == null || road.pointsXZ.Count == 0) continue;
                var siteIndex = road.id / SiteStrideInRoadIds;
                if (siteIndex < 0) continue;
                if (!boundsBySite.TryGetValue(siteIndex, out var bounds)) bounds = new RoadBounds();
                bounds.Add(road);
                boundsBySite[siteIndex] = bounds;
            }

            if (boundsBySite.Count < 2) return false;
            var authored = CityPrefabRoadNetworkBuilder.FindActiveRegionAsset()?.sites;
            foreach (var pair in boundsBySite) AddBuiltSite(pair.Key, pair.Value, authored);
            Debug.Log("[Population] city sites: " + _settlements.Count +
                      " reconstructed from " + roads.Count + " built road polylines; runtime build artifacts were " +
                      "empty and the authored region holds only " +
                      (authored != null ? authored.Count : 0) + " site(s).", builder);
            return true;
        }

        /// <summary>The builder whose serialized road cache describes the most cities (an inactive template has none).</summary>
        private static CityPrefabRoadNetworkBuilder FindRichestCityBuilder()
        {
            var builders = Object.FindObjectsByType<CityPrefabRoadNetworkBuilder>(FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            CityPrefabRoadNetworkBuilder best = null;
            var bestRoads = -1;
            for (var i = 0; i < builders.Length; i++)
            {
                var candidate = builders[i];
                var count = candidate != null && candidate.CachedPolylines != null
                    ? candidate.CachedPolylines.Count
                    : 0;
                if (count <= bestRoads) continue;
                best = candidate;
                bestRoads = count;
            }

            return best;
        }

        private void AddBuiltSite(int siteIndex, RoadBounds bounds, List<CityHubSite> authored)
        {
            var centerX = (bounds.MinX + bounds.MaxX) * 0.5f;
            var centerZ = (bounds.MinZ + bounds.MaxZ) * 0.5f;
            var type = ResolveSiteType(bounds);
            var id = "site-" + siteIndex.ToString(CultureInfo.InvariantCulture);
            var name = ResolveAuthoredName(authored, centerX, centerZ);
            _settlements.Add(new SettlementRecord
            {
                Id = id,
                Name = string.IsNullOrEmpty(name) ? id : name,
                Named = true,
                RoadKey = -1,
                CenterX = centerX,
                CenterZ = centerZ,
                HalfExtentX = Mathf.Max(MinimumHalfExtentMeters, CitySiteTypePresets.HalfWidth(type)),
                HalfExtentZ = Mathf.Max(MinimumHalfExtentMeters, CitySiteTypePresets.HalfDepth(type))
            });
        }

        /// <summary>
        ///     The regional builder lays the road network out inside the site footprint (its arterial ring is the
        ///     edge), so the polyline extent identifies the site's size class. The preset rectangle is then the true
        ///     site rect, which covers the outermost lots that a road-bounds-plus-margin box would miss.
        /// </summary>
        private static CitySiteType ResolveSiteType(RoadBounds bounds)
        {
            var halfX = (bounds.MaxX - bounds.MinX) * 0.5f;
            var halfZ = (bounds.MaxZ - bounds.MinZ) * 0.5f;
            var best = CitySiteType.Town;
            var bestDifference = float.MaxValue;
            foreach (CitySiteType type in System.Enum.GetValues(typeof(CitySiteType)))
            {
                var share = 0.5f * (halfX / CitySiteTypePresets.HalfWidth(type) +
                                    halfZ / CitySiteTypePresets.HalfDepth(type));
                var difference = Mathf.Abs(share - RoadFabricToSiteRatio);
                if (difference >= bestDifference) continue;
                bestDifference = difference;
                best = type;
            }

            return best;
        }

        /// <summary>
        ///     The built site is where the authored site was, but the region asset's site list is the only place a
        ///     display name survives in a loaded scene. Adopt it when the centre agrees, never to move the site.
        /// </summary>
        private static string ResolveAuthoredName(List<CityHubSite> authored, float x, float z)
        {
            if (authored == null) return null;
            var centre = new Vector2(x, z);
            var maximumSquared = AuthoredNameMatchMeters * AuthoredNameMatchMeters;
            for (var i = 0; i < authored.Count; i++)
            {
                var site = authored[i];
                if (site == null) continue;
                if ((site.centerXZ - centre).sqrMagnitude > maximumSquared) continue;
                if (!string.IsNullOrEmpty(site.displayName)) return site.displayName;
            }

            return null;
        }

        /// <summary>
        ///     Authored region of the loaded world. The shipped world is generated by the editor pipeline and only
        ///     loaded at runtime, so this asset is the live answer when no build artifacts exist.
        /// </summary>
        private void CollectRegionSites()
        {
            var sites = CityPrefabRoadNetworkBuilder.FindActiveRegionAsset()?.sites;
            if (sites == null) return;
            for (var i = 0; i < sites.Count; i++) AddHubSite(sites[i], i);
        }

        private void AddWorldSite(WorldCitySite site, int index)
        {
            if (site == null) return;
            var id = site.StableId != 0UL
                ? "site-" + site.StableId.ToString(CultureInfo.InvariantCulture)
                : "site-" + index.ToString(CultureInfo.InvariantCulture);
            _settlements.Add(new SettlementRecord
            {
                Id = id,
                Name = string.IsNullOrEmpty(site.DisplayName) ? id : site.DisplayName,
                Named = true,
                RoadKey = -1,
                CenterX = site.CenterXZ.x,
                CenterZ = site.CenterXZ.y,
                HalfExtentX = Mathf.Max(MinimumHalfExtentMeters, site.HalfWidthMeters),
                HalfExtentZ = Mathf.Max(MinimumHalfExtentMeters, site.HalfDepthMeters)
            });
        }

        private void AddHubSite(CityHubSite site, int index)
        {
            if (site == null) return;
            var id = "site-" + index.ToString(CultureInfo.InvariantCulture);
            _settlements.Add(new SettlementRecord
            {
                Id = id,
                Name = string.IsNullOrEmpty(site.displayName) ? id : site.displayName,
                Named = true,
                RoadKey = -1,
                CenterX = site.centerXZ.x,
                CenterZ = site.centerXZ.y,
                HalfExtentX = Mathf.Max(MinimumHalfExtentMeters, site.halfWidthMeters),
                HalfExtentZ = Mathf.Max(MinimumHalfExtentMeters, site.halfDepthMeters)
            });
        }

        private void CollectHouses()
        {
            var identities = Object.FindObjectsByType<HouseIdentity>(FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            for (var i = 0; i < identities.Length; i++)
            {
                var identity = identities[i];
                if (identity == null) continue;
                var instance = ResolveInstance(identity);
                _houses.Add(BuildHouse(identity, instance));
            }
        }

        /// <summary>The registered instance behind an identity, or null when it is not registered.</summary>
        private HouseInstance ResolveInstance(HouseIdentity identity)
        {
            var id = identity.HouseId;
            if (id == 0) return null;

            var position = identity.transform.position;
            if (HouseRegistry.TryGetHouseAt(position, out var hit) && hit.Instance != null && hit.Instance.Id == id)
                return hit.Instance;

            var count = HouseRegistry.FindHousesNear(position, QueryRadiusMeters, _query);
            for (var i = 0; i < count; i++)
            {
                var candidate = _query[i].Instance;
                if (candidate != null && candidate.Id == id) return candidate;
            }

            return null;
        }

        private HouseRecord BuildHouse(HouseIdentity identity, HouseInstance instance)
        {
            var position = instance != null ? instance.Position : identity.transform.position;
            var rotation = instance != null ? instance.Rotation : identity.transform.rotation;
            var plan = instance != null ? instance.Plan : PlanOf(identity);
            var archetype = ResolveArchetype(instance, identity);
            RecordBedrooms(archetype, plan, identity);
            var footprint = ResolveFootprint(instance, plan);
            var door = ResolveDoor(instance, position);
            var registered = identity.HouseId != 0;

            return new HouseRecord
            {
                Id = RegisteredId(identity, instance, registered),
                // Exactly HouseOwnershipStore.BuildStableKey's format. The live id above is a registration-order
                // counter; this key is the identity the save, the assembler order and the tie-breaks use.
                StableKey = instance != null
                    ? HouseOwnershipStore.BuildStableKey(instance)
                    : HouseStableKeys.Build(position.x, position.y, position.z, archetype),
                SettlementId = ResolveSettlementId(position.x, position.z),
                Archetype = archetype,
                Kind = HouseArchetypes.Classify(archetype),
                X = position.x,
                Z = position.z,
                YawDegrees = rotation.eulerAngles.y,
                FootprintX = Mathf.Max(2f, footprint.x),
                FootprintZ = Mathf.Max(2f, footprint.y),
                Storeys = ResolveStoreys(instance, plan),
                Bedrooms = _bedrooms.TryGetBedrooms(archetype, out var bedrooms) ? bedrooms : 0,
                DoorX = door.x,
                DoorZ = door.y,
                Registered = registered
            };
        }

        private static HousePlanData PlanOf(HouseIdentity identity) =>
            identity.Plan != null ? identity.Plan.Plan : null;

        /// <summary>
        ///     Fills the archetype -> bedrooms table from the SAME interior plan the house is built from, using the
        ///     same "room name contains Bedroom" rule as the offline table. Without this the host passed no table
        ///     to the generator and every residential house took the storeys/footprint fallback, which adds a
        ///     second bedroom to large 1-storey lots the plan says is a 1-bedroom house.
        /// </summary>
        private void RecordBedrooms(string archetype, HousePlanData plan, HouseIdentity identity)
        {
            if (plan == null || plan.rooms == null || plan.rooms.Length == 0) return;
            if (_bedrooms.TryGet(archetype, out _)) return;
            var bedrooms = 0;
            for (var i = 0; i < plan.rooms.Length; i++)
            {
                var room = plan.rooms[i];
                if (room == null || string.IsNullOrEmpty(room.name)) continue;
                if (room.name.IndexOf(BedroomToken, System.StringComparison.OrdinalIgnoreCase) >= 0) bedrooms++;
            }

            var planAsset = identity.Plan != null ? identity.Plan.name : archetype + "_Plan";
            _bedrooms.Add(archetype, bedrooms, planAsset);
        }

        private static string RegisteredId(HouseIdentity identity, HouseInstance instance, bool registered)
        {
            if (!registered) return "unregistered-" + identity.GetInstanceID().ToString(CultureInfo.InvariantCulture);
            var id = instance != null ? instance.Id : identity.HouseId;
            return "house-" + id.ToString(CultureInfo.InvariantCulture);
        }

        private string ResolveSettlementId(float x, float z)
        {
            for (var i = 0; i < _settlements.Count; i++)
            {
                var site = _settlements[i];
                if (Mathf.Abs(x - site.CenterX) <= site.HalfExtentX
                    && Mathf.Abs(z - site.CenterZ) <= site.HalfExtentZ) return site.Id;
            }

            return string.Empty;
        }

        private static Vector2 ResolveFootprint(HouseInstance instance, HousePlanData plan)
        {
            if (instance != null)
            {
                var size = instance.WorldBounds.size;
                return new Vector2(size.x, size.z);
            }

            return plan != null && plan.width > 0 && plan.depth > 0 && plan.cellSize > 0f
                ? new Vector2(plan.width * plan.cellSize, plan.depth * plan.cellSize)
                : Vector2.zero;
        }

        private static int ResolveStoreys(HouseInstance instance, HousePlanData plan)
        {
            if (instance != null) return Mathf.Max(1, instance.StoreyCount);
            return plan != null ? Mathf.Max(1, plan.storeyCount) : 1;
        }

        private static string ResolveArchetype(HouseInstance instance, HouseIdentity identity)
        {
            if (instance != null && !string.IsNullOrEmpty(instance.ArchetypeKey)) return instance.ArchetypeKey;
            var planAsset = identity.Plan;
            if (planAsset != null && !string.IsNullOrEmpty(planAsset.ArchetypeKey)) return planAsset.ArchetypeKey;
            return identity.gameObject.name;
        }

        private static Vector2 ResolveDoor(HouseInstance instance, Vector3 position)
        {
            if (instance == null || instance.FrontDoorWorld == Vector3.zero)
                return new Vector2(position.x, position.z);
            return new Vector2(instance.FrontDoorWorld.x, instance.FrontDoorWorld.z);
        }

        /// <summary>World XZ extent of the road polylines one site built.</summary>
        private sealed class RoadBounds
        {
            public float MinX = float.MaxValue;
            public float MaxX = float.MinValue;
            public float MinZ = float.MaxValue;
            public float MaxZ = float.MinValue;

            public void Add(RoadPolyline road)
            {
                var points = road.pointsXZ;
                for (var i = 0; i < points.Count; i++)
                {
                    var point = points[i];
                    if (point.x < MinX) MinX = point.x;
                    if (point.x > MaxX) MaxX = point.x;
                    if (point.y < MinZ) MinZ = point.y;
                    if (point.y > MaxZ) MaxZ = point.y;
                }
            }
        }
    }
}
