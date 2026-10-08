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
    ///     Idempotent by construction: it only adds the component where one is not already present, and it is
    ///     safe to run repeatedly. It also attaches to the player, because a player-controlled unit whose member
    ///     is left idle should behave like the rest of the squad when the player is controlling someone else.
    /// </remarks>
    public static class SquadAutoEngageBootstrap
    {
        private const float SweepIntervalSeconds = 3f;

        private static float _nextSweepAt;
        private static SweepRunner _runner;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            _nextSweepAt = 0f;

            // ONE hidden runner drives the sweep. Members spawned after load would otherwise never be picked up,
            // and hooking every spawn path - startup, recruitment, save restore, the test-scene bootstrap - is four
            // places to remember instead of one.
            if (_runner != null) return;

            var host = new GameObject("~SquadAutoEngageSweep") { hideFlags = HideFlags.HideAndDontSave };
            Object.DontDestroyOnLoad(host);
            _runner = host.AddComponent<SweepRunner>();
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
