// Managed UnityEngine shim — core object model.
//
// WHY THIS EXISTS. Attempt 1 (namespace-shadowed Time with the real UnityEngine.CoreModule linked) was
// probed and rejected: the shadow bound correctly (clock-probe printed 42), but CoreModule treats an
// uninitialised MonoBehaviour-derived instance as Unity "fake null" (== null returned True) and
// transform / GetComponent / name threw. So the linked sources compile against this shim instead, with no
// CoreModule reference at all. Every member here is plain managed code: no ECall, no native object.

using System;
using System.Collections.Generic;
using ClockHost = Zombera.OfflineCombat.SimClockHost;
using SeededRandom = Zombera.OfflineCombat.SimRandom;

namespace UnityEngine
{
    public class Object
    {
        private static int _nextId = 1;
        private int _instanceId;

        public virtual string name { get; set; } = string.Empty;

        public int GetInstanceID()
        {
            if (_instanceId == 0) _instanceId = _nextId++;
            return _instanceId;
        }

        public static implicit operator bool(Object obj)
        {
            return obj != null;
        }

        public static void Destroy(Object obj)
        {
        }

        public static void DontDestroyOnLoad(Object obj)
        {
        }

        public static T FindFirstObjectByType<T>() where T : Object
        {
            return null;
        }

