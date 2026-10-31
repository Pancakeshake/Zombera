// Shared test plumbing: the private-method bridge Unity callbacks need, the FactionManager lifecycle, and
// the Unit stand-in factory. None of this replaces logic under test.
using System;
using System.Reflection;
using Zombera.Characters;
using Zombera.Factions;
using UnityEngine;

namespace Zombera.Logic.WantedFactionSave
{
    internal static class PrivateAccess
    {
        public static object Invoke(object target, string methodName, params object[] arguments)
        {
            var method = target.GetType().GetMethod(methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException(target.GetType().Name, methodName);
            return method.Invoke(target, arguments);
        }

        public static object InvokeStatic(Type type, string methodName, params object[] arguments)
        {
            var method = type.GetMethod(methodName,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException(type.Name, methodName);
            return method.Invoke(null, arguments);
        }
    }

    internal static class FactionManagerTestKit
    {
        // Awake/OnDestroy are Unity callbacks, so the offline suite invokes them explicitly.
        public static FactionManager NewManager()
        {
            DestroyManager();
            var manager = new FactionManager();
            PrivateAccess.Invoke(manager, "Awake");
            return manager;
        }

        public static void DestroyManager()
        {
            var manager = FactionManager.Instance;
            if (manager != null) PrivateAccess.Invoke(manager, "OnDestroy");
        }

        public static Unit NewUnit(UnitRole role, string factionId)
        {
            var host = new GameObject("unit");
            var unit = host.AddComponent<Unit>();
            unit.Role = role;

            var member = host.AddComponent<FactionMember>();
            member.EnsureSeededFromRole(role);
            if (!string.IsNullOrWhiteSpace(factionId)) member.SetFactionId(factionId);

            return unit;
        }
    }
}
