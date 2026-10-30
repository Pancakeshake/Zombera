// EnviroAudioSuppressionTests.cs
// Pins the persistence-safe Enviro audio write and the next-frame retry that lets the runtime
// clone be muted even when the controller's Start wins the race against EnviroManager.Start.

using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.Environment;
using Zombera.World.Enviro;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class EnviroAudioSuppressionTests
    {
        private AudioModuleStandIn _module;

        [SetUp]
        public void SetUp()
        {
            _module = ScriptableObject.CreateInstance<AudioModuleStandIn>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_module != null)
                UnityEngine.Object.DestroyImmediate(_module);
        }

        [Test]
        public void RuntimeClone_IsZeroedDisabledOnce_AndReturnsTrue()
        {
            _module.active = true;
            _module.ambientVolumeModifier = 0.8f;
            _module.weatherVolumeModifier = 0.9f;
            _module.thunderVolumeModifier = 0.7f;
            _module.Settings.ambientMasterVolume = 1f;
            _module.Settings.weatherMasterVolume = 1f;
            _module.Settings.thunderMasterVolume = 1f;

            var written = EnviroWeatherCycleController.TryZeroEnviroAudioModule(_module, _ => false);

            Assert.IsTrue(written);
            Assert.IsFalse(_module.active);
            Assert.AreEqual(0f, _module.ambientVolumeModifier);
            Assert.AreEqual(0f, _module.weatherVolumeModifier);
            Assert.AreEqual(0f, _module.thunderVolumeModifier);
            Assert.AreEqual(0f, _module.Settings.ambientMasterVolume);
            Assert.AreEqual(0f, _module.Settings.weatherMasterVolume);
            Assert.AreEqual(0f, _module.Settings.thunderMasterVolume);
            Assert.AreEqual(1, _module.DisableCalls);
        }

        [Test]
        public void PersistentModule_IsLeftBitForBitAndNotDisabled()
        {
            _module.active = true;
            _module.ambientVolumeModifier = 0.1234567f;
            _module.weatherVolumeModifier = 0.7654321f;
            _module.thunderVolumeModifier = 0.3333333f;
            _module.Settings.ambientMasterVolume = 0.1111111f;
            _module.Settings.weatherMasterVolume = 0.2222222f;
            _module.Settings.thunderMasterVolume = 0.4444444f;

            var written = EnviroWeatherCycleController.TryZeroEnviroAudioModule(_module, _ => true);

            Assert.IsFalse(written);
            Assert.IsTrue(_module.active);
            AssertBitsEqual(0.1234567f, _module.ambientVolumeModifier, "ambientVolumeModifier");
            AssertBitsEqual(0.7654321f, _module.weatherVolumeModifier, "weatherVolumeModifier");
            AssertBitsEqual(0.3333333f, _module.thunderVolumeModifier, "thunderVolumeModifier");
            AssertBitsEqual(0.1111111f, _module.Settings.ambientMasterVolume, "ambientMasterVolume");
            AssertBitsEqual(0.2222222f, _module.Settings.weatherMasterVolume, "weatherMasterVolume");
            AssertBitsEqual(0.4444444f, _module.Settings.thunderMasterVolume, "thunderMasterVolume");
            Assert.AreEqual(0, _module.DisableCalls);
        }

        [Test]
        public void RealPredicate_CreatedInstanceIsRuntime_ConfigAssetIsPersistent()
        {
            var runtime = ScriptableObject.CreateInstance<AudioModuleStandIn>();
            try
            {
                Assert.IsFalse(EditorUtility.IsPersistent(runtime));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(runtime);
            }

            var configuration = AssetDatabase.LoadMainAssetAtPath(EnviroFogLightPurge.DefaultConfigPath);
            if (configuration == null)
                Assert.Ignore("Gitignored Enviro configuration is absent: " + EnviroFogLightPurge.DefaultConfigPath);

            Assert.IsTrue(EditorUtility.IsPersistent(configuration));
        }

        [Test]
        public void RetryDecision_PersistenceSkip_RetriesNextFrameEvenWhenKeepAliveDisabled()
        {
            var delay = EnviroAudioSuppressionPolicy.ResolveNextDelaySeconds(
                skippedPersistent: true,
                alreadySuppressed: false,
                keepSuppressing: false,
                rescanIntervalSeconds: 4f);

            Assert.AreEqual(0f, delay);
        }

        [Test]
        public void RetryDecision_AlreadyMuted_UsesRescanInterval()
        {
            var delay = EnviroAudioSuppressionPolicy.ResolveNextDelaySeconds(
                skippedPersistent: false,
                alreadySuppressed: true,
                keepSuppressing: true,
                rescanIntervalSeconds: 4f);

            Assert.AreEqual(4f, delay);
        }

        [Test]
        public void RetryDecision_MissingManager_UsesRescanInterval()
        {
            var delay = EnviroAudioSuppressionPolicy.ResolveNextDelaySeconds(
                skippedPersistent: false,
                alreadySuppressed: false,
                keepSuppressing: false,
                rescanIntervalSeconds: 4f);

            Assert.AreEqual(4f, delay);
        }

        private static void AssertBitsEqual(float expected, float actual, string label)
        {
            var expectedBits = BitConverter.ToInt32(BitConverter.GetBytes(expected), 0);
            var actualBits = BitConverter.ToInt32(BitConverter.GetBytes(actual), 0);
            Assert.AreEqual(expectedBits, actualBits, label + " changed");
        }
    }

    [Serializable]
    internal sealed class AudioModuleStandIn : ScriptableObject
    {
        public bool active = true;
        public float ambientVolumeModifier = 1f;
        public float weatherVolumeModifier = 1f;
        public float thunderVolumeModifier = 1f;
        public SettingsStandIn Settings = new();
        public int DisableCalls;

        public void Disable()
        {
            DisableCalls++;
        }
    }

    [Serializable]
    internal sealed class SettingsStandIn
    {
        public float ambientMasterVolume = 1f;
        public float weatherMasterVolume = 1f;
        public float thunderMasterVolume = 1f;
    }
}
