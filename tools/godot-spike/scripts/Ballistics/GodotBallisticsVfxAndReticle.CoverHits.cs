// Plays hitscan surface impacts when the corresponding visible tracer reaches the contact.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotBallisticsVfxAndReticle
    {
        private struct PendingCoverHit
        {
            public BallisticSurfaceContact Contact;
            public Vector3 Direction;
            public float Remaining;
        }

        private readonly PendingCoverHit[] _pendingCover = new PendingCoverHit[PoolCapacity];
        private int _pendingCoverCount;

        internal void ScheduleCoverHit(BallisticSurfaceContact contact, Vector3 dir, float distance)
        {
            if (contact.Material == CoverMaterialKind.None || _pendingCoverCount == _pendingCover.Length) return;
            _pendingCover[_pendingCoverCount++] = new PendingCoverHit
            { Contact = contact, Direction = dir, Remaining = TracerContactTime(distance) };
        }

        private void TickPendingCoverHits(float dt)
        {
            for (var i = _pendingCoverCount - 1; i >= 0; i--)
            {
                ref var hit = ref _pendingCover[i];
                // Tracers submit their current age, then advance the clock for the next rendered frame.
                if (hit.Remaining > 0f)
                {
                    hit.Remaining -= dt;
                    continue;
                }
                var contact = hit.Contact;
                SpawnCoverPenetrationBurst(contact.Position, contact.Normal, hit.Direction, contact.Material, false);
                hit = _pendingCover[--_pendingCoverCount];
            }
        }

        internal int CoverDecalCount(CoverMaterialKind material) =>
            _decalVisScratch[ResolveDecalSurfaceSlot(material)];
    }
}
