// Cursor-hover handle carried by a doorway's trigger collider. PlayerInputController raycasts layer 2 only and reads
// this to resolve (house, door) without a hierarchy walk, and the bound leaf renderer for the MaterialPropertyBlock
// highlight. It is also the doorway's IPerceptionOccluder: Stealth's sight/sound rays include layer 2 triggers and
// read the contract from the hit collider, so a closed or barricaded door must block sight.

using UnityEngine;
using Zombera.Interiors;
using Zombera.Perception;

namespace Zombera.World.Interiors
{
    public sealed class HouseDoorHoverTarget : MonoBehaviour, IPerceptionOccluder
    {
        private bool _bound;

        public int HouseId { get; private set; }
        public int DoorIndex { get; private set; }
        public Renderer LeafRenderer { get; set; }

        public bool IsBound => _bound;

        // Every read asks the registry, so a rebound or recycled lease can never serve a stale door state.
        public float SightTransmission01 => Resolve().SightTransmission01;

        public float SoundTransmission01 => Resolve().SoundTransmission01;

        public bool IsOpen => Resolve().IsOpen;

        public void Set(int houseId, int doorIndex)
        {
            HouseId = houseId;
            DoorIndex = doorIndex;
            _bound = true;
        }

        public void Clear()
        {
            HouseId = 0;
            DoorIndex = 0;
            LeafRenderer = null;
            _bound = false;
        }

        /// <summary>Live contract: unbound passes, a barricade outranks an open flag, closed blocks.</summary>
        private HouseDoorSight Resolve()
        {
            if (!_bound) return HouseDoorSightRules.Transparent;

            return HouseDoorSightRules.Resolve(
                true,
                HouseRegistry.IsDoorOpen(HouseId, DoorIndex),
                HouseRegistry.IsDoorBarricaded(HouseId, DoorIndex));
        }
    }
}
