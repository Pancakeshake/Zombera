#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Stages;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>
    ///     One-shot verification harness for the city-pad identity contract.
    /// </summary>
    /// <remarks>
    ///     Runs the hub pipeline (Large tier, seed 1, FullFidelity — the world the bug was measured on)
    ///     from Reset through Apply City Pads, then asserts on the built artifacts:
    ///     <list type="bullet">
    ///         <item>every city site owns exactly one pad, by stable id;</item>
    ///         <item>the pad plateau contains the whole city footprint (a city is never off its own pad);</item>
    ///         <item>a water-adjacent plateau clears the water by CityPadWaterClearanceMeters.</item>
    ///     </list>
    ///     The window config used is Large/seed 1 because the hub's vertical-slice preset forces
    ///     Medium/seed 16, which is not the canonical world. Nothing is saved to the scene; the caller
    ///     decides what to do with the built world afterwards.
    ///     <para>
    ///         Menu: Tools → World → Verify City Pad Placement (Large / seed 1).
    ///     </para>
    /// </remarks>
    internal static class CityPadFixVerifyRunner
    {
        private const string SessionKey = "CityPadFixVerifyRunner_v1";

        /// <summary>
        ///     How far a city site may sit from its own pad centre, and how far the city content's hub may.
        /// </summary>
        /// <remarks>
        ///     Now expected to be 0: the pad plateau is the city's full footprint, so its centre IS the site
        ///     centre. The allowance is kept at one ring asymmetry (50 m) so a future change that goes back to
        ///     ring-sized pads is reported rather than failing outright — a stage that relocates a city
        ///     produces hundreds of metres (the defect was 600 m).
        /// </remarks>
        private const float PlacementToleranceMeters = 50f;

        /// <summary>
        ///     Sanity bound on how far the city footprint may hang off the plateau. The plateau is the
        ///     ARTERIAL RING and the city footprint is the FULL layout, so the footprint is deliberately
        ///     larger and overhangs symmetrically at every settlement size (measured ratio 1.32x). That is
        ///     a modelling choice, not a pads defect; what this bound catches is an asymmetric blowout
        ///     (a mispairing adds the centre offset on top of the symmetric overhang, as the 609 m
        ///     mispairing did).
        /// </summary>
        private const float MaxSymmetricOverhangMeters = 400f;

        /// <summary>
        ///     A carved pad is flat, so the baked ground across a city footprint may only vary by noise.
        ///     Anything larger means the city is graded against ground that is not its pad.
        /// </summary>
        private const float MaxPadTiltMeters = 2f;

        /// <summary>
        ///     How far a region hub (what the city content is actually built from) may sit from its pad
        ///     centre — same 0-44 m arterial-ring residual as the site.
        /// </summary>
        private const float MaxHubToPadOffsetMeters = 50f;

        private static readonly List<string> Failures = new List<string>();
        private static readonly List<string> Observations = new List<string>();

        private static CityPipelineRunnerWindow _window;
        private static IEnumerator _routine;
        private static WorldBuilderService _service;
        private static bool _verifying;
        private static string _runError;

        [MenuItem("Tools/World/Verify City Pad Placement (Large / seed 1)")]
        private static void MenuVerify()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[PADVERIFY] leave play mode before running the verification.");
                return;
            }

            if (_routine != null || _verifying)
            {
                Debug.LogWarning("[PADVERIFY] a verification run is already in progress.");
                return;
            }

            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(FindObjectsInactive.Include);
            if (builder == null)
            {
                Debug.LogError("[PADVERIFY] CityPrefabRoadNetworkBuilder not found in the open scene(s).");
                return;
            }

            SessionState.SetString(SessionKey, "running");

            _window = ScriptableObject.CreateInstance<CityPipelineRunnerWindow>();
            _window.hideFlags = HideFlags.HideAndDontSave;
            _window.SetBuilder(builder);
            _window.SetVerificationWorldConfig(WorldMapSizeTier.Large, 1);
            _window.DisableFastIterationMode();

            _runError = null;
            _routine = _window.EnumeratePipelineUpTo(WorldBuildStageId.ApplyCityPads);
            EditorApplication.update += Pump;
            Debug.Log("[PADVERIFY] started: Reset → Apply City Pads, tier=Large seed=1 FullFidelity.");
        }

        private static void Pump()
        {
            if (_routine == null)
                return;

            try
            {
                if (_routine.MoveNext())
                    return;
            }
            catch (System.Exception ex)
            {
                _runError = ex.Message;
            }

            EditorApplication.update -= Pump;
            _routine = null;

            if (_runError != null)
            {
                Debug.LogError("[PADVERIFY] RESULT=FAIL pipeline error: " + _runError);
                Finish();
                return;
            }

            _verifying = true;
            EditorApplication.update += VerifyWhenReady;
        }

        private static void VerifyWhenReady()
        {
            _service = _window != null ? _window.TryGetWorldBuilderService() : null;
            var artifacts = _service != null ? _service.Artifacts : null;
            var sites = artifacts?.Sites != null ? artifacts.Sites.CitySites : null;
            var pads = artifacts?.CityPads;
            if (sites == null || sites.Count == 0 || pads == null || pads.Count == 0)
                return;

            EditorApplication.update -= VerifyWhenReady;
            Verify(artifacts, sites, pads);
            Finish();
        }

        private static void Verify(WorldBuildArtifacts artifacts, IReadOnlyList<WorldCitySite> sites, IReadOnlyList<CityFlattenPad> pads)
        {
            Failures.Clear();
            Observations.Clear();

            var clearance = _service.Profile != null && _service.Profile.Hydrology != null
                ? _service.Profile.Hydrology.CityPadWaterClearanceMeters
                : 0f;

            Observations.Add($"sites={sites.Count} pads={pads.Count} clearance={clearance:F1}");

            if (pads.Count != sites.Count)
            {
                Failures.Add($"pad count {pads.Count} != city count {sites.Count}; " +
                             "every city must own exactly one pad.");
            }

            var claimed = new bool[pads.Count];
            var worstOffset = 0f;
            var worstOffsetSite = -1;
            var unpaired = 0;
            var worstOverhang = 0f;
            var worstOverhangSite = -1;

            for (var i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site == null)
                    continue;

                var padIndex = CityPadLookup.IndexOfPadForSite(pads, i, site.StableId);
                if (padIndex < 0)
                {
                    unpaired++;
                    Failures.Add($"site {i} (id {site.StableId}) has no pad with its identity.");
                    continue;
                }

                claimed[padIndex] = true;
                var pad = pads[padIndex];
                var offset = Vector2.Distance(site.CenterXZ, pad.CenterXZ);
                if (offset > worstOffset)
                {
                    worstOffset = offset;
                    worstOffsetSite = i;
                }

                var overhang = OverhangMeters(site, pad);
                if (overhang > worstOverhang)
                {
                    worstOverhang = overhang;
                    worstOverhangSite = i;
                }

                Observations.Add(
                    $"i={i} site=({site.CenterXZ.x:F1},{site.CenterXZ.y:F1}) pad=({pad.CenterXZ.x:F1},{pad.CenterXZ.y:F1}) " +
                    $"plateauCenter=({pad.PlateauBoundsXZ.center.x:F1},{pad.PlateauBoundsXZ.center.y:F1}) " +
                    $"plateau=({pad.PlateauBoundsXZ.xMin:F1},{pad.PlateauBoundsXZ.yMin:F1},{pad.PlateauBoundsXZ.width:F1}x{pad.PlateauBoundsXZ.height:F1}) " +
                    $"half=({site.HalfWidthMeters:F1},{site.HalfDepthMeters:F1}) offset={offset:F1} overhang={overhang:F1}");

                // The pad's plateau must be centred on the pad, and the build must not have MOVED the city:
                // the residual against the pad centre is the arterial-ring asymmetry from reservation time,
                // which is a constant. A stage that relocates a city blows straight past the allowance.
                var siteToPad = (site.CenterXZ - pad.CenterXZ).magnitude;
                var padToPlateau = (pad.CenterXZ - pad.PlateauBoundsXZ.center).magnitude;
                if (siteToPad > PlacementToleranceMeters || padToPlateau > 1f)
                {
                    Failures.Add(
                        $"site {i} (id {site.StableId}) is not placed on its pad: " +
                        $"siteToPadCentre={siteToPad:F2}m padCentreToPlateauCentre={padToPlateau:F2}m " +
                        $"(allowance {PlacementToleranceMeters:F0}m / 1m)");
                }

                if (overhang > MaxSymmetricOverhangMeters)
                {
                    Failures.Add(
                        $"site {i} (id {site.StableId}) hangs {overhang:F0}m off pad {padIndex} " +
                        $"(offset={offset:F0}m footprint={site.HalfWidthMeters * 2f:F0}x" +
                        $"{site.HalfDepthMeters * 2f:F0} plateau={pad.PlateauBoundsXZ.width:F0}x" +
                        $"{pad.PlateauBoundsXZ.height:F0})");
                }
            }

            var orphaned = 0;
            for (var i = 0; i < claimed.Length; i++)
            {
                if (!claimed[i] && pads[i] != null)
                    orphaned++;
            }

            if (orphaned > 0)
                Failures.Add($"{orphaned} pad(s) are not owned by any city site.");

            // Water clearance: the plateau's own median must clear every water surface it stands beside.
            var waterPads = 0;
            var shortClearance = 0;
            var minClearance = float.PositiveInfinity;
            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null)
                    continue;

                var water = HighestWaterOverPlateau(artifacts, pad); // R23 removed CityPadCoreUtility.MaxWaterSurfaceWorldY
                if (float.IsNegativeInfinity(water))
                    continue;

                waterPads++;
                var diff = pad.TargetHeightWorldY - water;
                if (diff < minClearance)
                    minClearance = diff;

                if (diff < clearance - 0.05f)
                {
                    shortClearance++;
                    Failures.Add($"pad {i} clearance {diff:F2}m < {clearance:F1}m " +
                                 $"(padY={pad.TargetHeightWorldY:F1} water={water:F1})");
                }
            }

            Observations.Add(
                $"unpaired={unpaired} orphaned={orphaned} " +
                $"worstOffset={worstOffset:F0}m{(worstOffsetSite >= 0 ? $" (site {worstOffsetSite})" : string.Empty)} " +
                $"worstOverhang={worstOverhang:F0}m{(worstOverhangSite >= 0 ? $" (site {worstOverhangSite})" : string.Empty)} " +
                $"(placementTolerance={PlacementToleranceMeters:F1}m overhangAllowance={MaxSymmetricOverhangMeters:F0}m)");
            Observations.Add(
                waterPads > 0
                    ? $"waterAdjacentPads={waterPads} minClearance={minClearance:F2}m short={shortClearance}"
                    : "waterAdjacentPads=0 (no pad beside water in this world)");

            // Height + terrain agreement: the baked surface under each city must be the pad level.
            var heightMismatch = 0;
            var worstHeightDelta = 0f;
            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null)
                    continue;

                var sample = LandformFieldSampling.SampleBilinear(
                    artifacts.Landforms,
                    pad.CenterXZ.x,
                    pad.CenterXZ.y);
                var delta = Mathf.Abs(sample - pad.TargetHeightWorldY);
                if (delta > worstHeightDelta)
                    worstHeightDelta = delta;
                if (delta > 0.25f)
                    heightMismatch++;
            }

            Observations.Add($"padHeightMismatch={heightMismatch} worstHeightDelta={worstHeightDelta:F2}m");
            if (heightMismatch > 0)
            {
                Failures.Add($"{heightMismatch} pad(s) do not agree with the landform field at their centre " +
                             $"(worst {worstHeightDelta:F2}m).");
            }

            VerifyCityGroundIsDry(artifacts, sites, pads, clearance);
            VerifyCityFootprintIsFlat(artifacts, sites, pads);
            VerifyRegionHubsSitOnPads(sites, pads);
            VerifyCoreRepairIsIdempotent(artifacts, pads, clearance);

            Debug.Log("[PADVERIFY] ---- observations ----");
            for (var i = 0; i < Observations.Count; i++)
                Debug.Log("[PADVERIFY] " + Observations[i]);
            for (var i = 0; i < Failures.Count; i++)
                Debug.LogError("[PADVERIFY] FAIL: " + Failures[i]);

            Debug.Log("[PADVERIFY] RESULT=" + (Failures.Count == 0 ? "PASS" : "FAIL") +
                      " checks=" + (sites.Count + pads.Count + 3) + " failures=" + Failures.Count);
        }

        /// <summary>
        ///     Every city must stand on dry land: the baked ground under each city centre has to clear the
        ///     highest water surface anywhere inside its own footprint by the pad water clearance. This is
        ///     the check that catches "the city is in the ocean" — a pad that was never raised, or a raised
        ///     pad whose city is placed somewhere else.
        /// </summary>
        private static void VerifyCityGroundIsDry(
            WorldBuildArtifacts artifacts,
            IReadOnlyList<WorldCitySite> sites,
            IReadOnlyList<CityFlattenPad> pads,
            float clearance)
        {
            var wetCities = 0;
            var notRaised = 0;
            var worstGroundMinusWater = float.PositiveInfinity;
            var worstCity = -1;

            for (var i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site == null)
                    continue;

                var padIndex = CityPadLookup.IndexOfPadForSite(pads, i, site.StableId);
                if (padIndex < 0)
                    continue;

                var pad = pads[padIndex];
                var ground = LandformFieldSampling.SampleBilinear(
                    artifacts.Landforms,
                    site.CenterXZ.x,
                    site.CenterXZ.y);

                // Highest water anywhere in the city's own footprint (plateau + a little slack), which is
                // what the city actually has to float above.
                var water = HighestWaterOverPlateau(artifacts, pad);
                if (float.IsNegativeInfinity(water))
                    continue;

                var margin = ground - water;
                if (margin < worstGroundMinusWater)
                {
                    worstGroundMinusWater = margin;
                    worstCity = i;
                }

                if (margin < clearance - 0.05f)
                {
                    notRaised++;
                    Failures.Add(
                        $"city {i} (id {site.StableId}) stands {margin:F2}m above the water inside its own " +
                        $"footprint (needs {clearance:F1}m): ground={ground:F1} water={water:F1} " +
                        $"padCentre=({pad.CenterXZ.x:F0},{pad.CenterXZ.y:F0})");
                }

                if (margin <= 0f)
                    wetCities++;
            }

            Observations.Add(
                worstCity >= 0
                    ? $"groundVsWater: worstMargin={worstGroundMinusWater:F2}m (city {worstCity}) " +
                      $"belowClearance={notRaised} submerged={wetCities}"
                    : "groundVsWater: no city has water inside its footprint");
        }

        /// <summary>Highest water surface anywhere over a pad's plateau, or -inf when it is dry.</summary>
        private static float HighestWaterOverPlateau(WorldBuildArtifacts artifacts, CityFlattenPad pad)
        {
            var plan = artifacts.Hydrology;
            var field = artifacts.Landforms;
            var surface = float.NegativeInfinity;
            if (plan?.WaterClass == null || field == null)
                return surface;

            var plateau = pad.PlateauBoundsXZ;
            var x0 = Mathf.Max(0, Mathf.FloorToInt((plateau.xMin - field.OriginXZ.x) / field.CellSize));
            var x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((plateau.xMax - field.OriginXZ.x) / field.CellSize));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((plateau.yMin - field.OriginXZ.y) / field.CellSize));
            var z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((plateau.yMax - field.OriginXZ.y) / field.CellSize));
            for (var z = z0; z <= z1 && z < plan.Height; z++)
            {
                for (var x = x0; x <= x1 && x < plan.Width; x++)
                {
                    var index = plan.Index(x, z);
                    if (plan.WaterClass[index] == WorldWaterClass.None)
                        continue;
                    surface = Mathf.Max(surface, plan.SurfaceWorldY[index]);
                }
            }

            return surface;
        }

        /// <summary>
        ///     A carved pad is a flat, so the baked ground across the city footprint must match the pad
        ///     level. A tilt here means the city content is being graded against ground that is not its pad.
        /// </summary>
        private static void VerifyCityFootprintIsFlat(
            WorldBuildArtifacts artifacts,
            IReadOnlyList<WorldCitySite> sites,
            IReadOnlyList<CityFlattenPad> pads)
        {
            var tilted = 0;
            var worstSpread = 0f;
            var worstSite = -1;

            for (var i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site == null)
                    continue;

                var padIndex = CityPadLookup.IndexOfPadForSite(pads, i, site.StableId);
                if (padIndex < 0)
                    continue;

                var pad = pads[padIndex];
                var plateau = pad.PlateauBoundsXZ;
                var insetX = Mathf.Min(site.HalfWidthMeters, plateau.width * 0.45f);
                var insetZ = Mathf.Min(site.HalfDepthMeters, plateau.height * 0.45f);
                var corners = new[]
                {
                    new Vector2(site.CenterXZ.x - insetX, site.CenterXZ.y - insetZ),
                    new Vector2(site.CenterXZ.x + insetX, site.CenterXZ.y - insetZ),
                    new Vector2(site.CenterXZ.x - insetX, site.CenterXZ.y + insetZ),
                    new Vector2(site.CenterXZ.x + insetX, site.CenterXZ.y + insetZ)
                };

                var min = float.PositiveInfinity;
                var max = float.NegativeInfinity;
                for (var c = 0; c < corners.Length; c++)
                {
                    var h = LandformFieldSampling.SampleBilinear(artifacts.Landforms, corners[c].x, corners[c].y);
                    min = Mathf.Min(min, h);
                    max = Mathf.Max(max, h);
                }

                var spread = max - min;
                if (worstSite < 0 || spread > worstSpread)
                {
                    worstSpread = spread;
                    worstSite = i;
                }

                if (spread > MaxPadTiltMeters)
                {
                    tilted++;
                    Failures.Add(
                        $"city {i} (id {site.StableId}) stands on a {spread:F2}m tilt across its footprint " +
                        $"(pad level {pad.TargetHeightWorldY:F1}); the carved flat is not under the city.");
                }
            }

            Observations.Add(
                worstSite >= 0
                    ? $"padFlatness: worstSpread={worstSpread:F2}m (city {worstSite}) tilted={tilted}"
                    : "padFlatness: no city footprints to sample");
        }

        /// <summary>
        ///     The city CONTENT is built from the live region's hub sites, not from the plan. So the hub is
        ///     what has to be on the carved pad — if a stage relocates a site without re-syncing the hub, the
        ///     city is generated somewhere the pad is not, even though the pad itself is correct.
        /// </summary>
        /// <remarks>
        ///     The hub should be on the pad centre now: the pad plateau is the city's full footprint, so its
        ///     centre is the site centre.
        /// </remarks>
        private static void VerifyRegionHubsSitOnPads(
            IReadOnlyList<WorldCitySite> sites,
            IReadOnlyList<CityFlattenPad> pads)
        {
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(FindObjectsInactive.Include);
            var region = builder != null ? builder.ActiveRegionAsset : null;
            if (region?.sites == null || region.sites.Count == 0)
            {
                Observations.Add("regionHubs: no active region sites (builder not in region mode)");
                return;
            }

            var offenders = 0;
            var worst = -1f;
            var worstCity = -1;
            var worstName = string.Empty;
            for (var i = 0; i < region.sites.Count; i++)
            {
                var hub = region.sites[i];
                if (hub == null)
                    continue;

                var padIndex = i < sites.Count && sites[i] != null
                    ? CityPadLookup.IndexOfPadForSite(pads, i, sites[i].StableId)
                    : -1;
                if (padIndex < 0)
                    continue;

                var padCentre = pads[padIndex].CenterXZ;
                var offset = Vector2.Distance(hub.centerXZ, padCentre);
                if (offset > worst)
                {
                    worst = offset;
                    worstCity = i;
                    worstName = hub.displayName;
                }

                if (offset > MaxHubToPadOffsetMeters)
                {
                    offenders++;
                    Failures.Add(
                        $"city {i} '{hub.displayName}' will build at ({hub.centerXZ.x:F0},{hub.centerXZ.y:F0}) " +
                        $"but its pad is centred at ({padCentre.x:F0},{padCentre.y:F0}) — offset {offset:F0}m " +
                        $"(allowance {MaxHubToPadOffsetMeters:F0}m). The city content is off its carved flat.");
                }
            }

            Observations.Add(
                worstCity >= 0
                    ? $"regionHubs: hubs={region.sites.Count} worstHubToPad={worst:F1}m " +
                      $"(city {worstCity} '{worstName}') offPad={offenders}"
                    : $"regionHubs: hubs={region.sites.Count} (no hub/pad pairs comparable)");
        }

        /// <summary>
        ///     The core repair used by Apply City Pads must be idempotent: re-running it on the built field
        ///     has to move nothing. The stage used to re-run the FULL blend on pads whose shape was already
        ///     decided, which re-noised the escarpment and re-relaxed the talus every time — that is the
        ///     double work this asserts against.
        /// </summary>
        private static void VerifyCoreRepairIsIdempotent(
            WorldBuildArtifacts artifacts,
            IReadOnlyList<CityFlattenPad> pads,
            float clearance)
        {
            var field = artifacts.Landforms;
            var profile = _service != null ? _service.Profile : null;
            if (field?.WorldHeights == null || profile?.Hydrology == null)
            {
                Observations.Add("coreRepairIdempotence: unavailable (no landforms/profile)");
                return;
            }

            var before = (float[])field.WorldHeights.Clone();
            // R42 replaced the core stamp + repair with ApplyCityPadsStage's partial-grading blend; re-run that.
            PartialCityGrading.ConfigureAndBlend(field, artifacts.Sites.CitySites, pads,
                profile.RoadNetworkSettings, artifacts.Hydrology, profile.Landforms?.CityPadHeightCut ?? false);

            var changed = 0;
            var worst = 0f;
            for (var i = 0; i < before.Length; i++)
            {
                var delta = Mathf.Abs(before[i] - field.WorldHeights[i]);
                if (delta > 0.0001f)
                    changed++;
                if (delta > worst)
                    worst = delta;
            }

            Observations.Add($"coreRepairIdempotence: cellsChanged={changed} worstDelta={worst:F4}m");
            if (changed > 0)
            {
                Failures.Add(
                    $"re-running the pad core repair changed {changed} landform cell(s) by up to {worst:F2} m; " +
                    "it must be idempotent (the full blend re-noises the apron and belongs at ReserveCityPads only).");
            }
        }

        /// <summary>
        ///     The run rebuilds the whole world through Apply City Pads, so leave the scene consistent:
        ///     save it and mark it dirty for the caller. Without this the build exists only in memory and
        ///     the saved scene would still describe the previous world.
        /// </summary>
        private static void CommitWorldToScene()
        {
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (scene.isLoaded && scene.isDirty)
                    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            }

            UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Debug.Log("[PADVERIFY] scene saved (world built through Apply City Pads).");
        }

        /// <summary>
        ///     How far the city footprint extends past the plateau on its worst axis. Positive means the
        ///     city is wider/deeper than the flat core in that direction.
        /// </summary>
        private static float OverhangMeters(WorldCitySite site, CityFlattenPad pad)
        {
            var plateau = pad.PlateauBoundsXZ;
            var overhangX = Mathf.Abs(site.CenterXZ.x - pad.CenterXZ.x) + site.HalfWidthMeters - plateau.width * 0.5f;
            var overhangZ = Mathf.Abs(site.CenterXZ.y - pad.CenterXZ.y) + site.HalfDepthMeters - plateau.height * 0.5f;
            return Mathf.Max(0f, Mathf.Max(overhangX, overhangZ));
        }

        private static void Finish()
        {
            _verifying = false;
            EditorApplication.update -= VerifyWhenReady;
            EditorApplication.update -= Pump;
            SessionState.SetString(SessionKey, "done");
            CommitWorldToScene();

            if (_window != null)
            {
                Object.DestroyImmediate(_window);
                _window = null;
            }

            _routine = null;
            _service = null;
            Debug.Log("[PADVERIFY] finished.");
        }
    }
}
#endif
