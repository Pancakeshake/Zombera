// Host commands that overwrite wanted state: stop outcomes and despawn cleanup.
namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        public void ApplyStopResult(long targetKey, in StopResult result)
        {
            int index = FindPerpetrator(targetKey);
            if (index < 0)
            {
                if (_perpCount >= _perps.Length)
                {
                    _rejectedItems++;
                    return;
                }
                index = _perpCount++;
                _perps[index] = default(PerpetratorState);
                _perps[index].Key = targetKey;
            }

            ref PerpetratorState perp = ref _perps[index];
            int previousStars = perp.Stars;
            if (result.NewStars <= 0)
            {
                ClearWithoutMemory(ref perp, previousStars);
                return;
            }

            perp.Stars = ClampStars(result.NewStars);
            perp.Heat = StarThresholds.ThresholdFor(perp.Stars, _tuning);
            if (perp.Stars != previousStars) EmitStarsChanged(targetKey, perp.Stars, previousStars);
            if (result.StartPursuit) EnterPursuit(ref perp);
        }

        public void RemovePerpetrator(long targetKey)
        {
            int index = FindPerpetrator(targetKey);
            if (index < 0) return;
            int last = _perpCount - 1;
            if (index != last) _perps[index] = _perps[last];
            _perps[last] = default(PerpetratorState);
            _perpCount--;
        }

        private void ClearWithoutMemory(ref PerpetratorState perp, int previousStars)
        {
            perp.Heat = 0;
            perp.Stars = 0;
            perp.Phase = WantedPhase.Clean;
            perp.ArrivalAt = 0f;
            perp.SearchUntil = 0f;
            perp.CooldownAt = 0f;
            perp.PackageStars = 0;
            perp.Cars = 0;
            perp.Officers = 0;
            perp.ArmedResponse = false;
            perp.MemoryStars = 0;
            perp.MemoryExpiry = 0f;
            if (previousStars != 0) EmitStarsChanged(perp.Key, 0, previousStars);
            EmitCleared(perp.Key, previousStars);
        }

        private int ClampStars(int stars)
        {
            int last = _tuning.StarThresholds == null ? 5 : _tuning.StarThresholds.Length - 1;
            if (last < 0) last = 0;
            if (stars > last) return last;
            return stars;
        }
    }
}
