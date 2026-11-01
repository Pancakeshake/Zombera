// Stand-in art names for the Jobs tab, exactly as PLAN.md §13.6 names them. This is a pure table:
// no Unity objects, no loading. Patrol, Landscape, Cook and Farm are the §13.6 GAPS and deliberately
// have no name, so the header keeps its existing text glyph instead of borrowing another column's art.
using Zombera.Jobs;
using Zombera.Jobs.Presentation;

namespace Zombera.UI.SquadManagement
{
    /// <summary>
    ///     Column, posture and badge -> sprite-name table for the Jobs tab. Names are the authority:
    ///     a blank entry means §13.6 names no stand-in, and the tab falls back to its text.
    /// </summary>
    public static class JobsTabIconNames
    {
        /// <summary>Folder the HUD preview resolves named art from; the runtime route is the serialized list.</summary>
        public const string SpriteFolder = "Assets/02_Shared/Art/UI/HudPreview/Sprites";

        public const string Chip = "Card_Chip";
        public const string PostureAlert = "IconBtn_Warning";
        public const string PostureWary = "IconBtn_Eye";
        public const string BadgeBlocked = "IconBtn_Lock";
        public const string BadgeOnOrders = "IconBtn_Bell";

        private static readonly string[] ColumnSpriteNames =
        {
            "IconBtn_Shield",   // Guard
            string.Empty,       // Patrol — §13.6 GAP
            "Action_Medic",     // Medic
            "Glyph_Crafting",   // Construct
            "IconBtn_Settings", // Repair
            string.Empty,       // Landscape — §13.6 GAP
            "Glyph_Crafting",   // Craft
            string.Empty,       // Cook — §13.6 GAP
            "Glyph_Inventory",  // Haul
            "IconBtn_Search",   // Scavenge
            string.Empty        // Farm — §13.6 GAP
        };

        /// <summary>One entry per <see cref="JobColumns" /> column; a blank entry is a documented gap.</summary>
        public static int ColumnCount => ColumnSpriteNames.Length;

        /// <summary>The sprite name for a column, or an empty string when §13.6 names no stand-in.</summary>
        public static string ColumnAt(int columnIndex) =>
            (uint)columnIndex < ColumnSpriteNames.Length ? ColumnSpriteNames[columnIndex] : string.Empty;

        /// <summary>The interim posture icon; Calm has no named stand-in and stays text-only.</summary>
        public static string Posture(ThreatPosture posture) => posture switch
        {
            ThreatPosture.Alert => PostureAlert,
            ThreatPosture.Wary => PostureWary,
            _ => string.Empty
        };

        /// <summary>
        ///     The interim member badge. Only Blocked and On orders have named stand-ins; Asleep and
        ///     Direct control stay text-only rather than borrowing an unrelated icon.
        /// </summary>
        public static string Badge(MemberStatusKind kind) => kind switch
        {
            MemberStatusKind.OnOrders => BadgeOnOrders,
            MemberStatusKind.Blocked => BadgeBlocked,
            _ => string.Empty
        };
    }
}
