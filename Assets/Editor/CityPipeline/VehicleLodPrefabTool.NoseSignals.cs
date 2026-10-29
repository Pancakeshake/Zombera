#if UNITY_EDITOR
// VehicleLodPrefabTool.NoseSignals.cs
// The independent signals that harden the axle-overhang nose landmark (see VehicleLodPrefabTool.Normalize.cs).
//
// WHY. Brief 39 replaced the wheel-marker sign with an axle-overhang landmark: the front axle sits closer to
// its bumper. That is right for the five current prefabs, but overhang alone is not proof - a long-nosed
// front-wheel-drive car with CORRECT labels has a long front overhang, so the landmark would flip it. The
// overhang therefore only overrides the names when a second, independent signal agrees, and any signal that
// contradicts it keeps the names:
//   * two-wheelers, wheel size: the rear tyre is the larger one (Harley 0.18 m against 0.14 m; the four cars
//     are within 2%, so car tyre size is deliberately not read - it depends on the drivetrain);
//   * two-wheelers, high region: handlebar/mirrors sit ahead of the wheelbase midpoint;
//   * cars, high region: cabin/greenhouse sits behind the wheelbase midpoint (Sedan/Jeep about 0.5-1.0 m).
// The high region is the top 15% of the body renderers' vertices. The LOD0 meshes are not Read/Write enabled,
// so it is read through MeshUtility.AcquireReadOnlyMeshData, which is Editor-only and skips that check.
//
// FRAME (brief 39c). Those vertices come back MESH-LOCAL, 0.01-scaled by the FBX importer, while the wheel
// markers are world positions. The live build compared them raw and reported a handlebar "centroid" 48.55 m
// toward -X of a 1.64 m wheelbase, so every vertex is transformed by the renderer's own matrix (and the result
// is refused unless it lands inside the body's bounds) before it can reach the height cut.
//
// All measurements are name-blind: the wheel transforms are clustered into two axles by position, and the body
// renderers are identified as everything that is not under a wheel marker. Nothing here keys on a prefab name.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class VehicleLodPrefabTool
    {
        /// <summary>
        ///     Chooses between the marker names and the overhang when they disagree. The overhang is used only
        ///     when at least one independent signal points the same way and no signal points the other way;
        ///     otherwise the marker labels are kept and the report says "inconclusive". Returns the chosen nose.
        /// </summary>
        private static Vector3 ResolveNoseDisagreement(string name, Transform lod0Root, Renderer[] lod0,
            Vector3 axis, Vector3 markerNose, Vector3 landmarkNose, string overhangEvidence, bool twoWheeler,
            StringBuilder report)
        {
            var agree = new List<string>(2);
            var disagree = new List<string>(2);

            if (TryWheelSizeSignal(lod0Root, axis, twoWheeler, landmarkNose, out var wheelNose, out var wheelEvidence))
            {
                RecordSignal(wheelNose, landmarkNose, wheelEvidence, agree, disagree);
            }
            if (TryHighRegionSignal(lod0, lod0Root, axis, twoWheeler, out var highNose, out var highEvidence))
            {
                RecordSignal(highNose, landmarkNose, highEvidence, agree, disagree);
            }

            if (agree.Count > 0 && disagree.Count == 0)
            {
                report.AppendLine(string.Format(
                    "NORMALISE WARNING: {0} wheel markers put the nose on {1}, but the axle-overhang landmark ({2}) puts it on {3}; independent signal(s) agree ({4}) - using the landmark; the source wheel markers are mislabelled",
                    name, FormatAxis(markerNose), overhangEvidence, FormatAxis(landmarkNose), string.Join("; ", agree)));
                return landmarkNose;
            }

            var detail = agree.Count == 0 && disagree.Count == 0
                ? "no measurable signal"
                : "agree: " + (agree.Count == 0 ? "none" : string.Join("; ", agree))
                  + " / disagree: " + (disagree.Count == 0 ? "none" : string.Join("; ", disagree));
            report.AppendLine(string.Format(
                "NORMALISE WARNING: {0} wheel markers put the nose on {1}, and the axle-overhang landmark ({2}) puts it on {3}, but the independent signals do not support the overhang ({4}) - keeping the marker labels (inconclusive)",
                name, FormatAxis(markerNose), overhangEvidence, FormatAxis(landmarkNose), detail));
            return markerNose;
        }

        private static void RecordSignal(Vector3 signalNose, Vector3 landmarkNose, string evidence,
            List<string> agree, List<string> disagree)
        {
            if (Vector3.Dot(signalNose, landmarkNose) > 0f) { agree.Add(evidence); }
            else { disagree.Add(evidence); }
        }

        /// <summary>
        ///     Two-wheelers carry a clear wheel-size asymmetry (a fat rear tyre); cars do not, and their front/rear
        ///     sizes depend on the drivetrain, so this signal is only read for the one-marker-per-axle layout. It
        ///     agrees with an overhang that puts the nose on the smaller wheel.
        /// </summary>
        private static bool TryWheelSizeSignal(Transform lod0Root, Vector3 axis, bool twoWheeler,
            Vector3 landmarkNose, out Vector3 nose, out string evidence)
        {
            nose = landmarkNose;
            evidence = string.Empty;
            if (!twoWheeler) { return false; }
            if (!TryReadAxles(lod0Root, axis, out var lowWheels, out var highWheels, out _, out _)) { return false; }

            var frontIsLow = Vector3.Dot(landmarkNose, axis) < 0f;
            var frontRadius = MeanWheelRadius(frontIsLow ? lowWheels : highWheels, axis);
            var rearRadius = MeanWheelRadius(frontIsLow ? highWheels : lowWheels, axis);
            if (frontRadius <= 0f || rearRadius <= 0f) { return false; }
            if (rearRadius < frontRadius * MinRearTyreRatio) { return false; }

            evidence = string.Format("rear tyre radius {0:F2} m vs front {1:F2} m", rearRadius, frontRadius);
            return true;
        }

        private static float MeanWheelRadius(List<Transform> wheels, Vector3 axis)
        {
            var sum = 0f;
            var count = 0;
            foreach (var wheel in wheels)
            {
                var renderer = wheel.GetComponentInChildren<Renderer>(true);
                if (renderer == null) { continue; }
                var extents = renderer.bounds.extents;
                var along = Mathf.Abs(axis.x) * extents.x + Mathf.Abs(axis.z) * extents.z;
                sum += Mathf.Max(along, extents.y);
                count++;
            }
            return count == 0 ? 0f : sum / count;
        }

        /// <summary>
        ///     The body's high region is the cabin roof on a car and the handlebar/mirrors on a bike. A car's
        ///     cabin sits behind the wheelbase midpoint, a bike's bars ahead of it, so the high region is on the
        ///     REAR side for a car and the FRONT side for a bike. The side is only used when the offset is at
        ///     least <see cref="MinHighRegionOffset" /> (bike) or <see cref="MinCarHighRegionOffset" /> (car) of
        ///     the wheelbase.
        /// </summary>
        private static bool TryHighRegionSignal(Renderer[] lod0, Transform lod0Root, Vector3 axis, bool twoWheeler,
            out Vector3 nose, out string evidence)
        {
            nose = axis;
            evidence = string.Empty;
            if (!TryReadAxles(lod0Root, axis, out _, out _, out var lowAxle, out var highAxle)) { return false; }
            if (!TryHighRegionCentre(lod0, lod0Root, axis, out var centre)) { return false; }

            var wheelbase = highAxle - lowAxle;
            if (wheelbase <= 0f) { return false; }
            var offset = centre - (lowAxle + highAxle) * 0.5f;
            var minimum = (twoWheeler ? MinHighRegionOffset : MinCarHighRegionOffset) * wheelbase;
            if (Mathf.Abs(offset) < minimum) { return false; }

            var highSide = offset > 0f ? axis : -axis;
            nose = twoWheeler ? highSide : -highSide;
            evidence = string.Format("{0} centroid {1:F2} m toward {2} of the wheelbase midpoint",
                twoWheeler ? "handlebar/mirror" : "cabin/greenhouse", Mathf.Abs(offset), FormatAxis(highSide));
            return true;
        }

        /// <summary>
        ///     Vertex centroid of the top <see cref="HighRegionFraction" /> of the body renderers' height, projected
        ///     on <paramref name="axis" />. Wheel renderers are excluded by name classification, so a fat tyre
        ///     cannot pull the cabin signal. MeshUtility is Editor-only and reads meshes whose Read/Write is off.
        /// </summary>
        private static bool TryHighRegionCentre(Renderer[] lod0, Transform lod0Root, Vector3 axis, out float centre)
        {
            centre = 0f;
            var wheels = WheelTransforms(lod0Root);
            var points = new List<Vector3>(4096);
            if (lod0 != null)
            {
                foreach (var renderer in lod0)
                {
                    if (renderer == null || IsUnderWheel(renderer.transform, wheels, lod0Root)) { continue; }
                    AddBodyVertices(renderer, points);
                }
            }
            if (points.Count == 0) { return false; }

            var minY = float.PositiveInfinity;
            var maxY = float.NegativeInfinity;
            foreach (var point in points)
            {
                minY = Mathf.Min(minY, point.y);
                maxY = Mathf.Max(maxY, point.y);
            }
            if (maxY <= minY) { return false; }

            var cut = minY + HighRegionFraction * (maxY - minY);
            var sum = 0f;
            var count = 0;
            var mean = Vector3.zero;
            foreach (var point in points)
            {
                if (point.y < cut) { continue; }
                sum += Vector3.Dot(point, axis);
                mean += point;
                count++;
            }
            if (count == 0) { return false; }

            // FRAME GUARD. The live failure (brief 39c) reported this centroid 48.55 m toward -X of a
            // 1.64 m wheelbase: a raw, mesh-local cloud measured against world markers. Every vertex is now
            // in world space, so a handlebar or a cabin roof MUST land inside the body's own bounds. If it
            // does not, the frame is wrong again and the hardening keeps the marker labels instead of
            // letting a 48 m "centroid" decide the nose. This is the check that would have caught it.
            mean /= count;
            if (!WorldBounds(lod0).Contains(mean)) { return false; }

            centre = sum / count;
            return true;
        }

        /// <summary>Union of the LOD0 renderers' world bounds, i.e. the body a high-region centroid must lie in.</summary>
        private static Bounds WorldBounds(Renderer[] lod0)
        {
            var bounds = new Bounds();
            var found = false;
            if (lod0 != null)
            {
                foreach (var renderer in lod0)
                {
                    if (renderer == null) { continue; }
                    if (!found) { bounds = renderer.bounds; found = true; }
                    else { bounds.Encapsulate(renderer.bounds); }
                }
            }
            return bounds;
        }

        private static void AddBodyVertices(Renderer renderer, List<Vector3> points)
        {
            var mesh = SharedMesh(renderer);
            if (mesh == null) { return; }
            var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
            try
            {
                var vertices = data[0].GetVertexData<Vector3>();
                // THE VERTICES ARE MESH-LOCAL. MeshUtility hands back the FBX mesh in its own space,
                // 0.01-scaled by the importer here, while the wheel markers are world positions. Comparing
                // the two raw is what produced the live 48.55 m centroid, so every vertex goes through
                // the renderer's own matrix before it can reach the height cut or the centroid - nothing
                // below ever sees a raw mesh-local point.
                var matrix = renderer.localToWorldMatrix;
                for (var i = 0; i < vertices.Length; i++) { points.Add(matrix.MultiplyPoint3x4(vertices[i])); }
            }
            finally
            {
                data.Dispose();
            }
        }

        private static Mesh SharedMesh(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned) { return skinned.sharedMesh; }
            var filter = renderer.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }

        private static List<Transform> WheelTransforms(Transform lod0Root)
        {
            var wheels = new List<Transform>(8);
            foreach (var candidate in lod0Root.GetComponentsInChildren<Transform>(true))
            {
                if (ClassifyWheel(candidate.name) != 0) { wheels.Add(candidate); }
            }
            return wheels;
        }

        private static bool IsUnderWheel(Transform transform, List<Transform> wheels, Transform lod0Root)
        {
            for (var current = transform; current != null && current != lod0Root; current = current.parent)
            {
                if (wheels.Contains(current)) { return true; }
            }
            return false;
        }

        /// <summary>
        ///     Splits the LOD0 wheel transforms into two axles by the largest gap along <paramref name="axis" />.
        ///     Deliberately name-blind: every wheel marker is just a point. Returns the clusters as well as their
        ///     mean projections, so the hardening can compare tyre sizes without another traversal.
        /// </summary>
        private static bool TryReadAxles(Transform lod0Root, Vector3 axis, out List<Transform> lowWheels,
            out List<Transform> highWheels, out float low, out float high)
        {
            lowWheels = new List<Transform>(4);
            highWheels = new List<Transform>(4);
            low = 0f;
            high = 0f;
            var wheels = new List<Transform>(8);
            var projections = new List<float>(8);
            foreach (var candidate in lod0Root.GetComponentsInChildren<Transform>(true))
            {
                if (ClassifyWheel(candidate.name) == 0) { continue; }
                wheels.Add(candidate);
                projections.Add(Vector3.Dot(candidate.position, axis));
            }
            if (wheels.Count < 2) { return false; }

            var order = new List<int>(wheels.Count);
            for (var i = 0; i < wheels.Count; i++) { order.Add(i); }
            order.Sort((a, b) => projections[a].CompareTo(projections[b]));

            var split = 1;
            var widestGap = 0f;
            for (var i = 1; i < order.Count; i++)
            {
                var gap = projections[order[i]] - projections[order[i - 1]];
                if (gap > widestGap) { widestGap = gap; split = i; }
            }
            if (widestGap <= 0f) { return false; }

            for (var i = 0; i < split; i++)
            {
                var index = order[i];
                lowWheels.Add(wheels[index]);
                low += projections[index];
            }
            for (var i = split; i < order.Count; i++)
            {
                var index = order[i];
                highWheels.Add(wheels[index]);
                high += projections[index];
            }
            low /= split;
            high /= order.Count - split;
            return true;
        }
    }
}
#endif
