using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Places utility poles on the sidewalk strip in front of district lots and
    ///     strings power wires between them. Candidate positions come from each
    ///     lot's street frontage offset onto the footpath (see the
    ///     <c>CityPowerLinePlacer.Lots</c> partial) — the pole chain skips the
    ///     terrain painted for each building's driveway and front-door path, so
    ///     poles land on the footpath on either side of those crossings.
    /// </summary>
    public static partial class CityPowerLinePlacer
    {
        private const string ContainerName = "PowerLines";
        private const string WiresContainerName = "Wires";
        private const float WireTopOffsetMeters = 6f;
        private const float RoadSurfaceClearanceMeters = 4f;
        private const float DuplicateSlotEpsilonMeters = 0.5f;

        /// <summary>
        ///     A resolved pole position on a lot's sidewalk line, carrying the frontage line it belongs to.
        /// </summary>
        internal readonly struct PoleCandidate
        {
            public readonly Vector2 PositionXZ;
            public readonly Quaternion Facing;
            public readonly bool IsHorizontal;
            public readonly float Line;

            public PoleCandidate(Vector2 positionXZ, Quaternion facing, bool isHorizontal, float line)
            {
                PositionXZ = positionXZ;
                Facing = facing;
                IsHorizontal = isHorizontal;
                Line = line;
            }

            /// <summary>Position along the frontage line (X on a horizontal street, Z on a vertical one).</summary>
            public float Along => IsHorizontal ? PositionXZ.x : PositionXZ.y;
        }

        // ── Hub entry point ──

        public static int PlaceForHub(
            Transform networkRoot,
            Transform areasRoot,
            IReadOnlyList<RoadPolyline> roads,
            CityStreetscapeConfig streetscape,
            DistrictLotTerrainLayout lotTerrainLayout,
            Func<Vector2, float> resolveHeight,
            StreetPlacementGrid placementGrid = null)
        {
            if (networkRoot == null || areasRoot == null || streetscape == null || resolveHeight == null)
                return 0;
            if (!streetscape.spawnPowerLines || CityPlacerPrefabResolver.UtilityPole == null)
                return 0;

            Clear(networkRoot);
            var container = GetOrCreateContainer(networkRoot);
            var wiresRoot = GetOrCreateChild(container, WiresContainerName);

            var spacing = Mathf.Max(1f, streetscape.utilityPoleSpacingMeters);
            var sidewalkOffset = Mathf.Max(0.1f, streetscape.utilityPoleLateralOffsetMeters);
            var crossingClearance = Mathf.Max(0f, streetscape.utilityPoleCrossingClearanceMeters);

            var candidates = new List<PoleCandidate>(128);
            CollectSidewalkCandidates(areasRoot, lotTerrainLayout,
                sidewalkOffset, crossingClearance, spacing, candidates);
            if (candidates.Count == 0)
                return 0;

            // Defensive: never let a pole stand on the road surface itself — the
            // sidewalk line already lives between the lot edge and the road edge.
            candidates.RemoveAll(c => TooCloseToAnyRoad(c.PositionXZ, roads, RoadSurfaceClearanceMeters));
            if (candidates.Count == 0)
                return 0;

            // Lamps run in the stage before poles (28 before 29), so the previous stage's instances
            // are read back from the scene. The placement grid cannot do this: every ground item
            // stamps the same OccupiedGround bit, so it cannot tell a lamp from a signal, sign,
            // bench, tree or another pole.
            var lamps = new List<Vector2>(256);
            CollectPlacedLamps(networkRoot, lamps);

            // Frontage-major ordering (axis, line, along) and duplicate collapse, then the lamp
            // separation: a pole within LampClearanceMeters of a lamp moves LampShiftMeters along
            // its own frontage line when the new base is clear (see the .LampShift partial).
            var placedCandidates = ResolveCandidates(candidates, lamps, placementGrid,
                out var shifted, out var keptInPlace);
            if (placedCandidates.Count == 0)
                return 0;

            if (lamps.Count > 0)
                Debug.Log("[CityPowerLinePlacer] lamp separation: lamps=" + lamps.Count +
                          " shifted=" + shifted + " keptInPlace=" + keptInPlace);

            var poleTops = new List<Vector3>(placedCandidates.Count);
            for (var i = 0; i < placedCandidates.Count; i++)
            {
                var pos = placedCandidates[i].PositionXZ;

                // NO GATE (brief 17 §1, GrandPlan option b): the pole only stamps occupancy, so a
                // building / junction / door-path / occupancy rejection can never drop one. The lamp
                // separation above relocates a pole, it does not reject it. The invalid-base count is
                // reported by the proof (artifacts\offline-world\street-dress\grid), not acted on here.
                StreetPlacementRules.StampOccupancy(placementGrid, pos,
                    StreetPlacementRules.PoleRadiusMeters);

                var world = new Vector3(pos.x, resolveHeight(pos), pos.y);
                var instance = UnityEngine.Object.Instantiate(
                    CityPlacerPrefabResolver.UtilityPole, world, placedCandidates[i].Facing, container);
                instance.name = "UtilityPole_B" + i;
                CityGeneratedUndo.RegisterChild(instance, "Place Utility Pole");
                poleTops.Add(world + Vector3.up * WireTopOffsetMeters);
            }

            ConnectPolesWithWires(wiresRoot, placedCandidates, poleTops, streetscape);
            return placedCandidates.Count;
        }

        // ── Spatial ordering ──

        private static int CompareByGridPosition(PoleCandidate a, PoleCandidate b)
        {
            if (a.IsHorizontal != b.IsHorizontal)
                return a.IsHorizontal ? 1 : -1;

            var line = a.Line.CompareTo(b.Line);
            return line != 0 ? line : a.Along.CompareTo(b.Along);
        }

        // ── Wire connection ──

        /// <summary>
        ///     Index pairs of consecutive poles on one frontage line within the span budget. Kept pure and
        ///     internal so an offline check exercises the shipped chain instead of transcribing it.
        /// </summary>
        internal static List<(int A, int B)> BuildWireSpans(List<PoleCandidate> poles, float spacing)
        {
            const float wireSpacingFactor = 1.75f;
            var spans = new List<(int A, int B)>();
            if (poles == null || poles.Count < 2)
                return spans;

            var maxSpan = spacing * wireSpacingFactor;
            for (var i = 1; i < poles.Count; i++)
            {
                if (poles[i - 1].IsHorizontal != poles[i].IsHorizontal)
                    continue;
                if (Mathf.Abs(poles[i - 1].Line - poles[i].Line) > 0.001f)
                    continue;
                if (Vector2.Distance(poles[i - 1].PositionXZ, poles[i].PositionXZ) > maxSpan)
                    continue;
                spans.Add((i - 1, i));
            }

            return spans;
        }

        private static void ConnectPolesWithWires(
            Transform wiresRoot,
            List<PoleCandidate> poles,
            List<Vector3> poleTops,
            CityStreetscapeConfig settings)
        {
            if (wiresRoot == null || poleTops.Count < 2)
                return;

            var spans = BuildWireSpans(poles, settings.utilityPoleSpacingMeters);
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

        // ── Road proximity check ──

        /// <summary>
        ///     Returns true when <paramref name="point"/> is within
        ///     <paramref name="minDist"/> of any road centerline segment.
        /// </summary>
        private static bool TooCloseToAnyRoad(
            Vector2 point,
            IReadOnlyList<RoadPolyline> roads,
            float minDist)
        {
            if (roads == null || roads.Count == 0) return false;

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;

                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    var a = road.pointsXZ[i - 1];
                    var b = road.pointsXZ[i];
                    var closest = ClosestPointOnSegment(point, a, b);
                    if (Vector2.Distance(point, closest) < minDist)
                        return true;
                }
            }

            return false;
        }

        private static Vector2 ClosestPointOnSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = Vector2.Dot(p - a, ab) / Vector2.Dot(ab, ab);
            t = Mathf.Clamp01(t);
            return a + t * ab;
        }
    }
}
