#region

using System;
using System.Reflection;
using UnityEngine;

#endregion

namespace Zombera.Environment
{
    internal sealed class DayNightEnviroBridge
    {
        private static Type _cachedEnviroManagerType;
        private static bool _attemptedEnviroTypeResolve;

        private Component _detectedManager;
        private object _boundTimeModule;
        private Action<int, int, int, int, int, int> _setDateTime;
        private Action<float> _setTimeOfDay;

        /// <summary>Instance id of the last detected Enviro manager, or 0 when none.</summary>
        public int ManagerInstanceId { get; private set; }

        /// <summary>
        ///     Probes for a live Enviro manager and reports whether the instance changed since the last probe
        ///     (including a destroy/recreate). Nothing is latched: a transient null is simply "not detected".
        /// </summary>
        public bool DetectEnviro(out bool managerChanged)
        {
            managerChanged = false;
            var enviroManagerType = ResolveEnviroManagerType();
            if (enviroManagerType == null) return ClearDetection(ref managerChanged);

            var manager = GetEnviroManager(enviroManagerType);
            if (manager == null || !manager.isActiveAndEnabled) return ClearDetection(ref managerChanged);

            var configuration = GetMemberValue(enviroManagerType, manager, "configuration") as UnityEngine.Object;
            if (configuration == null) return ClearDetection(ref managerChanged);

            managerChanged = !ReferenceEquals(manager, _detectedManager);
            _detectedManager = manager;
            ManagerInstanceId = manager.GetInstanceID();
            return true;
        }

        private static Behaviour GetEnviroManager(Type enviroManagerType)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

            // Enviro 3.3.2 declares `instance` as a STATIC PROPERTY over the private `_instance` field.
            // Asking only for the field returned null forever, so detection never fired and Enviro kept
            // running its own simulate clock while ours advanced beside it. Resolve the property (which
            // also scene-searches) first, then keep the field path for other Enviro versions.
            var instanceProperty = enviroManagerType.GetProperty("instance", flags);
            if (instanceProperty != null)
            {
                try
                {
                    return instanceProperty.GetValue(null) as Behaviour;
                }
                catch
                {
                    // Fall through to the field lookup.
                }
            }

            var instanceField = enviroManagerType.GetField("instance", flags);
            return instanceField?.GetValue(null) as Behaviour;
        }

        private bool ClearDetection(ref bool managerChanged)
        {
            managerChanged = _detectedManager != null;
            _detectedManager = null;
            ManagerInstanceId = 0;
            return false;
        }

        public bool SyncTime(float currentHour, int dayNumber, bool forceImmediateUpdate, DayNightCalendarDate baseDate)
        {
            if (!TryGetEnviroTimeModule(out var timeModule)) return false;

            var settings = GetMemberValue(timeModule, "Settings");
            if (settings == null) return false;

            // Enviro only updates sky/lighting if these toggles are enabled.
            TryEnableEnviroSkyAndLightingUpdates();

            // Enviro is a renderer, never a clock: disable its simulation on EVERY push (a reconfigured or
            // recreated manager comes back with simulate = true).
            SetMemberValue(settings, "simulate", false);

            if (!TryBindTimeModule(timeModule)) return false;

            var date = DayNightEnviroDateLogic.ComputeDate(baseDate, dayNumber);
            if (!TryPushTime(currentHour, date)) return false;

            // EnviroManager.Update already runs UpdateModules on a normal frame; a forced jump must not wait a
            // frame, and must still run it exactly once.
            if (forceImmediateUpdate && TryGetEnviroManager(out var manager))
                InvokeMethod(manager, "UpdateModules");

            return true;
        }

