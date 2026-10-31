// A short, self-expiring lease that parks a worker's job claim while combat owns its legs.
namespace Zombera.Jobs
{
    public struct CombatHoldLease
    {
        public const float LeaseSeconds = 2f;

        private float _expiry;

        public void Renew(float now)
        {
            _expiry = now + LeaseSeconds;
        }

        public void Clear()
        {
            _expiry = 0f;
        }

        public bool IsHeldAt(float now) => _expiry > 0f && now < _expiry;
    }
}
