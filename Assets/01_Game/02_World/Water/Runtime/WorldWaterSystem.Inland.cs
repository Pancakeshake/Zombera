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
                    ResolveRiverFlowSpeeds(run, controls.Count), settings, bodies, generated);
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
                    ResolveRiverFlowSpeeds(river, controls.Count), settings, bodies, generated);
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
            var result = WaterRiverRibbonMeshBuilder.TryBuild(
                controls, radius, depths, flowSpeeds, WaterRibbonValidationSettings.RiverSubdivisionCount, closed: false);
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
        ///     Downstream flow speeds interpolated across a river's controls, from the profile's authored window.
        /// </summary>
        /// <remarks>
        ///     Ramps from the minimum to the maximum across the reach rather than assigning one constant, because a river
        ///     that flows at the same speed from source to sea reads as a canal. The flow DIRECTION comes from the
        ///     sampler's own tangent inside the mesh builder, so this only supplies the speed.
        /// </remarks>
        private float[] ResolveRiverFlowSpeeds(RiverPolyline river, int controlCount)
        {
            var speeds = new float[Mathf.Max(0, controlCount)];
            if (speeds.Length == 0)
                return speeds;

            var minimum = Mathf.Max(0f, _settings.RiverMinimumFlowSpeedMetersPerSecond);
            var maximum = Mathf.Max(minimum, _settings.RiverMaximumFlowSpeedMetersPerSecond);
            for (var i = 0; i < speeds.Length; i++)
            {
                var t = speeds.Length > 1 ? i / (float)(speeds.Length - 1) : 0f;
                speeds[i] = Mathf.Lerp(minimum, maximum, t);
            }

            _ = river;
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
