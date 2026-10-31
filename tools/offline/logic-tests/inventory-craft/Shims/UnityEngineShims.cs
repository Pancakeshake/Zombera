// Minimal UnityEngine stand-ins for the offline harness.
//
// The linked game files under test are plain C# logic, but they compile inside the Unity assembly, so
// they name a handful of engine types (ScriptableObject, MonoBehaviour, Vector3, Time, Debug, the
// inspector attributes). This file provides ONLY those type shapes, with no engine behaviour.
//
// Object lookup (Resources.Load / FindFirstObjectByType / GetComponent) is routed through
// UnityTestDoubles so a test can install exactly the object the code under test should see. Nothing
// here is the logic under test.
using System;
using System.Collections.Generic;
using Zombera.LogicTests.InventoryCraft.Shims;

namespace UnityEngine
{
    public class Object
    {
        public string name = string.Empty;

        public static T FindFirstObjectByType<T>() where T : class
        {
            return UnityTestDoubles.Find<T>();
        }

        public static void Destroy(Object target)
        {
        }

        public static void DontDestroyOnLoad(Object target)
        {
        }
    }

    public class Transform : Object
    {
        public Vector3 position;
    }

    public class GameObject : Object
    {
        private readonly Dictionary<Type, Component> _components = new Dictionary<Type, Component>();

        public GameObject()
        {
        }

        public GameObject(string goName)
        {
            name = goName;
        }

        public T AddComponent<T>() where T : Component, new()
        {
            var component = new T();
            component.gameObject = this;
            _components[typeof(T)] = component;
            return component;
        }
    }

    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform = new Transform();

        public T GetComponent<T>() where T : class
        {
            return UnityTestDoubles.Attached<T>(this);
        }
    }

    public class MonoBehaviour : Component
    {
    }

    public class ScriptableObject : Object
    {
    }

    public class Sprite : Object
    {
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

        public static Vector3 zero { get { return new Vector3(0f, 0f, 0f); } }
    }

    public static class Time
    {
        public static float deltaTime;
        public static double timeAsDouble;
    }

    public static class Debug
    {
        public static readonly List<string> Lines = new List<string>();

        public static void Log(object message)
        {
            Lines.Add("log: " + message);
        }

        public static void LogWarning(object message)
        {
            Lines.Add("warn: " + message);
        }

        public static void LogError(object message)
        {
            Lines.Add("error: " + message);
        }
    }

    public static class Resources
    {
        public static T Load<T>(string path) where T : class
        {
            return UnityTestDoubles.Resource<T>(path);
        }

        public static T[] FindObjectsOfTypeAll<T>() where T : class
        {
            return UnityTestDoubles.ResourceList<T>();
        }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string menuName { get; set; }
        public string fileName { get; set; }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TooltipAttribute : Attribute
    {
        public TooltipAttribute(string tooltip)
        {
        }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TextAreaAttribute : Attribute
    {
        public TextAreaAttribute(params int[] lines)
        {
        }
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute()
        {
        }

        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType)
        {
        }
    }

    public enum RuntimeInitializeLoadType
    {
        AfterSceneLoad,
        BeforeSceneLoad,
        AfterAssembliesLoaded,
        BeforeSplashScreen,
        SubsystemRegistration
    }
}
