using System;
using System.Reflection;
using UnityEngine;

namespace Zombera.Environment
{
    [DisallowMultipleComponent]
    public class EnviroWeatherCycleController : MonoBehaviour
    {
        [SerializeField] private bool disableZoneAutoWeather = true;
        [SerializeField] private bool startOnPlay = true;
        [SerializeField] private bool autoFixPurpleRain = true;
        [SerializeField] private float rainFixRescanIntervalSeconds = 8f;
        [Header("Runtime Audio Safeguards")]
        [SerializeField] private bool suppressEnviroAudioOnPlay = true;
        [SerializeField] private bool keepSuppressingEnviroAudio = true;
        [SerializeField] private float audioSuppressionRescanIntervalSeconds = 4f;
        [SerializeField] private bool logEnviroAudioSuppression = true;

        private float _nextRainFixTimer;
        private float _nextAudioSuppressionTimer;
        private bool _enviroAudioSuppressed;
        private bool _persistenceSkipLogged;
        private static Type _enviroManagerType;

        private void Start()
        {
            if (!Application.isPlaying) return;

            if (suppressEnviroAudioOnPlay)
                AttemptEnviroAudioSuppression(fromStart: true);

            if (!startOnPlay) return;

            if (!TryGetEnviroWeatherModule(out var weatherModule)) return;

            if (disableZoneAutoWeather)
                SetBoolMember(weatherModule, "globalAutoWeatherChange", false);

            if (!autoFixPurpleRain) return;

            EnviroRainFixUtility.ApplySceneRainFixes();
            _nextRainFixTimer = Mathf.Max(1f, rainFixRescanIntervalSeconds);
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            if (suppressEnviroAudioOnPlay)
                TickEnviroAudioSuppression();

            if (!startOnPlay) return;
            if (!TryGetEnviroWeatherModule(out _)) return;
            if (!autoFixPurpleRain) return;

            _nextRainFixTimer -= Time.deltaTime;
            if (_nextRainFixTimer > 0f) return;

            EnviroRainFixUtility.ApplySceneRainFixes();
            _nextRainFixTimer = Mathf.Max(1f, rainFixRescanIntervalSeconds);
        }

        private void TickEnviroAudioSuppression()
        {
            // Keep retrying while the clone has not been muted once, so a persistence skip is
            // retried next frame even with keep-alive rescans disabled.
            if (_enviroAudioSuppressed && !keepSuppressingEnviroAudio) return;

            _nextAudioSuppressionTimer -= Time.deltaTime;
            if (_nextAudioSuppressionTimer > 0f) return;

            AttemptEnviroAudioSuppression(fromStart: false);
        }

        private void AttemptEnviroAudioSuppression(bool fromStart)
        {
            var suppressed = TrySuppressEnviroAudio(out var skippedPersistent);
            _nextAudioSuppressionTimer = EnviroAudioSuppressionPolicy.ResolveNextDelaySeconds(
                skippedPersistent,
                _enviroAudioSuppressed,
                keepSuppressingEnviroAudio,
                Mathf.Max(0.5f, audioSuppressionRescanIntervalSeconds));

            if (skippedPersistent)
            {
                LogPersistenceSkipOnce();
                return;
            }

            if (!suppressed) return;

            var shouldLog = logEnviroAudioSuppression && !_enviroAudioSuppressed;
            _enviroAudioSuppressed = true;

            if (!shouldLog) return;

            Debug.Log(
                fromStart
                    ? "[EnviroWeatherCycleController] Suppressed Enviro runtime audio module for this play session."
                    : "[EnviroWeatherCycleController] Re-applied Enviro audio suppression after module refresh.",
                this);
        }

        private void LogPersistenceSkipOnce()
        {
            if (_persistenceSkipLogged || !logEnviroAudioSuppression) return;

            _persistenceSkipLogged = true;
            Debug.Log("[EnviroWeatherCycleController] Enviro audio module is a persistent asset; retrying until the runtime clone is available.", this);
        }

