namespace Zombera.Props
{
    /// <summary>
    ///     What a prop contributes to a room, mirrored from the editor-only <c>RoomPropRole</c>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE MEMBER NAMES AND NUMERIC VALUES ARE A CONTRACT, not a suggestion. The editor's
    ///     <c>RoomPropRole</c> stores role integers in palette assets, and a baked <c>HousePropTag</c>
    ///     serialises this enum's value. Inserting a member would re-point every stored role in both places,
    ///     so append only, exactly as the editor enum does.
    ///     </para>
    ///     <para>
    ///     An EditMode test reflects both enums and asserts a 1:1 name/value mapping, so the two cannot drift
    ///     without a red test.
    ///     </para>
    /// </remarks>
    public enum HousePropRole
    {
        // ── Bathroom ──────────────────────────────────────────────────────────────────────────────
        /// <summary>Bath, shower tray or shower column — the fixture the room is named for.</summary>
        Bathing = 0,

        /// <summary>Toilet.</summary>
        Sanitary = 1,

        /// <summary>Vanity, basin or sink.</summary>
        Washing = 2,

        // ── Bedroom ───────────────────────────────────────────────────────────────────────────────
        /// <summary>Bed or cot — the fixture a bedroom is named for.</summary>
        Sleeping = 3,

        /// <summary>Wardrobe, chest of drawers, nightstand.</summary>
        Storage = 4,

        // ── Kitchen / dining / utility ────────────────────────────────────────────────────────────
        /// <summary>Counter run, island or sink unit — the working surface of a kitchen.</summary>
        Counter = 5,

        /// <summary>Cooker, oven, fridge, washing machine — a tall or bulky appliance.</summary>
        Appliance = 6,

        /// <summary>Table, desk or other surface a person sits or works at.</summary>
        Table = 7,

        // ── Living room / office ──────────────────────────────────────────────────────────────────
        /// <summary>Sofa, armchair, bench.</summary>
        Seating = 8,

        /// <summary>Bookcase, cabinet, shelving.</summary>
        Casegood = 9,

        /// <summary>Television, lamp, rug — decoration that makes a room read as inhabited.</summary>
        Decor = 10,

        // ── Universal ─────────────────────────────────────────────────────────────────────────────
        /// <summary>Wall clutter: rails, hooks, pictures, dispensers. Optional, and never floor-standing.</summary>
        Accessory = 11,

        /// <summary>
        ///     A kitchen island or breakfast bar — a work surface that stands CLEAR OF THE WALL, unlike
        ///     <see cref="Counter" />, which is a run fitted against one.
        /// </summary>
        Island = 12
    }
}
