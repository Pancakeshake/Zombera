// One subscription to GameEnvironment for the jobs host: forwards continuous game hours to the board and
// turns a clock jump into sleep credit only when the jump was our own sleep/skip request.
using System;
using Zombera.Core.Environment;
using Zombera.Jobs;

namespace Zombera.Characters.Work
{
    public sealed class JobClockBridge
    {
        private readonly WorkManager _host;
        private float _cachedHour;
        private int _cachedDay;
        private bool _subscribed;

        public JobClockBridge(WorkManager host)
        {
            _host = host;
        }

        public void Attach()
        {
            if (_subscribed)
            {
                return;
            }

            CacheCurrentClock();
            GameEnvironment.GameHoursAdvanced += OnGameHoursAdvanced;
            GameEnvironment.ClockJumped += OnClockJumped;
            _subscribed = true;
        }

        public void Detach()
        {
            if (!_subscribed)
            {
                return;
            }

            GameEnvironment.GameHoursAdvanced -= OnGameHoursAdvanced;
            GameEnvironment.ClockJumped -= OnClockJumped;
            _subscribed = false;
        }

        private void CacheCurrentClock()
        {
            _cachedHour = GameEnvironment.Hour;
            _cachedDay = GameEnvironment.DayNumber;
        }

        private void OnGameHoursAdvanced(float hours)
        {
            if (!WorkManager.IsWorldSessionActive())
            {
                return;
            }

            _host.ForwardGameHoursAdvanced(hours);
            CacheCurrentClock();
        }

        private void OnClockJumped()
        {
            var jumped = ClockJumpFilter.ComputeJumpHours(
                _cachedHour,
                _cachedDay,
                GameEnvironment.Hour,
                GameEnvironment.DayNumber);
            CacheCurrentClock();

            if (!WorkManager.IsWorldSessionActive() || jumped <= 0f)
            {
                return;
            }

            _host.ForwardClockJumped(jumped, ClockJumpFilter.ShouldCredit(_host.OwnSleepJumpPending));
        }
    }
}
