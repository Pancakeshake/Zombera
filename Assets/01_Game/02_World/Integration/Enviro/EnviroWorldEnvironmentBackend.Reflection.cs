// EnviroWorldEnvironmentBackend.Reflection.cs
// Cached reflection + manager lookup. Nothing in this file resolves metadata or scans the
// scene on a per-frame path: Enviro's members are cached once per Type, and the manager is
// cached until the cached UnityEngine.Object is destroyed.

using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using UnityEngine;

namespace Zombera.World.Enviro
{
    public sealed partial class EnviroWorldEnvironmentBackend
    {
        private const BindingFlags StaticAny =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        private static Type _cachedEnviroManagerType;
        private static bool _enviroManagerTypeResolved;
        private static PropertyInfo _enviroManagerInstanceProperty;
        private static bool _enviroManagerInstancePropertyResolved;
        private static Component _cachedEnviroManager;
        private static bool _managerResolvedOnce;
        private static float _nextManagerLookupTime;

        /// <summary>Unity's overloaded null check on an object-typed reference (destroyed UI objects).</summary>
        private static bool IsAliveObject(object value) =>
            value is UnityEngine.Object unity ? unity != null : value != null;

        private static object GetMemberValue(object target, string name) =>
            EnviroMemberCache.Get(target, name);

        private static void TrySetMember(object target, string name, object value) =>
            EnviroMemberCache.Set(target, name, value);

        private static bool TryInvoke(object target, string methodName, params object[] args) =>
            EnviroMemberCache.TryInvoke(target, methodName, args);

        private static Type ResolveEnviroManagerType()
        {
            if (_enviroManagerTypeResolved)
                return _cachedEnviroManagerType;

            _cachedEnviroManagerType = FindType("Enviro.EnviroManager") ??
                                       FindType("EnviroManager") ??
                                       FindType("Enviro3.EnviroManager");
            _enviroManagerTypeResolved = true;
            return _cachedEnviroManagerType;
        }

        private static PropertyInfo ResolveEnviroManagerInstanceProperty()
        {
            if (_enviroManagerInstancePropertyResolved)
                return _enviroManagerInstanceProperty;

            var type = ResolveEnviroManagerType();
            _enviroManagerInstanceProperty = type?.GetProperty("instance", StaticAny);
            _enviroManagerInstancePropertyResolved = true;
            return _enviroManagerInstanceProperty;
        }

        /// <summary>Per-tick lookup: cached manager only, never a scene scan.</summary>
        private static bool TryGetEnviroManager(out Component manager) =>
            TryGetEnviroManager(out manager, allowSceneScan: false);

        /// <summary>
        /// Resolves Enviro's static <c>instance</c> PROPERTY once, caches the result, and only
        /// re-reads it when the cached object compares equal to null (destroyed). A scene scan is
        /// allowed only for provisioning callers, never for the Update/fog path.
        /// </summary>
        private static bool TryGetEnviroManager(out Component manager, bool allowSceneScan)
        {
            using var scope = ManagerLookupMarker.Auto();

            manager = _cachedEnviroManager;
            if (manager != null)
                return true;

            if (!allowSceneScan && !_managerResolvedOnce)
            {
                // No manager has ever been resolved: a miss is retried at most once a second so
                // Enviro's property cannot turn into a FindAnyObjectByType scan every frame.
                var now = Time.unscaledTime;
                if (now < _nextManagerLookupTime)
                {
                    manager = null;
                    return false;
                }

                _nextManagerLookupTime = now + 1f;
            }

            manager = ReadEnviroManagerProperty();
            if (!IsSceneObject(manager) && allowSceneScan)
                manager = FindSceneInstance(ResolveEnviroManagerType());

            if (!IsSceneObject(manager))
            {
                manager = null;
                // A destroyed/absent manager falls back to the throttled miss path above instead
                // of re-reading Enviro's property (and its internal search) every fog tick.
                _managerResolvedOnce = false;
                return false;
            }

            _cachedEnviroManager = manager;
            _managerResolvedOnce = true;
            return true;
        }

        private static Component ReadEnviroManagerProperty()
        {
            var property = ResolveEnviroManagerInstanceProperty();
            if (property == null)
                return null;

            try
            {
                return property.GetValue(null) as Component;
            }
            catch
            {
                return null;
            }
        }

