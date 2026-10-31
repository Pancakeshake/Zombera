// The engine object graph a Unity scene would provide, reduced to what this suite needs to install:
//   * FindFirstObjectByType<T>      -> one registered instance per type
//   * Resources.Load<T>(path)       -> one registered resource per (type, path)
//   * Resources.FindObjectsOfTypeAll -> the registered resource list
//   * Component.GetComponent<T>      -> components explicitly attached to that component
//
// Tests reset this in [SetUp] so no test can inherit another test's scene.
using System;
using System.Collections.Generic;

namespace Zombera.LogicTests.InventoryCraft.Shims
{
    public static class UnityTestDoubles
    {
        private static readonly Dictionary<Type, object> _found = new Dictionary<Type, object>();
        private static readonly Dictionary<string, object> _resources = new Dictionary<string, object>(StringComparer.Ordinal);
        private static readonly Dictionary<object, Dictionary<Type, object>> _attached =
            new Dictionary<object, Dictionary<Type, object>>();

        public static void Reset()
        {
            _found.Clear();
            _resources.Clear();
            _attached.Clear();
            UnityEngine.Debug.Lines.Clear();
            UnityEngine.Time.deltaTime = 0f;
            UnityEngine.Time.timeAsDouble = 0d;
        }

        public static void SetFound<T>(T instance) where T : class
        {
            if (instance == null)
            {
                _found.Remove(typeof(T));
                return;
            }

            _found[typeof(T)] = instance;
        }

        public static T Find<T>() where T : class
        {
            return _found.TryGetValue(typeof(T), out var found) ? (T)found : null;
        }

        public static void SetResource<T>(string path, T instance) where T : class
        {
            _resources[Key<T>(path)] = instance;
        }

        public static T Resource<T>(string path) where T : class
        {
            return _resources.TryGetValue(Key<T>(path), out var value) ? value as T : null;
        }

        public static T[] ResourceList<T>() where T : class
        {
            var matches = new List<T>();
            foreach (var value in _resources.Values)
            {
                if (value is T typed)
                {
                    matches.Add(typed);
                }
            }

            return matches.ToArray();
        }

        public static void Attach<T>(UnityEngine.Component owner, T component) where T : class
        {
            if (owner == null)
            {
                throw new ArgumentNullException(nameof(owner));
            }

            if (!_attached.TryGetValue(owner, out var components))
            {
                components = new Dictionary<Type, object>();
                _attached[owner] = components;
            }

            components[typeof(T)] = component;
        }

        public static T Attached<T>(UnityEngine.Component owner) where T : class
        {
            if (owner != null && _attached.TryGetValue(owner, out var components) &&
                components.TryGetValue(typeof(T), out var value))
            {
                return (T)value;
            }

            return null;
        }

        private static string Key<T>(string path)
        {
            return typeof(T).FullName + "|" + (path ?? string.Empty);
        }
    }
}
