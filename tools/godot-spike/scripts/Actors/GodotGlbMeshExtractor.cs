// GodotGlbMeshExtractor.cs — Runtime glTF/GLB loader for Godot 4.7.2: loads Node3D scenes,
// merges multi-part vehicle/prop GLBs into single multi-surface ArrayMeshes with exact bottomY,
// builds posed static Tier-1 humanoid meshes, and extracts AnimationLibraries from clip GLBs.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public static class GodotGlbMeshExtractor
    {
        private readonly record struct SurfacePart(Mesh Mesh, int SurfaceIndex, Transform3D Transform, Material Material);

        public static Node3D LoadScene(string glbPath)
        {
            if (string.IsNullOrWhiteSpace(glbPath) || !File.Exists(glbPath)) return null;

            var doc = new GltfDocument();
            var state = new GltfState();
            var err = doc.AppendFromFile(glbPath, state);
            if (err != Error.Ok)
            {
                GD.PushWarning($"[GodotGlbMeshExtractor] AppendFromFile failed ({err}): {glbPath}");
                return null;
            }

            var generated = doc.GenerateScene(state);
            if (generated is Node3D root3D) return root3D;
            generated?.Free();
            return null;
        }

        public static ArrayMesh ExtractMergedMesh(
            string glbPath, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat) =>
            ExtractMeshFromFile(glbPath, armMode: 0, out bottomY, out boundsSize, out primaryMat);

        public static ArrayMesh ExtractStaticHumanoidMesh(
            string characterGlbPath, int armMode, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat) =>
            ExtractMeshFromFile(characterGlbPath, armMode, out bottomY, out boundsSize, out primaryMat);

        public static ArrayMesh ExtractStaticHumanoidMeshFromScene(
            Node3D root, int armMode, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat)
        {
            bottomY = 0f;
            boundsSize = Vector3.One;
            primaryMat = null;
            if (root == null) return null;

            var parts = new List<SurfacePart>(16);
            CollectSurfaceParts(root, Transform3D.Identity, parts);
            return parts.Count > 0 ? BuildMergedArrayMesh(parts, armMode, out bottomY, out boundsSize, out primaryMat) : null;
        }

        public static AnimationLibrary ExtractAnimationClips(
            string glbPath, string targetSkeletonPath = "", Skeleton3D validSkeleton = null)
        {
            var root = LoadScene(glbPath);
            if (root == null) return null;

            try
            {
                var player = FindFirst<AnimationPlayer>(root);
                if (player == null) return null;

                var lib = new AnimationLibrary();
                var names = player.GetAnimationList();
                var added = 0;

                for (var i = 0; i < names.Length; i++)
                {
                    var clipName = names[i];
                    var src = player.GetAnimation(clipName);
                    if (src == null) continue;

                    var clone = (Animation)src.Duplicate(true);
                    if (!string.IsNullOrEmpty(targetSkeletonPath))
                        RemapSkeletonTrackPaths(clone, targetSkeletonPath, validSkeleton);
                    if (ShouldLoopClip(clipName))
                        clone.LoopMode = Animation.LoopModeEnum.Linear;

                    lib.AddAnimation(clipName, clone);
                    added++;
                }

                return added > 0 ? lib : null;
            }
            finally
            {
                root.Free();
            }
        }

        public static T FindFirst<T>(Node node) where T : Node
        {
            if (node is T match) return match;
            for (var i = 0; i < node.GetChildCount(); i++)
            {
                var found = FindFirst<T>(node.GetChild(i));
                if (found != null) return found;
            }
            return null;
        }

        public static void CollectAll<T>(Node node, List<T> results) where T : Node
        {
            if (node is T match) results.Add(match);
            for (var i = 0; i < node.GetChildCount(); i++)
                CollectAll(node.GetChild(i), results);
        }

        private static ArrayMesh ExtractMeshFromFile(
            string glbPath, int armMode, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat)
        {
            bottomY = 0f;
            boundsSize = Vector3.One;
            primaryMat = null;

            var root = LoadScene(glbPath);
            if (root == null) return null;

            try { return ExtractStaticHumanoidMeshFromScene(root, armMode, out bottomY, out boundsSize, out primaryMat); }
            finally { root.Free(); }
        }

        private static void CollectSurfaceParts(Node node, Transform3D parentXform, List<SurfacePart> parts)
        {
            var currentXform = node is Node3D n3 ? parentXform * n3.Transform : parentXform;

            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                var bakeXform = mi.Skin != null ? Transform3D.Identity : currentXform;
                for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                {
                    var mat = mi.GetActiveMaterial(s) ?? mi.Mesh.SurfaceGetMaterial(s);
                    parts.Add(new SurfacePart(mi.Mesh, s, bakeXform, mat));
                }
            }

            for (var i = 0; i < node.GetChildCount(); i++)
                CollectSurfaceParts(node.GetChild(i), currentXform, parts);
        }

        private static ArrayMesh BuildMergedArrayMesh(
            List<SurfacePart> parts, int armMode, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat)
        {
            var merged = new ArrayMesh();
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            primaryMat = null;

            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var src = part.Mesh.SurfaceGetArrays(part.SurfaceIndex);
                if (src == null || src.Count <= (int)Mesh.ArrayType.Vertex) continue;

                var verts = src[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (verts == null || verts.Length == 0) continue;

                var normals = src[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var tangents = src[(int)Mesh.ArrayType.Tangent].AsFloat32Array();
                TransformGeometry(verts, normals, tangents, part.Transform, armMode, ref min, ref max);

                var dst = new Godot.Collections.Array();
                dst.Resize((int)Mesh.ArrayType.Max);
                dst[(int)Mesh.ArrayType.Vertex] = verts;
                if (normals != null && normals.Length == verts.Length) dst[(int)Mesh.ArrayType.Normal] = normals;
                if (tangents != null && tangents.Length == verts.Length * 4) dst[(int)Mesh.ArrayType.Tangent] = tangents;
                CopyOptional(src, dst, Mesh.ArrayType.TexUV);
                CopyOptional(src, dst, Mesh.ArrayType.TexUV2);
                CopyOptional(src, dst, Mesh.ArrayType.Color);
                CopyOptional(src, dst, Mesh.ArrayType.Index);

                var prim = part.Mesh is ArrayMesh am ? am.SurfaceGetPrimitiveType(part.SurfaceIndex) : Mesh.PrimitiveType.Triangles;
                var surfIdx = merged.GetSurfaceCount();
                merged.AddSurfaceFromArrays(prim, dst);
                if (part.Material != null)
                {
                    merged.SurfaceSetMaterial(surfIdx, part.Material);
                    if (primaryMat == null && part.Material is StandardMaterial3D std) primaryMat = std;
                }
            }

            if (merged.GetSurfaceCount() == 0 || float.IsInfinity(min.Y))
            {
                bottomY = 0f; boundsSize = Vector3.One;
                return null;
            }

            bottomY = min.Y;
            boundsSize = max - min;
            return merged;
        }

        private static void TransformGeometry(
            Vector3[] verts, Vector3[] normals, float[] tangents,
            Transform3D xform, int armMode, ref Vector3 min, ref Vector3 max)
        {
            var isId = xform == Transform3D.Identity;
            var nBasis = isId ? Basis.Identity : xform.Basis.Inverse().Transposed();
            var hasNorm = normals != null && normals.Length == verts.Length;
            var hasTan = tangents != null && tangents.Length == verts.Length * 4;

            for (var v = 0; v < verts.Length; v++)
            {
                var p = isId ? verts[v] : xform * verts[v];
                var n = hasNorm ? (isId ? normals[v] : (nBasis * normals[v]).Normalized()) : Vector3.Up;
                if (armMode != 0) PoseTPoseArmVertex(ref p, ref n, armMode);

                verts[v] = p;
                if (hasNorm) normals[v] = n;
                if (hasTan && !isId)
                {
                    var ti = v * 4;
                    var tv = (nBasis * new Vector3(tangents[ti], tangents[ti + 1], tangents[ti + 2])).Normalized();
                    tangents[ti] = tv.X; tangents[ti + 1] = tv.Y; tangents[ti + 2] = tv.Z;
                }

                if (p.X < min.X) min.X = p.X; if (p.Y < min.Y) min.Y = p.Y; if (p.Z < min.Z) min.Z = p.Z;
                if (p.X > max.X) max.X = p.X; if (p.Y > max.Y) max.Y = p.Y; if (p.Z > max.Z) max.Z = p.Z;
            }
        }

        private static void PoseTPoseArmVertex(ref Vector3 p, ref Vector3 n, int armMode)
        {
            var absX = MathF.Abs(p.X);
            if (absX < 0.21f || p.Y < 1.15f || p.Y > 1.58f) return;

            var side = p.X >= 0f ? 1f : -1f;
            var w = Math.Clamp((absX - 0.21f) / 0.14f, 0f, 1f);
            var pivot = new Vector3(side * 0.19f, 1.40f, 0f);
            var rel = p - pivot;

            if (armMode == 1)
            {
                var a = -side * (1.08f * w);
                var c = MathF.Cos(a); var s = MathF.Sin(a);
                p = pivot + new Vector3(rel.X * c - rel.Y * s, rel.X * s + rel.Y * c, rel.Z);
                n = new Vector3(n.X * c - n.Y * s, n.X * s + n.Y * c, n.Z).Normalized();
            }
            else if (armMode == 2)
            {
                var yaw = -side * (1.18f * w);
                var cy = MathF.Cos(yaw); var sy = MathF.Sin(yaw);
                p = pivot + new Vector3(rel.X * cy + rel.Z * sy, rel.Y - 0.12f * w, -rel.X * sy + rel.Z * cy);
                n = new Vector3(n.X * cy + n.Z * sy, n.Y, -n.X * sy + n.Z * cy).Normalized();
            }
        }

        private static void CopyOptional(Godot.Collections.Array src, Godot.Collections.Array dst, Mesh.ArrayType type)
        {
            var idx = (int)type;
            if (idx < src.Count && src[idx].VariantType != Variant.Type.Nil) dst[idx] = src[idx];
        }

        // Handles both skinned (Skeleton3D:Bone) and meshless clip GLB (UMA_Male_Rig/Hips/.../Bone) paths.
        private static void RemapSkeletonTrackPaths(Animation anim, string targetSkeletonPath, Skeleton3D validSkeleton)
        {
            for (var i = anim.GetTrackCount() - 1; i >= 0; i--)
            {
                var path = anim.TrackGetPath(i).ToString();
                var colon = path.IndexOf(':');
                var bone = colon >= 0
                    ? path.Substring(colon + 1)
                    : (path.LastIndexOf('/') >= 0 ? path.Substring(path.LastIndexOf('/') + 1) : path);

                if (string.IsNullOrEmpty(bone) || (validSkeleton != null && validSkeleton.FindBone(bone) < 0))
                {
                    anim.RemoveTrack(i);
                    continue;
                }
                anim.TrackSetPath(i, new NodePath(targetSkeletonPath + ":" + bone));
            }
        }

        private static bool ShouldLoopClip(string name) =>
            !string.IsNullOrEmpty(name) && (
                name.Contains("Idle", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Walk", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Run", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Jog", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Sprint", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Loop", StringComparison.OrdinalIgnoreCase));
    }
}
