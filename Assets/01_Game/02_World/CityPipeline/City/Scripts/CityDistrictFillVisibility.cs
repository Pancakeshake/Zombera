using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Retires the district-lot fill renderers that a baked world carries in its scene.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHAT THESE ARE. Every subdivided lot gets a flat, semi-transparent quad showing its rectangle - a
    ///         generation-time debug visual that colours district lots by district. In a built world they read as a
    ///         uniform cyan wash over the ground, because a lot's fallback colour is a light blue at 42% alpha and
    ///         thousands of them overlap.
    ///     </para>
    ///     <para>
    ///         WHY ONLY THE RENDERER MAY BE TURNED OFF. The quad's mesh is not a visual - it is the lot's RECTANGLE
    ///         RECORD. <c>CityDistrictLotPlacement.ExtractLotRect</c> rebuilds the lot rect from
    ///         <c>MeshFilter.sharedMesh.bounds</c>, and building placement, driveways, lot terrain painting, parked
    ///         cars and power lines all read it back. Destroying the object or its mesh would silently turn every one
    ///         of those into a zero-size rect. Disabling the <c>MeshRenderer</c> costs nothing and breaks nothing.
    ///     </para>
    ///     <para>
    ///         WHY THIS RUNS AT RUNTIME AT ALL. <c>CityBuildConfig.createEditorFloorVisuals</c> now stops new
    ///         generations from creating the renderer, but a world already baked into a scene keeps the ones it was
    ///         built with, and the only other ways to remove them are to regenerate the world or to save a ~1.8 GB
    ///         scene. This walk is the cheap way, and it is a no-op once the config change has taken effect.
    ///     </para>
    ///     <para>
    ///         IT FINDS LOTS BY THEIR MARKER, NOT BY NAME. <c>CityLotFacingMarker</c> is placed on exactly these
    ///         objects during subdivision, so one typed find returns the lot set precisely - no scene-wide transform
    ///         walk, no <c>Object.name</c> reads, and no dependence on the "DistrictLots" container hierarchy.
    ///     </para>
    /// </remarks>
    public static class CityDistrictFillVisibility
    {
        /// <summary>
        ///     Disables the fill renderer on every lot in the loaded scene and returns how many it changed. Safe to
        ///     call more than once; the second call finds nothing left enabled.
        /// </summary>
        public static int HideBakedLotFillRenderers()
        {
            var markers = Object.FindObjectsByType<CityLotFacingMarker>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            var hidden = 0;
            for (var i = 0; i < markers.Length; i++)
            {
                var marker = markers[i];
                if (marker == null) continue;

                var fill = marker.GetComponent<MeshRenderer>();
                if (fill == null || !fill.enabled) continue;

                fill.enabled = false;
                hidden++;
            }

            return hidden;
        }
    }
}
