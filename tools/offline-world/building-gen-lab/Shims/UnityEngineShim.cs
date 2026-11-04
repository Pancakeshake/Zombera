using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public static class Mathf
    {
        public const float PI = (float)Math.PI;
        public const float Epsilon = 1e-5f;
        public const float Infinity = float.PositiveInfinity;
        public const float Deg2Rad = PI / 180f;
        public const float Rad2Deg = 180f / PI;

        public static float Round(float value) => (float)Math.Round(value, MidpointRounding.ToEven);
        public static int RoundToInt(float value) => (int)Math.Round(value, MidpointRounding.ToEven);
        public static float Floor(float value) => (float)Math.Floor(value);
        public static int FloorToInt(float value) => (int)Math.Floor(value);
        public static float Ceil(float value) => (float)Math.Ceiling(value);
        public static int CeilToInt(float value) => (int)Math.Ceiling(value);

        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
        public static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

        public static int Min(int a, int b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;

        public static int Abs(int value) => value < 0 ? -value : value;
        public static float Abs(float value) => Math.Abs(value);

        public static bool Approximately(float a, float b)
        {
            return Abs(b - a) < Max(1e-6f * Max(Abs(a), Abs(b)), Epsilon * 8f);
        }

        public static float DeltaAngle(float current, float target)
        {
            return Repeat(target - current + 180f, 360f) - 180f;
        }

        public static float Repeat(float t, float length) => t - Floor(t / length) * length;

        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float InverseLerp(float a, float b, float value) =>
            Approximately(a, b) ? 0f : Clamp01((value - a) / (b - a));

        public static float Sign(float value) => value >= 0f ? 1f : -1f;
        public static float Sqrt(float value) => (float)Math.Sqrt(value);
        public static float Pow(float value, float power) => (float)Math.Pow(value, power);
        public static float Sin(float value) => (float)Math.Sin(value);
        public static float Cos(float value) => (float)Math.Cos(value);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static float MoveTowards(float current, float target, float maxDelta) =>
            Abs(target - current) <= maxDelta ? target : current + Sign(target - current) * maxDelta;

        public static float SmoothStep(float from, float to, float t)
        {
            t = Clamp01(t);
            t = t * t * (3f - 2f * t);
            return from + (to - from) * t;
        }
    }

    public struct Vector3 : IEquatable<Vector3>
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

        public static Vector3 zero => new(0f, 0f, 0f);
        public static Vector3 one => new(1f, 1f, 1f);
        public static Vector3 up => new(0f, 1f, 0f);
        public static Vector3 down => new(0f, -1f, 0f);
        public static Vector3 forward => new(0f, 0f, 1f);
        public static Vector3 back => new(0f, 0f, -1f);
        public static Vector3 right => new(1f, 0f, 0f);
        public static Vector3 left => new(-1f, 0f, 0f);

        public float magnitude => Mathf.Sqrt(x * x + y * y + z * z);
        public float sqrMagnitude => x * x + y * y + z * z;

        public Vector3 normalized
        {
            get
            {
                var m = magnitude;
                return m > 1e-8f ? new Vector3(x / m, y / m, z / m) : zero;
            }
        }

        public void Normalize()
        {
            var m = magnitude;
            if (m > 1e-8f)
            {
                x /= m;
                y /= m;
                z /= m;
            }
            else
            {
                x = 0f;
                y = 0f;
                z = 0f;
            }
        }

        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        public static Vector3 Cross(Vector3 a, Vector3 b) =>
            new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        public static float Distance(Vector3 a, Vector3 b) => (a - b).magnitude;

        public static Vector3 Scale(Vector3 a, Vector3 b) => new(a.x * b.x, a.y * b.y, a.z * b.z);

        public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
        }

        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator -(Vector3 a) => new(-a.x, -a.y, -a.z);
        public static Vector3 operator *(Vector3 a, float d) => new(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator *(float d, Vector3 a) => a * d;
        public static Vector3 operator /(Vector3 a, float d) => new(a.x / d, a.y / d, a.z / d);

        public bool Equals(Vector3 other) => x == other.x && y == other.y && z == other.z;
        public override bool Equals(object obj) => obj is Vector3 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y, z);
        public static bool operator ==(Vector3 a, Vector3 b) => a.Equals(b);
        public static bool operator !=(Vector3 a, Vector3 b) => !a.Equals(b);

        public override string ToString() => "(" + x + ", " + y + ", " + z + ")";
    }

    public struct Vector2Int : IEquatable<Vector2Int>
    {
        public int x;
        public int y;

        public Vector2Int(int x, int y)
        {
            this.x = x;
            this.y = y;
        }

        public bool Equals(Vector2Int other) => x == other.x && y == other.y;
        public override bool Equals(object obj) => obj is Vector2Int other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y);
        public static bool operator ==(Vector2Int a, Vector2Int b) => a.Equals(b);
        public static bool operator !=(Vector2Int a, Vector2Int b) => !a.Equals(b);
        public override string ToString() => "(" + x + ", " + y + ")";
    }

    public struct Vector3Int : IEquatable<Vector3Int>
    {
        public int x;
        public int y;
        public int z;

        public Vector3Int(int x, int y, int z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public bool Equals(Vector3Int other) => x == other.x && y == other.y && z == other.z;
        public override bool Equals(object obj) => obj is Vector3Int other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y, z);
        public static bool operator ==(Vector3Int a, Vector3Int b) => a.Equals(b);
        public static bool operator !=(Vector3Int a, Vector3Int b) => !a.Equals(b);
    }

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

        public static Quaternion identity => new(0f, 0f, 0f, 1f);

        public static Quaternion Euler(float x, float y, float z)
        {
            if (Math.Abs(x) > 1e-6f || Math.Abs(z) > 1e-6f)
                throw new NotSupportedException("Quaternion.Euler only supports yaw (X and Z must be zero).");

            var half = y * Mathf.PI / 360f;
            return new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
        }

        public static Quaternion Euler(Vector3 euler) => Euler(euler.x, euler.y, euler.z);

        public Vector3 eulerAngles
        {
            get
            {
                var yaw = (float)(Math.Atan2(2f * (w * y), 1f - 2f * (y * y)) * 180.0 / Math.PI);
                yaw = Mathf.Repeat(yaw, 360f);
                return new Vector3(0f, yaw, 0f);
            }
        }

        public static Quaternion operator *(Quaternion a, Quaternion b)
        {
            return new Quaternion(
                a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
                a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
                a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
                a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
        }

        public static Vector3 operator *(Quaternion rotation, Vector3 point)
        {
            var qv = new Vector3(rotation.x, rotation.y, rotation.z);
            var t = Vector3.Cross(qv, point) * 2f;
            return point + t * rotation.w + Vector3.Cross(qv, t);
        }

        public override string ToString() => "(" + x + ", " + y + ", " + z + ", " + w + ")";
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
        public static Color black => new(0f, 0f, 0f, 1f);
        public static Color clear => new(0f, 0f, 0f, 0f);
        public static Color gray => new(0.5f, 0.5f, 0.5f, 1f);

        public static void RGBToHSV(Color rgbColor, out float h, out float s, out float v) =>
            throw new NotSupportedException(nameof(RGBToHSV));

        public static Color HSVToRGB(float h, float s, float v) => throw new NotSupportedException(nameof(HSVToRGB));
    }

    public static class Debug
    {
        private static readonly List<string> _warnings = new();
        private static readonly List<string> _errors = new();

        public static int LogCount { get; private set; }
        public static int WarningCount { get; private set; }
        public static int ErrorCount { get; private set; }
        public static IReadOnlyList<string> Warnings => _warnings;
        public static IReadOnlyList<string> Errors => _errors;

        public static void ClearCaptures()
        {
            _warnings.Clear();
            _errors.Clear();
            LogCount = 0;
            WarningCount = 0;
            ErrorCount = 0;
        }

        public static void Log(object message) => LogCount++;
        public static void LogWarning(object message)
        {
            WarningCount++;
            _warnings.Add(message?.ToString() ?? string.Empty);
        }

        public static void LogError(object message)
        {
            ErrorCount++;
            _errors.Add(message?.ToString() ?? string.Empty);
        }
    }

    public class Object
    {
        public string name = string.Empty;
        public override string ToString() => name;
    }

    public class ScriptableObject : Object
    {
        public ScriptableObject()
        {
        }

        public static T CreateInstance<T>() where T : ScriptableObject, new() => new T();
    }

    public class Component : Object
    {
        public GameObject gameObject { get; internal set; }
        public Transform transform => gameObject?.transform;

        public T GetComponent<T>() where T : Component => gameObject != null ? gameObject.GetComponent<T>() : null;
    }

    public class Behaviour : Component
    {
        public bool enabled = true;
    }

    public class MonoBehaviour : Behaviour
    {
    }

    public class Transform : Component
    {
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public Vector3 localPosition;
        public Quaternion localRotation = Quaternion.identity;
        public Vector3 localScale = Vector3.one;
        public Transform parent;

        public int childCount => 0;

        public Vector3 TransformPoint(Vector3 point) => position + rotation * Vector3.Scale(point, localScale);
        public Vector3 InverseTransformPoint(Vector3 point) => point - position;
        public Vector3 TransformDirection(Vector3 direction) => rotation * direction;

        public void SetParent(Transform newParent) => parent = newParent;
        public Transform Find(string childName) => null;
        public Transform GetChild(int index) => null;
    }

    public class GameObject : Object
    {
        private readonly List<Component> _components = new();

        public GameObject()
        {
            transform = new Transform { gameObject = this, name = name };
            transform.position = Vector3.zero;
            _components.Add(transform);
        }

        public GameObject(string objectName) : this()
        {
            name = objectName;
            transform.name = objectName;
        }

        public Transform transform { get; }
        public bool activeSelf { get; private set; } = true;

        public void SetActive(bool value) => activeSelf = value;

        public T AddComponent<T>() where T : Component, new()
        {
            var component = new T { gameObject = this, name = name };
            _components.Add(component);
            return component;
        }

        public T GetComponent<T>() where T : Component
        {
            foreach (var component in _components)
                if (component is T typed)
                    return typed;
            return null;
        }
    }

    public class Material : Object
    {
        public Color color = Color.white;
    }

    public class Renderer : Component
    {
        public bool enabled = true;
        public Material material;
        public Material[] materials = Array.Empty<Material>();
        public Material sharedMaterial => material;
        public Material[] sharedMaterials => materials;
        public Bounds bounds;
    }

    public struct Bounds
    {
        public Vector3 center;
        public Vector3 size;

        public Bounds(Vector3 center, Vector3 size)
        {
            this.center = center;
            this.size = size;
        }

        public Vector3 min => center - size * 0.5f;
        public Vector3 max => center + size * 0.5f;

        public void SetMinMax(Vector3 min, Vector3 max)
        {
            center = (min + max) * 0.5f;
            size = max - min;
        }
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

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class HideInInspectorAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeFieldAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string menuName;
        public string fileName;
        public int order;
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SpaceAttribute : Attribute
    {
        public SpaceAttribute()
        {
        }

        public SpaceAttribute(float height)
        {
        }
    }

    public static class Random
    {
        public struct State
        {
        }

        private static State _state;

        public static State state
        {
            get => _state;
            set => _state = value;
        }

        public static float value => throw new NotSupportedException(nameof(value));

        public static float Range(float min, float max) => throw new NotSupportedException(nameof(Range));
        public static int Range(int min, int max) => throw new NotSupportedException(nameof(Range));
    }
}
