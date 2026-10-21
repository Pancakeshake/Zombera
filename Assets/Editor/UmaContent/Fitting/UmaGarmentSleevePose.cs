#if UNITY_EDITOR
// UmaGarmentSleevePose.cs
// Rotates a garment's SLEEVES down onto the arms. Region placement puts the torso of a T-shirt on the chest, but a
// Mesh-family garment arrives posed with its sleeves straight out sideways, while the UMA rest pose holds the arms
// down and out at roughly 45 degrees - measured on HumanMale: shoulder (0.207, 0.076, 1.603) to elbow
// (0.401, 0.118, 1.408), i.e. 46 degrees below horizontal. Left alone the sleeves hang in empty space beside the
// body, which no clearance pass or weighting can fix, because the vertices are simply in the wrong place.
//
// WHY A BLENDED ROTATION AND NOT A RIGID ONE. A rigid rotation about the shoulder joint would tear the sleeve away
// from the torso at the seam. The blend keeps the vertices at the seam where the fitter put them and rotates the far
// end fully, so the sleeve bends at the joint the way a shoulder seam does. The clearance pass runs AFTER this, so
// the rotation cannot quietly push a sleeve into the arm.
//
// WHY SIDES ARE RESOLVED BY GEOMETRY, NOT BY BONE NAME. The first version looked for bones called "LeftArm" and
// "RightArm" and classified ZERO vertices on a shirt with obvious sleeves. The body's skin weights name the sleeve
// bones "LeftArmAdjust" and "RightArmAdjust" - UMA's adjustment bones - and, measured, the bone called "LeftArmAdjust"
// owns the vertices at POSITIVE x while the rest-pose "LeftArm" bone sits at x = -0.207. So a name-based side is a
// coin flip: the shoulder joint for a side is now chosen by which side of x = 0 the bone actually is, and sleeve
// membership is decided by the vertex's own side plus whether the bone that owns it is an arm bone at all.
//
// The classification itself is NOT guesswork about which vertices "look like" a sleeve: each garment vertex asks the
// body which bone owns the surface nearest to it, using the body's own skin weights. That is the same correspondence
// the weight transfer will use later, so the sleeve is aligned to the limb it is about to be weighted to.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>What the sleeve alignment did, in numbers.</summary>
    public sealed class UmaSleevePoseResult
    {
        public int LeftVertices;
        public int RightVertices;
        public float LeftDegrees;
        public float RightDegrees;
        public bool LeftRotated;
        public bool RightRotated;
        public string Note = string.Empty;

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("sleeves: -x side " + LeftVertices + " vert(s) rotated " + LeftDegrees.ToString("F1") +
                          " deg, +x side " + RightVertices + " vert(s) rotated " + RightDegrees.ToString("F1") + " deg");
            if (!string.IsNullOrEmpty(Note)) sb.AppendLine(Note);
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>Rotates garment sleeves from the authored pose onto the race's arm pose.</summary>
    public static class UmaGarmentSleevePose
    {
        /// <summary>Below this many classified vertices a "sleeve" is more likely noise than a sleeve.</summary>
        private const int MinSleeveVertices = 24;

        /// <summary>
        ///     Vertices closer to the shoulder joint than the blend start do not move at all, and those beyond the end
        ///     rotate fully. Chosen from the measured sleeve length (~0.27 m from seam to cuff on the test shirt) so
        ///     the transition happens across the deltoid rather than along the whole sleeve.
        /// </summary>
        private const float BlendStartMetres = 0.02f;

        private const float BlendEndMetres = 0.13f;

        /// <summary>
        ///     Aligns both sleeves in place. Returns false only on a hard failure; a garment with no sleeves found is a
        ///     success with a note, because a rigid accessory legitimately has none.
        /// </summary>
        public static bool TryAlign(
            Vector3[] vertices,
            UmaBodyReference body,
            UmaBodySurfaceQuery query,
            UmaRaceBonePose pose,
            out UmaSleevePoseResult result,
            out string reason)
        {
            result = new UmaSleevePoseResult();
            reason = null;

            if (vertices == null || vertices.Length == 0)
            {
                reason = "garment has no vertices to pose.";
                return false;
            }

            if (body == null || query == null || pose == null)
            {
                reason = "sleeve alignment needs the body, its surface query and the race skeleton.";
                return false;
            }

            result.LeftVertices = AlignSide(vertices, body, query, pose, -1, out result.LeftDegrees);
            result.RightVertices = AlignSide(vertices, body, query, pose, 1, out result.RightDegrees);
            result.LeftRotated = result.LeftVertices >= MinSleeveVertices;
            result.RightRotated = result.RightVertices >= MinSleeveVertices;

            if (!result.LeftRotated && !result.RightRotated)
                result.Note = "no sleeve found on either side - the garment may be sleeveless, or it does not reach the arms.";

            return true;
        }

        /// <summary>Rotates one side's sleeve; returns how many vertices were classified as sleeve.</summary>
        /// <param name="sideSign">-1 for the -x half of the garment, +1 for the +x half.</param>
        private static int AlignSide(
            Vector3[] vertices,
            UmaBodyReference body,
            UmaBodySurfaceQuery query,
            UmaRaceBonePose pose,
            int sideSign,
            out float degrees)
        {
            degrees = 0f;

            if (!TrySideArmJoints(pose, sideSign, out var shoulder, out var elbow))
                return 0;

            var armDirection = elbow - shoulder;
            if (armDirection.sqrMagnitude < 1e-6f) return 0;
            armDirection.Normalize();

            // CLASSIFY PER POSITION, NOT PER VERTEX. The garment stands ~2.7 vertex copies on every position, and on
            // the armhole rim one copy can sit nearest an arm bone while its twin sits nearest the chest. Rotating one
            // and not the other, then welding the pair afterwards, averages a rotated point with an unrotated one and
            // FOLDS the surface - which is the row of white shards along both shoulders on the worn render. Deciding
            // once per position makes that fold impossible.
            var groups = UmaPositionGroups.Build(
                vertices, UmaPositionGroups.DefaultToleranceMetres, out var groupCount, out _);

            var centres = new Vector3[groupCount];
            var members = new List<int>[groupCount];
            for (var g = 0; g < groupCount; g++) members[g] = new List<int>(2);

            for (var v = 0; v < vertices.Length; v++)
            {
                centres[groups[v]] += vertices[v];
                members[groups[v]].Add(v);
            }

            for (var g = 0; g < groupCount; g++)
                if (members[g].Count > 0)
                    centres[g] /= members[g].Count;

            var sleeve = new List<int>();
            var classified = 0;

            for (var g = 0; g < groupCount; g++)
            {
                if (Mathf.Sign(centres[g].x) != sideSign) continue;
                if (!query.TryClosest(centres[g], out var hit)) continue;
                if (!IsArmBone(pose, DominantBoneNear(body, hit))) continue;

                sleeve.Add(g);
                classified += members[g].Count;
            }

            if (classified < MinSleeveVertices) return classified;

            // The authored sleeve axis is measured, not assumed to be +x: the centroid of a sleeve tube sits roughly
            // halfway along it, so the direction from the shoulder joint to that centroid is the axis.
            var centroid = Vector3.zero;
            for (var i = 0; i < sleeve.Count; i++) centroid += centres[sleeve[i]];
            centroid /= sleeve.Count;

            var authoredAxis = centroid - shoulder;
            if (authoredAxis.sqrMagnitude < 1e-4f) return classified;
            authoredAxis.Normalize();

            var rotation = Quaternion.FromToRotation(authoredAxis, armDirection);
            degrees = Quaternion.Angle(Quaternion.identity, rotation);

            for (var i = 0; i < sleeve.Count; i++)
            {
                var group = sleeve[i];
                var offset = centres[group] - shoulder;

                // Blend by distance along the authored sleeve axis, so the shoulder seam stays welded to the torso.
                var along = Vector3.Dot(offset, authoredAxis);
                var t = Mathf.InverseLerp(BlendStartMetres, BlendEndMetres, along);
                if (t <= 0f) continue;

                var blended = Quaternion.Slerp(Quaternion.identity, rotation, Mathf.SmoothStep(0f, 1f, t));
                var delta = shoulder + blended * offset - centres[group];
                if (delta.sqrMagnitude <= 0f) continue;

                // Every copy of this position moves by the SAME delta, so the surface cannot open here.
                for (var m = 0; m < members[group].Count; m++) vertices[members[group][m]] += delta;
            }

            return classified;
        }

        /// <summary>
        ///     Finds the shoulder and elbow joints on one side of x = 0. The shoulder is the "…Arm" bone (not
        ///     "…ForeArm") whose rest origin is on that side and nearest the midline; the elbow is that bone's
        ///     "…ForeArm". Falls back to the shoulder's own position when there is no elbow, which disables the
        ///     rotation rather than rotating to a guessed direction.
        /// </summary>
        private static bool TrySideArmJoints(
            UmaRaceBonePose pose, int sideSign, out Vector3 shoulder, out Vector3 elbow)
        {
            shoulder = default;
            elbow = default;

            var hashes = pose.Hashes;
            var bestDistance = float.MaxValue;
            var bestPrefix = string.Empty;
            var foundShoulder = false;
            var foundElbow = false;

            for (var i = 0; i < hashes.Count; i++)
            {
                if (!pose.TryGetName(hashes[i], out var name)) continue;

                var canonical = StripAdjust(name);
                if (!canonical.EndsWith("Arm", StringComparison.OrdinalIgnoreCase)) continue;
                if (canonical.EndsWith("ForeArm", StringComparison.OrdinalIgnoreCase)) continue;
                if (!pose.TryGetOrigin(hashes[i], out var origin)) continue;
                if (Mathf.Sign(origin.x) != sideSign) continue;

                var distance = Mathf.Abs(origin.x);
                if (distance >= bestDistance) continue;

                bestDistance = distance;
                shoulder = origin;
                bestPrefix = canonical.Substring(0, canonical.Length - 3);
                foundShoulder = true;
            }

            if (!foundShoulder) return false;

            for (var i = 0; i < hashes.Count; i++)
            {
                if (!pose.TryGetName(hashes[i], out var name)) continue;
                if (!string.Equals(StripAdjust(name), bestPrefix + "ForeArm", StringComparison.OrdinalIgnoreCase)) continue;
                if (!pose.TryGetOrigin(hashes[i], out var origin)) continue;

                elbow = origin;
                foundElbow = true;
                break;
            }

            // No elbow means no measured arm direction. Reporting that as a failure is the honest answer - rotating
            // the sleeve to a guessed direction would be worse than leaving it where the author put it.
            return foundElbow;
        }

        /// <summary>UMA names its adjustment bones "&lt;Bone&gt;Adjust"; the suffix must come off to recognise a limb.</summary>
        private static string StripAdjust(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            return name.EndsWith("Adjust", StringComparison.OrdinalIgnoreCase)
                ? name.Substring(0, name.Length - "Adjust".Length)
                : name;
        }

        /// <summary>True for bones that drive an arm: the upper arm, forearm, hand and anything in the fingers.</summary>
        public static bool IsArmBone(UmaRaceBonePose pose, int hash)
        {
            if (hash == 0 || !pose.TryGetName(hash, out var name)) return false;

            var canonical = StripAdjust(name);
            if (canonical.EndsWith("Arm", StringComparison.OrdinalIgnoreCase)) return true;
            if (canonical.EndsWith("Hand", StringComparison.OrdinalIgnoreCase)) return true;

            return canonical.IndexOf("Finger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   canonical.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   canonical.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   canonical.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   canonical.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   canonical.IndexOf("Pinky", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        ///     The bone that owns the body vertex nearest the hit point. Takes the nearest of the hit triangle's three
        ///     corners rather than interpolating, because a bone choice is discrete - a blend of two bone names is not
        ///     a bone.
        /// </summary>
        public static int DominantBoneNear(UmaBodyReference body, BodySurfaceHit hit)
        {
            var triangle = hit.Triangle * 3;
            if (triangle < 0 || triangle + 2 >= body.Triangles.Length) return -1;

            var bestVertex = body.Triangles[triangle];
            var bestDistance = float.MaxValue;

            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = body.Triangles[triangle + corner];
                var distance = (body.Vertices[vertex] - hit.Point).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                bestVertex = vertex;
            }

            return DominantBone(body, bestVertex);
        }

        private static int DominantBone(UmaBodyReference body, int vertex)
        {
            if (vertex < 0 || vertex >= body.InfluenceOffset.Length) return -1;

            var offset = body.InfluenceOffset[vertex];
            var count = body.InfluenceCount[vertex];
            var best = -1;
            var bestWeight = -1f;

            for (var i = 0; i < count; i++)
            {
                var weight = body.InfluenceWeight[offset + i];
                if (weight <= bestWeight) continue;
                bestWeight = weight;
                best = body.InfluenceBoneHash[offset + i];
            }

            return best;
        }
    }
}
#endif

