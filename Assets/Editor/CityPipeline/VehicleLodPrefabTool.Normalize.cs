#if UNITY_EDITOR
// VehicleLodPrefabTool.Normalize.cs
// Puts every generated vehicle on the convention its CONSUMERS already assume: pivot at tyre contact, nose +Z.
//
// WHY. Every consumer of these prefabs places one by writing `position.y` straight from the terrain and then
// `Quaternion.Euler(0, yaw, 0)` - CityParkedCarPlacer.cs:236-241, CityParkedCarPlacer.CommercialCarParks.cs:101-110
// ("Yaw so the prefab's +Z forward points along the nose direction") and the TrafficSystem. BuildPrefab used to
// add the LODGroup and nothing else, so the prefabs kept the FBX pivot - the bounding-box centre - and the FBX
// nose. Measured (artifacts/offline-world/findings/parked-cars-pivot-and-forward.md): cars sat 0.57-1.04 m
// underground, and every car's nose pointed +X (the Harley's -X), i.e. exactly 90 deg across the driveway a
// 4.2-5.3 m car is meant to fit. That switch is where the two conventions met, so the fix belongs here, at the
// owner of the data, and not in each placer.
//
// THE AXIS IS THE BODY'S, NOT THE WHEELS'. The first cut yawed by the front/rear wheel means, which is only as
// straight as the wheel markers: measured, the Harley's front wheel sits 0.13 m off the body centreline and its
// rear 0.21 m the other way, so that line is 12 deg off the body (the four cars are within 0.55 deg). A bike
// parked 12 deg across its driveway is visible. So the LOD0 bounds' longer horizontal axis sets the heading and
// the wheel line only picks which end is the nose; the yaw is then exactly a multiple of 90 deg.
//
// THE WHEEL *NAMES* ARE NOT TRUSTWORTHY. Brief 39: the Harley was generated nose -Z and drove tail-first. Its
// source FBX labels the REAR wheel `Harley_Wheel_Front` (and the front one `_Rear`) - proved offline by the
// saddlebags and the handlebar (artifacts/offline-world/vehicles-nose.md). Taking the nose sign from those names
// therefore flipped the bike by 180 deg, while the bounds/wheel-line check happily reported "+Z 5/5". So the sign
// now comes from a label-free landmark first: THE FRONT AXLE SITS CLOSER TO ITS BUMPER THAN THE REAR AXLE DOES.
// Measured overhang (short/long, metres): Harley 0.32/0.47, Sedan 0.81/0.97, Jeeps 0.72/1.22, Ute 0.82/1.55.
// Wheel POSITIONS are right even when their names are swapped, and an overhang ratio above 0.85 is too close to
// call at all. But the overhang is only a claim until something independent supports it:
//
// OVERHANG ALONE IS NOT PROOF. A long-nosed front-wheel-drive car with CORRECT labels has a long front overhang,
// so that landmark would pick its tail - the exact case the marker names get right. The landmark therefore only
// overrides the names when a second, independent signal AGREES with it:
//   * two-wheelers, wheel size: the rear tyre is the larger one (Harley 0.18 m against 0.14 m);
//   * two-wheelers, high region: the handlebar/mirrors sit AHEAD of the wheelbase midpoint;
//   * cars, high region: the cabin/greenhouse sits BEHIND the wheelbase midpoint (Sedan/Jeep about 0.5-1.0 m).
// The high region is the top 15% of the body renderers' own vertices, read through MeshUtility because the LOD0
// meshes are not Read/Write enabled - so it is measured from geometry, never from a name. If the overhang
// disagrees with the names and no signal agrees, or any signal contradicts, the names are KEPT and the build
// report says "NORMALISE WARNING ... inconclusive". Never a name-keyed special case.
//
// WHAT IT DOES NOT CHANGE. No new parent node is introduced: each LOD child keeps its own pose, only yawed and
// lifted together. The `Root/LODn/...` hierarchy and the wheel child names (`_Wheel_FL/FR/RL/RR`, the Harley's
// `_Wheel_Front/Rear`) are what TrafficSystem binds for wheel spin, so they must survive unchanged.

