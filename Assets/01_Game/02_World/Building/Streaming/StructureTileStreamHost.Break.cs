// StructureTileStreamHost.Break.cs
// Scope: react to a saved piece being destroyed while its tile is live, so the breach opens immediately
// and the destroyed piece is remembered as Broken instead of coming back whole on the next stream-in.
//
// THREE NON-OBVIOUS POINTS.
//   1. StructureHealth.Die() raises Destroyed and THEN calls Destroy(gameObject), so the handler runs on a
//      still-valid root. The record transition in StructureBreakRules.MarkBroken is the exactly-once guard:
//      a second notification must not queue a second rebake for the same piece.
//   2. The subscription is removed in WriteBackAndRelease before the NavMesh lease is released, so a tile
//      streaming out cannot leave a handler on a health component that this host no longer tracks.
//   3. UnsubscribeBreak uses ReferenceEquals: once Unity has destroyed the component, `health == null` is
//      true through the overloaded operator while the managed event list is still valid, and only the
//      managed reference can still unsubscribe.

using System;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.World.Building.Navigation;

namespace Zombera.World.Building.Streaming
{
    public sealed partial class StructureTileStreamHost
    {
        private void SubscribeBreak(SpawnedPiece piece)
        {
            var health = piece.Marker != null ? piece.Marker.Health : null;
            if (health == null) return;

            piece.Health = health;
            piece.DestroyedHandler = () => HandleLiveBreak(piece);
            health.Destroyed += piece.DestroyedHandler;
        }

        private static void UnsubscribeBreak(SpawnedPiece piece)
        {
            if (piece.DestroyedHandler != null && !ReferenceEquals(piece.Health, null))
                piece.Health.Destroyed -= piece.DestroyedHandler;

            piece.Health = null;
            piece.DestroyedHandler = null;
        }

        private void HandleLiveBreak(SpawnedPiece piece)
        {
            piece.Killed = true;
            StructureRegistryHost.Unregister(piece.Record.StructureId);
            if (!StructureBreakRules.MarkBroken(piece.Record)) return;

            if (piece.Root != null && BuildCatalog.TryGet(piece.Record.DefId, out var def))
                BuildVfxHooks.PlayDestroyed(def, piece.Root.transform.position);

            var navHost = StructureNavMeshHost.Instance;
            if (navHost == null || !piece.HasFootprint || piece.Root == null) return;

            navHost.TrackBroken(piece.StructureId, piece.Root, piece.Footprint);

            if (_logSpawns)
                Debug.Log("[StructureStream] piece#" + piece.StructureId + " broken live -> rebake", this);
        }
    }
}
