// Anti-farm XP book: XP per effective work-hour, tunable, default 160 for the Skills §10 400-hour pace,
// with per-(worker, owner) diminishing returns.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed class XpLedger
    {
        public const float DefaultXpPerGameHour = 160f;
        public const float DiminishAfterHours = 4f;
        public const float DiminishHardAfterHours = 8f;
        public const float DiminishFactor = 0.5f;
        public const float DiminishHardFactor = 0.25f;

        private readonly Dictionary<OwnerHoursKey, float> _hoursByOwner = new();
        private float _xpPerGameHour;

        public XpLedger() : this(DefaultXpPerGameHour) { }

        public XpLedger(float xpPerGameHour)
        {
            XpPerGameHour = xpPerGameHour;
        }

        public float XpPerGameHour
        {
            get => _xpPerGameHour;
            set => _xpPerGameHour = value > 0f ? value : 0f;
        }

        // The 3-argument form tracks all owners under worker 0 (offline/tests); the board uses the 4-argument form.
        public float Award(long ownerKey, float gameHoursWorkedThisTick, float dtWork) =>
            Award(0L, ownerKey, gameHoursWorkedThisTick, dtWork);

        public float Award(long workerId, long ownerKey, float gameHoursWorkedThisTick, float dtWork)
        {
            if (dtWork <= 0f || gameHoursWorkedThisTick < 0f)
            {
                return 0f;
            }

            var key = new OwnerHoursKey(workerId, ownerKey);
            _hoursByOwner.TryGetValue(key, out var priorHours);
            var totalHours = priorHours + gameHoursWorkedThisTick;
            _hoursByOwner[key] = totalHours;

            var xp = XpPerGameHour * dtWork / 60f;
            if (totalHours > DiminishHardAfterHours)
            {
                return xp * DiminishHardFactor;
            }

            return totalHours > DiminishAfterHours ? xp * DiminishFactor : xp;
        }

        public float HoursWorked(long workerId, long ownerKey) =>
            _hoursByOwner.TryGetValue(new OwnerHoursKey(workerId, ownerKey), out var hours) ? hours : 0f;

        public void Clear() => _hoursByOwner.Clear();

        private readonly struct OwnerHoursKey : IEquatable<OwnerHoursKey>
        {
            private readonly long _workerId;
            private readonly long _ownerKey;

            public OwnerHoursKey(long workerId, long ownerKey)
            {
                _workerId = workerId;
                _ownerKey = ownerKey;
            }

            public bool Equals(OwnerHoursKey other) =>
                _workerId == other._workerId && _ownerKey == other._ownerKey;

            public override bool Equals(object obj) => obj is OwnerHoursKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (_workerId.GetHashCode() * 397) ^ _ownerKey.GetHashCode();
                }
            }
        }
    }
}
