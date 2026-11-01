// Four procedural case meshes (8-sided cylinder, both caps: 18 vertices / 32 triangles) and two flat
// materials. No import, no GUID, no art dependency. Real case size is applied per instance.
using UnityEngine;
using UnityEngine.Rendering;

namespace Zombera.Combat.Firearms
{
    public static class CasingMeshes
    {
        private const int Sides = 8;

        private static Mesh[] _meshes;
        private static Material[] _materials;

        public static bool Ready => _meshes != null;

        public static Mesh MeshFor(CasingMeshClass meshClass)
        {
            EnsureBuilt();
            return _meshes[(int)meshClass];
        }

        public static Material MaterialFor(CasingCaliber caliber)
        {
            EnsureBuilt();
            return caliber == CasingCaliber.Sg ? _materials[1] : _materials[0];
        }

        private static void EnsureBuilt()
        {
            if (_meshes != null)
            {
                return;
            }

            var mesh = BuildCase();
            _meshes = new[] { mesh, mesh, mesh, mesh };
            _materials = new[] { BuildMaterial("CasingBrass", new Color(0.72f, 0.55f, 0.20f)), BuildMaterial("CasingHull", new Color(0.55f, 0.12f, 0.10f)) };
        }

        private static Material BuildMaterial(string name, Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            var material = new Material(shader) { name = name, enableInstancing = true };
            material.color = color;
            return material;
        }

        /// <summary>Unit cylinder along Y: length 1, diameter 1. Scaled per instance to real size.</summary>
        private static Mesh BuildCase()
        {
            var vertices = new Vector3[(Sides * 2) + 2];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[(Sides * 3) * 2 + (Sides * 3) * 2];

            vertices[0] = new Vector3(0f, -0.5f, 0f);
            vertices[1] = new Vector3(0f, 0.5f, 0f);
            normals[0] = Vector3.down;
            normals[1] = Vector3.up;

            for (var side = 0; side < Sides; side++)
            {
                var angle = (side / (float)Sides) * Mathf.PI * 2f;
                var x = Mathf.Cos(angle) * 0.5f;
                var z = Mathf.Sin(angle) * 0.5f;
                var normal = new Vector3(x * 2f, 0f, z * 2f).normalized;
                var bottom = 2 + side;
                var top = 2 + Sides + side;
                vertices[bottom] = new Vector3(x, -0.5f, z);
                vertices[top] = new Vector3(x, 0.5f, z);
                normals[bottom] = normal;
                normals[top] = normal;
            }

            var index = 0;
            for (var side = 0; side < Sides; side++)
            {
                var next = (side + 1) % Sides;
                var b0 = 2 + side;
                var b1 = 2 + next;
                var t0 = 2 + Sides + side;
                var t1 = 2 + Sides + next;
                index = WriteTriangle(triangles, index, b0, t0, t1);
                index = WriteTriangle(triangles, index, b0, t1, b1);
                index = WriteTriangle(triangles, index, 0, b1, b0);
                index = WriteTriangle(triangles, index, 1, t0, t1);
            }

            var mesh = new Mesh { name = "CasingCase" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static int WriteTriangle(int[] triangles, int index, int a, int b, int c)
        {
            triangles[index] = a;
            triangles[index + 1] = b;
            triangles[index + 2] = c;
            return index + 3;
        }
    }
}
