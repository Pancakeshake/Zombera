// Pure retry-gated animator lookup: reuses a live target and warns once when no horse Animator exists.
using System;

namespace Zombera.Riding
{
    /// <summary>
    ///     Caches a live target and retries the find delegate at most once per retry interval while it is missing
    ///     or dead. The missing warning is consumed once and never re-armed.
    /// </summary>
    public sealed class GaitAnimatorLookup<T> where T : class
    {
        private readonly Func<T> _find;
        private readonly Func<T, bool> _isAlive;
        private readonly float _retryInterval;

        private T _cached;
        private bool _hasAttempted;
        private float _lastAttempt;
        private bool _warningPending;
        private bool _warningConsumed;

        public GaitAnimatorLookup(Func<T> find, Func<T, bool> isAlive, float retryInterval)
        {
            _find = find ?? throw new ArgumentNullException(nameof(find));
            _isAlive = isAlive ?? throw new ArgumentNullException(nameof(isAlive));
            _retryInterval = retryInterval;
        }

        public int FindCalls { get; private set; }

        public bool TryResolve(float now, out T target)
        {
            if (_cached != null && _isAlive(_cached))
            {
                target = _cached;
                return true;
            }

            _cached = null;
            if (_hasAttempted && now - _lastAttempt < _retryInterval)
            {
                target = null;
                return false;
            }

            _hasAttempted = true;
            _lastAttempt = now;
            FindCalls++;
            var found = _find();
            if (found != null && _isAlive(found))
            {
                _cached = found;
                target = found;
                return true;
            }

            _warningPending = !_warningConsumed;
            target = null;
            return false;
        }

        public bool ConsumeMissingWarning()
        {
            if (!_warningPending) return false;

            _warningPending = false;
            _warningConsumed = true;
            return true;
        }
    }
}
