// Attempt-1 probe for Brief 03: does a type declared in the SAME namespace as the linked code bind
// before a `using UnityEngine;` import, and are CoreModule members usable on uninitialised
// MonoBehaviour-derived instances? Throwaway evidence only; not part of the test run.

using System;
using System.Runtime.CompilerServices;

namespace Probe.Combat
{
    using UnityEngine;

    internal static class Time
    {
        public static float time => 42f;
        public static float deltaTime => 0.5f;
    }

    internal sealed class ProbeBehaviour : MonoBehaviour
    {
        public float Plain = 7f;
    }

    internal static class Program
    {
        private static void Main()
        {
            Console.WriteLine($"shadowed Time.time = {Time.time} (expect 42)");

            var probe = (ProbeBehaviour)RuntimeHelpers.GetUninitializedObject(typeof(ProbeBehaviour));
            Console.WriteLine($"uninitialised field = {probe.Plain}");

            Try("probe == null", () => (probe == null).ToString());
            Try("probe.transform", () => probe.transform.ToString());
            Try("probe.GetComponent<ProbeBehaviour>()", () => probe.GetComponent<ProbeBehaviour>()?.ToString() ?? "null");

            var go = (GameObject)RuntimeHelpers.GetUninitializedObject(typeof(GameObject));
            Try("go.GetComponent<ProbeBehaviour>()", () => go.GetComponent<ProbeBehaviour>()?.ToString() ?? "null");
            Try("go.name", () => go.name ?? "null");
        }

        private static void Try(string label, Func<string> action)
        {
            try
            {
                Console.WriteLine($"{label} -> {action()}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"{label} THREW {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
