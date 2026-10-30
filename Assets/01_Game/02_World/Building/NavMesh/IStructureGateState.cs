// IStructureGateState.cs
// Scope: the seam between a gate prefab and GateLinkHost (PLAN 5.8). A gate owns its open/closed state;
// the NavMesh host only translates that state into a carve or a NavMesh link, so a save restore and a
// player interaction take the same path and no engine handle is ever saved.
//
// B3 supplies the real gate component. Until then this file is the contract: implement it on the gate
// prefab root (or any child), and GateLinkHost picks it up automatically when the piece is spawned.

using UnityEngine;

namespace Zombera.World.Building.Navigation
{
    /// <summary>
    ///     A gate's authoritative state and its doorway geometry. <see cref="SetOpenImmediate" /> is the
    ///     restore seam: the NavMesh host calls it with the saved value before applying link/carve, so
    ///     restoring a save and opening/closing at runtime are the same code path.
    /// </summary>
    public interface IStructureGateState
    {
        /// <summary>The authoritative open/closed flag. Never driven by link presence.</summary>
        bool IsOpen { get; }

        /// <summary>Clear opening width in metres; <c>&lt; 1.8</c> is a small gate (PLAN 5.8).</summary>
        float OpeningWidthMeters { get; }

        /// <summary>Clear opening height in metres; used only to size the closed-gate carve.</summary>
        float OpeningHeightMeters { get; }

        /// <summary>World-space centre of the opening, at mid height.</summary>
        Vector3 DoorwayCenter { get; }

        /// <summary>World-space horizontal direction through the doorway. Flattened by the link rules.</summary>
        Vector3 DoorwayOutward { get; }

        /// <summary>Sets the gate's state without animation or interaction; safe to call when already in that state.</summary>
        void SetOpenImmediate(bool open);
    }
}
