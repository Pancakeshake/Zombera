#if UNITY_EDITOR
// CivilianPreviewBounds.cs
// ONE measurement of "what the model actually draws", shared by CivilianLineupTool and CivilianRenderCheck.
//
// WHY THIS FILE EXISTS - DO NOT REPLACE THIS WITH renderer.bounds. Measured on an INSTANTIATED civilian
// prefab in EDIT MODE, renderer.bounds reports centre (1.01, 1.04, -0.27) size (2.28, 0.64, 1.40): a pancake
// 0.64 m tall whose centre sits 1.01 m beside a 1.99 m character. It is stale under skinning, and framing it
// is what left the reference rig's PreviewCamera at x=1.014 with the figure 0.8 frame-widths right of centre.
// The mesh's OWN bounds are no better: the UMA mesh is authored Z-UP (1.56, 0.39, 1.99 - the height is on Z),
// so framing those lays a 1.99 m character on its side.
//
// WHAT WORKS: SkinnedMeshRenderer.BakeMesh applies the skinning and returns the drawn vertices. Measured on
// the same prefab: 0.82 x 1.99 x 0.81 with the feet at y=0, which frames a slot dead centre.
//
// SO the rule is: skinned -> BAKE; anything else -> renderer.bounds, where it is trustworthy. The temporary
// baked Mesh is destroyed before returning, and the prefab's shared mesh is never written to.
//
// IT IS ONE FILE BECAUSE THE TWO CALLERS ALREADY DRIFTED APART. CivilianLineupTool baked; CivilianRenderCheck
// kept its own renderer.bounds copy; only one of them produced a centred image. Sharing the measurement is
// what stops that happening again - the tools may frame differently, but they may not disagree about where
// the model is.

using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>
    ///     World-space bounds of what a model actually DRAWS. <see cref="Renderer.bounds" /> is stale for a
    ///     skinned renderer in edit mode, so a skinned mesh is baked; see the header for the measurements.
    /// </summary>
    public static class CivilianPreviewBounds
    {
        /// <summary>
        ///     The box around everything <paramref name="root" /> draws, in world space. False only when the
        ///     root draws nothing at all, which is a caller-side failure, not a zero-size frame.
        /// </summary>
        public static bool TryMeasure(GameObject root, out Bounds bounds)
        {
            bounds = default;
            if (root == null) return false;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return false;

            bounds = DrawnBounds(renderers[0]);
            for (var i = 1; i < renderers.Length; i++) bounds.Encapsulate(DrawnBounds(renderers[i]));
            return true;
        }

        /// <summary>One renderer: a BAKED skinned mesh, or renderer.bounds where that is honest.</summary>
        private static Bounds DrawnBounds(Renderer renderer)
        {
            // A non-readable or absent mesh cannot be baked, and renderer.bounds is all that is left. That is
            // the only fallback allowed here; see the header for why every other path bakes.
            var skinned = renderer as SkinnedMeshRenderer;
            if (skinned == null || skinned.sharedMesh == null || !skinned.sharedMesh.isReadable)
                return renderer.bounds;

            var baked = new Mesh();
            try
            {
                skinned.BakeMesh(baked);
                return BoundsOfBaked(baked, skinned.transform.localToWorldMatrix);
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }
        }

        /// <summary>Bounds of a baked mesh in world space. An empty bake reports zero rather than NaN.</summary>
        private static Bounds BoundsOfBaked(Mesh baked, Matrix4x4 localToWorld)
        {
            var vertices = baked.vertices;
            if (vertices.Length == 0) return new Bounds(localToWorld.MultiplyPoint3x4(Vector3.zero), Vector3.zero);

            var bounds = new Bounds(localToWorld.MultiplyPoint3x4(vertices[0]), Vector3.zero);
            for (var i = 1; i < vertices.Length; i++) bounds.Encapsulate(localToWorld.MultiplyPoint3x4(vertices[i]));
            return bounds;
        }
    }
}
#endif
