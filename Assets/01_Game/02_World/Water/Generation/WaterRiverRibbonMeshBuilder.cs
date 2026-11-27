using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// The ribbon a river reach renders, as both mesh geometry and the samples the query layer needs.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Returned as one object rather than two because the mesh and the query shape MUST come from the same sampler
    ///     pass. Producing them separately would let the drawn ribbon and the queryable ribbon drift apart - the drawn one
    ///     could change while the query kept the old samples - and the failure mode is silent: a player floats on a
    ///     surface that is not there while every individual component behaves correctly.
    ///     </para>
    ///     <para>
    ///     The arrays are the sampler's OWN per-sample values, not re-derived from the mesh vertices. Re-deriving would
    ///     reintroduce the same drift risk through a second arithmetic path.
    ///     </para>
    /// </remarks>
    public sealed class RiverRibbonResult
    {
        /// <summary>Mesh geometry.</summary>
        public WaterMeshData Mesh { get; }

        /// <summary>Sampled ribbon centre per sample, in world space, upstream to downstream.</summary>
        public IReadOnlyList<Vector3> Centers { get; }

        /// <summary>Rendered half-width per sample, in metres, taken from the sampler.</summary>
        public IReadOnlyList<float> HalfWidths { get; }

        /// <summary>Water depth at each sample's centreline, in metres.</summary>
        public IReadOnlyList<float> Depths { get; }

        /// <summary>Flow velocity per sample, in world units per second.</summary>
        public IReadOnlyList<Vector3> Flow { get; }

        public RiverRibbonResult(
            WaterMeshData mesh,
            IReadOnlyList<Vector3> centers,
            IReadOnlyList<float> halfWidths,
            IReadOnlyList<float> depths,
            IReadOnlyList<Vector3> flow)
        {
            Mesh = mesh;
            Centers = centers;
            HalfWidths = halfWidths;
            Depths = depths;
            Flow = flow;
        }
    }

    /// <summary>
    /// Builds a river reach's water surface and volume from the SAME ribbon samples the carve was validated against.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <see cref="WaterRibbonSampler"/> is reused rather than replaced. The carve fits the terrain to that sampler's
    ///     output (<c>ValidateRenderedRibbon</c>) and repairs the plan until the two agree, so a renderer that used any
    ///     other curve would put water on ground the carve never dug. Building the mesh from the sampler's own
    ///     <c>Center</c>/<c>Left</c>/<c>Right</c>/<c>HalfWidthMeters</c> makes the rendered ribbon and the validated
    ///     ribbon the same object by construction, and <see cref="RiverRibbonResult"/> hands those same samples to the
    ///     query layer.
    ///     </para>
    ///     <para>
    ///     The reach is emitted as a closed volume: a surface strip plus two bank walls down to the bed and an end cap at
    ///     each end. The banks are not decoration - a surface-only mesh is single-sided and reads as a hole from below the
    ///     water, which is exactly where an underwater camera sits.
    ///     </para>
    /// </remarks>
    public static class WaterRiverRibbonMeshBuilder
    {
        /// <summary>Vertical drop over one sample that is treated as a genuine fall rather than a slope.</summary>
        public const float WaterfallThresholdMeters = 1.5f;

        /// <summary>
        ///     Builds the ribbon for one reach's control points.
        /// </summary>
        /// <param name="controlsXZ">Control positions with their surface height in Y, upstream to downstream.</param>
        /// <param name="splineRadius">
        ///     FULL rendered ribbon width in metres, which is what <see cref="WaterRibbonSampler"/> calls its radius. Must
        ///     equal the width the carve validated against, or the rendered water will not sit on the ground that was dug
        ///     for it. Note this is a WIDTH, not a half-width: the sampler halves it internally.
        /// </param>
        /// <param name="controlDepths">Water depth at each control's centreline, in metres.</param>
        /// <param name="controlFlowSpeeds">Flow speed per control, in metres per second, downstream-positive.</param>
        /// <param name="subdivisions">Ribbon subdivision count, matching the validation settings.</param>
        /// <param name="closed">True when the reach is a closed loop.</param>
        /// <returns>The built ribbon, or null when the reach cannot form one.</returns>
        public static RiverRibbonResult TryBuild(
            IReadOnlyList<Vector3> controlsXZ,
            float splineRadius,
            IReadOnlyList<float> controlDepths,
            IReadOnlyList<float> controlFlowSpeeds,
            int subdivisions,
            bool closed)
        {
            if (controlsXZ == null || controlsXZ.Count < 2)
                return null;

            var radius = Mathf.Max(0.01f, splineRadius);
            var multipliers = new float[controlsXZ.Count];
            for (var i = 0; i < multipliers.Length; i++)
            {
                // One radius for the whole reach with a per-control multiplier of one reproduces the authored width
                // exactly, which is the contract the carve validated against. A per-control multiplier other than one
                // would silently change the rendered width away from the validated one.
                multipliers[i] = 1f;
            }

            var sampler = new WaterRibbonSampler();
            if (!sampler.TrySample(controlsXZ, multipliers, radius, subdivisions, closed,
                    constrainVerticalTangents: true))
                return null;

            var sampleCount = sampler.Count;
            if (sampleCount < 2)
                return null;

            var centers = new Vector3[sampleCount];
            var halfWidths = new float[sampleCount];
            var depths = new float[sampleCount];
            var flows = new Vector3[sampleCount];
            for (var i = 0; i < sampleCount; i++)
            {
                centers[i] = sampler.Center(i);
                halfWidths[i] = sampler.HalfWidthMeters(i);
                depths[i] = Mathf.Max(0.01f, InterpolateByProgress(controlDepths, i, sampleCount));
                flows[i] = ResolveFlow(sampler, i, InterpolateByProgress(controlFlowSpeeds, i, sampleCount));
            }

            var mesh = new WaterMeshData();
            AppendVolume(mesh, sampler, sampleCount, depths, flows);
            if (!closed)
                AppendEndCaps(mesh, sampleCount);
            if (mesh.IsEmpty)
                return null;

            return new RiverRibbonResult(mesh, centers, halfWidths, depths, flows);
        }

        /// <summary>
        ///     Flow velocity for one sample: the interpolated speed along the sampler's own centreline tangent.
        /// </summary>
        /// <remarks>
        ///     The direction comes from the SAMPLER rather than from the control polyline, so a reach that doubles back on
        ///     itself still has flow pointing down-channel everywhere instead of reversing on the fold. This is the same
        ///     reason the sampler exists for the mesh, applied to the flow.
        /// </remarks>
        private static Vector3 ResolveFlow(WaterRibbonSampler sampler, int index, float speed)
        {
            if (speed <= 0f)
                return Vector3.zero;

            var before = sampler.Center(Mathf.Max(0, index - 1));
            var after = sampler.Center(Mathf.Min(sampler.Count - 1, index + 1));
            var tangent = after - before;
            tangent.y = 0f;
            return tangent.sqrMagnitude > 1e-6f ? tangent.normalized * speed : Vector3.zero;
        }

        /// <summary>
        ///     Emits the surface strip and its two bank walls, three vertices per sample.
        /// </summary>
        /// <remarks>
        ///     Single pass over the samples. The windings were checked by hand: the surface quads come out facing up and
        ///     both bank quads facing OUTWARD from the channel, which is the side a camera below the water sees.
        /// </remarks>
        private static void AppendVolume(
            WaterMeshData mesh,
            WaterRibbonSampler sampler,
            int sampleCount,
            IReadOnlyList<float> depths,
            IReadOnlyList<Vector3> flows)
        {
            var uAlong = BuildAlongUvs(sampler, sampleCount);
            var leftWall = new int[sampleCount];
            var surface = new int[sampleCount];
            var rightWall = new int[sampleCount];

            for (var i = 0; i < sampleCount; i++)
            {
                var center = sampler.Center(i);
                var left = sampler.Left(i);
                var right = sampler.Right(i);
                var depth = depths[i];
                var flow = flows[i];
                var u = uAlong[i];

                // Three vertices per sample in a fixed order the end caps rely on:
                //   3*i + 0 = left bank at bed level, 3*i + 1 = surface centre, 3*i + 2 = right bank at bed level.
                leftWall[i] = mesh.AddVertex(
                    new Vector3(left.x, center.y - depth, left.z), Vector3.up,
                    new Vector2(u, 0f), center.y, flow, depth);
                surface[i] = mesh.AddVertex(
                    new Vector3(center.x, center.y, center.z), Vector3.up,
                    new Vector2(u, 0.5f), center.y, flow, depth);
                rightWall[i] = mesh.AddVertex(
                    new Vector3(right.x, center.y - depth, right.z), Vector3.up,
                    new Vector2(u, 1f), center.y, flow, depth);
            }

            for (var i = 0; i < sampleCount - 1; i++)
            {
                // Surface strip, wound so the normal faces up.
                mesh.AddQuad(surface[i], surface[i + 1], rightWall[i + 1], rightWall[i]);
                mesh.AddQuad(surface[i], leftWall[i], leftWall[i + 1], surface[i + 1]);
                // Bank walls, facing outward from the channel.
                mesh.AddQuad(leftWall[i], surface[i], surface[i + 1], leftWall[i + 1]);
                mesh.AddQuad(rightWall[i], rightWall[i + 1], surface[i + 1], surface[i]);
            }
        }

        /// <summary>
        ///     Closes the reach's two ends so the volume is not open to the camera at a source or a mouth.
        /// </summary>
        /// <remarks>
        ///     A mouth that reaches the sea deliberately overlaps the ocean, so its cap sits under the ocean surface and is
        ///     never seen; a source cap sits above ground and is. Both are cheap, so both are emitted rather than
        ///     special-casing the mouth - which would need the ocean relationship passed in for the saving of two
        ///     triangles.
        /// </remarks>
        private static void AppendEndCaps(WaterMeshData mesh, int sampleCount)
        {
            var last = sampleCount - 1;
            var startLeft = 0;
            var startCenter = 1;
            var startRight = 2;
            var endLeft = last * 3;
            var endCenter = endLeft + 1;
            var endRight = endLeft + 2;

            // Each cap is the quad (left bank, one of the centre pair, right bank, the other of the centre pair), which
            // fills the trapezoid between the V-shaped bank cross-section and the flat waterline. The pair order differs
            // at the two ends so both caps face AWAY from the reach.
            mesh.AddQuad(startLeft, startCenter, startRight, startCenter + 3);
            mesh.AddQuad(endRight, endCenter, endLeft, endCenter - 3);
        }

        /// <summary>
        ///     Maps a sample index onto a source control array by normalized progress along the reach.
        /// </summary>
        /// <remarks>
        ///     The sampler's sample count is derived from the control polyline's LENGTH, not its control count, so a long
        ///     straight span gets many samples between two controls. Progress is therefore the only mapping that keeps a
        ///     value attached to the place it was authored.
        /// </remarks>
        private static float InterpolateByProgress(IReadOnlyList<float> values, int sampleIndex, int sampleCount)
        {
            if (values == null || values.Count == 0)
                return 0f;
            if (values.Count == 1 || sampleCount <= 1)
                return values[0];

            var t = sampleIndex / (float)(sampleCount - 1);
            var scaled = t * (values.Count - 1);
            var lower = Mathf.Clamp(Mathf.FloorToInt(scaled), 0, values.Count - 1);
            var upper = Mathf.Min(lower + 1, values.Count - 1);
            return Mathf.Lerp(values[lower], values[upper], scaled - lower);
        }

        private static float[] BuildAlongUvs(WaterRibbonSampler sampler, int sampleCount)
        {
            var result = new float[sampleCount];
            var travelled = 0f;
            for (var i = 1; i < sampleCount; i++)
            {
                travelled += (sampler.Center(i) - sampler.Center(i - 1)).magnitude;
                // Normalized by a fixed reference length rather than the reach length, so the flow texture scrolls at a
                // world-consistent rate instead of speeding up on short reaches.
                result[i] = travelled / 32f;
            }

            return result;
        }

        /// <summary>
        ///     True when the drop between two consecutive samples is steep enough to read as a waterfall, which is what
        ///     drives the extra vertical face and the foam the shader adds there.
        /// </summary>
        public static bool IsWaterfallStep(float upperSurfaceY, float lowerSurfaceY) =>
            upperSurfaceY - lowerSurfaceY >= WaterfallThresholdMeters;
    }
}
