// Managed UnityEngine shim for the offline skills lab. It models only what the linked sources use.
// JsonUtility is separated because its header must state that it is not the native implementation.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.Serialization;

namespace UnityEngine
{
    public class Object
    {
        public string name = string.Empty;

        public static void DestroyImmediate(Object value) { }
    }

    public class Transform : Object
    {
        public Vector3 position;
    }

    public class Collider : Object { }

    public class Component : Object
    {
        public GameObject gameObject { get; internal set; }

        public Transform transform => gameObject == null ? null : gameObject.transform;

        public T GetComponent<T>() where T : Component
        {
            return gameObject == null ? null : gameObject.GetComponent<T>();
        }

        public T GetComponentInChildren<T>() where T : Component
        {
            return gameObject == null ? null : gameObject.GetComponent<T>();
        }

        public T GetComponentInParent<T>() where T : Component
        {
            return gameObject == null ? null : gameObject.GetComponent<T>();
        }
    }

    public class MonoBehaviour : Component { }

    public class ScriptableObject : Object { }

    public sealed class GameObject : Object
    {
        private readonly List<Component> _components = new();

        public GameObject(string objectName = "")
        {
            name = objectName;
        }

        public Transform transform { get; } = new();

        public T AddComponent<T>() where T : Component, new()
        {
            var component = new T { gameObject = this };
            _components.Add(component);
            InvokeAwake(component);
            return component;
        }

        public T GetComponent<T>() where T : Component
        {
            for (var i = 0; i < _components.Count; i++)
            {
                if (_components[i] is T match) return match;
            }

            return null;
        }

        public T GetComponentInChildren<T>() where T : Component => GetComponent<T>();

        public T GetComponentInParent<T>() where T : Component => GetComponent<T>();

        private static void InvokeAwake(Component component)
        {
            var awake = component.GetType().GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            awake?.Invoke(component, null);
        }
    }

    public static class Mathf
    {
        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;

        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;

        public static float Clamp01(float value) => Clamp(value, 0f, 1f);

        public static int Max(int a, int b) => a > b ? a : b;

        public static float Max(float a, float b) => a > b ? a : b;

        public static int Min(int a, int b) => a < b ? a : b;

        public static float Min(float a, float b) => a < b ? a : b;

        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

        public static float InverseLerp(float a, float b, float value)
        {
            return a == b ? 0f : Clamp01((value - a) / (b - a));
        }

        public static float Abs(float value) => Math.Abs(value);

        public static int RoundToInt(float value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
    }

    public static class Debug
    {
        public static void Log(object message) { }
        public static void Log(object message, Object context) { }
        public static void LogWarning(object message) { }
        public static void LogWarning(object message, Object context) { }
        public static void LogError(object message) { }
        public static void LogError(object message, Object context) { }
    }

    public static class Time
    {
        public static float time;
        public static float unscaledTime;
        public static float unscaledDeltaTime;
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute { }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class HeaderAttribute : Attribute
    {
        public HeaderAttribute(string header) { }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class MinAttribute : Attribute
    {
        public MinAttribute(float min) { }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class RangeAttribute : Attribute
    {
        public RangeAttribute(float min, float max) { }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TooltipAttribute : Attribute
    {
        public TooltipAttribute(string tooltip) { }
    }

    public enum RuntimeInitializeLoadType
    {
        SubsystemRegistration
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string menuName { get; set; }
        public string fileName { get; set; }
    }

    public class AnimationCurve
    {
        public int length;
        public float Evaluate(float time) => 0f;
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

    public struct Quaternion
    {
        public float x;
        public float y;
        public float z;
        public float w;

        public static Quaternion identity => new Quaternion { w = 1f };
    }
}

namespace UnityEngine.Serialization
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class FormerlySerializedAsAttribute : Attribute
    {
        public FormerlySerializedAsAttribute(string oldName) { }
    }
}
