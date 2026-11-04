using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Reads the authored deck geometry out of the kit, so the water-clearance floor measures the deck's
    ///     UNDER SIDE instead of assuming a slab thickness.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE UNDERSIDE OFFSET IS NOT A CONSTANT IN CODE. The mid prefab authors its roadbed at local Y = 0 with a
    ///     0.55 m slab below it and 1.15 m rails above it, so the mesh Y extent is 1.70 m while the thickness is
    ///     0.55 m. Measuring the extent and calling it thickness would put the underside 1.15 m too low and raise
    ///     every deck by that much; the number that matters is the minimum local Y of the deck mesh.
    ///     </para>
    ///     <para>
    ///     Measured from the prefab asset, never from a literal, so a kit re-export moves the clearance check with
    ///     it. A prefab with no mesh reports 0 (no underside credit) rather than inventing one.
    ///     </para>
    /// </remarks>
    public static class BridgeDeckGeometry
    {
        /// <summary>Deck top minus deck underside in prefab-local space, i.e. a negative offset.</summary>
        public static float MeasureUndersideOffsetMeters(GameObject deckPrefab)
        {
            if (deckPrefab == null)
                return 0f;

            var filters = deckPrefab.GetComponentsInChildren<MeshFilter>(true);
            var lowest = float.PositiveInfinity;
            var found = false;
            for (var i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                if (filter == null || filter.sharedMesh == null)
                    continue;

                var meshBounds = filter.sharedMesh.bounds;
                var localToRoot = filter.transform.localToWorldMatrix;
                var min = meshBounds.min;
                var max = meshBounds.max;
                for (var corner = 0; corner < 8; corner++)
                {
                    var point = new Vector3(
                        (corner & 1) == 0 ? min.x : max.x,
                        (corner & 2) == 0 ? min.y : max.y,
                        (corner & 4) == 0 ? min.z : max.z);
                    var y = localToRoot.MultiplyPoint3x4(point).y;
                    if (y < lowest)
                        lowest = y;
                    found = true;
                }
            }

            if (!found || float.IsInfinity(lowest))
                return 0f;

            // The prefab root sits at local Y = 0, so this is already the offset below the deck top.
            return lowest;
        }
    }
}
