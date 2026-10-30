#region

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using Zombera.Characters;

#endregion

// ReSharper disable MemberCanBePrivate.Global
// ReSharper disable EventNeverSubscribedTo.Global
// ReSharper disable UnusedMember.Global

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Minimal destructible health for base structures.
    /// </summary>
    /// <remarks>
    ///     IMPLEMENTS <see cref="IDamageable" />, which is what makes anything holding this
    ///     component actually damageable. It previously exposed only <c>IsDestroyed</c> while
    ///     the interface requires <c>IsDead</c>, so <c>DamageSystem.ApplyDamage</c> - which
    ///     takes <see cref="IDamageable" /> and nothing else - could never route to it, and
    ///     the <c>TakeDamage</c> below had no reachable caller outside the save system.
    ///     <para>
    ///         The bridge is free for projectiles rather than needing a new hit path:
    ///         <c>Projectile.ResolveDamageable</c> already calls
    ///         <c>GetComponentInParent&lt;IDamageable&gt;()</c> on whatever it spherecasts into,
    ///         so any collider carrying this becomes a valid target with no further wiring.
    ///         MELEE IS NOT COVERED - melee never casts, it picks from pre-built
    ///         <c>UnitHealth</c> lists, so a static structure is never a candidate.
    ///     </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class StructureHealth : MonoBehaviour, IDamageable
    {
        [SerializeField] [Min(1f)] private float maxHealth = 100f;
        [SerializeField] private bool initializeOnAwake = true;
        [SerializeField] private bool destroyGameObjectOnDeath = true;
        [SerializeField] private UnityEvent onDestroyed;

        // ReSharper disable once UnusedMember.Global
        public float MaxHealth => maxHealth;
        public float CurrentHealth { get; private set; }
        public bool IsDestroyed { get; private set; }

        /// <summary>
        ///     <see cref="IDamageable" /> spelling of <see cref="IsDestroyed" />. One flag,
        ///     two names - renaming the existing member would break every serialized
        ///     reference to it.
        /// </summary>
        public bool IsDead => IsDestroyed;

        private void Awake()
        {
            if (initializeOnAwake) ResetHealthToMax();
        }

        public event Action<float, GameObject> Damaged;
        public event Action Destroyed;

        public void ResetHealthToMax()
        {
            CurrentHealth = maxHealth;
            IsDestroyed = false;
        }

        /// <summary>
        ///     Clears <paramref name="buffer" /> and fills it with the health of player-built structures
        ///     within <paramref name="radius" /> of <paramref name="origin" /> (full 3D sqr magnitude).
        ///     Only objects carrying the <see cref="PlayerStructure" /> marker are considered — streamed
        ///     world content is never a target. Mirrors <see cref="DoorHealth.FindNearbyDoors" /> and
        ///     allocates nothing.
        /// </summary>
        public static int FindNearbyStructures(Vector3 origin, float radius, List<StructureHealth> buffer)
        {
            return PlayerStructureRegistry.FindNearbyHealth(origin, radius, buffer);
        }

        // ReSharper disable once UnusedMember.Global
        public void SetMaxHealth(float value, bool refillCurrentHealth)
        {
            maxHealth = Mathf.Max(1f, value);

            if (refillCurrentHealth || CurrentHealth > maxHealth) CurrentHealth = maxHealth;

            if (CurrentHealth > 0f) IsDestroyed = false;
        }

        // ReSharper disable once UnusedMember.Global
        public void SetDestroyGameObjectOnDeath(bool shouldDestroy)
        {
            destroyGameObjectOnDeath = shouldDestroy;
        }

        public void TakeDamage(float amount, GameObject source = null)
        {
            if (IsDestroyed || amount <= 0f) return;

            CurrentHealth = Mathf.Max(0f, CurrentHealth - amount);
            Damaged?.Invoke(amount, source);

            if (CurrentHealth <= 0f) Die();
        }

        public void Heal(float amount)
        {
            if (IsDestroyed || amount <= 0f) return;

            CurrentHealth = Mathf.Min(maxHealth, CurrentHealth + amount);
        }

        public void Die()
        {
            if (IsDestroyed) return;

            IsDestroyed = true;
            CurrentHealth = 0f;
            Destroyed?.Invoke();
            onDestroyed?.Invoke();

            if (destroyGameObjectOnDeath) Destroy(gameObject);
        }
    }
}