// Reusable mesh arrays for the interior haze; the builder only adds, so warm capacity means no allocations.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public sealed class HazeMeshBuffers
    {
        public readonly List<Vector3> Vertices = new();
        public readonly List<Color32> Colors = new();
        public readonly List<int> Indices = new();

        public void Clear()
        {
            Vertices.Clear();
            Colors.Clear();
            Indices.Clear();
        }
    }
}
