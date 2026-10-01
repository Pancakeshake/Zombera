#if UNITY_EDITOR
// WorldProbeCatalog.BuildingShellGeometry.cs
// IS THE THING WE WOULD BAKE ACTUALLY BAKEABLE, AND DOES IT HAVE A DOOR?
//
// THE TWO QUESTIONS THE EXISTING AUDITS CANNOT ANSWER.
//
// 1. READABILITY. A MeshCollider needs a CPU copy of its mesh. The proxy shells are BAKED assets
//    (_ProxyMeshes.asset, written by StreamedCityProxyGeometryHelper.WriteMeshAsset through
//    AssetDatabase.CreateAsset), and whether such a mesh comes back readable decides whether a shell can be a
//    collider at all. That is not a design question - it is a fact about the asset on disk, and if it comes back
//    false the whole "bake the shell" approach needs a fallback rather than a rebuild.
//
// 2. WHERE THE DOOR IS. BuildingShellDoorwayTests measures the longest bare stretch of the wall ring at door
//    height and reports 2.60 m on all 26 proxies, but a longest gap is not a door: it could be the door, or it
//    could be the nearest stretch of wall between two windows. The door anchor (StairSocket, the marker the
//    placement code already treats as the front door) is the only thing that can tell them apart, so this
//    probe measures the DISTANCE FROM THE STRAIR SOCKET TO THE GAP.
//
//    It also measures the same ring at WINDOW height. A shell whose longest gap is 2.60 m at both 1.2 m and
//    2.6 m is a HOLE through the building, not a doorway - exactly the case that would make a shell blocker
//    leave a walkable route. Recast only cares about what is reachable from the ground, so a doorway is a gap
//    that closes above door height and a hole is one that does not.
//
// WHY A PROBE AND NOT A TEST. The measurement is about the ARTEFACTS on disk, it wants the mesh's own vertex
// data, and a probe's report is a text file an agent can re-read. The acceptance test for the fix itself is
// BuildingShellBlockerTests, which bakes.
//
// Runs through WorldProbeRunner.QueueProbe("building-shell-geometry") - never from a direct MCP call.
// The measurements are in WorldProbeCatalog.BuildingShellGeometry.Measure.cs.

using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string BuildingShellGeometryProbe = "building-shell-geometry";

        /// <summary>Proxies measured. Each costs one mesh read of ~20k vertices.</summary>
        private const int DefaultShellGeometryBudget = 40;

        /// <summary>Height above the shell's own base at which the wall ring is measured - door height.</summary>
        private const float ShellDoorHeightMeters = 1.2f;

        /// <summary>
        ///     Height of the SECOND ring. Well above the door head (~2.1 m) and inside a typical storey, so a gap
        ///     here that matches the door gap means the opening runs the full height of the wall.
        /// </summary>
        private const float ShellWindowHeightMeters = 2.6f;

        /// <summary>Bare perimeter run, in metres, that counts as an opening rather than a modelling seam.</summary>
        private const float ShellOpeningRunMeters = 0.8f;

        /// <summary>
        ///     Heights above the shell's own base at which the wall ring is swept. Deliberately spans the kerb, the
        ///     sill, the door head and a storey: the SHAPE of the gap-versus-height curve is what says whether the
        ///     opening is a doorway, a window band, or a hole running the full height of the wall.
        /// </summary>
        private static readonly float[] ShellGapProfileHeightsMeters = { 0.15f, 0.6f, 1.2f, 1.8f, 2.4f, 3.0f, 4.0f };

        /// <summary>
        ///     Distance from the door anchor to the opening, in metres, under which the opening IS the door.
        ///     The socket is placed outside the wall at the foot of the exterior stairs, so a couple of metres is
        ///     the expected reading for a doorway and anything over ~4 m is a different gap.
        /// </summary>
        private const float ShellDoorAnchorToleranceMeters = 4f;

        private static EditorJobResult RunBuildingShellGeometry(int sampleBudget)
        {
            var budget = Mathf.Max(1, sampleBudget);
            var folder = ProxyPrefabFolder;
            if (!UnityEditor.AssetDatabase.IsValidFolder(folder))
            {
                return EditorJobResult.Failure(
                    "no '" + folder + "' folder - the proxy prefabs this probe measures are missing.");
            }

            var guids = UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { folder });
            if (guids.Length == 0)
            {
                return EditorJobResult.Failure("no proxy prefabs found under '" + folder + "'.");
            }

            var report = new StringBuilder();
            report.AppendLine("proxyFolder=" + folder + " prefabsFound=" + guids.Length + " measured=" + budget);

            var rows = new List<ShellGeometryRow>(budget);
            for (var i = 0; i < guids.Length && rows.Count < budget; i++)
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                var row = MeasureShellGeometry(prefab, path);
                if (row != null) rows.Add(row);
            }

            AppendShellGeometryReadability(report, rows);
            AppendShellGeometryOpenings(report, rows);
            AppendShellGeometryGapProfile(report, rows);
            AppendShellGeometryVerdict(report, rows);

            return EditorJobResult.Success(report.ToString());
        }
    }
}
#endif