        public override string ToString()
        {
            return string.IsNullOrEmpty(name) ? GetType().Name : name;
        }
    }

    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject, new()
        {
            return new T();
        }
    }

    public static class Resources
    {
        /// <summary>No Resources asset exists offline, so the catalog falls back to the code defaults.</summary>
        public static T Load<T>(string path) where T : Object
        {
            return null;
        }
    }

    public class Component : Object
    {
        internal GameObject Owner;

        /// <summary>Unity semantics: a Component's name is its GameObject's name.</summary>
        public override string name
        {
            get => Owner != null ? Owner.name : base.name;
            set
            {
                if (Owner != null) Owner.name = value;
                else base.name = value;
            }
        }

        public GameObject gameObject => Owner;

        public Transform transform => Owner != null ? Owner.transform : null;

        public T GetComponent<T>() where T : class
        {
            return Owner != null ? Owner.GetComponent<T>() : null;
        }

        public bool TryGetComponent<T>(out T component) where T : class
        {
            component = GetComponent<T>();
            return component != null;
        }

        public T GetComponentInParent<T>() where T : class
        {
            return GetComponent<T>();
        }

        public T GetComponentInChildren<T>() where T : class
        {
            return GetComponent<T>();
        }
    }

    public class Behaviour : Component
    {
        public bool enabled = true;

        public bool isActiveAndEnabled => enabled;
    }

    public class MonoBehaviour : Behaviour
    {
    }

    public sealed class Scene
    {
    }

    public sealed class GameObject : Object
    {
        private readonly List<Component> _components = new();

        public GameObject() : this("GameObject")
        {
        }

        public GameObject(string objectName)
        {
            name = objectName;
            transform = new Transform();
            transform.Owner = this;
            _components.Add(transform);
        }

        public Transform transform { get; }

        public Scene scene { get; } = new();

        public T AddComponent<T>() where T : Component, new()
        {
            var component = new T { Owner = this };
            _components.Add(component);
            return component;
        }

        public Component AddComponent(System.Type type)
        {
            if (type == null || !typeof(Component).IsAssignableFrom(type)) return null;

            var component = (Component)System.Activator.CreateInstance(type);
            component.Owner = this;
            _components.Add(component);
            return component;
        }

        public T GetComponent<T>() where T : class
        {
            for (var i = 0; i < _components.Count; i++)
            {
                if (_components[i] is T typed) return typed;
            }

            return null;
        }

        public Component GetComponent(System.Type type)
        {
            for (var i = 0; i < _components.Count; i++)
            {
                if (type.IsInstanceOfType(_components[i])) return _components[i];
            }

            return null;
        }

        public T GetComponentInParent<T>() where T : class
        {
            return GetComponent<T>();
        }

        public T GetComponentInChildren<T>() where T : class
        {
            return GetComponent<T>();
        }
    }

    public class Transform : Component
    {
        private Quaternion _rotation = Quaternion.identity;
        public Vector3 position;

        public Quaternion rotation
        {
            get => _rotation;
            set => _rotation = value;
        }

        public Vector3 forward
        {
            get => rotation * Vector3.forward;
            set => _rotation = Quaternion.LookRotation(value, Vector3.up);
        }

        public bool IsChildOf(Transform parent)
        {
            return parent != null && ReferenceEquals(parent, this);
        }
    }

    public class Collider : Component
    {
    }

    public class Rigidbody : Component
    {
        public bool isKinematic;

        public void AddForce(Vector3 force, ForceMode mode)
        {
        }
    }

    public class RuntimeAnimatorController : Object
    {
    }

    public class Motion : Object
    {
    }

    public class AnimationClip : Motion
    {
        public float length;
    }

    public enum AnimatorControllerParameterType
    {
        Float = 1,
        Int = 3,
        Bool = 4,
        Trigger = 9
    }

    public struct AnimatorControllerParameter
    {
        public string name;
        public int nameHash;
        public AnimatorControllerParameterType type;
    }

    public class Animator : Behaviour
    {
        public RuntimeAnimatorController runtimeAnimatorController;
        public AnimatorControllerParameter[] parameters = System.Array.Empty<AnimatorControllerParameter>();

        /// <summary>Records every cross-fade the product asked for, in call order.</summary>
        public readonly List<string> CrossFades = new();

        /// <summary>Simulated-clock time of every cross-fade, index-aligned with <see cref="CrossFades" />.</summary>
        public readonly List<float> CrossFadeTimes = new();

        /// <summary>Records every trigger the product set, in call order.</summary>
        public readonly List<string> Triggers = new();

        /// <summary>Records every trigger the product reset, in call order.</summary>
        public readonly List<string> TriggerResets = new();

        /// <summary>Triggers currently set, i.e. queued until an AnyState transition consumes them.</summary>
        public readonly HashSet<string> SetTriggers = new();

        /// <summary>Triggers queued before the previous cross-fade; they replay when this state exits.</summary>
        private readonly HashSet<string> _queuedTriggers = new();

        /// <summary>Triggers set since the previous cross-fade (they cannot replay on the entry they set).</summary>
        private readonly HashSet<string> _triggersSetSinceCrossFade = new();

        /// <summary>When non-empty, HasState only accepts these hashes (as a real controller would).</summary>
        public readonly HashSet<int> KnownStates = new();

        public int CurrentShortNameHash;
        public int NextShortNameHash;
        public bool InTransition;

        public bool HasState(int layerIndex, int stateHash)
        {
            return KnownStates.Count == 0 || KnownStates.Contains(stateHash);
        }

        public AnimatorStateInfo GetCurrentAnimatorStateInfo(int layerIndex)
        {
            return new AnimatorStateInfo { shortNameHash = CurrentShortNameHash };
        }

        public AnimatorStateInfo GetNextAnimatorStateInfo(int layerIndex)
        {
            return new AnimatorStateInfo { shortNameHash = NextShortNameHash };
        }

        public bool IsInTransition(int layerIndex)
        {
            return InTransition;
        }

        public bool IsTriggerSet(string triggerName)
        {
            return !string.IsNullOrEmpty(triggerName) && SetTriggers.Contains(triggerName);
        }

        public void SetBool(int paramHash, bool value)
        {
        }

        public void SetFloat(int paramHash, float value)
        {
        }

        public void SetFloat(string paramName, float value)
        {
        }

        public void SetInteger(int paramHash, int value)
        {
        }

        public void SetTrigger(string triggerName)
        {
            Triggers.Add(triggerName);
            if (string.IsNullOrEmpty(triggerName)) return;

            SetTriggers.Add(triggerName);
            _triggersSetSinceCrossFade.Add(triggerName);
        }

        public void SetTrigger(int triggerHash)
        {
            Triggers.Add(triggerHash.ToString());
        }

        public void ResetTrigger(string triggerName)
        {
            TriggerResets.Add(triggerName);
            if (string.IsNullOrEmpty(triggerName)) return;

            SetTriggers.Remove(triggerName);
            _queuedTriggers.Remove(triggerName);
            _triggersSetSinceCrossFade.Remove(triggerName);
        }

        public void ResetTrigger(int triggerHash)
        {
            TriggerResets.Add(triggerHash.ToString());
        }

        public void CrossFadeInFixedTime(string stateName, float fixedTransitionDuration)
        {
            CrossFadeInFixedTime(stateName, fixedTransitionDuration, 0);
        }

        public void CrossFadeInFixedTime(string stateName, float fixedTransitionDuration, int layerIndex)
        {
            EnterState(stateName, StringToHash(stateName));
        }

        public void CrossFadeInFixedTime(int stateHashName, float fixedTransitionDuration, int layerIndex)
        {
            EnterState(stateHashName.ToString(), stateHashName);
        }

        public void CrossFadeInFixedTime(int stateHashName, float fixedTransitionDuration, int layerIndex,
            float fixedTimeOffset)
        {
            EnterState(stateHashName.ToString(), stateHashName);
        }

        /// <summary>
        ///     Every state entry, in order. A trigger left set before the previous cross-fade is replayed by the
        ///     AnyState transition when the current state exits, so it records an extra entry here — the phantom
        ///     second swing F1 removes.
        /// </summary>
        private void EnterState(string stateName, int stateHash)
        {
            foreach (var queuedTrigger in _queuedTriggers)
            {
                CrossFades.Add($"<queued:{queuedTrigger}>");
                SetTriggers.Remove(queuedTrigger);
            }

            CrossFades.Add(stateName);
            CrossFadeTimes.Add(Time.time);
            CurrentShortNameHash = stateHash;

            _queuedTriggers.Clear();
            foreach (var trigger in _triggersSetSinceCrossFade) _queuedTriggers.Add(trigger);
            _triggersSetSinceCrossFade.Clear();
        }

        /// <summary>Stable FNV-1a hash; Unity's own hash is native, but only consistency is needed offline.</summary>
        public static int StringToHash(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;

            unchecked
            {
                var hash = 2166136261u;
                for (var i = 0; i < name.Length; i++)
                {
                    hash ^= name[i];
                    hash *= 16777619u;
                }

                return (int)hash;
            }
        }

        public static int StringToHash(int value)
        {
            return value;
        }
    }

    public struct AnimatorStateInfo
    {
        public float normalizedTime;
        public int shortNameHash;
        public int fullPathHash;
    }

    public struct RaycastHit
    {
        public Collider collider;
    }

    public enum ForceMode
    {
        Force = 0,
        Impulse = 1,
        VelocityChange = 2,
        Acceleration = 5
    }

    public enum QueryTriggerInteraction
    {
        UseGlobal = 0,
        Ignore = 1,
        Collide = 2
    }

    public enum RuntimeInitializeLoadType
    {
        AfterSceneLoad = 0,
        BeforeSceneLoad = 1,
        AfterAssembliesLoaded = 2,
        BeforeSplashScreen = 3,
        SubsystemRegistration = 4
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class HeaderAttribute : Attribute
    {
        public HeaderAttribute(string header)
        {
        }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TooltipAttribute : Attribute
    {
        public TooltipAttribute(string tooltip)
        {
        }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class MinAttribute : Attribute
    {
        public MinAttribute(float min)
        {
        }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class RangeAttribute : Attribute
    {
        public RangeAttribute(float min, float max)
        {
        }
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

        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType)
        {
        }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string fileName;
        public string menuName;
    }

    /// <summary>Simulated scaled clock. Every linked `Time.*` read lands here.</summary>
    public static class Time
    {
        public static float time => ClockHost.Current.Time;
        public static float unscaledTime => ClockHost.Current.UnscaledTime;
        public static float deltaTime => ClockHost.Current.DeltaTime;
        public static int frameCount => ClockHost.Current.FrameCount;

        public static float timeScale
        {
            get => ClockHost.Current.TimeScale;
            set => ClockHost.Current.TimeScale = value;
        }
    }

    /// <summary>Seeded replacement for UnityEngine.Random; the seed is in every failure message.</summary>
    public static class Random
    {
        public static float value => SeededRandom.Value;

        public static float Range(float min, float max)
        {
            return SeededRandom.Range(min, max);
        }

        public static int Range(int min, int max)
        {
            return SeededRandom.Range(min, max);
        }
    }

    /// <summary>Sight probes always report "clear" (benign stub: line of sight = true).</summary>
    public static class Physics
    {
        public static bool Linecast(Vector3 start, Vector3 end, out RaycastHit hit, int layerMask,
            QueryTriggerInteraction queryTriggerInteraction)
        {
            hit = default;
            return false;
        }
    }

    public static class Debug
    {
        public static readonly List<string> Messages = new();

        public static void Log(object message)
        {
            Messages.Add(message?.ToString() ?? "null");
        }

        public static void LogWarning(object message)
        {
            Messages.Add(message?.ToString() ?? "null");
        }

        public static void LogError(object message)
        {
            Messages.Add(message?.ToString() ?? "null");
        }
    }
}
