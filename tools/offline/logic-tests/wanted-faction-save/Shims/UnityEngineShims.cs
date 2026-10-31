// Minimal stand-ins for the UnityEngine types the linked game files touch. This suite runs under plain
// .NET, so only the members the linked sources actually reference are modelled; nothing here is under test.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public enum FindObjectsInactive
    {
        Exclude,
        Include
    }

    public enum FindObjectsSortMode
    {
        None,
        InstanceID
    }

    public enum RuntimeInitializeLoadType
    {
        AfterSceneLoad,
        BeforeSceneLoad,
        AfterAssembliesLoaded,
        BeforeSplashScreen,
        SubsystemRegistration
    }

    public class Object
    {
        public string name = string.Empty;

        public static void Destroy(Object target)
        {
            if (target is MonoBehaviour behaviour) behaviour.IsDestroyed = true;
        }

        public static T[] FindObjectsByType<T>(FindObjectsInactive inactive, FindObjectsSortMode sortMode)
            where T : Object
        {
            return Array.Empty<T>();
        }
    }

    public class GameObject : Object
    {
        private readonly List<Object> _components = new();

        public GameObject()
        {
        }

        public GameObject(string objectName) => name = objectName;

        public T AddComponent<T>() where T : Object, new()
        {
            var component = new T { name = name };
            _components.Add(component);
            if (component is Component positioned) positioned.gameObject = this;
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
    }

    public class Component : Object
    {
        public GameObject gameObject = new();

        public T GetComponent<T>() where T : class => gameObject.GetComponent<T>();

        public T AddComponent<T>() where T : Object, new() => gameObject.AddComponent<T>();
    }

    public class MonoBehaviour : Component
    {
        public bool enabled = true;
        internal bool IsDestroyed;
    }

    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject, new() => new();
    }

    public sealed class Sprite : Object
    {
    }

    public static class Resources
    {
        public static T Load<T>(string path) where T : Object => null;

        public static T[] FindObjectsOfTypeAll<T>() where T : Object => Array.Empty<T>();
    }

    public static class Debug
    {
        public static readonly List<string> Warnings = new();

        public static void LogWarning(object message) => Warnings.Add(message?.ToString() ?? string.Empty);
    }

    public static class Mathf
    {
        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;

        public static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

        public static int Max(int left, int right) => left > right ? left : right;

        public static float Max(float left, float right) => left > right ? left : right;

        public static int Min(int left, int right) => left < right ? left : right;

        public static float Min(float left, float right) => left < right ? left : right;
    }

    public struct Color
    {
        public float r;
        public float g;
        public float b;
        public float a;

        public Color(float r, float g, float b, float a = 1f)
        {
            this.r = r;
            this.g = g;
            this.b = b;
            this.a = a;
        }

        public static Color white => new(1f, 1f, 1f, 1f);

        public static Color gray => new(0.5f, 0.5f, 0.5f, 1f);
    }

    [Serializable]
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

    [Serializable]
    public struct Quaternion
    {
        public float x;
        public float y;
        public float z;
        public float w;

        public Quaternion(float x, float y, float z, float w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string menuName;
        public string fileName;
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TextAreaAttribute : Attribute
    {
        public TextAreaAttribute(int minLines, int maxLines)
        {
            MinLines = minLines;
            MaxLines = maxLines;
        }

        public int MinLines { get; }

        public int MaxLines { get; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class DisallowMultipleComponent : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute()
        {
        }

        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType) => LoadType = loadType;

        public RuntimeInitializeLoadType LoadType { get; }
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
