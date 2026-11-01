// Solo construction rules (B3b): the player holds the interact key next to a construction site and the
// same build handler a squad worker would tick is advanced for that unit. This file is the Unity-free
// decision, so in-range / out-of-range / no-materials / already-complete are testable without a scene.
using System;

namespace Zombera.Building
{
    /// <summary>Why a solo hold may not advance a site; <see cref="None"/> means it may.</summary>
    public enum SoloBuildReason
    {
        None = 0,
        NotHeld = 1,
        OutOfRange = 2,
        NotBuildable = 3,
        AlreadyComplete = 4,
        NoMaterials = 5,
        NoJob = 6
    }

    /// <summary>
    /// Pure rules for the player's own build tick. The handler and the material port stay in the host;
    /// this only answers "is there a buildable site in reach that the player may work on right now?".
    /// </summary>
    public static class SoloBuildRules
    {
        /// <summary>
        /// How far past the footprint ring the player may stand and still work. Mirrors the squad
        /// member's own arrival slack (radius + 0.75 m).
        /// </summary>
        public const float ReachSlackMeters = 0.75f;

        /// <summary>A Site or a part-built Building still wants work; every other state does not.</summary>
        public static bool IsBuildable(StructureState state) =>
            state == StructureState.Site || state == StructureState.Building;

        /// <summary>Centre-to-player distance that counts as "at the work point" for this piece.</summary>
        public static float ReachRadius(BuildPieceDef def)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return ConstructionWorkPoint.Radius(def) + ReachSlackMeters;
        }

        /// <summary>XZ distance only: a site on a slope is still reachable from its own ground point.</summary>
        public static bool InReach(BuildPieceDef def, Vec3 pieceCentre, Vec3 unitPosition)
        {
            if (def == null)
            {
                return false;
            }

            var dx = pieceCentre.X - unitPosition.X;
            var dz = pieceCentre.Z - unitPosition.Z;
            var radius = ReachRadius(def);
            return (dx * dx) + (dz * dz) <= radius * radius;
        }

        /// <summary>
        /// The full gate. <paramref name="hasJob"/> is the host's answer after it has reserved the
        /// site's build job for this hold; <paramref name="hasMaterials"/> is only consulted before the
        /// first tick, because a resumed site already paid (<paramref name="consumed"/>).
        /// </summary>
        public static SoloBuildReason Decide(
            bool held,
            bool inReach,
            StructureState state,
            bool consumed,
            bool hasMaterials,
            bool hasJob)
        {
            if (!held)
            {
                return SoloBuildReason.NotHeld;
            }

            if (!inReach)
            {
                return SoloBuildReason.OutOfRange;
            }

            if (state == StructureState.Complete || state == StructureState.Broken)
            {
                return SoloBuildReason.AlreadyComplete;
            }

            if (!IsBuildable(state))
            {
                return SoloBuildReason.NotBuildable;
            }

            if (!hasJob)
            {
                return SoloBuildReason.NoJob;
            }

            if (!consumed && !hasMaterials)
            {
                return SoloBuildReason.NoMaterials;
            }

            return SoloBuildReason.None;
        }

        public static string Describe(SoloBuildReason reason)
        {
            switch (reason)
            {
                case SoloBuildReason.NotHeld: return "interact is not held";
                case SoloBuildReason.OutOfRange: return "no construction site in reach";
                case SoloBuildReason.NotBuildable: return "the piece is not under construction";
                case SoloBuildReason.AlreadyComplete: return "the piece is already finished";
                case SoloBuildReason.NoMaterials: return "not enough materials";
                case SoloBuildReason.NoJob: return "no build job could be reserved";
                default: return "ok";
            }
        }
    }
}
