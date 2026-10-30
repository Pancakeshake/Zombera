// Timed, cancellable reload that transfers the magazine's missing rounds from its reserve on completion.
using System;

namespace Zombera.Combat.Firearms
{
    public sealed class ReloadState
    {
        private readonly MagazineState _magazine;
        private readonly IAmmoSource _ammoSource;
        private readonly string _ammoId;
        private double _startedAt;
        private float _durationSeconds;
        private bool _isReloading;

        public ReloadState(MagazineState magazine)
            : this(magazine, null, null)
        {
        }

        /// <summary>
        ///     When an <paramref name="ammoSource" /> is supplied, reserve reads and takes go through it;
        ///     otherwise the magazine's own reserve is the store (the pre-seam behaviour, byte for byte).
        /// </summary>
        public ReloadState(MagazineState magazine, IAmmoSource ammoSource, string ammoId)
        {
            _magazine = magazine ?? throw new ArgumentNullException(nameof(magazine));
            _ammoSource = ammoSource;
            _ammoId = ammoId;
        }

        public bool IsReloading => _isReloading;

        public bool TryStart(double now, float reloadSeconds)
        {
            if (_isReloading || _magazine.IsFull || AvailableReserve() <= 0)
            {
                return false;
            }

            _startedAt = now;
            _durationSeconds = reloadSeconds > 0f ? reloadSeconds : 0f;
            _isReloading = true;
            return true;
        }

        /// <summary>Returns true exactly once, on the call where the reload completes.</summary>
        public bool Tick(double now)
        {
            if (!_isReloading)
            {
                return false;
            }

            if (now < _startedAt + _durationSeconds)
            {
                return false;
            }

            var moved = _magazine.MissingRounds;
            var available = AvailableReserve();
            if (moved > available)
            {
                moved = available;
            }

            if (moved > 0 && _ammoSource != null)
            {
                moved = _ammoSource.Take(_ammoId, moved);
            }

            _magazine.Rounds += moved;
            _magazine.Reserve -= moved;
            if (_magazine.Reserve < 0)
            {
                _magazine.Reserve = 0;
            }

            _isReloading = false;
            return true;
        }

        private int AvailableReserve()
        {
            return _ammoSource != null ? _ammoSource.CountAvailable(_ammoId) : _magazine.Reserve;
        }

        public void Cancel()
        {
            _isReloading = false;
        }

        public float Progress01(double now)
        {
            if (!_isReloading)
            {
                return 0f;
            }

            if (!(_durationSeconds > 0f))
            {
                return 1f;
            }

            var progress = (now - _startedAt) / _durationSeconds;
            if (progress < 0.0)
            {
                return 0f;
            }

            return progress > 1.0 ? 1f : (float)progress;
        }
    }
}
