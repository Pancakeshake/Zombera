// Reusable hotwire hold timer: progress, completion and cancellation by movement or damage.
namespace Zombera.Driving
{
    public enum HotwireTick
    {
        Idle = 0,
        Running = 1,
        Completed = 2,
        Cancelled = 3
    }

    /// <summary>
    ///     Allocation-free hotwire progress state, reused for every interaction. <see cref="Begin" /> arms it;
    ///     each <see cref="Tick" /> returns Running until the duration elapses (Completed exactly once) or the
    ///     actor leaves the start point / takes damage (Cancelled). A zero or negative duration completes on
    ///     the first tick.
    /// </summary>
    public sealed class HotwireSession
    {
        private float _duration;
        private float _elapsed;
        private float _startX;
        private float _startZ;
        private float _cancelDistance;
        private bool _running;
        private bool _completed;

        public bool IsRunning => _running;

        /// <summary>Elapsed fraction in [0,1]; stays at the partial value after a cancel.</summary>
        public float Progress01
        {
            get
            {
                if (_completed)
                {
                    return 1f;
                }

                if (_duration <= 0f)
                {
                    return _running ? 1f : 0f;
                }

                var progress = _elapsed / _duration;
                if (progress < 0f)
                {
                    return 0f;
                }

                return progress > 1f ? 1f : progress;
            }
        }

        /// <summary>Seconds left while running; 0 when idle, cancelled or completed.</summary>
        public float RemainingSeconds
        {
            get
            {
                if (!_running)
                {
                    return 0f;
                }

                var remaining = _duration - _elapsed;
                return remaining > 0f ? remaining : 0f;
            }
        }

        /// <summary>Arms the session at the actor's current position; a second call restarts it.</summary>
        public void Begin(float seconds, float startX, float startZ, float cancelDistance)
        {
            _duration = seconds > 0f ? seconds : 0f;
            _elapsed = 0f;
            _startX = startX;
            _startZ = startZ;
            _cancelDistance = cancelDistance > 0f ? cancelDistance : 0f;
            _running = true;
            _completed = false;
        }

        /// <summary>Advances the hold. Cancellation is checked before elapsed time, then completion.</summary>
        public HotwireTick Tick(float dt, float actorX, float actorZ, bool damaged)
        {
            if (!_running)
            {
                return HotwireTick.Idle;
            }

            if (damaged || MovedTooFar(actorX, actorZ))
            {
                Cancel();
                return HotwireTick.Cancelled;
            }

            if (dt > 0f)
            {
                _elapsed += dt;
            }

            if (_elapsed < _duration)
            {
                return HotwireTick.Running;
            }

            _elapsed = _duration;
            _running = false;
            _completed = true;
            return HotwireTick.Completed;
        }

        /// <summary>Stops a running session without reporting a tick result; idempotent.</summary>
        public void Cancel()
        {
            _running = false;
        }

        private bool MovedTooFar(float actorX, float actorZ)
        {
            var deltaX = actorX - _startX;
            var deltaZ = actorZ - _startZ;
            return (deltaX * deltaX) + (deltaZ * deltaZ) > _cancelDistance * _cancelDistance;
        }
    }
}
