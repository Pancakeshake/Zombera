using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Places utility poles along the street edge, one side per street run, and strings power wires between
    ///     consecutive poles of a run (see the <c>CityPowerLinePlacer.Roads</c> partial). Lots get no pole of their own.
    /// </summary>
    public static partial class CityPowerLinePlacer
    {
        private const string ContainerName = "PowerLines";
        private const string WiresContainerName = "Wires";
        private const float WireTopOffsetMeters = 6f;
        // shortcut: the live hub has no road settings here, so it assumes the default kerb; pass it in if kerbs vary.
        private const float LiveKerbWidthMeters = 0.4f;

        /// <summary>A planned pole base, its facing (outward, away from the street) and the index of its road.</summary>
        internal readonly struct PoleCandidate
        {
            public readonly Vector2 PositionXZ;
            public readonly Quaternion Facing;
            public readonly int Road;

            public PoleCandidate(Vector2 positionXZ, Quaternion facing, int road)
            {
                PositionXZ = positionXZ;
                Facing = facing;
                Road = road;
            }
        }

        // ── Hub entry point ──

        public static int PlaceForHub(
            Transform networkRoot,
            IReadOnlyList<RoadPolyline> roads,
            CityStreetscapeConfig streetscape,
            Func<Vector2, float> resolveHeight,
            StreetPlacementGrid placementGrid = null)
        {
            if (networkRoot == null || streetscape == null || resolveHeight == null)
                return 0;
            if (!streetscape.spawnPowerLines || CityPlacerPrefabResolver.UtilityPole == null)
                return 0;

            Clear(networkRoot);
            var container = GetOrCreateContainer(networkRoot);
            var wiresRoot = GetOrCreateChild(container, WiresContainerName);

            var spacing = Mathf.Max(1f, streetscape.utilityPoleSpacingMeters);
            var verge = Mathf.Max(0.1f, streetscape.utilityPoleLateralOffsetMeters);

            // Lamps run in the stage before poles (28 before 29), so the previous stage's instances are read back
            // from the scene: the placement grid stamps one OccupiedGround bit for every ground item.
            var lamps = new List<Vector2>(256);
            CollectPlacedLamps(networkRoot, lamps);

            var poles = PlanRoadPoles(roads, spacing, verge, LiveKerbWidthMeters, lamps, placementGrid, null,
                out var spans);
            var poleTops = new List<Vector3>(poles.Count);
            for (var i = 0; i < poles.Count; i++)
            {
                var pos = poles[i].PositionXZ;
                StreetPlacementRules.StampOccupancy(placementGrid, pos, StreetPlacementRules.PoleRadiusMeters);

                var world = new Vector3(pos.x, resolveHeight(pos), pos.y);
                var instance = UnityEngine.Object.Instantiate(
                    CityPlacerPrefabResolver.UtilityPole, world, poles[i].Facing, container);
                instance.name = "UtilityPole_B" + i;
                CityGeneratedUndo.RegisterChild(instance, "Place Utility Pole");
                poleTops.Add(world + Vector3.up * WireTopOffsetMeters);
            }

            ConnectPolesWithWires(wiresRoot, spans, poleTops, streetscape);
            return poles.Count;
        }

        // ── Wire connection ──

        private static void ConnectPolesWithWires(
            Transform wiresRoot,
            List<(int A, int B)> spans,
            List<Vector3> poleTops,
            CityStreetscapeConfig settings)
        {
            if (wiresRoot == null || poleTops.Count < 2)
                return;

            for (var s = 0; s < spans.Count; s++)
            {
                var a = poleTops[spans[s].A];
                var b = poleTops[spans[s].B];

                var wireGo = new GameObject("PowerWire_" + spans[s].B);
                wireGo.transform.SetParent(wiresRoot, false);
                var lr = wireGo.AddComponent<LineRenderer>();
                lr.positionCount = 2;
                lr.SetPosition(0, a);
                lr.SetPosition(1, b);
                lr.startWidth = settings.powerLineWireWidthMeters;
                lr.endWidth = settings.powerLineWireWidthMeters;
                lr.material = CityPlacerPrefabResolver.PowerLineWireMaterial != null
                    ? CityPlacerPrefabResolver.PowerLineWireMaterial
                    : new Material(Shader.Find("Sprites/Default"));
                lr.useWorldSpace = true;
                CityGeneratedUndo.RegisterChild(wireGo, "Create Power Wire");
            }
        }

        // ── Container management ──

        public static void Clear(Transform networkRoot)
        {
            if (networkRoot == null)
                return;

            var container = networkRoot.Find(ContainerName);
            if (container == null)
                return;

            if (Application.isPlaying)
                UnityEngine.Object.Destroy(container.gameObject);
            else
                UnityEngine.Object.DestroyImmediate(container.gameObject);
        }

        private static Transform GetOrCreateContainer(Transform networkRoot)
        {
            var existing = networkRoot.Find(ContainerName);
            if (existing != null)
                return existing;

            var go = new GameObject(ContainerName);
            go.transform.SetParent(networkRoot, false);
            // Clear() destroys the previous container before every pass, so this one owns the undo record
            // for every pole and wire placed into it (and into its child containers).
            CityGeneratedUndo.RegisterRoot(go, "Create Power Lines Container");
            return go.transform;
        }

        private static Transform GetOrCreateChild(Transform parent, string childName)
        {
            var existing = parent.Find(childName);
            if (existing != null)
                return existing;

            var go = new GameObject(childName);
            go.transform.SetParent(parent, false);
            // Covered by the registered container above it, so this needs no record of its own.
            CityGeneratedUndo.RegisterChild(go, "Create " + childName);
            return go.transform;
        }
    }
}
