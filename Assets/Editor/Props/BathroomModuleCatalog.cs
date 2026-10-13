#if UNITY_EDITOR
namespace Zombera.Editor
{
    // The role enum and the module struct this catalog is built from now live in
    // Placement/RoomPropTypes.cs, shared with the palette-driven placement tool. They were
    // <c>BathroomRole</c> and <c>BathroomModule</c> while the packer was bathroom-only; the names were
    // generalised rather than duplicated so one placer can dress any room type.

    /// <summary>
    ///     The measured fixture set the bathroom placer draws from. Adding a fixture is one line here plus
    ///     its measurement — deliberately NOT a hand-authored prefab layout per room size, which would grow
    ///     combinatorially across the footprints a procedural generator produces.
    /// </summary>
    /// <remarks>
    ///     This is a hand-measured table that predates <see cref="RoomPropMeasure"/>. New palettes take
    ///     their numbers from that measurement pass instead; this table stays because the generator and
    ///     its test suite are pinned to it, and because it is the reference the measurement was validated
    ///     against.
    /// </remarks>
    internal static class BathroomModuleCatalog
    {
        /// <summary>
        ///     Gap left between a freestanding fixture and the wall behind it, so a tub or tray is not
        ///     embedded in the slab. Matches the wall surface offset the existing scatter path uses.
        /// </summary>
        internal const float FreestandingGap = 0.05f;

        /// <summary>
        ///     Clearance kept between a module's back and the wall face for wall-backed items, so nothing
        ///     z-fights or intersects the wall mesh.
        /// </summary>
        internal const float WallBackGap = 0.02f;

