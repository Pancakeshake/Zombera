using System;

namespace Zombera.Inventory
{
    public sealed class CompositeCapacity : IStoreCapacity
    {
        private readonly IStoreCapacity _a;
        private readonly IStoreCapacity _b;
        private float _usedWeightKg;
        private float _usedVolumeL;

        public CompositeCapacity(IStoreCapacity a, IStoreCapacity b)
        {
            _a = a ?? throw new ArgumentNullException(nameof(a));
            _b = b ?? throw new ArgumentNullException(nameof(b));
        }

        public float UsedWeightKg { get { return _usedWeightKg; } }
        public float UsedVolumeL { get { return _usedVolumeL; } }

        public float MaxWeightKg
        {
            get
            {
                return Minimum(CapacityUsage.MaxWeightKg(_a), CapacityUsage.MaxWeightKg(_b));
            }
        }

        public float MaxVolumeL
        {
            get
            {
                return Minimum(CapacityUsage.MaxVolumeL(_a), CapacityUsage.MaxVolumeL(_b));
            }
        }

        public bool CanAccept(ItemDef def, int quantity, int currentQuantity, out string reason)
        {
            return Accepts(def, quantity, out reason);
        }

        internal bool Accepts(ItemDef def, int quantity, out string reason)
        {
            if (!CapacityUsage.Accepts(_a, def, quantity, out reason))
            {
                return false;
            }

            return CapacityUsage.Accepts(_b, def, quantity, out reason);
        }

        internal void SetUsed(float weightKg, float volumeL)
        {
            _usedWeightKg = weightKg;
            _usedVolumeL = volumeL;
            CapacityUsage.SetUsed(_a, weightKg, volumeL);
            CapacityUsage.SetUsed(_b, weightKg, volumeL);
        }

        private static float Minimum(float left, float right)
        {
            return left < right ? left : right;
        }
    }
}
