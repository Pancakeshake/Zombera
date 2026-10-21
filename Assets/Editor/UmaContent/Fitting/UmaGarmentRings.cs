#if UNITY_EDITOR
// UmaGarmentRings.cs
// Holds every opening's SHAPE through an arbitrary deformation pass.
//
// WHY THIS EXISTS. The fitter is a sequence of passes that each move vertices toward their own idea of correct, and nothing
// protected the openings between them. Measured on the sleeve opening, per pass - perimeter, enclosed area, and how far the
// ring sits out of its own plane:
//
//     placed              433 mm    135.3 cm2     3.6 mm
//     shrinkwrap          379 mm     61.2 cm2    19.3 mm     area halved
//     boundary            311 mm     49.9 cm2    13.7 mm
//     arm                 545 mm     59.7 cm2    50.5 mm     twisted 50 mm out of plane
//
// Perimeter went UP while area HALVED: the ring was being crumpled, which a perimeter check cannot see. The hem and collar
// failed the opposite way (659 -> 1213 cm2, 147 -> 395 cm2), by ballooning. Both are the same defect - no pass respected the
// opening - so the rule belongs around the passes rather than inside any one of them:
//
//     var hold = UmaGarmentRings.Begin(vertices, triangles);
//     ... run any pass ...
//     UmaGarmentRings.Restore(hold, vertices);
//
// Restore reduces whatever the pass did to the rim to a PER-RING RIGID TRANSLATION: the ring keeps its shape exactly and is
// free to move with the cloth around it. That is the only motion that cannot change area, planarity or perimeter, so it is
// the right constraint for something whose whole purpose is to stay an opening.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Protects the garment's openings from being resized by a deformation pass.</summary>
    public static class UmaGarmentRings
    {
        /// <summary>
        ///     A snapshot taken before a pass: where every vertex was, and which of them are on an opening.
        /// </summary>
        public readonly struct Hold
        {
            public Hold(Vector3[] positions, bool[] rim, int rimCount)
            {
                Positions = positions;
                Rim = rim;
                RimCount = rimCount;
            }

            public Vector3[] Positions { get; }
            public bool[] Rim { get; }
            public int RimCount { get; }

            public bool HasRim => Rim != null && RimCount > 0;
        }

        /// <summary>Records the mesh as it stands, so <see cref="Restore" /> can undo any rim distortion.</summary>
        public static Hold Begin(Vector3[] vertices, int[] triangles)
        {
            if (vertices == null || vertices.Length == 0) return default;

            var rim = UmaGarmentShell.FindRimVertices(triangles, vertices, out var rimCount);
            return new Hold((Vector3[])vertices.Clone(), rim, rimCount);
        }

        /// <summary>
        ///     Reduces whatever happened to the rims during the pass to one translation per ring, and re-applies it.
        ///     A non-rim vertex is never touched, so the pass's work on the body of the garment stands.
        /// </summary>
        public static void Restore(Hold hold, Vector3[] vertices, int[] triangles)
        {
            if (!hold.HasRim || vertices == null || vertices.Length != hold.Positions.Length) return;

            // The field is filled for EVERY vertex, not just the rims. Filling only rims made HoldRingsRigid read its non-rim
            // neighbours as "moved by zero" and average the ring's translation down to nothing - so the rings were FROZEN at
            // their pre-pass positions instead of being carried along by the cloth around them. A frozen ring is nearly as
            // wrong as a resized one: the garment moves and the opening does not follow it.
            var delta = new Vector3[vertices.Length];
            for (var i = 0; i < vertices.Length; i++)
                delta[i] = vertices[i] - hold.Positions[i];

            var graph = UmaVertexNeighbours.Build(vertices.Length, triangles, vertices);
            UmaGarmentShell.HoldRingsRigid(delta, hold.Rim, graph);

            for (var i = 0; i < vertices.Length; i++)
            {
                if (!hold.Rim[i]) continue;
                vertices[i] = hold.Positions[i] + delta[i];
            }
        }

        /// <summary>
        ///     Runs <paramref name="pass" /> and then restores the openings. The graph is rebuilt for the restore because the
        ///     pass may have moved vertices enough to change which ones are coincident; that costs a few milliseconds and
        ///     only runs once per pass.
        /// </summary>
        public static void Around(Vector3[] vertices, int[] triangles, System.Action pass)
        {
            if (pass == null) return;

            var hold = Begin(vertices, triangles);
            pass();
            Restore(hold, vertices, triangles);
        }
    }
}
#endif
