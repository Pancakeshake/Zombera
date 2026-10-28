// Turns HouseProxyBlocker boxes into closed triangle meshes for a MeshCollider: 8 vertices and 12 triangles
// (36 indices) per box, all in plan space. Winding follows Unity's clockwise front-face convention, so every front
// face points out of its box. Both lists are cleared first, so one builder can be reused for every building.
// Pure data only; no UnityEngine.Object.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>Builds the closed box mesh a plan-based proxy blocker needs, one box at a time.</summary>
    public static class HouseBlockerMeshBuilder
    {
        private const int VerticesPerBox = 8;
        private const int TrianglesPerBox = 12;

        /// <summary>
        /// Clears <paramref name="vertices"/> and <paramref name="triangles"/>, then appends a closed box for each
        /// usable <paramref name="boxes"/> entry. Boxes with a non-positive or non-finite size are skipped.
        /// </summary>
        public static void Build(
            IReadOnlyList<HouseBox> boxes,
            List<Vector3> vertices,
            List<int> triangles)
        {
            vertices?.Clear();
            triangles?.Clear();
            if (boxes == null || vertices == null || triangles == null) return;

            for (var i = 0; i < boxes.Count; i++)
            {
                if (!IsUsable(boxes[i])) continue;
                AppendBox(boxes[i], vertices, triangles);
            }
        }

        private static bool IsUsable(HouseBox box) =>
            IsPositive(box.size.x) && IsPositive(box.size.y) && IsPositive(box.size.z)
            && IsFinite(box.center.x) && IsFinite(box.center.y) && IsFinite(box.center.z);

        private static bool IsPositive(float value) => value > 0f && IsFinite(value);

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static void AppendBox(HouseBox box, List<Vector3> vertices, List<int> triangles)
        {
            var baseIndex = vertices.Count;
            var h = box.size * 0.5f;
            var c = box.center;

            vertices.Add(new Vector3(c.x - h.x, c.y - h.y, c.z - h.z));
            vertices.Add(new Vector3(c.x + h.x, c.y - h.y, c.z - h.z));
            vertices.Add(new Vector3(c.x + h.x, c.y + h.y, c.z - h.z));
            vertices.Add(new Vector3(c.x - h.x, c.y + h.y, c.z - h.z));
            vertices.Add(new Vector3(c.x - h.x, c.y - h.y, c.z + h.z));
            vertices.Add(new Vector3(c.x + h.x, c.y - h.y, c.z + h.z));
            vertices.Add(new Vector3(c.x + h.x, c.y + h.y, c.z + h.z));
            vertices.Add(new Vector3(c.x - h.x, c.y + h.y, c.z + h.z));

            // -Z
            AddTriangle(triangles, baseIndex, 0, 2, 3);
            AddTriangle(triangles, baseIndex, 0, 1, 2);
            // +Z
            AddTriangle(triangles, baseIndex, 4, 6, 5);
            AddTriangle(triangles, baseIndex, 4, 7, 6);
            // -X
            AddTriangle(triangles, baseIndex, 0, 7, 4);
            AddTriangle(triangles, baseIndex, 0, 3, 7);
            // +X
            AddTriangle(triangles, baseIndex, 1, 6, 2);
            AddTriangle(triangles, baseIndex, 1, 5, 6);
            // -Y
            AddTriangle(triangles, baseIndex, 0, 5, 1);
            AddTriangle(triangles, baseIndex, 0, 4, 5);
            // +Y
            AddTriangle(triangles, baseIndex, 3, 6, 7);
            AddTriangle(triangles, baseIndex, 3, 2, 6);
        }

        private static void AddTriangle(List<int> triangles, int baseIndex, int a, int b, int c)
        {
            triangles.Add(baseIndex + a);
            triangles.Add(baseIndex + b);
            triangles.Add(baseIndex + c);
        }
    }
}
