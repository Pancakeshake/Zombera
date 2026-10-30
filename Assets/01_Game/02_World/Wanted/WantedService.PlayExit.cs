// WantedService.PlayExit.cs — play-mode-exit teardown for the three HideAndDontSave roots. A HideAndDontSave
// object is not destroyed when the Editor leaves play mode, so the normal OnDestroy path (which disposes the
// dispatch service) never runs on a play exit. Application.quitting does fire there; the handler below returns
// the officers and destroys the roots, and the next Install's sweep is the backstop if it ever misses one.
using UnityEngine;
using Zombera.Core;

namespace Zombera.Wanted.Host
{
    public sealed partial class WantedService
    {
        private static bool _quittingSubscribed;

        /// <summary>Subscribe exactly once; the handler unsubscribes itself before doing any work.</summary>
        private static void SubscribeQuitting()
        {
            if (_quittingSubscribed) return;
            _quittingSubscribed = true;
            Application.quitting += OnApplicationQuitting;
        }

        private static void OnApplicationQuitting()
        {
            Application.quitting -= OnApplicationQuitting;
            _quittingSubscribed = false;
            Instance?.TeardownForPlayExit();
            // Backstop for roots whose host was already gone (e.g. a sweep from an earlier install failed).
            WantedRootSweep.DestroyLeftovers();
        }

        /// <summary>
        ///     Play-mode exit teardown: return pooled and active officers first so UnityWantedWorld unregisters
        ///     their observer ids, then destroy both officer roots and this host immediately. Null-safe and
        ///     idempotent — every field is cleared, so a second call finds nothing to destroy.
        /// </summary>
        private void TeardownForPlayExit()
        {
            if (this == null) return;

            if (_subscribed)
            {
                CoreEventBus.Instance?.Unsubscribe(_deathHandler);
                _subscribed = false;
            }
            if (Instance == this)
            {
                WantedStars.Unregister(this);
                Instance = null;
            }

            _dispatch?.TeardownForPlayExit();
            _dispatch?.Dispose();
            _dispatch = null;
            _installed = false;
            UnityEngine.Object.DestroyImmediate(gameObject);
        }
    }
}
