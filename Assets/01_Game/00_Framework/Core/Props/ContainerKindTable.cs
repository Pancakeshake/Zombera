using System;
using Zombera.Inventory;

namespace Zombera.Props
{
    /// <summary>
    ///     Maps a prop prefab's name to the inventory <see cref="ContainerKind" /> it represents.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     ROWS LIVE IN CODE because there is no asset to load at bake time and the table is small enough to
    ///     review. The rules are case-insensitive SUBSTRING matches, evaluated in order, first match wins —
    ///     the same shape Crafting uses for <c>FoundStationTable</c>. More specific rows therefore come first:
    ///     <c>Freezer</c> before the generic <c>Chest</c>, <c>MedicineCabinet</c> before <c>BathroomCabinet</c>,
    ///     and so on.
    ///     </para>
    ///     <para>
    ///     THE TOKENS COME FROM THE REAL PREFAB NAMES under <c>Assets/02_Shared/Prefabs/Props_Per_Room</c>,
    ///     not from invented names. A token that does not occur in that set is still useful for the prop
    ///     library and future sets, but every token that DOES occur was checked against the actual file list —
    ///     see <c>artifacts/inventory/i4/kind-coverage.md</c>.
    ///     </para>
    ///     <para>
    ///     EXPLICIT EXCLUSIONS EXIST FOR THE FALSE HITS THAT MATTER. <c>Safe</c> would otherwise match
    ///     <c>SafetyRail</c>; <c>Pallet</c> would match <c>PalletJack</c>; <c>Fridge</c> would match a
    ///     <c>RefrigeratorFreezer</c> before the freezer row could claim it. A row whose exclusion matches is
    ///     skipped and the next row gets its chance, which is what "first rule wins, explicit exclusions"
    ///     means in practice.
    ///     </para>
    ///     <para>
    ///     PURE: no UnityEngine, no editor types. It is called at bake time by the editor stamper and can be
    ///     tested offline without Unity.
    ///     </para>
    /// </remarks>
    public static class ContainerKindTable
    {
        /// <summary>
        ///     Ordered rules. The array is intentionally small and readable; a rule is one token plus the
        ///     tokens that veto it.
        /// </summary>
        private static readonly Rule[] _rules =
        {
            // Cold storage first: "ChestFreezer" is a freezer, not a chest of drawers.
            new Rule(ContainerKind.Freezer, "freezer"),
            new Rule(ContainerKind.Fridge, "refrigerator", "freezer"),
            new Rule(ContainerKind.Fridge, "fridge", "freezer"),

            // Cabinets: most specific room first, then the kitchen carcass names.
            new Rule(ContainerKind.MedicineCabinet, "medicine"),
            new Rule(ContainerKind.BathroomCabinet, "bathroomvanity"),
            new Rule(ContainerKind.BathroomCabinet, "bathroomcabinet", "medicine"),
            new Rule(ContainerKind.KitchenCupboard, "cabinetbase"),
            new Rule(ContainerKind.KitchenCupboard, "cabinetwall"),
            new Rule(ContainerKind.KitchenCupboard, "kitchencabinet"),
            new Rule(ContainerKind.KitchenCupboard, "cupboard", "medicine", "bathroom"),

            new Rule(ContainerKind.Pantry, "pantry"),
            new Rule(ContainerKind.Pantry, "larder"),

            // Clothes and linen storage.
            new Rule(ContainerKind.Wardrobe, "wardrobe"),
            new Rule(ContainerKind.Wardrobe, "armoire"),
            new Rule(ContainerKind.Wardrobe, "linen"),
            new Rule(ContainerKind.Wardrobe, "hutch"),
            new Rule(ContainerKind.Dresser, "dresser"),
            new Rule(ContainerKind.Dresser, "tallboy"),
            new Rule(ContainerKind.Dresser, "lowboy"),
            new Rule(ContainerKind.Dresser, "kids_chest"),
            new Rule(ContainerKind.Dresser, "chest", "freezer"),

            new Rule(ContainerKind.Bookshelf, "bookcase"),
            new Rule(ContainerKind.Bookshelf, "bookshelf"),
            new Rule(ContainerKind.Bookshelf, "etagere"),
            new Rule(ContainerKind.Bookshelf, "shelving"),
            new Rule(ContainerKind.Bookshelf, "shelf"),

            // Office desks are the only "desk-like" prefabs in the room set; the exact table families
            // keep this from claiming a dining or living-room table.
            new Rule(ContainerKind.Desk, "desk"),
            new Rule(ContainerKind.Desk, "table43"),
            new Rule(ContainerKind.Desk, "table44"),

            new Rule(ContainerKind.Toolbox, "toolbox"),
            new Rule(ContainerKind.Toolbox, "tool chest"),
            new Rule(ContainerKind.Workbench, "workbench"),
            new Rule(ContainerKind.Workbench, "work bench"),

            // Boxes and packed loads.
            new Rule(ContainerKind.Crate, "crate"),
            new Rule(ContainerKind.Crate, "boxespack"),
            new Rule(ContainerKind.Crate, "cardboardbox"),
            new Rule(ContainerKind.Crate, "woodbox"),
            new Rule(ContainerKind.Crate, "propspacked"),
            new Rule(ContainerKind.Crate, "racksbox"),

            new Rule(ContainerKind.Evidence, "evidence"),
            new Rule(ContainerKind.Locker, "locker"),
            new Rule(ContainerKind.Safe, "safe", "safety"),
            new Rule(ContainerKind.Trash, "trash"),
            new Rule(ContainerKind.Trash, "garbage"),
            new Rule(ContainerKind.Trash, "wastebin"),
            new Rule(ContainerKind.Trash, "bin_"),

            // Kinds that are mostly quest / stockpile containers rather than room furniture; the rows keep
            // the table complete for prefabs that exist in the wider prop library.
            new Rule(ContainerKind.Stash, "stash"),
            new Rule(ContainerKind.Corpse, "corpse"),
            new Rule(ContainerKind.Corpse, "bodybag"),
            new Rule(ContainerKind.Bulk, "bulk"),
            new Rule(ContainerKind.Bulk, "stockpile"),
            new Rule(ContainerKind.Bulk, "pallet", "palletjack"),
        };

