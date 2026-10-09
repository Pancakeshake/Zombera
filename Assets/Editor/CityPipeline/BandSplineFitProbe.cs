#if UNITY_EDITOR
// BandSplineFitProbe.cs
// Answers one question: at each of the ring's four rounded corners, is the corner-block outline the
// same shape as the road's, and does the sidewalk band built from it follow the road?
//
// The four corners come from one set of ring bounds and one band width, so any difference between
// them is a layout fault and not a matter of taste. This probe states that difference as numbers
// instead of as a screenshot, and classifies each hand-drawn reference spline into "straight run at
// offset X from the road centre" or "circular arc of radius R about centre C", which is the form the
// builder can be held to.
//
// Queued through EditorJobQueue; writes artifacts/junction-probe/band-spline-fit.txt. The measurement
// itself lives in BandSplineFitProbe.Measurements.cs.

using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Compares the four ring corners and the hand-drawn sidewalk reference splines.</summary>
    public static partial class BandSplineFitProbe
    {
        private const string OutRelative = "artifacts/junction-probe/band-spline-fit.txt";

        /// <summary>Corner radius the arterial ring is built with, so every radius here is measured against it.</summary>
        private const float RingCornerRadius = 28f;

        /// <summary>Inset from a street centreline to the block edge: half carriageway plus the sidewalk band.</summary>
        private const float LotLineInset = 7.4f;

        /// <summary>Radius window, about a ring corner, that can only contain that corner's band.</summary>
        private const float CornerInnerLimit = 12f;
        private const float CornerOuterLimit = 32f;

        /// <summary>Road edge radius about a ring corner.</summary>
        private const float RoadEdgeRadius = 23f;

        /// <summary>Lot line radius about a ring corner, which is also the band's inner edge.</summary>
        private const float LotLineRadius = 20.6f;

        /// <summary>
        ///     Window that isolates the road corridor: wide enough for the band plus the kerb, narrow enough
        ///     to exclude block interiors and neighbouring streets.
        /// </summary>
        private const float CorridorInnerLimit = 18f;
        private const float CorridorOuterLimit = 24.5f;

        public static string Queue() => EditorJobQueue.TryBegin("band spline fit probe", Run, out var error)
            ? "QUEUED -> " + OutRelative
            : "REFUSED: " + error;

        /// <summary>
        ///     Queue the probe so that it REBUILDS the city first, in its own domain.
        /// </summary>
        /// <remarks>
        ///     The layout's block list is a static, and any script change triggers a domain reload that wipes
        ///     it, so a probe run after a build reads null and can only describe what is already in the scene.
        ///     Building inside the job is what makes the block RECTANGLES and the band's RINGS readable
        ///     together, and the difference between those two is the whole question.
        /// </remarks>
        public static string QueueAfterBuild()
        {
            BuildFirst = true;
            return EditorJobQueue.TryBegin("band spline fit probe (with build)", Run, out var error)
                ? "QUEUED (rebuilds first) -> " + OutRelative
                : "REFUSED: " + error;
        }

        private static bool BuildFirst;

        [MenuItem("Tools/World/Probe Band vs Spline", priority = 79)]
        private static void Menu() => Debug.Log("[BandSplineFitProbe] " + Queue());

        private static EditorJobResult Run()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(CityJunctionBench.ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                return EditorJobResult.Failure("bench scene not loaded");

            var buildNote = "not rebuilt (statics describe an earlier domain, or none at all)";
            if (BuildFirst)
            {
                BuildFirst = false;
                if (!CityJunctionBench.BuildCityNow(out var buildError))
                    return EditorJobResult.Failure("city build failed: " + buildError);
                buildNote = "rebuilt inside this job, so the statics below are this build's";
            }

            var sb = new StringBuilder();
            sb.AppendLine("=== BUILD ===");
            sb.AppendLine("  " + buildNote);
            sb.AppendLine("  LastBlocksBuilt = " + (ProceduralCityBlockSidewalkBuilder.LastBlocksBuilt?.Count ?? -1) +
                          " blocks   LastGeneratedBlocks = " +
                          (CityMathBlockLayoutGenerator.LastGeneratedBlocks?.Count ?? -1) + " blocks");
            sb.AppendLine();

            AppendRingMath(sb, scene);

            // The builder's own two numbers, so the rings measured below are measured against the width the
            // band was actually built with rather than against a constant copied into this file.
            var settings = ResolveSettings(scene);
            var districtInset = CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings);
            var bandWidth = Mathf.Max(0.5f, districtInset - settings.ResolveCarriagewayHalfWidthMeters());

            AppendCornerBlocks(sb, districtInset, bandWidth);
            AppendReferenceSplines(sb, scene);
            AppendCornerCurbProfile(sb, scene);
            AppendSidewalkCornerProfile(sb, scene);
            AppendCornerGapProfile(sb, scene);

            var path = Path.Combine(Directory.GetCurrentDirectory(), OutRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, sb.ToString());
            return EditorJobResult.Success("wrote " + OutRelative);
        }
    }
}
#endif
