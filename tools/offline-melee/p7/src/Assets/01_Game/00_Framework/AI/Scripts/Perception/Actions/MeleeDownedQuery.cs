// MeleeDownedQuery — Melee's "already out" state for Stealth's takedown gate: dead, knocked out or tied.
// UnitKnockout (which owns the tie lookup) is resolved with ONE GetComponent per unit and cached by id.
// Only a found component is cached: Melee adds UnitKnockout lazily at KO time, so a missing one may appear later. A
// cached entry that Unity compares null (destroyed) is dropped and re-resolved. The cache is dropped on a
// scene load because instance ids are scene-scoped.
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using Zombera.Characters;
using Zombera.Combat;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>Registered once by <see cref="MeleeTakedownExecutor" /> via StealthActions.RegisterDownedQuery.</summary>
    public sealed class MeleeDownedQuery : ITakedownDownedQuery
    {
        private readonly Dictionary<int, UnitKnockout> _knockouts = new();
        private bool _subscribed;

        public MeleeDownedQuery()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            _subscribed = true;
        }

        public bool IsDowned(Unit target)
        {
            if (target == null) return true;
            if (target.Health != null && target.Health.IsDead) return true;

            var knockout = Resolve(target);
            return knockout != null && (knockout.IsOut || knockout.IsRestrained);
        }

        /// <summary>Unsubscribes the scene hook (play-mode restart with the domain reload disabled).</summary>
        public void Detach()
        {
            if (!_subscribed) return;
            _subscribed = false;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private UnitKnockout Resolve(Unit target)
        {
            var id = target.GetInstanceID();
            if (_knockouts.TryGetValue(id, out var cached))
            {
                if (cached != null) return cached;
                _knockouts.Remove(id);
            }

            var knockout = target.GetComponent<UnitKnockout>();
            if (knockout != null) _knockouts[id] = knockout;
            return knockout;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _knockouts.Clear();
        }
    }
}
