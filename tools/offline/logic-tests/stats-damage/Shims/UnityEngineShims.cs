// Minimal stand-ins for the UnityEngine members the linked Stats / DamageSystem sources touch.
// Nothing here is under test: Unity types are engine surface, not game rules.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace UnityEngine
{
    public class Object
    {
        private static int _nextInstanceId = 1;
        private readonly int _instanceId = _nextInstanceId++;

        public string name = string.Empty;

        public int GetInstanceID() => _instanceId;

        public static void Destroy(Object target)
        {
        }
    }

    public class GameObject : Object
    {
        private readonly List<Object> _components = new();

        internal GameObject _parent;

        public GameObject()
            : this(string.Empty)
        {
        }

        public GameObject(string objectName)
        {
            name = objectName;
            transform = new Transform { gameObject = this };
        }

        public Transform transform { get; }

        public T AddComponent<T>() where T : Object, new()
        {
            var component = new T { name = name };
            _components.Add(component);
            if (component is Component positioned) positioned.gameObject = this;

            // Unity invokes Awake on AddComponent; the stats/health components rely on it.
            var awake = typeof(T).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            awake?.Invoke(component, null);
            return component;
        }

        public T GetComponent<T>() where T : class
        {
            for (var i = 0; i < _components.Count; i++)
            {
                if (_components[i] is T match) return match;
            }

            return null;
        }

        public T GetComponentInParent<T>() where T : class
        {
            for (var go = this; go != null; go = go._parent)
            {
                var found = go.GetComponent<T>();
                if (found != null) return found;
            }

            return null;
        }

        public T GetComponentInChildren<T>() where T : class => GetComponent<T>();
    }

    public class Component : Object
    {
        public GameObject gameObject;

        public Transform transform => gameObject != null ? gameObject.transform : null;

        public T GetComponent<T>() where T : class => gameObject != null ? gameObject.GetComponent<T>() : null;

        public T GetComponentInParent<T>() where T : class =>
            gameObject != null ? gameObject.GetComponentInParent<T>() : null;

        public T GetComponentInChildren<T>() where T : class =>
            gameObject != null ? gameObject.GetComponentInChildren<T>() : null;

        public T AddComponent<T>() where T : Object, new() => gameObject.AddComponent<T>();
    }

    public class Transform : Component
    {
        public Vector3 position;
    }

    public class MonoBehaviour : Component
    {
        public bool enabled = true;

        protected Coroutine StartCoroutine(IEnumerator routine) => null;
    }

    public sealed class Coroutine : Object
    {
    }

    public sealed class WaitForSeconds
    {
        public WaitForSeconds(float seconds) => Seconds = seconds;

        public float Seconds { get; }
    }

    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject, new() => new();
    }

    public sealed class AnimationCurve
    {
        /// <summary>No curve is ever authored in this suite; every config falls back to its linear row.</summary>
        public int length => 0;

        public float Evaluate(float time) => 0f;
    }

    public static class Time
    {
        /// <summary>Writable so tests can pin the damage trace / melee-window clock.</summary>
        public static float time;
    }

    public static class Mathf
    {
        public static int Clamp(int value, int min, int max) =>
            value < min ? min : value > max ? max : value;

        public static float Clamp(float value, float min, float max) =>
            value < min ? min : value > max ? max : value;

        public static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

        public static int Max(int left, int right) => left > right ? left : right;

        public static float Max(float left, float right) => left > right ? left : right;

        public static int Min(int left, int right) => left < right ? left : right;

        public static float Min(float left, float right) => left < right ? left : right;

        public static float Abs(float value) => value < 0f ? -value : value;

        public static float Lerp(float a, float b, float t)
        {
            var clamped = Clamp01(t);
            return a + ((b - a) * clamped);
        }

        public static float InverseLerp(float a, float b, float value)
        {
            if (a == b) return 0f;
            return Clamp01((value - a) / (b - a));
        }
    }

    public static class Debug
    {
        public static readonly List<string> Logs = new();
        public static readonly List<string> Warnings = new();

        public static void Log(object message) => Logs.Add(message?.ToString() ?? string.Empty);

        public static void Log(object message, Object context) => Logs.Add(message?.ToString() ?? string.Empty);

        public static void LogWarning(object message) => Warnings.Add(message?.ToString() ?? string.Empty);

        public static void LogWarning(object message, Object context) =>
            Warnings.Add(message?.ToString() ?? string.Empty);
    }

    public struct Vector3
    {
        public float x;
        public float y;
        public float z;

        public Vector3(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }
    }

    /// <summary>Only the player save DTO's field type; nothing here is under test.</summary>
    public struct Quaternion
    {
        public float x;
        public float y;
        public float z;
        public float w;
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class HeaderAttribute : Attribute
    {
        public HeaderAttribute(string header) => Header = header;

        public string Header { get; }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TooltipAttribute : Attribute
    {
        public TooltipAttribute(string tooltip) => Tooltip = tooltip;

        public string Tooltip { get; }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class MinAttribute : Attribute
    {
        public MinAttribute(float min) => Min = min;

        public float Min { get; }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class RangeAttribute : Attribute
    {
        public RangeAttribute(float min, float max)
        {
            Min = min;
            Max = max;
        }

        public float Min { get; }

        public float Max { get; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string menuName;
        public string fileName;
    }
}

namespace UnityEngine.Serialization
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class FormerlySerializedAsAttribute : Attribute
    {
        public FormerlySerializedAsAttribute(string oldName) => OldName = oldName;

        public string OldName { get; }
    }
}
