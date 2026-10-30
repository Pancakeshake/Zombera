using System;

namespace Zombera.Inventory
{
    public sealed class WeightCapacity : IStoreCapacity
    {
        private readonly Func<float> _limitKg;
        private float _usedWeightKg;

        public WeightCapacity(Func<float> limitKg)
        {
            _limitKg = limitKg ?? throw new ArgumentNullException(nameof(limitKg));
        }

        public float UsedWeightKg { get { return _usedWeightKg; } }
        public float UsedVolumeL { get { return 0f; } }
        public float MaxWeightKg { get { return _limitKg(); } }

        public bool CanAccept(ItemDef def, int quantity, int currentQuantity, out string reason)
        {
            return Accepts(def, quantity, out reason);
        }

        internal void SetUsed(float weightKg)
        {
            _usedWeightKg = weightKg;
        }

        internal bool Accepts(ItemDef def, int quantity, out string reason)
        {
            reason = null;
            if (def == null || quantity <= 0)
            {
                reason = "invalid item or quantity";
                return false;
            }

            var projected = _usedWeightKg + (def.WeightKg * quantity);
            if (projected > _limitKg())
            {
                reason = "weight limit";
                return false;
            }

            return true;
        }
    }
}
