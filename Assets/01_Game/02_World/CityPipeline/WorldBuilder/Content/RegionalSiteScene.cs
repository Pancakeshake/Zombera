using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Installs and removes generated regional site geometry within the current build scope.</summary>
    internal static partial class RegionalSiteScene
    {
        public static IEnumerator Install(WorldBuildContext context, IReadOnlyList<RegionalSite> sites,
            IReadOnlyList<RegionalBuiltPart> savedParts = null, IReadOnlyList<RoadPolyline> savedRoads = null)
        {
            var parent = context.CityBuilder?.transform;
            if (parent == null)
                yield break;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (shader == null)
                yield break;
            Clear(context);
            var root = parent.Find(RegionalSiteConstruction.RootName);
            if (root == null)
                root = CreateRoot(RegionalSiteConstruction.RootName, parent, parent.position);
            var tiles = ScopeTiles(context);
            var restored = savedParts == null ? null : IndexParts(savedParts);
            foreach (var site in sites)
            {
                if (!Contains(tiles, context.Session, site.CenterXZ))
                    continue;
                context.Cancellation.ThrowIfRequested();
                var parts = restored == null
                    ? RegionalSiteConstruction.Plan(new[] { site }, context.Artifacts.Landforms, context.Artifacts.RegionalSeaLevel)
                    : restored.GetValueOrDefault(site.Id);
                if (parts == null || parts.Count == 0)
                    continue;
                var elevation = parts[0].Vertices[0].y;
                var section = CreateRoot($"{site.Kind}_{site.Id:x16}", root,
                    new Vector3(site.CenterXZ.x, elevation, site.CenterXZ.y));
                var colors = new Dictionary<string, Material>();
                foreach (var part in parts)
                    BuildPart(section, part, shader, colors, context.WorldBuilder);
                yield return null;
            }
            var railway = InstallRailway(context, root, shader, tiles, savedRoads);
            while (railway.MoveNext())
                yield return railway.Current;
        }

        private static Dictionary<ulong, List<RegionalBuiltPart>> IndexParts(IReadOnlyList<RegionalBuiltPart> parts)
        {
            var result = new Dictionary<ulong, List<RegionalBuiltPart>>();
            foreach (var part in parts)
            {
                if (!result.TryGetValue(part.SiteId, out var site))
                    result.Add(part.SiteId, site = new List<RegionalBuiltPart>());
                site.Add(part);
            }
            return result;
        }

        public static void Clear(WorldBuildContext context)
        {
            var root = context.CityBuilder?.transform.Find(RegionalSiteConstruction.RootName);
            if (root == null)
                return;
            var tiles = ScopeTiles(context);
            for (var i = root.childCount - 1; i >= 0; i--)
            {
                var child = root.GetChild(i);
                var position = child.position;
                if (context.Scope.Kind == WorldBuildScopeKind.FullMap ||
                    Contains(tiles, context.Session, new Vector2(position.x, position.z)) ||
                    IsRailSectionInScope(context.Session, tiles, child))
                    Remove(child, context.WorldBuilder);
            }
        }

        private static HashSet<WorldTileCoord> ScopeTiles(WorldBuildContext context)
        {
            var tiles = new List<WorldTileCoord>();
            WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, tiles);
            return new HashSet<WorldTileCoord>(tiles);
        }

        private static bool Contains(HashSet<WorldTileCoord> tiles, WorldMapSession session, Vector2 position)
        {
            var fromOrigin = (position - session.WorldOriginXZ) / Mathf.Max(1f, session.TileSizeMeters);
            return tiles.Contains(new WorldTileCoord(Mathf.FloorToInt(fromOrigin.x), Mathf.FloorToInt(fromOrigin.y)));
        }

        private static Transform CreateRoot(string name, Transform parent, Vector3 worldPosition)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.position = worldPosition;
            return child;
        }

        private static void BuildPart(Transform parent, RegionalBuiltPart part, Shader shader,
            Dictionary<string, Material> colors, WorldBuilderService world)
        {
            var child = CreateRoot(part.Name, parent, parent.position).gameObject;
            var mesh = new Mesh { name = part.Name };
            var vertices = (Vector3[])part.Vertices.Clone();
            for (var i = 0; i < vertices.Length; i++)
                vertices[i] = parent.InverseTransformPoint(vertices[i]);
            mesh.vertices = vertices;
            mesh.triangles = part.Triangles;
            mesh.RecalculateNormals();
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterial = SurfaceMaterial(part.Kind, shader, colors);
            if (!part.Collidable)
                return;
            var collider = child.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            if (part.Kind is "FerryLanding" or "FerryPierApproach" or "FerryTerminalWalk" or "FerryParking" or
                "RailPlatform" or "RailStationWalk" or "HarborJettyDeck" or "HarborJettyWalk")
                world?.RegisterTransitWalkSurface(collider, part.Kind is "RailPlatform" or "RailStationWalk");
        }

        private static Material SurfaceMaterial(string kind, Shader shader, Dictionary<string, Material> colors)
        {
            if (colors.TryGetValue(kind, out var material))
                return material;
            var color = kind switch
            {
                "Building" or "Watchtower" or "Canopy" or "CanopyColumn" or "Motel" or "Amenities" => new Color(0.52f, 0.48f, 0.40f),
                "Farmhouse" or "Barn" or "Market" or "FeedStore" or "Mill" or "Warehouse" or "Cottage" => new Color(0.54f, 0.42f, 0.32f),
                "Orchard" or "VillageGreen" => new Color(0.36f, 0.47f, 0.28f),
                "FerryParking" or "FerryDriveway" => new Color(0.39f, 0.40f, 0.39f),
                "FerryParkingBay" => new Color(0.83f, 0.82f, 0.70f),
                "BusStopShelter" => new Color(0.53f, 0.35f, 0.55f),
                "BusBayIn" or "BusBayOut" => new Color(0.22f, 0.24f, 0.24f),
                "BusBoardingPlatform" => new Color(0.62f, 0.60f, 0.54f),
                "RailPlatform" or "RailStationWalk" => new Color(0.63f, 0.60f, 0.50f),
                "RailShelter" => new Color(0.34f, 0.31f, 0.42f),
                "RailDeck" => new Color(0.39f, 0.37f, 0.34f),
                "RailPier" => new Color(0.48f, 0.46f, 0.42f),
                "RailHead" => new Color(0.66f, 0.67f, 0.68f),
                "RailSleeper" => new Color(0.26f, 0.19f, 0.14f),
                "FerryShelter" => new Color(0.23f, 0.37f, 0.40f),
                "FerryShelterPost" or "FerryShelterBench" => new Color(0.41f, 0.32f, 0.24f),
                "FerryTerminalWalk" or "HarborJettyWalk" => new Color(0.63f, 0.56f, 0.43f),
                "Wall" or "Gate" => new Color(0.36f, 0.32f, 0.26f),
                "FerryLanding" or "FerryPierPile" or "PedestrianCrossing" or "Marina" or "FishingPier" or "HarborJettyDeck" =>
                    new Color(0.48f, 0.36f, 0.24f),
                "TentPad" or "FootPath" or "FootTrail" or "Landscape" => new Color(0.52f, 0.49f, 0.35f),
                "ZebraCrossing" or "AccessibleBay" or "AccessibleHatch" => new Color(0.77f, 0.75f, 0.62f),
                _ => new Color(0.43f, 0.43f, 0.40f)
            };
            material = new Material(shader) { name = kind, color = color };
            colors.Add(kind, material);
            return material;
        }

        private static void Remove(Transform section, WorldBuilderService world)
        {
            foreach (var collider in section.GetComponentsInChildren<MeshCollider>(true))
                world?.UnregisterTransitWalkSurface(collider);
            var materials = new HashSet<Material>();
            foreach (var renderer in section.GetComponentsInChildren<MeshRenderer>(true))
                materials.Add(renderer.sharedMaterial);
            foreach (var filter in section.GetComponentsInChildren<MeshFilter>(true))
                Destroy(filter.sharedMesh);
            foreach (var material in materials)
                Destroy(material);
            section.SetParent(null, false);
            section.gameObject.SetActive(false);
            Destroy(section.gameObject);
        }

        private static void Destroy(Object item)
        {
            if (Application.isPlaying)
                Object.Destroy(item);
            else
                Object.DestroyImmediate(item);
        }
    }
}
