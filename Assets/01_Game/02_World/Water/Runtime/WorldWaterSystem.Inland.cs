using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Mesh and body generation for lakes and rivers, and the fingerprint that decides whether they must be rebuilt.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Both inland kinds read their geometry from <c>InlandWaterFootprintPlan</c>, which is the SAME plan the terrain
    ///     carve was fitted against and validated to support. That is the load-bearing decision of this whole system: the
    ///     carve proves the ground can carry the ribbon, and the renderer then draws exactly the ribbon that was proved,
    ///     so the two can never disagree about where the water is.
    ///     </para>
    ///     <para>
    ///     Rivers are read per RUN rather than per logical river. A river split by city-pad protection becomes several
    ///     runs that share a source id but have distinct run ids, their own control lists and their own surface heights;
    ///     rendering the logical river as one ribbon would bridge the gap the pad protection deliberately opened.
    ///     </para>
    /// </remarks>
    public sealed partial class WorldWaterSystem
    {
        /// <summary>
        ///     Fingerprint of the inland inputs.
        /// </summary>
        /// <remarks>
        ///     Covers the body counts, every lake's identity and shape descriptor, and every river run's identity and
        ///     control count. The whole depth raster is deliberately NOT hashed: it is megabytes on a large map and this
        ///     value only has to detect a change, which the record-level terms already do - a re-solved basin moves at
        ///     least one lake record, and a re-routed course changes at least one run's control count.
        /// </remarks>
        private ulong FingerprintInlandRequest(HydrologyPlan hydrology, WorldBuildScope scope)
        {
            var hash = new WaterStableHash(0x494E4C414E440001UL);
            // Placement is in because a body's host can be moved without any of the inputs below changing; see
            // BodyRenderRevision for the measured case where rivers and lakes kept a stale displaced mesh.
            hash.Append(BodyRenderRevision);
            hash.Append(hydrology.Lakes?.Length ?? 0);
            hash.Append(hydrology.Rivers?.Length ?? 0);
            hash.Append(hydrology.Width);
            hash.Append(hydrology.Height);
            hash.Append(hydrology.CellSizeMeters);
            hash.Append(hydrology.OriginXZ);
            hash.Append(scope.BoundsXZ);
            hash.Append(_settings.SeaLevelWorldY);

            // RENDER INPUTS THAT CHANGE THE MESH BUT NO HYDROLOGY RECORD. Every term above is a record or a count, so a
            // purely presentational edit used to leave this hash identical and the whole inland build was SKIPPED -
            // measured: raising the river's render subdivision from 1 to 3 changed nothing at all, the rendered course
            // stayed faceted at 4 m, and no log line said why. Anything here that shapes the generated geometry has to
            // be hashed, or the setting is inert until some unrelated hydrology change happens to move the hash.
            hash.Append(_settings.RiverRenderSubdivisionCount);
            hash.Append(_settings.RiverRenderHalfWidthMeters);
            hash.Append(_settings.LakeRenderHalfWidthMeters);
            hash.Append(_settings.RiverSurfaceOverlapMeters);

            var lakes = hydrology.Lakes;
            for (var i = 0; lakes != null && i < lakes.Length; i++)
            {
                var lake = lakes[i];
                if (lake == null)
                    continue;
                hash.Append(lake.StableId);
                hash.Append(lake.SurfaceWorldY);
                hash.Append(lake.MaxDepthMeters);
                hash.Append(lake.OutlineXZ?.Length ?? 0);
            }

            var features = hydrology.FootprintPlan?.Features;
            for (var i = 0; features != null && i < features.Count; i++)
            {
                var feature = features[i];
                if (feature == null)
                    continue;
                hash.Append(feature.StableId);
                hash.Append(feature.SourceRiverStableId);
                hash.Append(feature.RunIndex);
                hash.Append(feature.Points?.Count ?? 0);
                hash.Append(feature.SurfaceWorldY);

                // EVERY CONTROL'S OWN POSITION AND LEVEL, and the count above is not a substitute for them.
                //
                // A count only changes when the COURSE changes, so every pass that re-fits the existing controls in
                // place was invisible here: `RefitRiverLevelsToTerrain` moves 99 of 102 levels without adding or
                // removing a control, and the lateral repair drifts controls without changing how many there are. The
                // whole inland build was then skipped, the terrain was re-carved to the new levels, and the DRAWN water
                // kept the old ones - which is water left hanging in the air over ground that had moved out from under
                // it. Measured: BuildWaterSurfaces finished in 8 ms reporting `lake=0 river=0`, while the carve on the
                // same run reported re-fitting 99 control levels.
                //
                // The whole depth raster is still deliberately not hashed; this is a few hundred floats per feature.
                var points = feature.Points;
                for (var p = 0; points != null && p < points.Count; p++)
                {
                    var point = points[p];
                    if (point == null)
                        continue;
                    hash.Append(point.CenterXZ);
                    hash.Append(point.SurfaceWorldY);
                }
            }

            return hash.Finalize();
        }

        /// <summary>
        ///     Generates every lake body from the hydrology plan's lake records.
        /// </summary>
        /// <remarks>
        ///     Keyed on each record's own <c>StableId</c>, so a rebuild recognises the same lake across a re-solve and only
        ///     regenerates the ones whose outline or depth actually moved.
        /// </remarks>
        private void BuildLakeBodies(
            HydrologyPlan hydrology,
            in WaterSettings settings,
            List<WaterBodyRuntime> bodies,
            List<GeneratedBody> generated)
        {
            var lakes = hydrology.Lakes;
            if (lakes == null || lakes.Length == 0)
                return;

            var folder = EnsureGeneratedFolder(_lakeFolderName);
            for (var i = 0; i < lakes.Length; i++)
            {
                var lake = lakes[i];
                if (lake?.OutlineXZ == null || lake.OutlineXZ.Length < 3)
                {
                    _lastMetrics.invalidBodySkips++;
                    continue;
                }

                var mesh = new WaterMeshData();
                if (!WaterLakeMeshBuilder.TryBuild(lake.OutlineXZ, lake.SurfaceWorldY, lake.MaxDepthMeters, mesh))
                {
                    _lastMetrics.invalidBodySkips++;
                    continue;
                }

                var body = new WaterBodyRuntime(
                    lake.StableId,
                    WaterBodyKind.Lake,
                    FingerprintLake(lake, settings),
                    lake.SurfaceWorldY,
                    ComputeBounds(lake.OutlineXZ),
                    outlineXZ: lake.OutlineXZ,
                    maxCenterDepth: Mathf.Max(0.05f, lake.MaxDepthMeters));

                var host = MaterializeMesh(folder, $"Lake_{lake.StableId}", mesh, _materials?.LakeMaterial, body);
                bodies.Add(body);
                generated.Add(new GeneratedBody(body, host, mesh));
                AccumulateMeshMetrics(mesh);
            }
        }

        private static ulong FingerprintLake(LakeRecord lake, in WaterSettings settings)
        {
            var hash = new WaterStableHash(0x4C414B4500000001UL);
            hash.Append(lake.StableId);
            hash.Append(lake.SurfaceWorldY);
            hash.Append(lake.MaxDepthMeters);
            hash.Append(lake.AreaMetersSq);
            hash.Append(lake.OutlineXZ);
            hash.Append(settings.LakeWindSpeedKph);
            hash.Append(settings.LakeWaveWeight);
            hash.Append(settings.WindDirectionDegrees);
            return hash.Finalize();
        }

        /// <summary>
        ///     Generates every river run body from the footprint plan's river features.
        /// </summary>
        /// <remarks>
        ///     Falls back to the raw <c>RiverPolyline</c> when no footprint plan exists, so a plan-less hydrology result -
        ///     which tests construct directly - still produces water rather than silently nothing.
        /// </remarks>
        private void BuildRiverBodies(
            HydrologyPlan hydrology,
            in WaterSettings settings,
            List<WaterBodyRuntime> bodies,
            List<GeneratedBody> generated)
        {
            var features = hydrology.FootprintPlan?.Features;
            if (features != null && features.Count > 0)
            {
                BuildRiverBodiesFromFeatures(features, hydrology, settings, bodies, generated);
                return;
            }

            BuildRiverBodiesFromPolylines(hydrology, settings, bodies, generated);
        }

        private void BuildRiverBodiesFromFeatures(
            IReadOnlyList<InlandWaterFootprintPlan.Feature> features,
            HydrologyPlan hydrology,
            in WaterSettings settings,
            List<WaterBodyRuntime> bodies,
            List<GeneratedBody> generated)
        {
            var folder = EnsureGeneratedFolder(_riverFolderName);
            for (var f = 0; f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || !feature.IsRiver || feature.Points == null || feature.Points.Count < 2)
                    continue;

                var controls = new List<Vector3>(feature.Points.Count);
                var depths = new List<float>(feature.Points.Count);
                for (var p = 0; p < feature.Points.Count; p++)
                {
                    var point = feature.Points[p];
                    if (point == null)
                        continue;
                    controls.Add(new Vector3(point.CenterXZ.x, point.SurfaceWorldY, point.CenterXZ.y));
                    depths.Add(ResolvePointDepth(point));
                }

                var run = ResolveRiverRun(feature, hydrology);
                AppendRiverCandidates(
                    folder, feature.StableId, controls, depths,
                    ResolveRiverFlowSpeeds(controls), settings, bodies, generated);
            }
        }

        private void BuildRiverBodiesFromPolylines(
            HydrologyPlan hydrology,
            in WaterSettings settings,
            List<WaterBodyRuntime> bodies,
            List<GeneratedBody> generated)
        {
            var rivers = hydrology.Rivers;
            if (rivers == null || rivers.Length == 0)
                return;

            var folder = EnsureGeneratedFolder(_riverFolderName);
            for (var r = 0; r < rivers.Length; r++)
            {
                var river = rivers[r];
                if (river?.PointsXZ == null || river.PointsXZ.Length < 2)
                {
                    _lastMetrics.invalidBodySkips++;
                    continue;
                }

                var controls = new List<Vector3>(river.PointsXZ.Length);
                var depths = new List<float>(river.PointsXZ.Length);
                for (var p = 0; p < river.PointsXZ.Length; p++)
                {
                    var surfaceY = river.SurfaceWorldYMeters != null && p < river.SurfaceWorldYMeters.Length
                        ? river.SurfaceWorldYMeters[p]
                        : settings.SeaLevelWorldY;
                    controls.Add(new Vector3(river.PointsXZ[p].x, surfaceY, river.PointsXZ[p].y));
                    // The RAW polyline carries the river's own authored depth per point; the footprint's fitted clearance
                    // is the equivalent value when a plan exists, and this branch is only reached without one.
                    depths.Add(Mathf.Max(0.05f, river.DepthMeters != null && p < river.DepthMeters.Length
                        ? river.DepthMeters[p]
                        : 2f));
                }

                AppendRiverCandidates(
                    folder, river.StableId, controls, depths,
                    ResolveRiverFlowSpeeds(controls), settings, bodies, generated);
            }
        }

        /// <summary>
        ///     Builds one river run's mesh and body, counting an invalid skip when the ribbon cannot form.
        /// </summary>
        private void AppendRiverCandidates(
            Transform folder,
            ulong stableId,
            List<Vector3> controls,
            List<float> depths,
            float[] flowSpeeds,
            in WaterSettings settings,
            List<WaterBodyRuntime> bodies,
            List<GeneratedBody> generated)
        {
            if (controls.Count < 2)
            {
                _lastMetrics.invalidBodySkips++;
                return;
            }

            // The profile's value is the ribbon's FULL rendered WIDTH, which is what WaterRibbonSampler calls its "radius"
            // and what the carve validated against - the sampler halves it internally to get a half-width. Handing it a
            // doubled value renders a ribbon twice as wide as the concealed bank the carve shaped, so the water overhangs
            // its own channel on both sides.
            var radius = settings.RiverRenderHalfWidthMeters;
            // THE RENDER'S OWN SUBDIVISION COUNT, NOT THE CARVE'S. They were the same value until now, and it was
            // pinned at 1 - one sample every 4 m - because that is what the CARVE can afford to validate. A 4 m step
            // on a 40 m wide river is a visible straight facet per step, so the rendered course read as a chain of
            // overlapping segments rather than one smooth ribbon. The carve keeps its coarse count; this walks the
            // same curve more finely.
            var result = WaterRiverRibbonMeshBuilder.TryBuild(
                controls, radius, depths, flowSpeeds, settings.RiverRenderSubdivisionCount, closed: false);
            if (result == null)
            {
                _lastMetrics.invalidBodySkips++;
                return;
            }

            var ribbon = WaterRibbonShape.Build(result.Centers, result.HalfWidths, result.Depths, result.Flow);
            var maxCenterDepth = 0f;
            for (var i = 0; i < result.Depths.Count; i++)
                maxCenterDepth = Mathf.Max(maxCenterDepth, result.Depths[i]);

            var body = new WaterBodyRuntime(
                stableId,
                WaterBodyKind.River,
                FingerprintRiver(stableId, controls, depths, result),
                result.Centers[0].y,
                result.Mesh.BoundsXZ(),
                ribbon: ribbon,
                maxCenterDepth: maxCenterDepth);

            var host = MaterializeMesh(folder, $"River_{stableId}", result.Mesh, _materials?.RiverMaterial, body);
            bodies.Add(body);
            generated.Add(new GeneratedBody(body, host, result.Mesh));
            _riverBodyIds.Add(stableId);
            AccumulateMeshMetrics(result.Mesh);
        }

        /// <summary>
        ///     Water depth at a footprint control.
        /// </summary>
        /// <remarks>
        ///     Uses the control's REQUESTED bed clearance, which is the depth the carve was asked to produce, rather than
        ///     re-sampling terrain. Re-sampling would report a depth that disagrees with the mesh wherever the
        ///     cross-section tapers toward the bank, and would cost a terrain lookup per control per rebuild.
        /// </remarks>
        private static float ResolvePointDepth(InlandWaterFootprintPlan.Point point) =>
            Mathf.Max(0.05f, point.RequestedBedClearanceMeters);

        private RiverPolyline ResolveRiverRun(InlandWaterFootprintPlan.Feature feature, HydrologyPlan hydrology)
        {
            var rivers = hydrology.Rivers;
            if (rivers == null || feature.SourceRiverStableId == 0UL)
                return null;
            for (var i = 0; i < rivers.Length; i++)
            {
                if (rivers[i] != null && rivers[i].StableId == feature.SourceRiverStableId)
                    return rivers[i];
            }

            return null;
        }

        /// <summary>
        ///     Downstream flow speed per control, derived from the water's OWN local gradient.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THIS USED TO BE A LINEAR RAMP OVER THE CONTROL INDEX, and the river it was handed was explicitly
        ///     discarded. That made the speed depend on how far along the course a control sits rather than on how
        ///     steep the water is there, so a reach whose grade runs from 0.05 to 0.64 - measured on the seed-1 course -
        ///     showed the same flow on its cascades as on its flats, and the profile's min/max were a positional
        ///     interpolation rather than a window.
        ///     </para>
        ///     <para>
        ///     Open-channel flow goes roughly as the square root of the energy slope, so speed is taken from
        ///     <c>sqrt(localSlope)</c> and clamped to the profile's authored window. The window is normalised against
        ///     <c>MaxDownstreamGrade</c>, which maps the profile's own design grade to the MIDDLE of the window: a
        ///     reach at the design grade flows at the average of the two authored speeds, steeper runs faster up to the
        ///     maximum, and flatter runs slower down to the minimum. No new tuning value is introduced, and the flow now
        ///     follows the ground the surface was fitted to - which is also why this takes the MESH controls rather than
        ///     the raw polyline: those carry the fitted surface the water is actually drawn at.
        ///     </para>
        /// </remarks>
        private float[] ResolveRiverFlowSpeeds(IReadOnlyList<Vector3> controls)
        {
            var count = controls?.Count ?? 0;
            var speeds = new float[count];
            if (count == 0)
                return speeds;

            var minimum = Mathf.Max(0f, _settings.RiverMinimumFlowSpeedMetersPerSecond);
            var maximum = Mathf.Max(minimum, _settings.RiverMaximumFlowSpeedMetersPerSecond);

            // HOW FAR THE WATER HAS FALLEN SO FAR, as a fraction of the reach's own total fall. Speed follows the FALL
            // rather than the control index, so a steep section gains speed quickly and a flat one barely at all -
            // which is what makes the flow read as water going downhill instead of as a texture scrolling evenly.
            //
            // A LOCAL-GRADIENT rule was tried first and rejected on measurement: sqrt(localSlope) normalised against
            // MaxDownstreamGrade saturates at both ends, because a terrain-following surface is near-flat almost
            // everywhere with rare cascades. Measured on the seed-1 course it produced
            // "4.00 0.75 0.75 0.75 0.75 0.75 0.75 0.75" - every station pinned to an end of the window, which is a
            // step function and worse than the linear ramp this replaces. Cumulative fall cannot do that: it spans the
            // window by construction between the source and the mouth.
            var sourceY = controls[0].y;
            var totalFall = Mathf.Max(0.001f, sourceY - controls[count - 1].y);
            for (var i = 0; i < count; i++)
            {
                var t = Mathf.Clamp01((sourceY - controls[i].y) / totalFall);
                speeds[i] = Mathf.Lerp(minimum, maximum, t);
            }

            return speeds;
        }

        private static ulong FingerprintRiver(
            ulong stableId,
            List<Vector3> controls,
            List<float> depths,
            RiverRibbonResult result)
        {
            var hash = new WaterStableHash(0x5249564552000001UL);
            hash.Append(stableId);
            hash.Append(controls.Count);
            for (var i = 0; i < controls.Count; i++)
                hash.Append(controls[i]);
            for (var i = 0; i < depths.Count; i++)
                hash.Append(depths[i]);

            // The sample count is a builder output, not an input: including it means a change in the sampler's spacing rule
            // regenerates the geometry instead of silently leaving a stale mesh with the old topology.
            hash.Append(result.Centers.Count);
            hash.Append(result.Mesh.VertexCount);
            hash.Append(result.Mesh.TriangleCount);
            // FLOW TOO, because it is an input to how the surface reads and moves NO vertex. A flow-only change used to
            // leave this hash identical, so the river kept its old flow and nothing in any log said why - the same trap
            // the sample count above was added to close.
            hash.Append(result.Flow.Count);
            for (var i = 0; i < result.Flow.Count; i++)
                hash.Append(result.Flow[i]);
            return hash.Finalize();
        }

        private static Rect ComputeBounds(IReadOnlyList<Vector2> outlineXZ)
        {
            if (outlineXZ == null || outlineXZ.Count == 0)
                return new Rect(0f, 0f, 0f, 0f);
            var minX = float.PositiveInfinity;
            var minZ = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxZ = float.NegativeInfinity;
            for (var i = 0; i < outlineXZ.Count; i++)
            {
                var p = outlineXZ[i];
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.y < minZ) minZ = p.y;
                if (p.y > maxZ) maxZ = p.y;
            }

            return new Rect(minX, minZ, maxX - minX, maxZ - minZ);
        }

        private void AccumulateMeshMetrics(WaterMeshData mesh)
        {
            if (mesh == null)
                return;
            _lastMetrics.vertexCount += mesh.VertexCount;
            _lastMetrics.triangleCount += mesh.TriangleCount;
        }
    }
}