        private static bool TrySuppressEnviroAudio(out bool skippedPersistent)
        {
            skippedPersistent = false;

            if (!TryGetEnviroManager(out var manager)) return false;

            var audioModule = GetMemberValue(manager, "Audio");
            if (audioModule == null) return false;

            if (audioModule is UnityEngine.Object audioObject && IsPersistentAudioModule(audioObject))
            {
                skippedPersistent = true;
                return false;
            }

            return TryZeroEnviroAudioModule(audioModule, IsPersistentAudioModule);
        }

        /// <summary>
        /// Zeroes and disables an Enviro audio module, but never a persistent asset.
        /// Public so EditMode tests can drive the write path directly.
        /// </summary>
        /// <param name="audioModule">The module to mute.</param>
        /// <param name="isPersistent">Persistence predicate; players pass a constant false.</param>
        /// <returns>True when the module was written; false when it was skipped or invalid.</returns>
        public static bool TryZeroEnviroAudioModule(object audioModule, Func<UnityEngine.Object, bool> isPersistent)
        {
            if (audioModule == null || isPersistent == null) return false;
            if (!(audioModule is UnityEngine.Object audioObject)) return false;
            if (isPersistent(audioObject)) return false;

            // Enviro's audio module recreates runtime AudioSource objects; disable it and zero module volumes.
            SetBoolMember(audioModule, "active", false);
            SetFloatMember(audioModule, "ambientVolumeModifier", 0f);
            SetFloatMember(audioModule, "weatherVolumeModifier", 0f);
            SetFloatMember(audioModule, "thunderVolumeModifier", 0f);

            var settings = GetMemberValue(audioModule, "Settings");
            if (settings != null)
            {
                SetFloatMember(settings, "ambientMasterVolume", 0f);
                SetFloatMember(settings, "weatherMasterVolume", 0f);
                SetFloatMember(settings, "thunderMasterVolume", 0f);
            }

            InvokeMethod(audioModule, "Disable");
            return true;
        }

        private static bool IsPersistentAudioModule(UnityEngine.Object audioModule)
        {
#if UNITY_EDITOR
            return UnityEditor.EditorUtility.IsPersistent(audioModule);
#else
            return false;
#endif
        }

        private static bool TryGetEnviroManager(out object manager)
        {
            manager = null;

            _enviroManagerType ??= FindType("Enviro.EnviroManager");
            if (_enviroManagerType == null) return false;

            manager = GetMemberValue(_enviroManagerType, null, "instance");
            return manager != null;
        }

        private static bool TryGetEnviroWeatherModule(out object weatherModule)
        {
            weatherModule = null;

            if (!TryGetEnviroManager(out var manager)) return false;

            weatherModule = GetMemberValue(manager, "Weather");
            return weatherModule != null;
        }

        private static Type FindType(string fullName)
        {
            var type = Type.GetType(fullName);
            if (type != null) return type;

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                type = assemblies[i].GetType(fullName);
                if (type != null) return type;
            }

            return null;
        }

        private static object GetMemberValue(object instance, string memberName)
        {
            return GetMemberValue(instance.GetType(), instance, memberName);
        }

        private static object GetMemberValue(Type type, object instance, string memberName)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

            var field = type.GetField(memberName, flags);
            if (field != null) return field.GetValue(instance);

            var property = type.GetProperty(memberName, flags);
            return property != null ? property.GetValue(instance) : null;
        }

        private static void SetBoolMember(object instance, string memberName, bool value)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var type = instance.GetType();

            var field = type.GetField(memberName, flags);
            if (field != null && field.FieldType == typeof(bool))
            {
                field.SetValue(instance, value);
                return;
            }

            var property = type.GetProperty(memberName, flags);
            if (property != null && property.PropertyType == typeof(bool) && property.CanWrite)
                property.SetValue(instance, value);
        }

        private static void SetFloatMember(object instance, string memberName, float value)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var type = instance.GetType();

            var field = type.GetField(memberName, flags);
            if (field != null && field.FieldType == typeof(float))
            {
                field.SetValue(instance, value);
                return;
            }

            var property = type.GetProperty(memberName, flags);
            if (property != null && property.PropertyType == typeof(float) && property.CanWrite)
                property.SetValue(instance, value);
        }

        private static void InvokeMethod(object instance, string methodName)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var type = instance.GetType();
            var method = type.GetMethod(methodName, flags, null, Type.EmptyTypes, null);
            method?.Invoke(instance, null);
        }
    }
}
