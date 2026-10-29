// Scope: drives FollowController for an NPC that agreed to follow the player, and removes itself on expiry/death.
using UnityEngine;
using Zombera.Characters;
using Zombera.Environment;

namespace Zombera.Social
{
    /// <summary>Absolute game-hour clock reading shared by the follower and the executor that creates it.</summary>
    public static class NpcGameClock
    {
        /// <summary>Hours since the outbreak clock started (day 1 hour 0 = 0). False when no clock is in the world.</summary>
        public static bool TryGetHour(out float absoluteHour)
        {
            absoluteHour = 0f;
            var clock = DayNightController.Instance;
            if (clock == null) return false;

            absoluteHour = (clock.DayNumber - 1) * 24f + clock.CurrentHour;
            return true;
        }

        public static float HourOrZero()
        {
            return TryGetHour(out var hour) ? hour : 0f;
        }
    }

    /// <summary>
    ///     Nothing else ticks units (AITickManager round-robins zombies only), so the follower owns its own
    ///     Update and pulls <see cref="FollowController.TickFollow" /> on a 0.25 s cadence.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NpcFollower : MonoBehaviour
    {
        private const float TickIntervalSeconds = 0.25f;
        private const float FallbackHourSeconds = 50f;

        private Unit _self;
        private Unit _leader;
        private FollowController _follow;
        private float _expiryAbsoluteHour;
        private float _timer;

        public Unit Leader => _leader;
        public float ExpiryAbsoluteHour => _expiryAbsoluteHour;

        /// <summary>Adds (or reuses) a follower on <paramref name="npc" /> following <paramref name="leader" />.</summary>
        public static NpcFollower Attach(Unit npc, Unit leader, float durationGameHours)
        {
            if (npc == null || !npc.IsAlive) return null;

            var follower = npc.GetComponent<NpcFollower>();
            if (follower == null) follower = npc.gameObject.AddComponent<NpcFollower>();

            follower._self = npc;
            follower._leader = leader;
            follower._follow = npc.GetComponent<FollowController>();
            if (follower._follow == null) follower._follow = npc.gameObject.AddComponent<FollowController>();

            var now = NpcGameClock.TryGetHour(out var hour) ? hour : Time.time / FallbackHourSeconds;
            follower._expiryAbsoluteHour = now + Mathf.Max(0f, durationGameHours);
            follower._timer = 0f;
            return follower;
        }

        private void Update()
        {
            if (_self == null) _self = GetComponent<Unit>();
            if (_leader == null || !_leader.IsAlive || _self == null || !_self.IsAlive)
            {
                Expire();
                return;
            }

            if (IsExpired())
            {
                Expire();
                return;
            }

            _timer += Time.deltaTime;
            if (_timer < TickIntervalSeconds) return;

            _timer = 0f;
            if (_follow == null) _follow = GetComponent<FollowController>();
            if (_follow == null) return;

            _follow.TickFollow(_leader.transform.position, _leader.transform.forward);
        }

        private bool IsExpired()
        {
            if (NpcGameClock.TryGetHour(out var hour)) return hour >= _expiryAbsoluteHour;

            return Time.time / FallbackHourSeconds >= _expiryAbsoluteHour;
        }

        private void Expire()
        {
            if (_self != null && _self.TryGetComponent(out FollowController follow)) follow.enabled = false;
            Destroy(this);
        }
    }
}