        /// <summary>Everything the placer may place.</summary>
        internal static readonly RoomPropModule[] All =
        {
            // ── Bathing ───────────────────────────────────────────────────────────────────────────
            // Tubs: length on X, freestanding, so held off the wall by FreestandingGap.
            new RoomPropModule("BathTub03", RoomPropRole.Bathing, 1.36f, 0.62f, 0.31f, 0f, false),
            new RoomPropModule("BathTub04", RoomPropRole.Bathing, 1.50f, 0.78f, 0.39f, 0f, false),
            // Shower tray: 1.20 square, also freestanding, and a complete bathing fixture on its own.
            // MEASURED FROM ITS MESH, THIS IS A CORNER UNIT AND IS THEREFORE WALL-BACKED: its geometry hugs its
            // local -X and -Z box edges (54% of each, against 21% for +X/+Z), so it has two flat sides and its
            // curve faces +X/+Z. Recorded as freestanding it was seated 0.050 off a wall — and off the wall
            // BESIDE it — which reads as a bath floating in the corner. See MeasurePropShape.cs.
            new RoomPropModule("BathTub06", RoomPropRole.Bathing, 1.20f, 1.20f, 0.51f, 0f, true),
            //
            // The standalone ShowerSystem columns are deliberately NOT a Bathing module. They are only
            // 0.32 m of run, so a smallest-first pick would choose one over a tub and leave the bathroom
            // with a bare shower head on a wall and nothing to stand in — measured while testing. They
            // belong mounted OVER a tub or tray, which the placer does not yet do.

            // ── Sanitary ──────────────────────────────────────────────────────────────────────────
            // TOILETS FACE LOCAL -Z, the same way a vanity does. Measured from the geometry: a toilet is
            // 0.83 m tall at the tank and 0.40 m at the bowl rim, and in all seven prefabs the tall half
            // (raised lid, handle, flush button) is at +Z while the bowl and seat extend to -Z. Reading the
            // SEAT instead gives the opposite answer, because a seat ring spans the whole bowl and its
            // pivot-relative offset is its hinge end — that mistake seated every toilet with the bowl in the
            // wall and the tank in the room, and it was reported twice before it was measured properly.
            new RoomPropModule("Toilet01", RoomPropRole.Sanitary, 0.39f, 0.59f, 0.34f, 0f, true,
                frontIsNegativeZ: true),
            new RoomPropModule("Toilet02", RoomPropRole.Sanitary, 0.34f, 0.64f, 0.32f, 0f, true,
                frontIsNegativeZ: true),
            new RoomPropModule("Toilet04", RoomPropRole.Sanitary, 0.35f, 0.50f, 0.31f, 0f, true,
                frontIsNegativeZ: true),

            // ── Washing ───────────────────────────────────────────────────────────────────────────
            // Vanities face local -Z too, measured from the drawer — an overhang at -0.247 on
            // BathroomVanity01. Without the flag a vanity is seated with its DRAWER INSIDE THE WALL.
            new RoomPropModule("BathroomVanity03", RoomPropRole.Washing, 1.04f, 0.47f, 0.24f, 0f, true,
                frontIsNegativeZ: true),
            new RoomPropModule("BathroomVanity01", RoomPropRole.Washing, 0.78f, 0.48f, 0.25f, 0f, true,
                frontIsNegativeZ: true),
            new RoomPropModule("BathroomVanity05", RoomPropRole.Washing, 1.04f, 0.50f, 0.27f, 0f, true,
                frontIsNegativeZ: true),

            // ── Accessories ───────────────────────────────────────────────────────────────────────
            // Wall clutter is mounted at a LOGICAL HEIGHT ABOVE THE FLOOR, so its depth is only how far it
            // stands off the wall. These are design heights rather than measurements off a prefab: a towel
            // rail belongs 1.5 m up the wall, a roll holder about 0.7 m.
            //
            // THE MEASURED DEPTHS ARE PASSED EXPLICITLY BECAUSE THIS LIST'S DEFAULTS ARE MIRRORED FOR THESE.
            // An accessory declares behindPivot 0, so the constructor's fallback gives it 0..+protrusion —
            // the opposite side of its pivot from the prefabs, which measure -protrusion..0 with the mounting
            // plate ON the pivot plane. Left to the fallback, a rail projects INTO the wall; measured, it did
            // exactly that. frontIsNegativeZ marks the plate end as the wall side.
            new RoomPropModule("TowelHanger04", RoomPropRole.Accessory, 0.84f, 0.21f, 0f, 0f, true, 1.5f,
                minDepth: -0.21f, maxDepth: 0f, frontIsNegativeZ: true),
            new RoomPropModule("TowelHanger03", RoomPropRole.Accessory, 0.84f, 0.10f, 0f, 0f, true, 1.5f,
                minDepth: -0.103f, maxDepth: 0f, frontIsNegativeZ: true),
            new RoomPropModule("TissueHanger01", RoomPropRole.Accessory, 0.29f, 0.11f, 0f, 0f, true, 0.70f,
                minDepth: -0.114f, maxDepth: 0f, frontIsNegativeZ: true),
        };

        /// <summary>Required roles, in the order the bathroom is packed.</summary>
        internal static readonly RoomPropRole[] RequiredOrder =
        {
            RoomPropRole.Bathing,
            RoomPropRole.Sanitary,
            RoomPropRole.Washing,
        };

        /// <summary>Optional roles, placed into whatever run the required set leaves.</summary>
        internal static readonly RoomPropRole[] OptionalOrder =
        {
            RoomPropRole.Accessory,
        };

        /// <summary>
        ///     The basin that sits ON a vanity at its own authored height. Not in <see cref="All"/>, because
        ///     it is never a standalone wall-run item — it is a child of the vanity, which is what makes its
        ///     floating authored height correct.
        /// </summary>
        internal static bool TryGetBasinFor(string vanityPrefab, out string basinPrefab, out float height)
        {
            switch (vanityPrefab)
            {
                case "BathroomVanity03":
                    basinPrefab = "WashBasin03";
                    height = 0.80f;
                    return true;
                case "BathroomVanity05":
                    basinPrefab = "WashBasin05";
                    height = 0.89f;
                    return true;
                default:
                    basinPrefab = null;
                    height = 0f;
                    return false;
            }
        }
    }
}
#endif
