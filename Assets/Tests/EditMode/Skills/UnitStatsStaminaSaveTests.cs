using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Tests.Skills
{
    /// <summary>
    ///     Save/load coverage for the stamina pool: <c>baseMaxStamina</c> is the chosen pool, and
    ///     current stamina must not be allowed to overwrite it on load.
    /// </summary>
    /// <remarks>
    ///     <c>SetStamina</c> means "choose the pool" and sets both fields, so restoring a save through
    ///     it rewrites the pool from whatever current stamina happened to be. Two shapes of that bug
    ///     are pinned here:
    ///     <list type="bullet">
    ///         <item>A unit saved tired at 30 of 100 loads with a pool of 30.</item>
    ///         <item>
    ///             A unit saved full with an Endurance multiplier above 1 loads with the multiplied
    ///             maximum as its new base, so the pool grows on every save/load cycle.
    ///         </item>
    ///     </list>
    ///     <para>
    ///         The old save format has no <c>staminaPool</c> key and reads 0. A zero there cannot be
    ///         told from a missing key, so old saves keep the unit's own pool and restore current
    ///         stamina only; a new save carries the pool even when current stamina is exactly 0.
    ///     </para>
    ///     <para>
    ///         As in <see cref="UnitStatsSaveTests" />, the private save mapping is reached through
    ///         reflection rather than widening the production API, because the mapping is under test.
    ///     </para>
    /// </remarks>
    [TestFixture]
    public sealed class UnitStatsStaminaSaveTests
    {
        private const string BuildMethodName = "BuildUnitStatsSaveData";
        private const string ApplyMethodName = "ApplyUnitStatsSaveData";

        private const float DefaultPool = 100f;

        private readonly List<GameObject> _spawned = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null)
                    UnityEngine.Object.DestroyImmediate(_spawned[i]);

            _spawned.Clear();
        }

        [Test]
        public void SavedTiredAtThirtyOfOneHundred_LoadsCurrentWithoutShrinkingThePool()
        {
            var source = NewStats();
            source.DrainStamina(70f);
            Assert.AreEqual(30f, source.Stamina, 0.001f, "The source unit must be saved tired.");

            var expectedMax = source.MaxStamina;
            var loaded = LoadFrom(source);

            Assert.AreEqual(30f, loaded.Stamina, 0.001f, "Current stamina must load as saved.");
            Assert.AreEqual(expectedMax, loaded.MaxStamina, 0.001f,
                "Loading a tired unit must not shrink its stamina pool.");
            Assert.AreEqual(DefaultPool, loaded.BaseMaxStamina, 0.001f);
        }

        [Test]
        public void SavedFullWithEnduranceBonus_KeepsTheSameMaxStaminaAcrossFiveLoads()
        {
            var source = NewStats();
            source.SetStatProgress(UnitStatKey.Endurance, 60, 0f);
            source.RegenStamina(1000f);

            Assert.Greater(source.GetEnduranceStaminaMultiplier(), 1f,
                "This test needs an Endurance multiplier above 1 to expose the growing pool.");
            Assert.AreEqual(source.MaxStamina, source.Stamina, 0.001f, "The source unit must be saved full.");

            var expectedMax = source.MaxStamina;
            var current = source;
            for (var load = 1; load <= 5; load++)
            {
                current = LoadFrom(current);
                Assert.AreEqual(expectedMax, current.MaxStamina, 0.001f,
                    $"MaxStamina changed on load #{load} of the chain.");
                Assert.AreEqual(expectedMax, current.Stamina, 0.001f,
                    $"Current stamina changed on load #{load} of the full chain.");
            }
        }

        [Test]
        public void ChosenPoolOfOneForty_DrainedAndLoadedOnFreshUnit_KeepsThePool()
        {
            var source = NewStats();
            source.SetStamina(140f);
            source.DrainStamina(50f);
            Assert.AreEqual(90f, source.Stamina, 0.001f);

            var loaded = LoadFrom(source);

            Assert.AreEqual(140f, loaded.MaxStamina, 0.001f,
                "A chosen pool must survive a load even when the unit is drained.");
            Assert.AreEqual(90f, loaded.Stamina, 0.001f, "Current stamina must load as saved.");
        }

        [Test]
        public void NewSaveWithExactlyZeroStamina_LoadsZeroInsteadOfSpawnStamina()
        {
            var source = NewStats();
            source.DrainStamina(1000f);
            Assert.AreEqual(0f, source.Stamina, 0.001f);

            var loaded = LoadFrom(source);

            Assert.AreEqual(0f, loaded.Stamina, 0.001f, "A new save at exactly 0 must load 0, not spawn stamina.");
            Assert.AreEqual(DefaultPool, loaded.MaxStamina, 0.001f, "The pool must still load.");
        }

        [Test]
        public void OldFormatJsonWithStaminaAndNoPool_KeepsDefaultPoolAndLoadsCurrent()
        {
            const string oldJson = "{\"hasSkillProgressionData\":true,\"stamina\":30}";
            var data = JsonUtility.FromJson<UnitStatsSaveData>(oldJson);
            Assert.AreEqual(0f, data.staminaPool, "A missing staminaPool key must read as 0.");

            var loaded = NewStats();
            Apply(loaded, data);

            Assert.AreEqual(DefaultPool, loaded.MaxStamina, 0.001f, "An old save must keep the unit's own pool.");
            Assert.AreEqual(DefaultPool, loaded.BaseMaxStamina, 0.001f);
            Assert.AreEqual(30f, loaded.Stamina, 0.001f, "An old save must still load current stamina.");
        }

        [Test]
        public void OldFormatJsonWithoutStaminaKey_KeepsSpawnStaminaAndPool()
        {
            const string oldJson = "{\"hasSkillProgressionData\":true}";
            var data = JsonUtility.FromJson<UnitStatsSaveData>(oldJson);

            var loaded = NewStats();
            Apply(loaded, data);

            Assert.AreEqual(DefaultPool, loaded.Stamina, 0.001f,
                "An old save with no stamina key must keep the unit's spawn stamina.");
            Assert.AreEqual(DefaultPool, loaded.MaxStamina, 0.001f,
                "An old save with no stamina key must keep the unit's spawn pool.");
        }

        [Test]
        public void OldFormatJsonWithStaminaAboveThePool_ClampsToMaxStamina()
        {
            const string oldJson = "{\"hasSkillProgressionData\":true,\"stamina\":150}";
            var data = JsonUtility.FromJson<UnitStatsSaveData>(oldJson);

            var loaded = NewStats();
            Apply(loaded, data);

            Assert.AreEqual(DefaultPool, loaded.MaxStamina, 0.001f, "An old save must keep the unit's own pool.");
            Assert.AreEqual(loaded.MaxStamina, loaded.Stamina, 0.001f,
                "Current stamina above the pool must clamp to MaxStamina.");
        }

        [Test]
        public void SetStaminaStillSetsBothThePoolAndCurrentStamina()
        {
            var stats = NewStats();

            stats.SetStamina(140f);
            Assert.AreEqual(140f, stats.BaseMaxStamina, 0.001f, "SetStamina chooses the pool.");
            Assert.AreEqual(140f, stats.Stamina, 0.001f, "SetStamina fills the pool.");
            Assert.AreEqual(140f, stats.MaxStamina, 0.001f);

            stats.DrainStamina(60f);
            stats.SetStamina(80f);
            Assert.AreEqual(80f, stats.BaseMaxStamina, 0.001f, "A second SetStamina must replace the pool.");
            Assert.AreEqual(80f, stats.Stamina, 0.001f, "A second SetStamina must fill the new pool.");
        }

        private UnitStats LoadFrom(UnitStats source)
        {
            var data = Build(source);
            var json = JsonUtility.ToJson(data);
            var loaded = NewStats();
            Apply(loaded, JsonUtility.FromJson<UnitStatsSaveData>(json));
            return loaded;
        }

        private UnitStats NewStats()
        {
            var gameObject = new GameObject("UnitStatsStaminaSaveTests");
            _spawned.Add(gameObject);
            return gameObject.AddComponent<UnitStats>();
        }

        private static UnitStatsSaveData Build(UnitStats stats)
        {
            var method = FindMappingMethod(BuildMethodName);
            return (UnitStatsSaveData)method.Invoke(null, new object[] { stats });
        }

        private static void Apply(UnitStats stats, UnitStatsSaveData data)
        {
            var method = FindMappingMethod(ApplyMethodName);
            method.Invoke(null, new object[] { stats, data });
        }

        private static MethodInfo FindMappingMethod(string name)
        {
            var method = typeof(PlayerSaveProvider).GetMethod(
                name, BindingFlags.NonPublic | BindingFlags.Static);

            Assert.IsNotNull(method,
                $"PlayerSaveProvider.{name} was not found. If the save mapping was renamed, update this test.");

            return method;
        }
    }
}
