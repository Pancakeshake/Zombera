// Scope: ISfxEngineSource identity for the player-driven car plus horn/crash one-shot playback.
using UnityEngine;
using Zombera.Audio;

namespace Zombera.World.Vehicles
{
    public sealed partial class DrivableVehicle
    {
        private const int FirstSfxSourceId = -1000;

        private static int _nextSfxSourceId = FirstSfxSourceId;

        private int _sfxSourceId = int.MinValue;

        /// <summary>Negative id in the player-car range, so it can never collide with a traffic car id.</summary>
        public int Id => _sfxSourceId;

        /// <summary>The car root the engine loop follows.</summary>
        public Transform Transform => transform;

        /// <summary>Planar speed used for engine pitch and volume.</summary>
        public float SpeedMetersPerSecond => _state.Speed;

        public bool IsBike => false;

        /// <summary>Assigns this instance's id exactly once; the first car of a session is -1000.</summary>
        private void AssignSfxSourceId()
        {
            if (_sfxSourceId != int.MinValue) return;

            _sfxSourceId = _nextSfxSourceId--;
        }

        private void OnDestroy()
        {
            SfxEngineSources.Unregister(this);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSfxSourceIds()
        {
            _nextSfxSourceId = FirstSfxSourceId;
        }
    }
}
