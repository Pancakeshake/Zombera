// WantedStars: the public wanted read seam for Dialogue / HUD / UI, which live in assemblies that cannot
// reference Zombera.World. WantedService (World) registers an IWantedReader on Awake and clears it on
// destroy; with no reader every query answers "no wanted state" (0 / false). This facade is the one public
// wanted API: WantedService keeps no duplicate statics.
using UnityEngine;
using Zombera.Characters;
using Zombera.Wanted;

namespace Zombera.Wanted.Host
{
    /// <summary>
    ///     The World-side implementation behind <see cref="WantedStars" />. Units are passed whole so the
    ///     stable-key rule stays in the assembly that owns the registry.
    /// </summary>
    public interface IWantedReader
    {
        int StarsFor(Unit unit);

        bool TryGetStatus(Unit unit, out WantedStatus status);

        bool ApplyStopResult(Unit unit, in StopResult result);

        /// <summary>
        ///     The shoot-on-sight row the running host was constructed with, so the permission gate cannot
        ///     carry a second copy of the threshold.
        /// </summary>
        int ShootOnSightStars { get; }
    }

    public static class WantedStars
    {
        private static readonly WantedTuning DefaultTuning = WantedTuning.CreateDefault();
        private static IWantedReader _reader;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _reader = null;
        }

        /// <summary>Called by the host on Awake. A later host replaces the earlier registration.</summary>
        public static void Register(IWantedReader reader)
        {
            _reader = reader;
        }

        /// <summary>Called by the host on destroy; a stale reader cannot clear a newer one.</summary>
        public static void Unregister(IWantedReader reader)
        {
            if (ReferenceEquals(_reader, reader)) _reader = null;
        }

        /// <summary>Stars of a unit, or 0 when no host is registered or the unit has no record.</summary>
        public static int StarsFor(Unit unit)
        {
            return _reader == null || unit == null ? 0 : _reader.StarsFor(unit);
        }

        /// <summary>Full status of a unit; false when there is no host or no record.</summary>
        public static bool TryGetStatus(Unit unit, out WantedStatus status)
        {
            if (_reader == null || unit == null)
            {
                status = default;
                return false;
            }
            return _reader.TryGetStatus(unit, out status);
        }

        /// <summary>Applies a resolved police-stop outcome; false when there is no host or no unit.</summary>
        public static bool ApplyStopResult(Unit unit, in StopResult result)
        {
            return _reader != null && unit != null && _reader.ApplyStopResult(unit, in result);
        }

        /// <summary>
        ///     Shoot-on-sight stars of the registered host, or the default tuning row only when no host is
        ///     registered (boot, menu, or a world without a wanted service).
        /// </summary>
        public static int ShootOnSightStars
        {
            get
            {
                IWantedReader reader = _reader;
                return reader != null ? reader.ShootOnSightStars : DefaultTuning.OfficerShootOnSightStars;
            }
        }
    }
}