        private static Component FindSceneInstance(Type type)
        {
            if (type == null)
                return null;

            var all = Resources.FindObjectsOfTypeAll(type);
            for (var i = 0; i < all.Length; i++)
            {
                if (all[i] is Component candidate && IsSceneObject(candidate))
                    return candidate;
            }

            return null;
        }

        private static bool IsSceneObject(Component candidate)
        {
            if (candidate == null)
                return false;
            var go = candidate.gameObject;
            if (go == null)
                return false;
            if (!go.scene.IsValid() || !go.scene.isLoaded)
                return false;
#if UNITY_EDITOR
            if (UnityEditor.EditorUtility.IsPersistent(candidate))
                return false;
#endif
            return true;
        }

        private static Type FindType(string name)
        {
            var direct = Type.GetType(name);
            if (direct != null)
                return direct;

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                try
                {
                    var type = assemblies[i].GetType(name);
                    if (type != null)
                        return type;
                }
                catch (ReflectionTypeLoadException)
                {
                }
            }

            return null;
        }

        /// <summary>
        /// Drops the cached manager so a teardown or a Destroyed manager is re-resolved. The
        /// per-Type reflection caches stay warm.
        /// </summary>
        private static void ForgetEnviroManager(Component manager)
        {
            if (!ReferenceEquals(_cachedEnviroManager, manager))
                return;
            _cachedEnviroManager = null;
            _managerResolvedOnce = false;
            _nextManagerLookupTime = 0f;
        }
    }

    /// <summary>
    /// One reflection lookup per (Type, member) and per (Type, method, arity). The per-tick path
    /// only pays a dictionary lookup; no GetField/GetProperty/GetMethods by string.
    /// </summary>
    internal static class EnviroMemberCache
    {
        private const BindingFlags InstanceAny =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly Dictionary<Type, Dictionary<string, MemberInfo>> Members = new();
        private static readonly Dictionary<Type, Dictionary<(string Name, int Arity), MethodInfo[]>> Methods = new();
        private static readonly Dictionary<(Type Type, string Name), Func<object, bool>> BoolGetters = new();
        private static readonly Dictionary<(Type Type, string Name), Func<object, float>> FloatGetters = new();
        private static readonly Dictionary<(Type Type, string Name), Action<object, float>> FloatSetters = new();

        public static FieldInfo FindField(Type type, string name) =>
            type == null ? null : Find(type, name) as FieldInfo;

        public static object Get(object target, string name)
        {
            if (target == null)
                return null;

            var member = Find(target.GetType(), name);
            if (member is PropertyInfo property)
            {
                try { return property.CanRead ? property.GetValue(target) : null; }
                catch { return null; }
            }

            if (member is FieldInfo field)
            {
                try { return field.GetValue(target); }
                catch { return null; }
            }

            return null;
        }

        public static bool Set(object target, string name, object value)
        {
            if (target == null || value == null)
                return false;

            var member = Find(target.GetType(), name);
            if (member is PropertyInfo property && property.CanWrite)
            {
                try
                {
                    property.SetValue(target, ConvertValue(property.PropertyType, value));
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            if (member is FieldInfo field)
            {
                try
                {
                    field.SetValue(target, ConvertValue(field.FieldType, value));
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        public static bool TryInvoke(object target, string methodName, object[] args)
        {
            if (target == null)
                return false;

            var methods = FindMethods(target.GetType(), methodName, args?.Length ?? 0);
            for (var i = 0; i < methods.Length; i++)
            {
                try
                {
                    methods[i].Invoke(target, args);
                    return true;
                }
                catch
                {
                    // Try the next same-name/arity overload.
                }
            }

            return false;
        }

        public static bool TryInvokeFloat(object target, string methodName, out float value)
        {
            value = 0f;
            if (target == null)
                return false;

            var methods = FindMethods(target.GetType(), methodName, 0);
            for (var i = 0; i < methods.Length; i++)
            {
                try
                {
                    var result = methods[i].Invoke(target, null);
                    if (result is float single)
                    {
                        value = single;
                        return true;
                    }

                    if (result is double number)
                    {
                        value = (float)number;
                        return true;
                    }
                }
                catch
                {
                    // Try the next parameterless overload.
                }
            }

            return false;
        }

        /// <summary>Box-free bool reader for the hot fog fields; compiled once per member.</summary>
        public static Func<object, bool> BoolGetter(Type type, string name)
        {
            var key = (type, name);
            if (BoolGetters.TryGetValue(key, out var cached))
                return cached;

            Func<object, bool> getter = null;
            var field = type?.GetField(name, InstanceAny);
            if (field != null && field.FieldType == typeof(bool) && !field.IsStatic)
            {
                try
                {
                    var parameter = Expression.Parameter(typeof(object), "target");
                    var body = Expression.Field(Expression.Convert(parameter, type), field);
                    getter = Expression.Lambda<Func<object, bool>>(body, parameter).Compile();
                }
                catch
                {
                    getter = null;
                }
            }

            BoolGetters[key] = getter;
            return getter;
        }

        /// <summary>Box-free float reader for the hot fog fields; compiled once per member.</summary>
        public static Func<object, float> FloatGetter(Type type, string name)
        {
            var key = (type, name);
            if (FloatGetters.TryGetValue(key, out var cached))
                return cached;

            Func<object, float> getter = null;
            var field = type?.GetField(name, InstanceAny);
            if (field != null && field.FieldType == typeof(float) && !field.IsStatic)
            {
                try
                {
                    var parameter = Expression.Parameter(typeof(object), "target");
                    var body = Expression.Field(Expression.Convert(parameter, type), field);
                    getter = Expression.Lambda<Func<object, float>>(body, parameter).Compile();
                }
                catch
                {
                    getter = null;
                }
            }

            FloatGetters[key] = getter;
            return getter;
        }

        /// <summary>Box-free float writer for weather/fog overrides; compiled once per member.</summary>
        public static Action<object, float> FloatSetter(Type type, string name)
        {
            var key = (type, name);
            if (FloatSetters.TryGetValue(key, out var cached))
                return cached;

            Action<object, float> setter = null;
            var field = type?.GetField(name, InstanceAny);
            if (field != null && field.FieldType == typeof(float) && !field.IsStatic)
            {
                try
                {
                    var target = Expression.Parameter(typeof(object), "target");
                    var value = Expression.Parameter(typeof(float), "value");
                    var body = Expression.Assign(
                        Expression.Field(Expression.Convert(target, type), field), value);
                    setter = Expression.Lambda<Action<object, float>>(body, target, value).Compile();
                }
                catch
                {
                    setter = null;
                }
            }

            FloatSetters[key] = setter;
            return setter;
        }

        private static MemberInfo Find(Type type, string name)
        {
            if (!Members.TryGetValue(type, out var members))
            {
                members = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);
                Members[type] = members;
            }

            if (members.TryGetValue(name, out var cached))
                return cached;

            MemberInfo found = null;
            try { found = type.GetProperty(name, InstanceAny); }
            catch { /* ambiguous: fall back to a field */ }
            if (found == null)
            {
                try { found = type.GetField(name, InstanceAny); }
                catch { /* leave null; negative-cached */ }
            }

            members[name] = found;
            return found;
        }

        private static MethodInfo[] FindMethods(Type type, string name, int arity)
        {
            if (!Methods.TryGetValue(type, out var byName))
            {
                byName = new Dictionary<(string Name, int Arity), MethodInfo[]>();
                Methods[type] = byName;
            }

            var key = (name, arity);
            if (byName.TryGetValue(key, out var cached))
                return cached;

            List<MethodInfo> matches = null;
            var all = type.GetMethods(InstanceAny);
            for (var i = 0; i < all.Length; i++)
            {
                var method = all[i];
                if (method.Name != name || method.GetParameters().Length != arity)
                    continue;
                matches ??= new List<MethodInfo>(2);
                matches.Add(method);
            }

            var result = matches == null ? Array.Empty<MethodInfo>() : matches.ToArray();
            byName[key] = result;
            return result;
        }

        private static object ConvertValue(Type targetType, object value)
        {
            if (value == null || targetType.IsInstanceOfType(value))
                return value;
            try { return Convert.ChangeType(value, targetType); }
            catch { return value; }
        }
    }
}
