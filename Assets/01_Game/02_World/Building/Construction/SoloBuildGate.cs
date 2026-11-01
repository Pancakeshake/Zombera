// SoloBuildGate.cs
// Scope: the public, allocation-free answer to "why is the solo hold not building?" — the state a probe
// can read after a run that produced no [SoloBuild] line. Kept out of the host file so the host itself
// stays small; the host writes it on every early return and on every tick. No logging per frame.
namespace Zombera.World.Building.Construction
{
    /// <summary>Why <see cref="SoloConstructionHost" /> is not currently building for the held unit.</summary>
    public enum SoloBuildGate
    {
        /// <summary>Before the first Update, or after the component is disabled.</summary>
        Inactive = 0,

        /// <summary>A solo hold is live and its tick is advancing the site.</summary>
        Active,

        /// <summary>The world is in a state where the player may not act (not Playing/Paused).</summary>
        NotPlaying,

        /// <summary>The player input, WorkManager/board or ConstructionWorkHost could not be resolved.</summary>
        NoHosts,

        /// <summary>No unit is held: neither direct control nor an active player input unit.</summary>
        NoUnit,

        /// <summary>The Interact action is not held.</summary>
        NotHeld,

        /// <summary>The held unit could not be resolved to a worker id (roster/worker binding).</summary>
        BindFailed,

        /// <summary>No buildable site of the player's is inside <see cref="Zombera.Building.SoloBuildRules" /> reach.</summary>
        NoSite,

        /// <summary>The nearest in-reach site cannot be paid for.</summary>
        NoMaterials,

        /// <summary>The site's build job could not be taken off the board for this hold.</summary>
        NoJob,

        /// <summary>The site's record disappeared or its definition is missing.</summary>
        NoRecord,

        /// <summary>The site is not a Site or a part-built Building.</summary>
        NotBuildable,

        /// <summary>The live marker pose of the site could not be read.</summary>
        NoWorldPose,

        /// <summary>The held unit moved out of the site's reach during the hold.</summary>
        OutOfReach,

        /// <summary>The game clock or the unit's work speed produced no work this tick.</summary>
        NoWork,

        /// <summary>The build handler refused this tick (materials or the site could not be resolved).</summary>
        Blocked,

        /// <summary>The site completed; the hold is over.</summary>
        Complete
    }
}
