// Door half of the registry: resolves HouseHandle.FrontDoor to the plan's isFront record and validates the index
// before touching the shared door-state store, so an unknown house or a bad index is a clean false.

namespace Zombera.Interiors
{
    public sealed partial class HouseRegistryCore
    {
        public bool TryOpenDoor(int houseId, int doorIndex = HouseHandle.FrontDoor) => SetDoor(houseId, doorIndex, true);

        public bool TryCloseDoor(int houseId, int doorIndex = HouseHandle.FrontDoor) => SetDoor(houseId, doorIndex, false);

        public bool IsDoorOpen(int houseId, int doorIndex = HouseHandle.FrontDoor) =>
            TryResolveDoor(houseId, doorIndex, out var resolved) && _doors.IsOpen(houseId, resolved);

        /// <summary>True when the house and door index are valid; the store still reports only real changes.</summary>
        private bool SetDoor(int houseId, int doorIndex, bool open)
        {
            if (!TryResolveDoor(houseId, doorIndex, out var resolved)) return false;
            _doors.SetOpen(houseId, resolved, open);
            return true;
        }

        private bool TryResolveDoor(int houseId, int doorIndex, out int resolved)
        {
            resolved = 0;
            if (!_index.TryGet(houseId, out var instance)) return false;

            var count = DoorCount(instance);
            if (count <= 0) return false;

            resolved = doorIndex == HouseHandle.FrontDoor ? FrontDoorIndex(instance) : doorIndex;
            return resolved >= 0 && resolved < count;
        }

        private static int DoorCount(HouseInstance instance)
        {
            var doors = instance.Plan != null ? instance.Plan.doors : null;
            return doors != null ? doors.Length : 1;
        }

        private static int FrontDoorIndex(HouseInstance instance)
        {
            var doors = instance.Plan != null ? instance.Plan.doors : null;
            if (doors == null) return 0;

            for (var i = 0; i < doors.Length; i++)
            {
                if (doors[i] != null && doors[i].isFront) return i;
            }

            return 0;
        }
    }
}
