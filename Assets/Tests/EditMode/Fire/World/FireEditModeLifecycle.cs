// Scope: EditMode fire test helper - deliver the MonoBehaviour lifecycle the editor never sends without [ExecuteAlways].
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Zombera.World.Fire;

namespace Zombera.Tests.Fire
{
    /// <summary>
    ///     The editor does not call Awake/OnEnable/OnDisable/OnDestroy/Update on scripts without
    ///     [ExecuteAlways] in EditMode, so AddComponent, SetActive and DestroyImmediate are inert.
    ///     These helpers invoke the same private methods by reflection, walking base types, so the
    ///     World tests drive the runtime order explicitly. Ticking still goes through TickNow.
    /// </summary>
    internal static class FireEditModeLifecycle
    {
        private const BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private static readonly HashSet<MonoBehaviour> Woken = new HashSet<MonoBehaviour>();

        public static void Awake(MonoBehaviour behaviour)
        {
            if (behaviour == null) return;
            Woken.Add(behaviour);
            Invoke(behaviour, "Awake");
        }

        public static void Enable(MonoBehaviour behaviour)
        {
            if (behaviour == null) return;
            Woken.Add(behaviour);
            Invoke(behaviour, "OnEnable");
        }

        public static void Disable(MonoBehaviour behaviour)
        {
            Invoke(behaviour, "OnDisable");
        }

        public static void Destroy(MonoBehaviour behaviour)
        {
            Invoke(behaviour, "OnDestroy");
        }

        /// <summary>Activates the root, then enables every fire host on it (children included).</summary>
        public static void Activate(GameObject root)
        {
            if (root == null) return;

            root.SetActive(true);
            var behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (var i = 0; i < behaviours.Length; i++)
            {
                if (!IsFireBehaviour(behaviours[i])) continue;
                Enable(behaviours[i]);
            }
        }

        /// <summary>Disables every fire host on the root (children included), then deactivates it.</summary>
        public static void Deactivate(GameObject root)
        {
            if (root == null) return;

            var behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (var i = 0; i < behaviours.Length; i++)
            {
                if (!IsFireBehaviour(behaviours[i])) continue;
                Disable(behaviours[i]);
            }

            root.SetActive(false);
        }

        /// <summary>Runs the lifecycle a real destroy would, then DestroyImmediate.</summary>
        public static void DestroyNow(GameObject root)
        {
            if (root == null) return;

            var behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (var i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (!IsFireBehaviour(behaviour) && !Woken.Contains(behaviour)) continue;
                Disable(behaviour);
                Destroy(behaviour);
                Woken.Remove(behaviour);
            }

            UnityEngine.Object.DestroyImmediate(root);
        }

        /// <summary>Runs OnDestroy on every woken behaviour still alive, then forgets them.</summary>
        public static void ReleaseAll()
        {
            if (Woken.Count == 0) return;

            var behaviours = new List<MonoBehaviour>(Woken);
            Woken.Clear();

            for (var i = 0; i < behaviours.Count; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null) continue;
                Destroy(behaviour);
            }
        }

        /// <summary>Creates the test director and delivers the Awake/OnEnable a live host would receive.</summary>
        public static FireDirector StartDirector()
        {
            var director = FireDirector.CreateForTests();
            Awake(director);
            Enable(director);
            return director;
        }

        private static bool IsFireBehaviour(MonoBehaviour behaviour)
        {
            return behaviour is FireDirector || behaviour is FireSource;
        }

        private static void Invoke(MonoBehaviour behaviour, string name)
        {
            if (behaviour == null) return;

            var method = Method(behaviour.GetType(), name);
            if (method == null) return;

            method.Invoke(behaviour, null);
        }

        private static MethodInfo Method(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                var method = current.GetMethod(name, PrivateInstance);
                if (method != null) return method;
            }

            return null;
        }
    }
}
