// Managed UnityEngine shim — math, geometry and layer types. Pure managed code throughout.

using System;

namespace UnityEngine
{
    public struct Vector2
    {
        public float x;
        public float y;

        public Vector2(float x, float y)
        {
            this.x = x;
            this.y = y;
        }

        public static Vector2 zero => new(0f, 0f);

        public float sqrMagnitude => x * x + y * y;
        public float magnitude => Mathf.Sqrt(sqrMagnitude);

        public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.x + b.x, a.y + b.y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.x - b.x, a.y - b.y);
        public static Vector2 operator *(Vector2 a, float s) => new(a.x * s, a.y * s);

        public static Vector2 ClampMagnitude(Vector2 vector, float maxLength)
        {
            var sqr = vector.sqrMagnitude;
            if (sqr <= maxLength * maxLength) return vector;
            var magnitude = Mathf.Sqrt(sqr);
            return new Vector2(vector.x / magnitude * maxLength, vector.y / magnitude * maxLength);
        }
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

        public static Vector3 up => new(0f, 1f, 0f);
        public static Vector3 forward => new(0f, 0f, 1f);
        public static Vector3 right => new(1f, 0f, 0f);
        public static Vector3 back => new(0f, 0f, -1f);
        public static Vector3 zero => new(0f, 0f, 0f);

        public float sqrMagnitude => x * x + y * y + z * z;
        public float magnitude => Mathf.Sqrt(sqrMagnitude);

        public Vector3 normalized
        {
            get
            {
                var length = magnitude;
                return length > 1e-5f ? new Vector3(x / length, y / length, z / length) : zero;
            }
        }

        public void Normalize()
        {
            var n = normalized;
            x = n.x;
            y = n.y;
            z = n.z;
        }

        public static float Dot(Vector3 a, Vector3 b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z;
        }

        public static float Angle(Vector3 from, Vector3 to)
        {
            var denominator = Mathf.Sqrt(from.sqrMagnitude * to.sqrMagnitude);
            if (denominator < 1e-15f) return 0f;
            var cos = Mathf.Clamp(Dot(from, to) / denominator, -1f, 1f);
            return Mathf.Acos(cos) * Mathf.Rad2Deg;
        }

        public static Vector3 ClampMagnitude(Vector3 vector, float maxLength)
        {
            var sqr = vector.sqrMagnitude;
            if (sqr <= maxLength * maxLength) return vector;
            var magnitude = Mathf.Sqrt(sqr);
            return new Vector3(vector.x / magnitude * maxLength, vector.y / magnitude * maxLength,
                vector.z / magnitude * maxLength);
        }

        public static Vector3 MoveTowards(Vector3 current, Vector3 target, float maxDistanceDelta)
        {
            var delta = target - current;
            var distance = delta.magnitude;
            if (distance <= maxDistanceDelta || distance < 1e-6f) return target;
            return current + delta * (maxDistanceDelta / distance);
        }

        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a) => new(-a.x, -a.y, -a.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float s) => new(a.x * s, a.y * s, a.z * s);
        public static Vector3 operator *(float s, Vector3 a) => a * s;
        public static Vector3 operator /(Vector3 a, float s) => new(a.x / s, a.y / s, a.z / s);

        public override string ToString() => $"({x:0.###}, {y:0.###}, {z:0.###})";
    }

    /// <summary>Yaw-only quaternion: enough for LookRotation / RotateTowards / forward, all the path uses.</summary>
    public struct Quaternion
    {
        public float yawDegrees;

        public static Quaternion identity => default;

        public static Quaternion LookRotation(Vector3 forward, Vector3 up)
        {
            return new Quaternion { yawDegrees = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg };
        }

        public static Quaternion RotateTowards(Quaternion from, Quaternion to, float maxDegreesDelta)
        {
            var delta = WrapDegrees(to.yawDegrees - from.yawDegrees);
            var step = Mathf.Clamp(delta, -maxDegreesDelta, maxDegreesDelta);
            return new Quaternion { yawDegrees = from.yawDegrees + step };
        }

        public static Vector3 operator *(Quaternion rotation, Vector3 point)
        {
            var radians = rotation.yawDegrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(radians);
            var sin = Mathf.Sin(radians);
            return new Vector3(point.x * cos + point.z * sin, point.y, -point.x * sin + point.z * cos);
        }

        private static float WrapDegrees(float degrees)
        {
            while (degrees > 180f) degrees -= 360f;
            while (degrees < -180f) degrees += 360f;
            return degrees;
        }
    }

    public static class Mathf
    {
        public const float Deg2Rad = 0.0174532924f;
        public const float Rad2Deg = 57.29578f;
        public const float Epsilon = 1.401298E-45f;
        public const float PI = 3.14159274f;

        public static float Max(float a, float b) => a > b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Abs(float value) => Math.Abs(value);
        public static float Sqrt(float value) => (float)Math.Sqrt(value);
        public static float Cos(float radians) => (float)Math.Cos(radians);
        public static float Sin(float radians) => (float)Math.Sin(radians);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static float Acos(float value) => (float)Math.Acos(value);
        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
        public static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
        public static int RoundToInt(float value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
        public static int FloorToInt(float value) => (int)Math.Floor(value);
    }

    public struct LayerMask
    {
        public int value;

        public static implicit operator int(LayerMask mask) => mask.value;

        public static implicit operator LayerMask(int value) => new() { value = value };
    }
}
