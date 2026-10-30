using System;

namespace Zombera.Inventory
{
    public sealed class VolumeCapacity : IStoreCapacity
    {
        private readonly float _maxVolumeL;
        private readonly string[] _filterTags;
        private float _usedVolumeL;

        public VolumeCapacity(float maxVolumeL, string[] filterTags)
        {
            _maxVolumeL = maxVolumeL;
            _filterTags = filterTags ?? Array.Empty<string>();
        }

        public float UsedWeightKg { get { return 0f; } }
        public float UsedVolumeL { get { return _usedVolumeL; } }
        public float MaxVolumeL { get { return _maxVolumeL; } }

        public bool CanAccept(ItemDef def, int quantity, int currentQuantity, out string reason)
        {
            return Accepts(def, quantity, out reason);
        }

        internal void SetUsed(float volumeL)
        {
            _usedVolumeL = volumeL;
        }

        internal bool Accepts(ItemDef def, int quantity, out string reason)
        {
            reason = null;
            if (def == null || quantity <= 0)
            {
                reason = "invalid item or quantity";
                return false;
            }

            if (!MatchesFilter(def))
            {
                reason = "tag not allowed";
                return false;
            }

            var projected = _usedVolumeL + (def.VolumeL * quantity);
            if (projected > _maxVolumeL)
            {
                reason = "volume limit";
                return false;
            }

            return true;
        }

        private bool MatchesFilter(ItemDef def)
        {
            if (_filterTags.Length == 0)
            {
                return true;
            }

            for (var i = 0; i < _filterTags.Length; i++)
            {
                if (def.HasTag(_filterTags[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
