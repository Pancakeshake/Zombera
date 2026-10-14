#if UNITY_EDITOR
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Measures which way a prop's front faces, from the TALL end or the overhanging part.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE METHOD IS PRESCRIBED, NOT INVENTED. RoomPropTypes states it, and states the cost of not
    ///     following it: "A SYMMETRIC-LOOKING PART CANNOT SETTLE IT, AND READING ONE ANYWAY COST TWO ROUNDS.
    ///     This flag was first set from a toilet's SEAT ring, whose pivot-relative offset is its HINGE end and
    ///     therefore the opposite end from the bowl; every toilet was then placed with its bowl in the wall and
    ///     the tank in the room, and the placement was reported as correct twice. The bounds cannot answer it
    ///     either - a vanity spans -0.251..+0.231. Measure the TALL end or the overhanging part."
    ///     </para>
    ///     <para>
    ///     NO PART NAMES ANYWHERE. An earlier version matched on Drawer, Seat, Flush, Handle and Cover, and
    ///     that produced three different answers across seven toilets of one pack - those names sit in
    ///     different places on different models, and a SEAT sits on the opposite end from the bowl. Everything
    ///     here is read from vertex positions, so it cannot be fooled by a name.
    ///     </para>
    ///     <para>
    ///     THE ANSWER IS REPORTED, NOT ASSUMED. TryMeasureFront returns false when a prop has no measurable
    ///     asymmetry, which means UNKNOWN - the bathtubs are symmetric and have no facing to get wrong, and
    ///     nothing here should claim to have checked them.
    ///     </para>
    /// </remarks>
    public static class PropFrontMeasure
    {
        /// <summary>How much taller one end must be before a tank-backed shape is read from it.</summary>
        private const float TallEndMinimumDrop = 0.25f;

        /// <summary>How far apart the tall and low ends must sit in Z before the split means anything.</summary>
        private const float TallEndMinimumSeparation = 0.08f;

        /// <summary>How far ahead of its pivot a prop may reach and still count as plate-mounted.</summary>
        private const float PlateAtPivotReach = 0.02f;

        /// <summary>How far a plate-mounted prop's body must stand behind the pivot.</summary>
        private const float PlateAtPivotMinimumDepth = 0.05f;

        /// <summary>How far one end must overhang the pivot before the overhang names the front.</summary>
        private const float OverhangMinimum = 0.03f;

        /// <summary>
        ///     The family the tall-end inversion is valid for.
        /// </summary>
        /// <remarks>
        ///     THE INVERSION IS A TOILET RULE, NOT A GENERAL ONE, and applying it generally was measured wrong
        ///     twice over. It works because a toilet has a distinct heavy mass at its BACK - the tank - so the
        ///     tall end IS the wall side. A vanity tall end is its COUNTER OVERHANG AT THE FRONT, and a shower
        ///     column tall end is the head projecting into the room, so inverting either points the flag the
        ///     wrong way. Caught by the catalog cross-check: this rule wanted to leave BathroomVanity01 facing
        ///     +Z, and the hand-tuned catalog says it faces -Z.
        /// </remarks>
        private const string TankBackedFamily = "Toilet";

        /// <summary>
        ///     Whether the prop's front is its local -Z, and the evidence for it. False means UNKNOWN.
        /// </summary>
        public static bool TryMeasureFront(GameObject prefab, out string evidence, out bool frontIsNegativeZ)
        {
            evidence = null;
            frontIsNegativeZ = false;

            if (prefab == null || !TryVertexBounds(prefab, out var min, out var max))
                return false;

            // 1. THE TALL END. A tank-backed fixture is markedly taller at its back, and the back is the wall
            //    side, so the front faces the opposite way.
            var tankBacked =
                prefab.name.IndexOf(TankBackedFamily, System.StringComparison.OrdinalIgnoreCase) >= 0;

            if (tankBacked &&
                max.y - min.y >= TallEndMinimumDrop &&
                TryCentroidZ(prefab, y => y >= min.y + (max.y - min.y) * 0.7f, out var tallZ, out _) &&
                TryCentroidZ(prefab, y => y <= min.y + (max.y - min.y) * 0.3f, out var lowZ, out _))
            {
                var separation = tallZ - lowZ;
                if (Mathf.Abs(separation) >= TallEndMinimumSeparation)
                {
                    frontIsNegativeZ = separation > 0f;
                    evidence = $"tall end at {(separation > 0f ? "+Z" : "-Z")} (tallZ={tallZ:F3} lowZ={lowZ:F3})";
                    return true;
                }
            }

            // 2. THE PLATE ON THE PIVOT PLANE. A wall-hung prop measures -protrusion..0 with its mounting plate
            //    on the pivot plane, which puts the wall at +Z and the front at -Z.
            if (max.z <= PlateAtPivotReach && min.z <= -PlateAtPivotMinimumDepth)
            {
                frontIsNegativeZ = true;
                evidence = $"plate at pivot (z {min.z:F3}..{max.z:F3})";
                return true;
            }

            // 3. THE OVERHANGING PART. One end reaching further past the pivot than the other is the front.
            var behind = Mathf.Abs(Mathf.Min(min.z, 0f));
            var ahead = Mathf.Max(max.z, 0f);
            if (Mathf.Abs(behind - ahead) >= OverhangMinimum)
            {
                frontIsNegativeZ = behind > ahead;
                evidence = $"overhang {(behind > ahead ? "-Z" : "+Z")} (behind={behind:F3} ahead={ahead:F3})";
                return true;
            }

            return false;
        }

        /// <summary>
        ///     The prefab's local-space vertex bounds.
        /// </summary>
        /// <remarks>
        ///     VERTICES, NOT Renderer.bounds. A renderer's bounds are world space and are ZERO on a prefab asset
        ///     that was never instantiated, so a bounds-based version silently matched nothing while looking
        ///     perfectly reasonable.
        /// </remarks>
        public static bool TryVertexBounds(GameObject prefab, out Vector3 min, out Vector3 max)
        {
            min = Vector3.zero;
            max = Vector3.zero;

            var root = prefab.transform;
            var has = false;

            foreach (var r in prefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null)
                    continue;

                var m = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
                var verts = mesh.vertices;

                for (var i = 0; i < verts.Length; i++)
                {
                    var p = m.MultiplyPoint3x4(verts[i]);
                    if (!has) { min = p; max = p; has = true; continue; }
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }

            return has;
        }

        private static bool TryCentroidZ(GameObject prefab, System.Func<float, bool> accept,
            out float centroidZ, out int count)
        {
            centroidZ = 0f;
            count = 0;

            var root = prefab.transform;
            var sum = 0f;

            foreach (var r in prefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null)
                    continue;

                var m = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
                var verts = mesh.vertices;

                for (var i = 0; i < verts.Length; i++)
                {
                    var p = m.MultiplyPoint3x4(verts[i]);
                    if (!accept(p.y))
                        continue;

                    sum += p.z;
                    count++;
                }
            }

            if (count == 0)
                return false;

            centroidZ = sum / count;
            return true;
        }
    }
}
#endif