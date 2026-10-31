using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Logic.StatsDamage
{
    internal static class UnitFactory
    {
        /// <summary>Stats alone: the health-scaling hooks stay inert because no UnitHealth is attached.</summary>
        public static UnitStats NewStats() => new GameObject("unit").AddComponent<UnitStats>();

        /// <summary>
        ///     Stats first, health second, then both Awakes re-run. UnitStats.Awake has to resolve the
        ///     health component and cache the base pool; UnitHealth.Awake has to cache the stats it
        ///     applies Toughness through.
        /// </summary>
        public static UnitStats NewStatsWithHealth(out UnitHealth health)
        {
            var go = new GameObject("unit");
            var stats = go.AddComponent<UnitStats>();
            health = go.AddComponent<UnitHealth>();
            RerunAwake(stats);
            RerunAwake(health);
            return stats;
        }

        internal static void RerunAwake(Component component)
        {
            var awake = component.GetType().GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            awake?.Invoke(component, null);
        }

        /// <summary>Writes a serialized field, standing in for an out-of-range authored prefab value.</summary>
        public static void SetSerializedField(object component, string fieldName, object value)
        {
            var field = component.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, fieldName);
            field.SetValue(component, value);
        }

        public static UnitHealth NewHealth() => new GameObject("target").AddComponent<UnitHealth>();

        public static GameObject NewSource() => new GameObject("source");
    }

    /// <summary>Records application so a guard can be proven without depending on UnitHealth state.</summary>
    internal sealed class RecordingDamageable : IDamageable
    {
        public bool IsDead { get; set; }

        public int Hits { get; private set; }
        public float LastAmount { get; private set; }
        public GameObject LastSource { get; private set; }

        public void TakeDamage(float amount, GameObject source = null)
        {
            Hits++;
            LastAmount = amount;
            LastSource = source;
        }

        public void Heal(float amount)
        {
        }

        public void Die() => IsDead = true;
    }

    internal static class Approx
    {
        public const float Tolerance = 0.0005f;

        public static void Equal(float expected, float actual, string because = null)
        {
            Assert.That(actual, Is.EqualTo(expected).Within(Tolerance), because);
        }
    }
}
