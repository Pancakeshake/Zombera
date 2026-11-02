// Minimal UnityEngine surface for the door-exit logic suite: the pure selection code only needs Vector3 math,
// Mathf helpers and the plan's grid maths. Nothing here mirrors engine behaviour beyond those primitives.

using System;

namespace UnityEngine
{
    public static class Mathf
    {
        public static float Abs(float value) => Math.Abs(value);

        public static int FloorToInt(float value) => (int)Math.Floor(value);

        public static int Clamp(int value, int min, int max) =>
            value < min ? min : value > max ? max : value;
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

        public static Vector3 zero => new Vector3(0f, 0f, 0f);

        public float sqrMagnitude => x * x + y * y + z * z;

        public float magnitude => (float)Math.Sqrt(sqrMagnitude);

        public void Normalize()
        {
            var length = magnitude;
            if (length <= 0.0001f)
            {
                x = 0f;
                y = 0f;
                z = 0f;
                return;
            }

            x /= length;
            y /= length;
            z /= length;
        }

        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);

        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);

        public static Vector3 operator *(Vector3 a, float d) => new Vector3(a.x * d, a.y * d, a.z * d);

        public static Vector3 operator /(Vector3 a, float d) => new Vector3(a.x / d, a.y / d, a.z / d);
    }
}
