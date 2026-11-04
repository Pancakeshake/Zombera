// One found sink's tap: the house key is baked by the stamper; the water state stays on the farm world.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core.Environment;
using Zombera.Farming;
using Zombera.Needs;

namespace Zombera.Inventory.Farming
{
    [DisallowMultipleComponent]
    public sealed class FoundTapHost : MonoBehaviour
    {
        // Registration replaces a per-frame or per-hour scene scan. The list only grows with taps.
        private static readonly List<FoundTapHost> _hosts = new(8);

        [SerializeField] private string _houseKey = string.Empty;

        public string HouseKey => _houseKey ?? string.Empty;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _hosts.Clear();
        }

        private void OnEnable()
        {
            if (!_hosts.Contains(this))
            {
                _hosts.Add(this);
            }
        }

        private void OnDisable()
        {
            _hosts.Remove(this);
        }

        /// <summary>Nearest live host within <paramref name="radius" />, or false. No allocation.</summary>
        public static bool TryFindNearest(Vector3 position, float radius, out FoundTapHost host)
        {
            host = null;
            if (radius <= 0f)
            {
                return false;
            }

            var best = radius * radius;
            for (var i = 0; i < _hosts.Count; i++)
            {
                var candidate = _hosts[i];
                if (candidate == null)
                {
                    continue;
                }

                var distance = (candidate.transform.position - position).sqrMagnitude;
                if (distance > best)
                {
                    continue;
                }

                best = distance;
                host = candidate;
            }

            return host != null;
        }

        /// <summary>Idempotent writer used by the prop stamper.</summary>
        public void Configure(string houseKey)
        {
            _houseKey = houseKey ?? string.Empty;
        }

        /// <summary>
        ///     Draws from this sink's house. The result is the shared TapResult; item creation and the
        ///     interaction prompt stay with the caller so this host has no per-frame work.
        /// </summary>
        public TapResult TryDraw(float litres)
        {
            if (litres <= 0f || string.IsNullOrEmpty(_houseKey))
            {
                return TapResult.NoMains;
            }

            var world = FarmWorldAccess.World;
            if (world == null)
            {
                return TapResult.NoMains;
            }

            return world.Water.TryDrawTap(
                _houseKey,
                litres,
                GameEnvironment.DayNumber,
                world.ShutoffDay);
        }
    }
}
