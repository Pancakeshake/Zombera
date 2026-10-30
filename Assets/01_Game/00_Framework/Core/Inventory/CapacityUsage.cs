namespace Zombera.Inventory
{
    internal static class CapacityUsage
    {
        public static void SetUsed(IStoreCapacity capacity, float weightKg, float volumeL)
        {
            if (capacity is WeightCapacity weight)
            {
                weight.SetUsed(weightKg);
                return;
            }

            if (capacity is VolumeCapacity volume)
            {
                volume.SetUsed(volumeL);
                return;
            }

            if (capacity is CompositeCapacity composite)
            {
                composite.SetUsed(weightKg, volumeL);
            }
        }

        public static bool Accepts(
            IStoreCapacity capacity,
            ItemDef def,
            int quantity,
            out string reason)
        {
            if (capacity is WeightCapacity weight)
            {
                return weight.Accepts(def, quantity, out reason);
            }

            if (capacity is VolumeCapacity volume)
            {
                return volume.Accepts(def, quantity, out reason);
            }

            if (capacity is CompositeCapacity composite)
            {
                return composite.Accepts(def, quantity, out reason);
            }

            return capacity.CanAccept(def, quantity, 0, out reason);
        }

        public static float MaxWeightKg(IStoreCapacity capacity)
        {
            if (capacity is WeightCapacity weight)
            {
                return weight.MaxWeightKg;
            }

            if (capacity is CompositeCapacity composite)
            {
                return composite.MaxWeightKg;
            }

            return float.PositiveInfinity;
        }

        public static float MaxVolumeL(IStoreCapacity capacity)
        {
            if (capacity is VolumeCapacity volume)
            {
                return volume.MaxVolumeL;
            }

            if (capacity is CompositeCapacity composite)
            {
                return composite.MaxVolumeL;
            }

            return float.PositiveInfinity;
        }
    }
}
