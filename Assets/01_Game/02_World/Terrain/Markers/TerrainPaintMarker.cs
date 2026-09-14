// TerrainPaintMarker.cs
// Authoring-only scene marker that flags a terrain paint or height problem at a location.
//
// Convention:
//   * Name the GameObject with the audit prefix (default "FIX_") so it is discoverable by name.
//   * Scale the marker to cover the affected area and keep rotation at zero, so the audit can read an
//     exact world-space rectangle from the renderer bounds instead of guessing a radius.
//   * Delete the Collider after creating the primitive, so NavMesh baking ignores markers.
//   * Authoring aid only — strip these before shipping a build.

using UnityEngine;

namespace Zombera.World.TerrainMarkers
{
    public enum TerrainPaintMarkerSeverity
    {
        Note = 0,
        Minor = 1,
        Major = 2,
        Blocker = 3,
    }

    [DisallowMultipleComponent]
    public class TerrainPaintMarker : MonoBehaviour
    {
        [Tooltip("What is wrong here.")]
        [TextArea(2, 6)]
        public string issue;

        [Tooltip("What it should look like instead.")]
        [TextArea(2, 6)]
        public string expected;

        [Tooltip("Optional TerrainLayer name or index you want used in this area.")]
        public string layerHint;

        public TerrainPaintMarkerSeverity severity = TerrainPaintMarkerSeverity.Major;

        [Tooltip("Extra context: measurements, references, related markers.")]
        [TextArea(2, 6)]
        public string notes;
    }
}
