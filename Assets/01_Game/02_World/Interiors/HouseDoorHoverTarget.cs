// Cursor-hover handle carried by a doorway's trigger collider. PlayerInputController raycasts layer 2 only and reads
// this to resolve (house, door) without a hierarchy walk, and the bound leaf renderer for the MaterialPropertyBlock
// highlight.

using UnityEngine;

namespace Zombera.World.Interiors
{
    public sealed class HouseDoorHoverTarget : MonoBehaviour
    {
        private bool _bound;

        public int HouseId { get; private set; }
        public int DoorIndex { get; private set; }
        public Renderer LeafRenderer { get; set; }

        public bool IsBound => _bound;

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
    }
}
