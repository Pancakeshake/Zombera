// Shared fixtures and bit-exact comparison helpers for the raid/siege tests.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    internal static class RaidsTestSupport
    {
        public const float Epsilon = 1e-5f;

        /// <summary>An input that passes every gate, with a day hour and plenty of turned.</summary>
        public static RaidInputs EligibleInputs()
        {
            return new RaidInputs
            {
                Heat = 0f,
                BaseValue = 0f,
                ZombiesNear = 0f,
                IsRural = false,
                NearestSettlementDistanceMetres = 0f,
                NearestSettlementTurned = 40,
                Hour = 12f,
                OutbreakActive = true,
                GameHour = 100f,
                CooldownUntilGameHour = 0f,
                HasStructures = true
            };
        }

        /// <summary>Tuning whose heat term is exactly 1 for any positive heat (exp underflows).</summary>
        public static RaidTuning ForceHitTuning()
        {
            var tuning = RaidTuning.CreateDefault();
            tuning.KHeat = 1f;
            tuning.KValue = 0f;
            tuning.KNight = 0f;
            tuning.SizeHeat = 0f;
            tuning.SizeValue = 0f;
            tuning.SizeNight = 0f;
            tuning.HeatRef = 1f;
            return tuning;
        }

        public static void AssertOutcomeBitsEqual(in SiegeOutcome expected, in SiegeOutcome actual)
        {
            Assert.That(actual.Steps, Is.EqualTo(expected.Steps), "Steps");
            Assert.That(Bits(actual.DamageDealt), Is.EqualTo(Bits(expected.DamageDealt)), "DamageDealt");
            Assert.That(actual.RaidersKilled, Is.EqualTo(expected.RaidersKilled), "RaidersKilled");
            Assert.That(actual.RaidersRemaining, Is.EqualTo(expected.RaidersRemaining), "RaidersRemaining");
            Assert.That(actual.Arrived, Is.EqualTo(expected.Arrived), "Arrived");
            Assert.That(actual.Breached, Is.EqualTo(expected.Breached), "Breached");
            Assert.That(actual.StructuresBroken, Is.EqualTo(expected.StructuresBroken), "StructuresBroken");
            Assert.That(actual.StructureCount, Is.EqualTo(expected.StructureCount), "StructureCount");

            for (var i = 0; i < expected.StructureCount; i++)
            {
                Assert.That(
                    Bits(actual.DamageByStructure[i]),
                    Is.EqualTo(Bits(expected.DamageByStructure[i])),
                    "DamageByStructure[" + i + "]");
            }
        }

        public static int Bits(float value)
        {
            return BitConverter.SingleToInt32Bits(value);
        }

        public static SiegeInputs SiegeAtWall(params RaidPerimeterStructure[] structures)
        {
            return new SiegeInputs
            {
                ArrivalDistanceMetres = 0f,
                SpeedMetresPerHour = 40f,
                DamagePerRaiderHour = 5f,
                TrapKillsPerHour = 0f,
                TowerKillsPerHour = 0f,
                ApproachAngleDegrees = 0f,
                Structures = structures,
                StructureCount = structures.Length
            };
        }
    }
}
