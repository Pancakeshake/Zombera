using System;
using System.Reflection;
using UnityEngine;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     Runs the MonoBehaviour lifecycle callbacks an EditMode test would otherwise never get.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     NEITHER <c>ContainerBehaviour</c> NOR <c>LootContainer</c> IS <c>[ExecuteAlways]</c> — nor should
    ///     be. In EditMode an <c>AddComponent</c> runs no <c>Awake</c> / <c>OnEnable</c>, so nothing
    ///     registers. Reflection invokes the real methods instead, exactly once, without changing runtime
    ///     code. In play mode Unity owns the lifecycle, so every entry point no-ops.
    ///     </para>
    /// </remarks>
    internal static class EditModeLifecycle
    {
        private const BindingFlags Flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>Invokes <c>Awake</c> then <c>OnEnable</c>, each only when the type declares one.</summary>
        public static void Start(Component component)
        {
            if (component == null || Application.isPlaying)
                return;

            Invoke(component, "Awake");
            Invoke(component, "OnEnable");
        }

        /// <summary>Invokes <c>OnDisable</c> when the type declares one.</summary>
        public static void Stop(Component component)
        {
            if (component == null || Application.isPlaying)
                return;

            Invoke(component, "OnDisable");
        }

        private static void Invoke(Component component, string methodName)
        {
            for (var type = component.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
            {
                var method = type.GetMethod(methodName, Flags, null, Type.EmptyTypes, null);
                if (method == null)
                    continue;

                method.Invoke(component, null);
                return;
            }
        }
    }
}
