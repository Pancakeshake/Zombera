using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Pure seat math for one bridge abutment: how far to stretch it, where its root lands, and the world
    ///     heights its sockets must sit at.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE ROOT IS SCALED ABOUT ITS ORIGIN, SO A SOCKET'S WORLD HEIGHT IS <c>rootY + localY * scaleY</c>.
    ///     Writing a world height into a socket's local Y therefore multiplies it by the stretch - the bug that
    ///     put live crossing 200003's deck sockets tens of metres above the deck. Callers convert the world
    ///     heights this struct returns with <see cref="BridgeAbutmentSeatResult.DeckSocketLocalY" /> (and the
    ///     approach equivalent), which divides by the same stretch.
    ///     </para>
    ///     <para>
    ///     AT UNIT SCALE THE OLD ALGEBRA IS KEPT VERBATIM. The shipped bridges all sit on banks within 3 m of
    ///     the deck, so they take that branch, and their root and sockets must not move. Only a stretched
    ///     abutment takes the new solve, which spans ground .. deck top instead of pinning the root near the
    ///     ground and letting the sockets drift upward with the stretch.
    ///     </para>
    /// </remarks>
    internal static class BridgeAbutmentSeat
    {
        /// <summary>Scale within this of 1 is the authored block, not a stretched one.</summary>
        public const float UnitScaleTolerance = 0.0001f;

        /// <summary>
        ///     Solves the seat for one abutment. The caller has already rejected a missing renderer, a
        ///     non-positive authored height and an off-terrain ground sample.
        /// </summary>
        /// <param name="deckY">World Y of the prefab root as spawned, i.e. the crossing's deck height.</param>
        /// <param name="groundY">Terrain height under the abutment's XZ.</param>
        /// <param name="authoredHeight">Mesh Y extent at unit scale.</param>
        /// <param name="topOffsetFromRoot">Authored top face minus the root, at unit scale.</param>
        public static BridgeAbutmentSeatResult Solve(
            float deckY,
            float groundY,
            float authoredHeight,
            float topOffsetFromRoot)
        {
            var topY = deckY + topOffsetFromRoot;
            var gap = topY - groundY;
            var required = gap > authoredHeight ? gap : authoredHeight;
            var scaleY = required / authoredHeight;

            if (scaleY <= 1f + UnitScaleTolerance)
            {
                // The old expression, unchanged: the base lands on the ground and the deck socket stays at topY.
                var rootY = groundY + required - (authoredHeight * scaleY - topOffsetFromRoot);
                return new BridgeAbutmentSeatResult(rootY, scaleY, topY, rootY, false);
            }

            // STRETCHED: root + authoredHeight*scale = deck top, root - (authoredHeight - topOffset)*scale = ground.
            var localMinY = topOffsetFromRoot - authoredHeight;
            var stretchedRootY = groundY - localMinY * scaleY;
            // The approach socket sat at the old root (local 0) before this fix, so keep that world height: the
            // road meets the abutment exactly where it does on a unit-scale seat.
            var approachWorldY = groundY + topOffsetFromRoot;
            return new BridgeAbutmentSeatResult(stretchedRootY, scaleY, topY, approachWorldY, true);
        }
    }

    /// <summary>Result of <see cref="BridgeAbutmentSeat.Solve" />: world heights, never local offsets.</summary>
    internal readonly struct BridgeAbutmentSeatResult
    {
        public BridgeAbutmentSeatResult(
            float rootY,
            float scaleY,
            float deckSocketWorldY,
            float approachSocketWorldY,
            bool stretched)
        {
            RootY = rootY;
            ScaleY = scaleY;
            DeckSocketWorldY = deckSocketWorldY;
            ApproachSocketWorldY = approachSocketWorldY;
            Stretched = stretched;
        }

        /// <summary>World Y the prefab root is placed at.</summary>
        public float RootY { get; }

        /// <summary>Y scale applied to the prefab root.</summary>
        public float ScaleY { get; }

        /// <summary>World Y <c>Socket_Deck</c> must take.</summary>
        public float DeckSocketWorldY { get; }

        /// <summary>World Y <c>Socket_Approach</c> must take.</summary>
        public float ApproachSocketWorldY { get; }

        /// <summary>True when the block was stretched and both sockets must be re-seated.</summary>
        public bool Stretched { get; }

        /// <summary>Local Y <c>Socket_Deck</c> must take under the scaled root.</summary>
        public float DeckSocketLocalY => (DeckSocketWorldY - RootY) / ScaleY;

        /// <summary>Local Y <c>Socket_Approach</c> must take under the scaled root.</summary>
        public float ApproachSocketLocalY => (ApproachSocketWorldY - RootY) / ScaleY;
    }
}
