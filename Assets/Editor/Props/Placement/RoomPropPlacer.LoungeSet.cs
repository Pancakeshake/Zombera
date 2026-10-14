#if UNITY_EDITOR
using System.Globalization;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The FAMILY a prop belongs to — its colour and its depth range — so a lounge is assembled from one
    ///     matching set instead of from whatever fits.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A LOUNGE IS ONE PIECE OF FURNITURE, NOT A PILE OF SEATS. Every clearance in this pack can pass while a
    ///     room is still wrong in the way a person notices first: an orange armchair beside a white sofa, or a
    ///     0.69 m-deep run piece butted against a 0.82 m-deep corner, reads as a mistake however well it fits the
    ///     floor. Fit is a constraint; matching is a design rule, and the two are not the same check.
    ///     </para>
    ///     <para>
    ///     IT IS READ FROM THE NAME, which is why the rename to
    ///     <c>{Kind}_{X}x{Z}x{Y}_{Colour}</c> was worth doing. The colour is the token AFTER the size token, and
    ///     the size token is recognised by shape rather than by position, so the rule survives a piece gaining a
    ///     word — <c>Left_Corner_070x069x080_Orange_b</c> and <c>Armchair_067x083x073_Orange</c> both resolve
    ///     without a table of prefixes to keep in step.
    ///     </para>
    ///     <para>
    ///     THE DEPTH BAND IS THE SECOND KEY AND IT IS COARSE ON PURPOSE. These prefabs come in two product
    ///     ranges — a shallow 0.69-0.70 m one and a deep 0.82 m one — and the measured sizes do not repeat
    ///     exactly across a range (the deep chaise end is 1.48 m where its corner is 0.82). Comparing measured
    ///     depth would split a range that is meant to sit together; comparing the band keeps it whole.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>Metres of depth above which a piece counts as the deep range.</summary>
        private const float DeepRange = 0.75f;

        /// <summary>A prop's colour and range, as read from its name.</summary>
        private readonly struct PropFamily
        {
            public readonly string Colour;
            public readonly bool Deep;
            public readonly bool IsKnown;

            public PropFamily(string colour, bool deep)
            {
                Colour = colour;
                Deep = deep;
                IsKnown = !string.IsNullOrEmpty(colour);
            }

            public override string ToString() => IsKnown ? $"{Colour} {(Deep ? "deep" : "shallow")}" : "any";
        }

        /// <summary>
        ///     Reads a prop's family out of its name. Returns an UNKNOWN family when the name does not carry one,
        ///     which every match test then treats as a wildcard.
        /// </summary>
        /// <remarks>
        ///     AN UNPARSEABLE NAME MUST NOT EXCLUDE ANYTHING. A lounge that cannot be matched would fall back to
        ///     mixing, but a lounge that cannot be BUILT is worse than a mismatched one — so the unknown family
        ///     matches everything and the caller degrades to the old behaviour rather than to no sofa.
        /// </remarks>
        private static PropFamily FamilyOf(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
                return default;

            var tokens = prefabName.Split('_');

            for (var i = 0; i < tokens.Length - 1; i++)
            {
                if (!TrySizeToken(tokens[i], out _, out var depth))
                    continue;

                // The colour is what FOLLOWS the size, so a trailing suffix — the `_b` a rename adds when two
                // pieces collide — is never mistaken for one.
                return new PropFamily(tokens[i + 1], depth > DeepRange);
            }

            return default;
        }

        /// <summary>True when a token is the <c>NNNxNNNxNNN</c> centimetre size the renamed props carry.</summary>
        private static bool TrySizeToken(string token, out float run, out float depth)
        {
            run = 0f;
            depth = 0f;

            if (string.IsNullOrEmpty(token))
                return false;

            var parts = token.Split('x');
            if (parts.Length != 3)
                return false;

            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var runCm) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var depthCm) ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return false;

            run = runCm / 100f;
            depth = depthCm / 100f;
            return true;
        }

        /// <summary>
        ///     True when a candidate may stand in the same lounge as the family already chosen.
        /// </summary>
        /// <remarks>
        ///     BOTH KEYS OR NEITHER. A piece matches when its colour AND its range agree; an unknown family on
        ///     either side matches, so a prop whose name carries no size token is never excluded by this rule —
        ///     it simply cannot be the piece that SETS the family.
        /// </remarks>
        private static bool SameFamily(in PropFamily wanted, string candidateName)
        {
            if (!wanted.IsKnown)
                return true;

            var candidate = FamilyOf(candidateName);
            if (!candidate.IsKnown)
                return true;

            return string.Equals(wanted.Colour, candidate.Colour, System.StringComparison.OrdinalIgnoreCase) &&
                   wanted.Deep == candidate.Deep;
        }

        /// <summary>
        ///     The modules of a role that fit a run AND belong to the family, best first, or an empty list when
        ///     the family has nothing that fits.
        /// </summary>
        /// <remarks>
        ///     IT REPORTS RATHER THAN FALLS BACK, so the caller decides. A spread that cannot find a matching
        ///     armchair wants the loose seat it would otherwise have used — a mismatched chair beats no chair —
        ///     while a modular run wants to know its set is incomplete before it commits to a shape.
        /// </remarks>
        private static List<RoomPropModule> FittingInFamily(
            IReadOnlyList<RoomPropModule> catalog, RoomPropRole role, float maxRun, in PropFamily family)
        {
            var found = new List<RoomPropModule>(4);

            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (!module.IsValid || module.Role != role || module.AxisFootprint > maxRun)
                    continue;

                if (!SameFamily(family, module.Prefab))
                    continue;

                found.Add(module);
            }

            found.Sort((a, b) => a.AxisFootprint.CompareTo(b.AxisFootprint));
            return found;
        }
    }
}
#endif
