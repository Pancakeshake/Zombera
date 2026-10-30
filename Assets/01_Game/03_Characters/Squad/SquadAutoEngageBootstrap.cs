#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Systems;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     Attaches <see cref="SquadAutoEngage" /> to every squad member so they fight without being ordered to.
    /// </summary>
    /// <remarks>
    ///     WHY A BOOTSTRAP RATHER THAN A PREFAB COMPONENT. Squad members are spawned from several paths - the
    ///     startup spawner, recruitment, save restore, and the test-scene population bootstrap - so putting the
    ///     component on one prefab would fix exactly one of them and leave the others standing still. This runs
    ///     against the live unit registry instead, so every member gets the behaviour whichever path created it.
    ///
    ///     THE HOST IS HIDDEN, NOT "DON'T SAVE". A Don't Save object is never torn down with the play session, and
    ///     the next domain reload nulls the static runner, so every session would add another host that Update()s.
    ///     It is a plain DontDestroyOnLoad object instead, which play-mode exit destroys along with the session.
    ///
    ///     Idempotent by construction: it only adds the component where one is not already present, and it is
    ///     safe to run repeatedly. It also attaches to the player, because a player-controlled unit whose member
    ///     is left idle should behave like the rest of the squad when the player is controlling someone else.
    /// </remarks>
    public static class SquadAutoEngageBootstrap
    {
        private const float SweepIntervalSeconds = 3f;
        private const string HostName = "~SquadAutoEngageSweep";

        private static float _nextSweepAt;
        private static SweepRunner _runner;

        /// <summary>
        ///     Clears the statics for "Enter Play Mode without domain reload", which otherwise keeps a stale runner
        ///     reference and the previous session's sweep deadline.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _runner = null;
            _nextSweepAt = 0f;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            _nextSweepAt = 0f;

            // Runs once per play session, not per frame: hosts left behind by earlier sessions are destroyed here
            // so the editor cannot accumulate one more Update() per session.
            DestroyLeakedHosts();

            // ONE hidden runner drives the sweep. Members spawned after load would otherwise never be picked up,
            // and hooking every spawn path - startup, recruitment, save restore, the test-scene bootstrap - is four
            // places to remember instead of one.
            if (_runner != null) return;

            CreateHost();
        }

        /// <summary>
        ///     Destroys <see cref="SweepRunner" /> hosts from earlier sessions, which outlive their play session
        ///     because Don't Save objects are never torn down.
        /// </summary>
        private static void DestroyLeakedHosts()
        {
            var hosts = Resources.FindObjectsOfTypeAll<SweepRunner>();
            var destroyed = 0;

            for (var i = 0; i < hosts.Length; i++)
            {
                var host = hosts[i];
                if (host == null || host == _runner) continue;

                Object.Destroy(host.gameObject);
                destroyed++;
            }

            if (destroyed > 0) Debug.Log($"[SquadAutoEngage] destroyed {destroyed} leaked sweep host(s)");
        }

        /// <summary>
        ///     Creates the hidden runner. It is deliberately not a Don't Save object, so a play session teardown
        ///     takes it with the scene that owns it.
        /// </summary>
        private static void CreateHost()
        {
            var host = new GameObject(HostName)
            {
                hideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable
            };

            Object.DontDestroyOnLoad(host);
            _runner = host.AddComponent<SweepRunner>();

            // Play-mode exit raises quitting; the handler also covers a player quit, where the DontDestroyOnLoad
            // scene is torn down anyway. The -= makes a re-entry without a domain reload safe to subscribe again.
            Application.quitting -= OnQuitting;
            Application.quitting += OnQuitting;
        }

        /// <summary>Last-resort teardown for a session that ends without a normal scene unload.</summary>
        private static void OnQuitting()
        {
            Application.quitting -= OnQuitting;

            if (_runner != null) Object.Destroy(_runner.gameObject);
            _runner = null;
        }

        /// <summary>Polls for newly spawned members. Exists only to give the static bootstrap an Update.</summary>
        private sealed class SweepRunner : MonoBehaviour
        {
            private void Update()
            {
                Tick();
            }
        }

        /// <summary>
        ///     Ensures every living squad member has an engagement brain.
        /// </summary>
        public static int EnsureAll()
        {
            var installed = 0;

            var units = Object.FindObjectsByType<Unit>(FindObjectsSortMode.None);
            for (var i = 0; i < units.Length; i++)
            {
                var unit = units[i];
                if (unit == null) continue;

                if (unit.Role != UnitRole.SquadMember && unit.Role != UnitRole.Player) continue;

                // The SquadMember component is what carries the stance, so a unit without one has no stance to
                // read and nothing to attach to.
                var member = unit.GetComponent<SquadMember>();
                if (member == null) continue;

                if (unit.GetComponent<SquadAutoEngage>() != null) continue;

                unit.gameObject.AddComponent<SquadAutoEngage>();
                installed++;
            }

            return installed;
        }

        /// <summary>
        ///     Polled entry point, so members spawned after load are picked up without a registration hook in every
        ///     spawn path.
        /// </summary>
        internal static void Tick()
        {
            if (Time.time < _nextSweepAt) return;
            _nextSweepAt = Time.time + SweepIntervalSeconds;

            // A member destroyed while holding a share would otherwise leave its count behind, and enough deaths
            // would make every target look permanently full.
            SquadTargetClaims.PruneDestroyed();

            EnsureAll();
        }
    }
}
