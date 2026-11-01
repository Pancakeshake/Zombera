// The Unity-facing owner of the casing state: one CasingTable plus the landing event. Piles are
// world records, not chunk children, and nothing here saves (plan 1.10). The Crafting seam is
// TakeNear: a count, no event, no subscriber.
using UnityEngine;
using Zombera.Core;

namespace Zombera.Combat.Firearms
{
    public static class CasingPiles
    {
        private static CasingTable _table;
        private static CasingSettings _settings;

        /// <summary>Casings actually ejected. fired = standing + evicted + in flight, asserted offline.</summary>
        public static long Fired { get; private set; }

        public static CasingSettings Settings
        {
            get
            {
                EnsureInitialized();
                return _settings;
            }
        }

        public static CasingTable Table
        {
            get
            {
                EnsureInitialized();
                return _table;
            }
        }

        public static void EnsureInitialized()
        {
            if (_table != null)
            {
                return;
            }

            _settings = CasingSettings.Load();
            _table = new CasingTable(_settings.mergeRadius, _settings.pileCap)
            {
                GraceSeconds = _settings.freshnessGraceSeconds,
                Policy = CasingEviction.Smallest
            };
        }

        public static void NoteFired()
        {
            EnsureInitialized();
            Fired++;
        }

        /// <summary>
        /// One landing. The event is published only when a visible flight produced it, so a far-off
        /// NPC fight does not flood the bus Sound Effects will subscribe to.
        /// </summary>
        public static void ReportLanded(CasingCaliber caliber, Vector3 point, Vector3 normal,
            bool hardSurface, bool publishSound)
        {
            EnsureInitialized();
            _table.Land(point.x, point.y, point.z, normal.x, normal.y, normal.z, caliber, Time.time);
            if (!publishSound)
            {
                return;
            }

            CoreEventBus.PublishGlobal(new CasingLandedEvent
            {
                Caliber = caliber,
                Point = point,
                HardSurface = hardSurface
            });
        }

        /// <summary>Removes the nearest pile within radius and returns its casing count; 0 if none.</summary>
        public static int TakeNear(Vector3 point, float radius)
        {
            EnsureInitialized();
            return _table.TakeNear(point.x, point.y, point.z, radius);
        }

        public static int DiscardChunk(Bounds bounds)
        {
            EnsureInitialized();
            return _table.DiscardChunk(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z);
        }

        /// <summary>Feeds the camera XZ used by eviction distance and the 60 m cull.</summary>
        public static void SetView(Vector3 point)
        {
            EnsureInitialized();
            _table.CameraX = point.x;
            _table.CameraZ = point.z;
        }

        /// <summary>Test/teardown hook: drops every record and the fired counter.</summary>
        public static void ResetForTests()
        {
            EnsureInitialized();
            _table.Clear();
            Fired = 0;
        }
    }
}
