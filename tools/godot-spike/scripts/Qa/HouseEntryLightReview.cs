// Exercise the same pooled light nodes used by streamed lots, including player movement and cutaways.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class HouseEntryLightReview
    {
        internal static void Check(Node3D parent)
        {
            var root = new Node3D();
            parent.AddChild(root);
            try
            {
                var pool = new BuildingEntryLights(root);
                var fixtures = new[] { new KitEntryLight { Y = 2, Ny = -1, Push = 0.1f } };
                for (int i = 0; i < 9; i++)
                    pool.Add(i, fixtures, new Transform3D(Basis.Identity, Vector3.Right * (i * 3f)));
                pool.Update(Vector3.Zero);
                CheckNodes(root, 0, 3, 4);
                pool.Update(Vector3.Right * 24);
                CheckNodes(root, 5, 8, 4);
                pool.Update(Vector3.Right * 24, 7, true);
                foreach (var child in root.GetChildren())
                    if (child is SpotLight3D { Visible: true } lamp && Mathf.IsEqualApprox(lamp.Position.X, 21f))
                        throw new InvalidOperationException("Cutaway retained an orphaned entrance light.");
                pool.Hide();
                CheckNodes(root, 0, 0, 0);
                pool.Update(Vector3.Right * 150);
                CheckNodes(root, 0, 0, 0);
            }
            finally { root.Free(); }
        }

        private static void CheckNodes(Node3D root, int first, int last, int expected)
        {
            if (root.GetChildCount() != 4) throw new InvalidOperationException("Entrance light budget changed.");
            int count = 0;
            foreach (var child in root.GetChildren())
            {
                if (child is not SpotLight3D { Visible: true } light) continue;
                if (light.ShadowEnabled || !Mathf.IsEqualApprox(light.Position.Y, 1.9f) ||
                    light.Position.X < first * 3 || light.Position.X > last * 3)
                    throw new InvalidOperationException("Entrance light is outside its authored fixture or active range.");
                count++;
            }
            if (count != expected) throw new InvalidOperationException("Unexpected number of illuminated entrances.");
        }
    }
}
