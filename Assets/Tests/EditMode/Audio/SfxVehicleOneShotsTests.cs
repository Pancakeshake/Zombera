// Scope: EditMode coverage for the player-vehicle one-shot request events.

using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Zombera.Audio.Tests
{
    public sealed class SfxVehicleOneShotsTests
    {
        private int _hornCalls;
        private Vector3 _hornPosition;
        private int _crashCalls;
        private Vector3 _crashPosition;
        private float _crashIntensity;

        [SetUp]
        public void SetUp()
        {
            ResetEvents();
            _hornCalls = 0;
            _crashCalls = 0;
            _hornPosition = default;
            _crashPosition = default;
            _crashIntensity = float.NaN;
        }

        [TearDown]
        public void TearDown()
        {
            ResetEvents();
        }

        [Test]
        public void PlayHorn_RaisesHornRequestedWithThePosition()
        {
            var expected = new Vector3(1f, 2f, 3f);
            SfxVehicleOneShots.HornRequested += OnHorn;
            try
            {
                SfxVehicleOneShots.PlayHorn(expected);
            }
            finally
            {
                SfxVehicleOneShots.HornRequested -= OnHorn;
            }

            Assert.That(_hornCalls, Is.EqualTo(1));
            Assert.That(_hornPosition, Is.EqualTo(expected));
            Assert.That(_crashCalls, Is.Zero, "horn must not raise a crash");
        }

        [Test]
        public void PlayCrash_RaisesCrashRequestedWithThePositionAndIntensity()
        {
            var expected = new Vector3(-4f, 0.5f, 9f);
            SfxVehicleOneShots.CrashRequested += OnCrash;
            try
            {
                SfxVehicleOneShots.PlayCrash(expected, 0.6f);
            }
            finally
            {
                SfxVehicleOneShots.CrashRequested -= OnCrash;
            }

            Assert.That(_crashCalls, Is.EqualTo(1));
            Assert.That(_crashPosition, Is.EqualTo(expected));
            Assert.That(_crashIntensity, Is.EqualTo(0.6f).Within(1e-6f));
            Assert.That(_hornCalls, Is.Zero, "crash must not raise a horn");
        }

        [TestCase(-1f, 0f)]
        [TestCase(0f, 0f)]
        [TestCase(0.35f, 0.35f)]
        [TestCase(1f, 1f)]
        [TestCase(2f, 1f)]
        public void PlayCrash_ClampsIntensityToZeroOne(float input, float expected)
        {
            SfxVehicleOneShots.CrashRequested += OnCrash;
            try
            {
                SfxVehicleOneShots.PlayCrash(Vector3.zero, input);
            }
            finally
            {
                SfxVehicleOneShots.CrashRequested -= OnCrash;
            }

            Assert.That(_crashIntensity, Is.EqualTo(expected).Within(1e-6f));
        }

        [Test]
        public void NoSubscriber_DoesNotThrow()
        {
            Assert.DoesNotThrow(PlayBothRequests);
        }

        [Test]
        public void Reset_DetachesEverySubscriber()
        {
            SfxVehicleOneShots.HornRequested += OnHorn;
            SfxVehicleOneShots.CrashRequested += OnCrash;

            ResetEvents();
            SfxVehicleOneShots.PlayHorn(Vector3.one);
            SfxVehicleOneShots.PlayCrash(Vector3.one, 1f);

            Assert.That(_hornCalls, Is.Zero);
            Assert.That(_crashCalls, Is.Zero);
        }

        private static void PlayBothRequests()
        {
            SfxVehicleOneShots.PlayHorn(Vector3.zero);
            SfxVehicleOneShots.PlayCrash(Vector3.zero, 1f);
        }

        private void OnHorn(Vector3 position)
        {
            _hornCalls++;
            _hornPosition = position;
        }

        private void OnCrash(Vector3 position, float intensity01)
        {
            _crashCalls++;
            _crashPosition = position;
            _crashIntensity = intensity01;
        }

        private static void ResetEvents()
        {
            var method = typeof(SfxVehicleOneShots).GetMethod("Reset",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "SfxVehicleOneShots.Reset");
            method.Invoke(null, null);
        }
    }
}