using System;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class VehicleLodPrefabTool
    {
        /// <summary>Below this the front/rear markers are too close to define an axis, so the prefab is refused.</summary>
        private const float MinWheelbaseMeters = 0.5f;

        /// <summary>Beyond this the wheel markers do not describe the body at all, so the prefab is refused.</summary>
        private const float MaxWheelSkewDegrees = 20f;

        /// <summary>
        ///     A front overhang must be at most this fraction of the rear one to override the wheel-marker sign.
        ///     Measured margins: 0.83 (Sedan), 0.59 (Jeeps), 0.53 (Ute), 0.67 (Harley). Above it, keep the markers.
        /// </summary>
        private const float MaxOverhangRatio = 0.85f;

        /// <summary>
        ///     A two-wheeler's rear tyre must be at least this much larger in radius than the front one before its
        ///     size counts as a nose signal. Measured: Harley 0.18/0.14 = 1.29; the four cars are within 2%.
        /// </summary>
        private const float MinRearTyreRatio = 1.10f;

        /// <summary>Top fraction of the body renderers' height that counts as cabin roof / handlebar.</summary>
        private const float HighRegionFraction = 0.85f;

        /// <summary>
        ///     A bike's high region must sit at least this fraction of the wheelbase away from the midpoint before
        ///     its side is called (the Harley's handlebar is 0.07 of the way forward).
        /// </summary>
        private const float MinHighRegionOffset = 0.05f;

        /// <summary>
        ///     A car's high region must sit further out than a bike's: a ute's cab is only 0.07 of the wheelbase
        ///     ahead of centre, which is too close to call the nose from, so 0.10 keeps it inconclusive.
        /// </summary>
        private const float MinCarHighRegionOffset = 0.10f;

        /// <summary>
        ///     Yaws every LOD child so the longer horizontal axis of the combined LOD0 bounds points +Z, then
        ///     lifts them so LOD0's bounds rest on y = 0. The wheels only choose which end is the nose (sign of
        ///     <c>dot(front - rear, axis)</c>). The label-free axle-overhang landmark may override that sign, but
        ///     only when an independent body/tyre signal agrees with it; otherwise the marker labels win and the
        ///     report says "inconclusive". Returns false (never a guessed transform) when the LOD0 bounds or the
        ///     markers are missing, the wheel line projects less than 0.5 m onto the body axis, or it is more than
        ///     20 deg off that axis; <see cref="BuildPrefab"/> turns that into a failed build.
        /// </summary>
        private static bool NormalizeVehicleFrame(GameObject root, Renderer[] lod0, StringBuilder report)
        {
            var lod0Root = root != null ? root.transform.Find("LOD0") : null;
            if (lod0Root == null)
            {
                report.AppendLine("NORMALISE FAILED: no LOD0 child on " + (root != null ? root.name : "<null>"));
                return false;
            }
            if (!TryReadWheelbase(lod0Root, out var front, out var rear))
            {
                report.AppendLine("NORMALISE FAILED: front/rear wheel markers missing on " + root.name);
                return false;
            }
            if (!TryBodyAxis(lod0, out var axis, out var bodyBounds))
            {
                report.AppendLine("NORMALISE FAILED: LOD0 has no renderer bounds on " + root.name);
                return false;
            }

            var wheelLine = front - rear;
            wheelLine.y = 0f;
            var wheelbase = wheelLine.magnitude;
            if (wheelbase < MinWheelbaseMeters)
            {
                report.AppendLine(string.Format(
                    "NORMALISE FAILED: wheelbase {0:F3} m < {1:F1} m on {2}", wheelbase, MinWheelbaseMeters, root.name));
                return false;
            }

            // The wheels are a sign only. Their in-line separation still has to be believable, or a marker
            // placed beside the body would pick an end from noise.
            var along = Vector3.Dot(wheelLine, axis);
            if (Mathf.Abs(along) <= MinWheelbaseMeters)
            {
                report.AppendLine(string.Format(
                    "NORMALISE FAILED: wheel line projects {0:F3} m along the body axis on {1}", Mathf.Abs(along), root.name));
                return false;
            }

            var nose = along < 0f ? -axis : axis;

            // The marker NAMES are a claim, not evidence: the Harley's source FBX has them swapped. The axle
            // overhang is measurable without them, but it is not enough on its own - a long-nosed car with
            // correct names would be flipped by it. So it only wins when a second, independent signal agrees.
            if (TryLandmarkNose(lod0Root, bodyBounds, axis, out var landmarkNose, out var evidence, out var twoWheeler)
                && Vector3.Dot(landmarkNose, nose) < 0f)
            {
                nose = ResolveNoseDisagreement(root.name, lod0Root, lod0, axis, nose, landmarkNose, evidence,
                    twoWheeler, report);
            }
            axis = nose;

            // THE CHECK IS ON THE LINE, NOT ITS DIRECTION. The wheel line still runs from the label `_Front`
            // to the label `_Rear`; when the landmark overrides a swapped pair, that line points 180 deg away
            // from the nose we just chose while being perfectly aligned with the body. Live, the nose patch
            // read that as 180 - 12 = 168.1 deg and refused the Harley (brief 39c). The sign was already
            // decided above, so the only meaningful quantity is how far the line is off the axis - never
            // which way it points.
            var wheelSkew = Vector3.Angle(wheelLine, axis);
            if (wheelSkew > 90f) { wheelSkew = 180f - wheelSkew; }
            if (wheelSkew > MaxWheelSkewDegrees)
            {
                report.AppendLine(string.Format(
                    "NORMALISE FAILED: wheel line is {0:F1} deg off the body axis on {1} (max {2:F0})",
                    wheelSkew, root.name, MaxWheelSkewDegrees));
                return false;
            }

            // The axis is exactly +/-X or +/-Z, so this yaw is exactly a multiple of 90 deg. Unity's
            // SignedAngle(from, to, up) is the rotation that takes `from` onto `to`: +X comes back as -90 deg,
            // which is also why it can be pre-multiplied onto the existing rotation unchanged.
            var yaw = Vector3.SignedAngle(axis, Vector3.forward, Vector3.up);
            RotateLodChildren(root, yaw);

            var minY = MinWorldY(lod0);
            if (float.IsInfinity(minY))
            {
                report.AppendLine("NORMALISE FAILED: LOD0 has no renderer bounds on " + root.name);
                return false;
            }

            var lift = -minY;
            ShiftLodChildren(root, lift);

            report.AppendLine(string.Format(
                "NORMALISED {0} yaw={1:F2} lift={2:F3} wheelbase={3:F3} wheelSkew={4:F2} lod1MinY={5} lod2MinY={6}",
                root.name, yaw, lift, wheelbase, wheelSkew, FormatMetres(MinWorldY(root, "LOD1")), FormatMetres(MinWorldY(root, "LOD2"))));
            return true;
        }

        /// <summary>
        ///     The label-free nose landmark: the front axle sits closer to its end of the body than the rear axle
        ///     does. The wheel POSITIONS are clustered along <paramref name="axis" /> without reading any name, so
        ///     a swapped <c>_Wheel_Front</c>/<c>_Wheel_Rear</c> pair cannot move the answer. Also reports whether
        ///     the layout is a two-wheeler (exactly one marker per axle), which changes how the high-region signal
        ///     is read. Returns false when the overhangs are too close to call (ratio above
        ///     <see cref="MaxOverhangRatio" />) - a guess is worse than the marker sign.
        /// </summary>
        private static bool TryLandmarkNose(Transform lod0Root, Bounds bodyBounds, Vector3 axis,
            out Vector3 nose, out string evidence, out bool twoWheeler)
        {
            nose = axis;
            evidence = string.Empty;
            twoWheeler = false;
            if (!TryReadAxles(lod0Root, axis, out var lowWheels, out var highWheels, out var lowAxle, out var highAxle))
            {
                return false;
            }
            twoWheeler = lowWheels.Count == 1 && highWheels.Count == 1;
            var centre = Vector3.Dot(bodyBounds.center, axis);
            var half = Mathf.Abs(axis.x) * bodyBounds.size.x * 0.5f + Mathf.Abs(axis.z) * bodyBounds.size.z * 0.5f;
            var lowOverhang = lowAxle - (centre - half);
            var highOverhang = (centre + half) - highAxle;
            if (lowOverhang <= 0f || highOverhang <= 0f) { return false; }
            var shorter = Mathf.Min(lowOverhang, highOverhang);
            var longer = Mathf.Max(lowOverhang, highOverhang);
            if (shorter / longer > MaxOverhangRatio) { return false; }

            var lowEnd = -axis;
            var highEnd = axis;
            if (highOverhang < lowOverhang) { nose = highEnd; }
            else { nose = lowEnd; }
            evidence = string.Format("overhang {0:F2} m on {1} vs {2:F2} m on {3}",
                lowOverhang, FormatAxis(lowEnd), highOverhang, FormatAxis(highEnd));
            return true;
        }

        private static string FormatAxis(Vector3 axis)
        {
            if (Mathf.Abs(axis.x) >= Mathf.Abs(axis.z)) { return axis.x >= 0f ? "+X" : "-X"; }
            return axis.z >= 0f ? "+Z" : "-Z";
        }

        /// <summary>
        ///     The longer horizontal axis of the union of the LOD0 renderer bounds - the body's own long axis,
        ///     which is what a consumer sees - plus that union, which the overhang landmark measures against.
        ///     The wheel markers are deliberately NOT consulted here: they are off-centre on the Harley and
        ///     would tilt the bike (see the header comment).
        /// </summary>
        private static bool TryBodyAxis(Renderer[] lod0, out Vector3 axis, out Bounds bounds)
        {
            axis = Vector3.forward;
            bounds = new Bounds();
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
            if (!found) { return false; }
            axis = bounds.size.x >= bounds.size.z ? Vector3.right : Vector3.forward;
            return true;
        }

        /// <summary>
        ///     Front and rear axle centres from the LOD0 wheel children. Both wheels of an axle are averaged, so a
        ///     marker placed slightly off-centre on its mesh cannot tilt the yaw; the Harley has one per axle.
        /// </summary>
        private static bool TryReadWheelbase(Transform lod0Root, out Vector3 front, out Vector3 rear)
        {
            front = Vector3.zero;
            rear = Vector3.zero;
            var frontCount = 0;
            var rearCount = 0;

            foreach (var candidate in lod0Root.GetComponentsInChildren<Transform>(true))
            {
                var axle = ClassifyWheel(candidate.name);
                if (axle > 0) { front += candidate.position; frontCount++; }
                else if (axle < 0) { rear += candidate.position; rearCount++; }
            }

            if (frontCount == 0 || rearCount == 0) { return false; }
            front /= frontCount;
            rear /= rearCount;
            return true;
        }

        /// <summary>+1 front, -1 rear, 0 for anything that is not a wheel marker.</summary>
        private static int ClassifyWheel(string name)
        {
            if (HasSuffix(name, "_Wheel_FL") || HasSuffix(name, "_Wheel_FR") || HasSuffix(name, "_Wheel_Front")) { return 1; }
            if (HasSuffix(name, "_Wheel_RL") || HasSuffix(name, "_Wheel_RR") || HasSuffix(name, "_Wheel_Rear")) { return -1; }
            return 0;
        }

        private static bool HasSuffix(string value, string suffix)
        {
            return value.EndsWith(suffix, StringComparison.Ordinal);
        }

        /// <summary>
        ///     The same yaw on every LOD child, position included, so the three levels stay in one pose. No parent
        ///     node is added - TrafficSystem binds `Root/LODn/...` by path.
        /// </summary>
        private static void RotateLodChildren(GameObject root, float yaw)
        {
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            for (var i = 0; i < root.transform.childCount; i++)
            {
                var child = root.transform.GetChild(i);
                child.localRotation = rotation * child.localRotation;
                child.localPosition = rotation * child.localPosition;
            }
        }

        /// <summary>LOD0 sets the contact point; every level takes the same lift or LOD swaps would pop.</summary>
        private static void ShiftLodChildren(GameObject root, float lift)
        {
            for (var i = 0; i < root.transform.childCount; i++)
            {
                var child = root.transform.GetChild(i);
                child.localPosition += new Vector3(0f, lift, 0f);
            }
        }

        private static float MinWorldY(Renderer[] renderers)
        {
            var min = float.PositiveInfinity;
            if (renderers == null) { return min; }
            foreach (var renderer in renderers)
            {
                if (renderer != null) { min = Mathf.Min(min, renderer.bounds.min.y); }
            }
            return min;
        }

        private static float MinWorldY(GameObject root, string lodName)
        {
            var lod = root.transform.Find(lodName);
            return lod == null ? float.PositiveInfinity : MinWorldY(lod.GetComponentsInChildren<Renderer>(true));
        }

        private static string FormatMetres(float metres)
        {
            return float.IsInfinity(metres) ? "n/a" : metres.ToString("F3");
        }
    }
}
#endif
