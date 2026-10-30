#if UNITY_EDITOR
// WorldProbeCatalog.Registry.cs
// The probe registry: every named question, its budget, and how it runs.
//
// Split out of WorldProbeCatalog.cs, which was at the 500-line ceiling and could not take a new probe.
// The table and the dispatch below are ONE thing - a name that is in the table but not the dispatch
// silently fails at runtime, and a case with no entry is invisible to the 'list' probe - so they are kept
// in the same file, next to the rule that governs both.
//
// RULE: probes are REGISTERED here, not hand-rolled in script-execute. A probe may only touch the world
// through TerrainGridSampler, whose budget is enforced inside every sample, so no probe can run long
// enough to exceed the MCP client timeout and be re-executed. Adding a question means adding an entry
// here with a declared budget - not writing a loop in an MCP call.
//
// Each runner's own <c>Probe</c> constant lives with its implementation (WorldProbeCatalog.<Topic>.cs);
// only ListProbe is a bare string, because listing is this file's own concern.

using System;
using System.Collections.Generic;
using System.Text;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string ListProbe = "list";

        /// <summary>Every probe name plus the sample budget it needs and how it runs.</summary>
        public static readonly (string Name, int Budget, string Description, Func<int, EditorJobResult> Run)[]
            Probes =
            {
                (ListProbe, 1, "Lists the available probes. No world access.",
                    _ => EditorJobResult.Success(DescribeProbes())),
                (TerrainSummaryProbe, 60000,
                    "Terrain grid: tile count/size/resolution, height range, share below sea level.",
                    RunTerrainSummary),
                (ShorelineProbe, 600000,
                    "Traces the west shoreline: waviness, grid-lattice dominance, step histogram, beach profile.",
                    RunShoreline),
                (CoastProfileProbe, 5000,
                    "Coast band sweep: straight vs warped edge distance, blend gate, predicted height and the " +
                    "LIVE terrain height side by side. Uses the real landform/barrier seeds.",
                    RunCoastProfile),
                (ShoreBandsProbe, 600000,
                    "Shelf and beach width at hundreds of points along the real coast, with spread. Near-constant " +
                    "width means the band still hugs the map edge; high spread means it follows the contour.",
                    RunShoreBands),
                (ShorePaintProbe, 600000,
                    "Painted layer histogram bucketed by height relative to sea level and by shoreline shelter. " +
                    "Needs a run that reaches PaintNaturalSurfaces.",
                    _ => RunShorePaint()),
                (ShoreEdgesProbe, 900000,
                    "Traces the coastline on ALL FOUR edges and reports articulation per side (path length ratio, " +
                    "waviness, bay/headland count). The west-only trace cannot see a flat north edge.",
                    RunShoreEdges),
                (LakeSiteProbe, 200000,
                    "Recommends a drainable lake site on the LIVE terrain: land above sea level, gentle slope, inland " +
                    "and below the carve ceiling, with the bearing to the nearest sea for the river that must drain it.",
                    RunLakeSite),
                (RiverClipProbe, 500000,
                    "Measures the rendered river meshes against the terrain, split by ribbon lane. Edge burial is the " +
                    "designed concealed band; CENTRE burial is a clip, where open water has gone under the ground.",
                    RunRiverClip),
                (RiverCarveProbe, 200000,
                    "The river carve's acceptance test: 200 centreline stations measured for minimum depth, and 400 edge " +
                    "stations measured for terrain meeting the water rather than clipping through it.",
                    RunRiverCarve),
                (RiverBankProbe, 200000,
                    "Cross-sections of the terrain either side of the river spline at the reach's highest and lowest " +
                    "surface controls, 200 stations each, so the unevenness the carve has to blend into is a number.",
                    RunRiverBank),
                (RiverTraceProbe, 200000,
                    "Per-station three-way split - what the carve INTENDED, what the coarse field HOLDS, and what the " +
                    "terrain BAKED - so a wrong channel can be attributed to the carve, the bake, or the design.",
                    RunRiverTrace),
                (RiverBlendProbe, 200000,
                    "What the carve DID to the ground, measured against the pre-carve heights: fill vs cut, how wide, how " +
                    "tall, and how steep the flank - the embankment as a number rather than as a render.",
                    RunRiverBlend),
                (LakeEntryProbe, 60000,
                    "Cross-sections PERPENDICULAR to the river at its lake end, with attribution: coarse FIELD, the " +
                    "overlay's own RESOLVed answer, the BAKED terrain, and the signed distance to the lake outline. " +
                    "Answers how wide the mouth is open and whether the rim covers the lake's edge either side.",
                    RunLakeEntry),
                (TerrainSnapshotProbe, 200000,
                    "SNAPSHOT the terrain around the river spine, the lake ring and the ocean join, with the geometry, to " +
                    "artifacts/probes/terrain-snapshot.csv. Run BEFORE a hand edit, then 'terrain-diff' after it.",
                    RunTerrainSnapshot),
                (TerrainDiffProbe, 200000,
                    "Re-reads the LIVE terrain and reports what a HAND EDIT moved, by how much, at what distance from the " +
                    "feature line - the shape of the edit, so the rule behind it can be recovered. Do not rebuild first.",
                    RunTerrainDiff),
                (PaintBlendProbe, 1300,
                    "Measures the SHAPE of painted surface transitions: crossfade width in texels and metres, largest " +
                    "single-texel weight step, which layers take over at boundaries, the live painter's mode/coarse-res/" +
                    "soften state, and every control texture's real resolution. Distinguishes a hard cut from a ramp - " +
                    "the one thing a render cannot tell you.",
                    RunPaintBlend),
                (SeamProbe, 3000,
                    "Does a hard cut run along the TERRAIN TILE BOUNDARY in the alphamaps? Measures the step across each " +
                    "shared tile edge against the ordinary per-texel change beside it, with the same tile's interior " +
                    "edge as a control. paint-blend measures transitions strictly INSIDE tiles, so it cannot see this.",
                    RunSeam),
                (MicroSplatPerTexProbe, 1,
                    "Dumps MicroSplat's PER-TEXTURE settings (interpolation contrast, tint, brightness/contrast/" +
                    "saturation, height offset/contrast, noise + anti-tile strengths) straight from the live terrain's " +
                    "propData, plus the authoritative layer-to-texture mapping. No world sampling; budget unused.",
                    RunMicroSplatPerTex),
                (SurfaceRenderProbe, 1,
                    "FIXED-RIG top-down render of the terrain material with luma statistics: sparkle share (>215 luma) " +
                    "and edge hardness (adjacent-pixel luma deltas). Writes artifacts/surface/sparkle-<tile>.png. " +
                    "The only probe that measures what the SHADER produces, which is where a smooth alpha turns hard.",
                    RunSurfaceRender),
                (SurfaceSweepProbe, 1,
                    "Renders 12 tiles with the fixed rig and reports each one's REGION-BOUNDARY WIDTH in metres next " +
                    "to the ALPHA COMPETITION in the same framed region, so the same-family hypothesis can be " +
                    "correlated against the render instead of assumed. Also shows whether Terrain_7_3 is representative.",
                    RunSurfaceSweep),
                (SeamDetailProbe, 8000,
                    "One named tile edge, measured three ways: the boundary itself, the same pair 150m INLAND as a " +
                    "control, and a render centred exactly ON the join. Separates 'the paint jumps at the tile edge' " +
                    "from 'a real regional boundary happens to land there', which an absolute step cannot do. The " +
                    "'seam' probe already showed heights are stitched (0.00m residual) while NORMALS are not.",
                    RunSeamDetail),
                (SeamFrameProbe, 20000,
                    "A CALIBRATED orthographic top-down frame over the X=1000 tile boundary, with the world " +
                    "bounds printed, so a distance measured in PIXELS on the png converts to metres. Five scene " +
                    "cameras all aim at X~1000 and their screenshots show hard axis-aligned rectangular patches " +
                    "there, but no picture can say the GRID PITCH of those edges - and ~1000m means tile " +
                    "boundaries while ~16m means the classification field. Also walks a line of texels " +
                    "PERPENDICULAR to the boundary at six rows, printing the full layer stack at each offset: " +
                    "the width and side of the transition, which the two-texel seam comparison cannot show.",
                    RunSeamFrame),
                (WeightProfileProbe, 40000,
                    "Is a painted region DECISIVE or AMBIGUOUS? Reports the spread between the top two layer " +
                    "weights per texel, plus each layer's mean weight and win share. 'presence=100% on four layers' " +
                    "is the same number whether one layer wins every texel or none does - this separates them, and " +
                    "they need opposite fixes. Compares the reported mountain tile against grass references.",
                    RunWeightProfile),
                (RoadSurfaceProbe, 400000,
                    "Does the road SURFACE sit on the terrain? Walks every procedural road strip's corner pairs and " +
                    "reports burial split by the two EDGES, because the strip is built FLAT across its width from a " +
                    "single centreline height sample - so it is exact at the centre and can only clip toward an " +
                    "edge. A/B asymmetry means cross-slope; symmetric burial means the deck is simply too low.",
                    RunRoadSurface),
                (RoadCrossingsProbe, 60000,
                    "Did the river get a bridge? Prints the crossing SCAN's own output by policy, then the bridge " +
                    "roots actually present in the scene, then each span's deck height against the water surface. " +
                    "'No crossing at all' and 'crossing resolved as a Ford' look identical in a render and need " +
                    "opposite fixes, so the scan/scene/sanity split is the point.",
                    RunRoadCrossings),
                (RoadPaintProbe, 200000,
                    "What is the terrain painted UNDER the road? Reads the dominant alphamap layer at road-mesh " +
                    "centre points and reports the totals per layer. The road stamper used to select its layer by " +
                    "searching layer NAMES for 'road', find none, and fall back to layer 0 = grass, which is why " +
                    "the ground went green along every road. A render cannot separate that from a legitimate grass " +
                    "verge; this can.",
                    RunRoadPaint),
                (ContentCensusProbe, 1200000,
                    "How MUCH content a finished build left behind, per family container: renderers, distinct " +
                    "meshes and materials, colliders, LODGroups, lights. Per-stage milliseconds cannot separate a " +
                    "stage that was cheap because it did little from one that was cheap because it did nothing - " +
                    "GenerateRoadMarkings costs 6 ms and placed 0, GenerateParkedCars costs 2.7 s and placed 1648, " +
                    "and both read as 'fast'. This separates them.",
                    RunContentCensus),
                (RenderBudgetProbe, 400000,
                    "Where the draw calls go. Splits the parked-car family and the CityNamedAreas subtree into " +
                    "renderer counts by container and by shared mesh/material, and reports each material's GPU " +
                    "instancing flag and shader - so 'enable instancing', 'add an LODGroup', 'static batch' and " +
                    "'cut the car count' can be told apart instead of guessed at. URP's SRP Batcher already " +
                    "merges same-material draws WITHOUT instancing, which is why the sharing has to be counted.",
                    RunRenderBudget),
                (WorldSessionLoadProbe, 256,
                    "Did a world session actually START, and what did it leave behind? Reports the game state, the " +
                    "spawner's finalize flag, every Unit with its role and active state, the NavMesh cache " +
                    "hit/miss/reject counters, the loading stage's own tile-settled gate AT its focus with the " +
                    "reason, every camera with its culling mask and follow target, and whether a portrait studio " +
                    "survived. Units and cameras only - no terrain sampling, so the budget is nearly unused.",
                    RunWorldSessionLoad),
                (TerrainColliderAuditProbe, 256,
                    "Who puts a MeshCollider on a terrain? Unity warns 'TerrainCollider: MeshCollider is not " +
                    "supported on terrain at the moment' 1107 times per world load with no managed stack, so the " +
                    "answer has to come from the loaded scene - which is binary, and cannot be grepped. Splits " +
                    "every MeshCollider into same-object-with-a-TerrainCollider (the case Unity warns about), " +
                    "parented-under-a-terrain, and neither, and names up to ten of them by full hierarchy path. " +
                    "Run it once during a world session.",
                    RunTerrainColliderAudit),
                (MergeForecastProbe, 1200000,
                    "What would a per-cell static mesh merge do to the OPEN scene, and would it BLOAT the build? " +
                    "Reports merge candidates, why each renderer was rejected (readability is the usual reason, " +
                    "named by exact mesh asset), the batch forecast, and the number object counts CANNOT show: " +
                    "duplicationRatio = mergedVertices / distinctSourceVertices. Merging stores a private copy of " +
                    "every member's vertices, so 51,510 renderers of one 0.03 MB fence mesh become 51,510 copies - " +
                    "which grew the build 5.0 GB -> 9.5 GB and made the load ~7.8 s SLOWER. A ratio near 1 is " +
                    "size-neutral; a ratio in the tens means GPU instancing, not merging. Runs the same " +
                    "StaticMeshMerger.Analyze the build shaper runs, so the forecast cannot drift from what " +
                    "merge-meshes would actually do - and needs no build to answer.",
                    RunMergeForecast),
                (FenceAuditProbe, DefaultFenceAuditBudget,
                    "Why fences do not block, measured rather than argued. At sampled fence centres it reports the " +
                    "distance to the nearest NavMesh boundary (a blocking fence puts an edge AT the fence line; a " +
                    "fence the NavMesh ignores stands in open walkable ground), because BuildNavMeshSources feeds " +
                    "Recast TERRAIN ONLY while every unit moves by NavMeshAgent path. Also reports the collider " +
                    "type/enabled/place on each piece (the fence already carries a non-convex MeshCollider from " +
                    "its third-party base prefab), the signed gap between the lowest fence bound and the terrain " +
                    "under it (a buried fence looks identical to a missing collider), the live service's bake " +
                    "flags, and the duplicate-placement share that is the only load lever left once merging and " +
                    "instancing were refuted.",
                    RunFenceAudit),
                (FenceTraversalAuditProbe, DefaultFenceTraversalAuditBudget,
                    "S1 go/no-go: fence piece kinds, group sizes, collider/height/length distributions, runs " +
                    "planned per 32 m cell with their wall times, and NavMesh endpoint acceptance. Read-only.",
                    RunFenceTraversalAudit),
                (StructureAuditProbe, DefaultStructureAuditBudget,
                    "Why you can walk into a house - the same measurement the fence audit made, for PLACED BUILDINGS. " +
                    "Reports what one building carries (renderers, multi-material renderers, collider types and " +
                    "layers, footprint), whether any building collider is already on the NavMesh blocker layer, " +
                    "whether a convex collider covers most of the shell (that shape would SEAL a doorway rather " +
                    "than wall it), and the distance from the building centre and from its wall to the nearest " +
                    "NavMesh boundary. Far at both means the NavMesh runs through the house; that is the reading " +
                    "that separates 'gets in through the wall' from 'gets in through the door, by design'.",
                    RunStructureAudit),
                (BuildingShellProbe, DefaultShellAuditBudget,
                    "IS THERE A DOORWAY in the thing a bake would take? Placed buildings are PROXY clones whose " +
                    "only collider is one box covering the whole footprint, so 'bake the box' would seal every " +
                    "house with nowhere to walk in. Reports each proxy's renderer composition (shell vs interior " +
                    "parts by name, shadow mode, mesh submeshes) and compares the collider's volume against the " +
                    "shell's - which is the number that says whether the bake would wall the building up solid or " +
                    "leave a doorway standing.",
                    RunBuildingShellAudit),
                (BuildingShellGeometryProbe, DefaultShellGeometryBudget,
                    "Can the shell be a collider at all, and is its opening actually the door? The proxy shell is a " +
                    "BAKED mesh asset, so a MeshCollider needs it to be READABLE - a fact about the write, not a " +
                    "design choice. Reports isReadable per proxy, then the wall ring at 1.2 m (door height) AND at " +
                    "2.6 m (above the door head), because a longest gap is only a doorway if it CLOSES above the " +
                    "door: a gap that survives up there is a full-height hole, and a shell blocker would leave a " +
                    "walkable route through it. Finally the distance from the gap's middle to the StairSocket door " +
                    "anchor, which is the only thing that separates 'this opening is the front door' from 'this is " +
                    "the longest run of wall between two windows'.",
                    RunBuildingShellGeometry),
                (BuildingRoadAuditProbe, DefaultBuildingRoadBudget,
                    "IS A PLACED BUILDING ON THE ROAD? Measures every building's and every lot's distance to the " +
                    "nearest road CENTRELINE minus that road's own carriageway half width, so a negative clearance " +
                    "means the footprint is inside the carriageway. Neither containment guard can answer this: the " +
                    "one that writes a failure marker sits on the grid-fallback path a generated district never " +
                    "takes, and the one it DOES take destroys rejected instances with NO marker - so an empty " +
                    "marker list is the expected reading either way. Leads with a CROSS-TAB rather than a total, " +
                    "because a building on a road inside a lot rect that is ITSELF on a road (fix lot generation) " +
                    "and one inside a CLEAN lot (fix the skipped containment test) look identical in a count.",
                    RunBuildingRoadAudit),
                (NavMeshCoverageProbe, 160000,
                    "Does the world have NavMesh where the player can stand? Samples the spawn area and four 128 m " +
                    "windows on a 2 m grid, measures the no-NavMesh band across eight tile seams at 0.25 m, and " +
                    "compares every registered tile's NavMesh height against the live terrain. Writes coverage.json, " +
                    "coverage.csv and one PNG per area.",
                    RunNavMeshCoverage)
            };

        /// <summary>Runs one probe. Never throws; a failure comes back as <see cref="EditorJobResult"/>.</summary>
        public static EditorJobResult Run(string probeName, int sampleBudget)
        {
            try
            {
                var probes = Probes;
                for (var i = 0; i < probes.Length; i++)
                {
                    if (string.Equals(probes[i].Name, probeName, StringComparison.Ordinal))
                        return probes[i].Run(sampleBudget);
                }

                return EditorJobResult.Failure(
                    "Unknown probe '" + probeName + "'. Known: " + KnownNames());
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure(exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static string KnownNames()
        {
            var builder = new StringBuilder();
            for (var i = 0; i < Probes.Length; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append(Probes[i].Name);
            }

            return builder.ToString();
        }

        private static string DescribeProbes()
        {
            var builder = new StringBuilder();
            builder.AppendLine("probe | budget | description");
            for (var i = 0; i < Probes.Length; i++)
            {
                var probe = Probes[i];
                builder.AppendLine(probe.Name + " | " + probe.Budget + " | " + probe.Description);
            }

            return builder.ToString();
        }
    }
}
#endif