        /// <summary>
        ///     Binds typed delegates once per Enviro Time module so the per-frame push does not box its arguments
        ///     through reflection. Rebuilt only when the module instance changes.
        /// </summary>
        private bool TryBindTimeModule(object timeModule)
        {
            if (timeModule == null) return false;
            if (ReferenceEquals(_boundTimeModule, timeModule) && (_setDateTime != null || _setTimeOfDay != null))
                return true;

            _boundTimeModule = timeModule;
            _setDateTime = TryCreateDelegate<Action<int, int, int, int, int, int>>(timeModule, "SetDateTime",
                typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int));
            _setTimeOfDay = TryCreateDelegate<Action<float>>(timeModule, "SetTimeOfDay", typeof(float));
            return _setDateTime != null || _setTimeOfDay != null;
        }

        private static T TryCreateDelegate<T>(object target, string methodName, params Type[] parameterTypes)
            where T : Delegate
        {
            var method = target.GetType().GetMethod(methodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, parameterTypes, null);
            if (method == null || method.ReturnType != typeof(void)) return null;

            try
            {
                return (T)Delegate.CreateDelegate(typeof(T), target, method);
            }
            catch
            {
                return null;
            }
        }

        private bool TryPushTime(float currentHour, DayNightCalendarDate date)
        {
            if (_setDateTime != null)
            {
                SplitHour(currentHour, out var hour, out var minute, out var second);
                _setDateTime(second, minute, hour, date.Day, date.Month, date.Year);
                return true;
            }

            if (_setTimeOfDay == null) return false;

            _setTimeOfDay(Mathf.Repeat(currentHour, 24f));
            return true;
        }

        public bool TryReadEnviroTime(out float timeOfDay)
        {
            timeOfDay = 0f;
            if (!TryGetEnviroTimeModule(out var timeModule)) return false;

            if (TryInvokeMethodWithResult(timeModule, "GetTimeOfDay", out var directResult) &&
                TryConvertToFloat(directResult, out var directTod))
            {
                timeOfDay = Mathf.Repeat(directTod, 24f);
                return true;
            }

            var settings = GetMemberValue(timeModule, "Settings");
            if (settings == null) return false;

            var todObj = GetMemberValue(settings, "timeOfDay");
            if (todObj is not float tod) return false;

            timeOfDay = Mathf.Repeat(tod, 24f);
            return true;
        }

        private static void SplitHour(float hourFloat, out int hour, out int minute, out int second)
        {
            var wrapped = Mathf.Repeat(hourFloat, 24f);
            hour = Mathf.FloorToInt(wrapped);
            var fractionalMinutes = (wrapped - hour) * 60f;
            minute = Mathf.FloorToInt(fractionalMinutes);
            second = Mathf.FloorToInt((fractionalMinutes - minute) * 60f);
        }

        private static void TryEnableEnviroSkyAndLightingUpdates()
        {
            var enviroManagerType = ResolveEnviroManagerType();
            if (enviroManagerType == null) return;

            var manager = GetEnviroManager(enviroManagerType);
            if (manager == null) return;

            SetMemberValue(manager, "updateSkyAndLighting", true);
            SetMemberValue(manager, "updateSkyAndLightingHDRP", true);
        }

        private static bool TryConvertToFloat(object value, out float result)
        {
            result = 0f;
            if (value == null) return false;

            if (value is float f)
            {
                result = f;
                return true;
            }

            if (value is int i)
            {
                result = i;
                return true;
            }

            if (value is double d)
            {
                result = (float)d;
                return true;
            }

            try
            {
                result = Convert.ToSingle(value);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetEnviroManager(out object manager)
        {
            manager = null;
            var enviroManagerType = ResolveEnviroManagerType();
            if (enviroManagerType == null) return false;

            manager = GetEnviroManager(enviroManagerType);
            return manager != null;
        }

        private static bool TryGetEnviroTimeModule(out object timeModule)
        {
            timeModule = null;
            var enviroManagerType = ResolveEnviroManagerType();
            if (enviroManagerType == null) return false;

            var manager = GetEnviroManager(enviroManagerType);
            if (manager == null || !manager.isActiveAndEnabled) return false;

            var configuration = GetMemberValue(enviroManagerType, manager, "configuration") as UnityEngine.Object;
            if (configuration == null) return false;

            timeModule = GetMemberValue(enviroManagerType, manager, "Time");
            return timeModule != null;
        }

        private static Type ResolveEnviroManagerType()
        {
            if (_cachedEnviroManagerType != null) return _cachedEnviroManagerType;
            if (_attemptedEnviroTypeResolve) return null;

            _attemptedEnviroTypeResolve = true;
            _cachedEnviroManagerType = FindType("Enviro.EnviroManager");
            return _cachedEnviroManagerType;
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

        private static object GetMemberValue(Type type, object instance, string memberName)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var field = type.GetField(memberName, flags);
            if (field != null) return field.GetValue(instance);

            var property = type.GetProperty(memberName, flags);
            return property != null ? property.GetValue(instance) : null;
        }

        private static object GetMemberValue(object instance, string memberName)
        {
            return instance == null ? null : GetMemberValue(instance.GetType(), instance, memberName);
        }

        private static void SetMemberValue(object instance, string memberName, object value)
        {
            if (instance == null) return;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var type = instance.GetType();

            var field = type.GetField(memberName, flags);
            if (field != null)
            {
                field.SetValue(instance, value);
                return;
            }

            var property = type.GetProperty(memberName, flags);
            if (property != null && property.CanWrite)
                property.SetValue(instance, value);
        }

        private static void InvokeMethod(object instance, string methodName, params object[] args)
        {
            if (instance == null) return;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var methods = instance.GetType().GetMethods(flags);

            for (var i = 0; i < methods.Length; i++)
            {
                var method = methods[i];
                if (method.Name != methodName) continue;

                var parameters = method.GetParameters();
                if (!AreParametersCompatible(parameters, args)) continue;

                method.Invoke(instance, args);
                return;
            }
        }

        private static bool TryInvokeMethodWithResult(object instance, string methodName, out object result,
            params object[] args)
        {
            result = null;
            if (instance == null) return false;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var methods = instance.GetType().GetMethods(flags);
            for (var i = 0; i < methods.Length; i++)
            {
                var method = methods[i];
                if (method.Name != methodName) continue;

                var parameters = method.GetParameters();
                if (!AreParametersCompatible(parameters, args)) continue;

                result = method.Invoke(instance, args);
                return true;
            }

            return false;
        }

        private static bool AreParametersCompatible(ParameterInfo[] parameters, object[] args)
        {
            if (parameters.Length != args.Length) return false;

            for (var p = 0; p < parameters.Length; p++)
            {
                var arg = args[p];
                if (arg == null) continue;

                if (!parameters[p].ParameterType.IsInstanceOfType(arg))
                    return false;
            }

            return true;
        }
    }
}