        /// <summary>
        ///     Matches a prefab name (with or without a file extension) against the ordered table.
        /// </summary>
        /// <param name="prefabName">Prefab name to classify; null and blank are not containers.</param>
        /// <param name="kind">
        ///     The matched kind, or <see cref="ContainerKind.None" /> when no rule matches.
        /// </param>
        /// <returns>True when a rule matched; false means the prop has no container.</returns>
        public static bool TryMatch(string prefabName, out ContainerKind kind)
        {
            kind = ContainerKind.None;
            if (string.IsNullOrWhiteSpace(prefabName))
                return false;

            for (var i = 0; i < _rules.Length; i++)
            {
                var rule = _rules[i];
                if (HasExclusion(prefabName, rule.Exclusions))
                    continue;

                if (prefabName.IndexOf(rule.Token, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    kind = rule.Kind;
                    return true;
                }
            }

            return false;
        }

        private static bool HasExclusion(string prefabName, string[] exclusions)
        {
            for (var i = 0; i < exclusions.Length; i++)
                if (prefabName.IndexOf(exclusions[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;

            return false;
        }

        /// <summary>One substring rule and the substrings that veto it.</summary>
        private readonly struct Rule
        {
            public readonly ContainerKind Kind;
            public readonly string Token;
            public readonly string[] Exclusions;

            public Rule(ContainerKind kind, string token, params string[] exclusions)
            {
                Kind = kind;
                Token = token;
                Exclusions = exclusions ?? Array.Empty<string>();
            }
        }
    }
}
