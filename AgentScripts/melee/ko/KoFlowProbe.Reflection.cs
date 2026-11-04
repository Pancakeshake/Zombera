// KoFlowProbe.Reflection.cs - the one place the probe touches members the LIVE editor-compile reference
// may not carry yet (the p7a/p7c additions) and the HUD's private panel fields. Everything is listed in
// ONE manifest; Preflight resolves every entry at Start and returns the missing names, so a renamed or
// absent member is a scenario `error`, never a silent false / skip / pass. Runtime helpers throw
// MissingMemberException instead of returning false.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Interaction;
using Zombera.UI;

public static partial class KoFlowProbe
{
    private enum MemberKind { Method, Property, Field }

    private sealed class ReflectedMember
    {
        public readonly string TypeName;
        public readonly string Member;
        public readonly MemberKind Kind;

        public ReflectedMember(string typeName, string member, MemberKind kind)
        {
            TypeName = typeName;
            Member = member;
            Kind = kind;
        }

        public string Key => TypeName + "." + Member;
    }

    // Keep in sync with tools/offline-melee/p7/reflectioncheck (the compiled harness asserts the same set).
    private static readonly ReflectedMember[] Reflected =
    {
        new("Zombera.Combat.UnitKnockout", "Apply", MemberKind.Method),
        new("Zombera.Combat.UnitKnockout", "Wake", MemberKind.Method),
        new("Zombera.Combat.UnitKnockout", "IsOut", MemberKind.Property),
        new("Zombera.Combat.UnitKnockout", "IsGettingUp", MemberKind.Property),
        new("Zombera.Combat.UnitKnockout", "CanLoot", MemberKind.Property),
        new("Zombera.Combat.UnitRestraint", "GetOrAdd", MemberKind.Method),
        new("Zombera.Combat.UnitRestraint", "TryTie", MemberKind.Method),
        new("Zombera.Combat.UnitRestraint", "TryFree", MemberKind.Method),
        new("Zombera.Combat.UnitRestraint", "IsTied", MemberKind.Property),
        new("Zombera.Combat.CombatEncounterManager", "TryKillIncapacitated", MemberKind.Method),
        new("Zombera.Systems.PlayerInputController", "_suppressAutoEngageUntilAt", MemberKind.Field),
        new("Zombera.Systems.SquadAutoEngage", "enabled", MemberKind.Property),
        new("Zombera.World.Spawning.SurvivorSpawner", "SpawnSingle", MemberKind.Method),
        new("Zombera.Interaction.KoBodyInteractionProvider", "LootService", MemberKind.Property),
        new("Zombera.Interaction.KoBodyInteractionProvider", "ChoicePresenter", MemberKind.Property),
        new("Zombera.Interaction.KoBodyInteractionProvider", "_loggedMissingLoot", MemberKind.Field),
        new("Zombera.Economy.Host.EconomyService", "IsDowned", MemberKind.Method),
        new("Zombera.UI.WorldHUDController", "_koChoiceButtons", MemberKind.Field),
        new("Zombera.UI.WorldHUDController", "_koChoiceOptions", MemberKind.Field),
        new("Zombera.UI.WorldHUDController", "_koChoiceVisible", MemberKind.Field),
        new("Zombera.UI.WorldHUDController", "HideKoBodyChoicePanel", MemberKind.Method),
        new("Zombera.UI.WorldHUDController", "TickKoBodyChoicePanel", MemberKind.Method)
    };

    private static readonly Dictionary<string, MemberInfo> Resolved = new Dictionary<string, MemberInfo>(32);
    private static readonly Dictionary<string, Type> ResolvedTypes = new Dictionary<string, Type>(8);

    /// <summary>
    ///     Resolves every manifest entry and logs one line per member, then a summary. Returns the missing
    ///     "Type.Member" names (empty means the whole manifest resolved).
    /// </summary>
    private static List<string> Preflight()
    {
        var missing = new List<string>(4);
        Resolved.Clear();
        ResolvedTypes.Clear();
        for (var i = 0; i < Reflected.Length; i++)
        {
            var entry = Reflected[i];
            var type = ResolveType(entry.TypeName);
            if (type == null)
            {
                missing.Add(entry.TypeName + " (type)");
                Debug.LogError("[KoFlowProbe] preflight type MISSING " + entry.TypeName);
                continue;
            }
            var info = ResolveMember(type, entry);
            if (info == null)
            {
                missing.Add(entry.Key);
                Debug.LogError("[KoFlowProbe] preflight member MISSING " + entry.Key + " (" + entry.Kind + ")");
                continue;
            }
            Resolved[entry.Key] = info;
            Debug.Log("[KoFlowProbe] preflight ok " + entry.Key + " (" + entry.Kind + ")");
        }
        _preflightChecked = Reflected.Length;
        _preflightMissing = missing.Count;
        _preflightSummary = Reflected.Length + " members checked, " + missing.Count + " missing";
        return missing;
    }

    private static Type ResolveType(string name)
    {
        if (ResolvedTypes.TryGetValue(name, out var cached)) return cached;
        var type = Type.GetType(name + ", Zombera.Gameplay") ??
                   Type.GetType(name + ", Zombera.World") ??
                   Type.GetType(name + ", Zombera.Core") ??
                   Type.GetType(name + ", Assembly-CSharp") ??
                   FindInDomain(name);
        if (type != null) ResolvedTypes[name] = type;
        return type;
    }

    private static Type FindInDomain(string name)
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        for (var i = 0; i < assemblies.Length; i++)
        {
            var type = assemblies[i].GetType(name, false);
            if (type != null) return type;
        }
        return null;
    }

    private static MemberInfo ResolveMember(Type type, ReflectedMember entry)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        switch (entry.Kind)
        {
            case MemberKind.Method: return type.GetMethod(entry.Member, all);
            case MemberKind.Property: return type.GetProperty(entry.Member, all);
            default: return type.GetField(entry.Member, all);
        }
    }

    private static MemberInfo Require(object target, string member)
    {
        return Require(target != null ? target.GetType().FullName : "<null>", target != null ? target.GetType() : null, member);
    }

    private static MemberInfo Require(string typeName, Type type, string member)
    {
        var key = typeName + "." + member;
        if (Resolved.TryGetValue(key, out var known)) return known;
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var info = type?.GetMember(member, all);
        if (info == null || info.Length == 0)
            throw new MissingMemberException("reflected member missing (preflight did not cover it): " + key);
        return info[0];
    }

    private static bool GetBool(object target, string property)
    {
        var info = Require(target, property);
        if (info is PropertyInfo prop && prop.GetValue(target) is bool p) return p;
        if (info is FieldInfo field && field.GetValue(target) is bool f) return f;
        throw new MissingMemberException("not a bool member: " + property);
    }

    private static object GetStatic(string typeName, string member)
    {
        var info = Require(typeName, ResolveType(typeName), member);
        if (info is FieldInfo field) return field.GetValue(null);
        if (info is PropertyInfo prop) return prop.GetValue(null);
        throw new MissingMemberException("not a field/property: " + typeName + "." + member);
    }

    private static object GetInstance(object target, string member)
    {
        if (target == null) return null;
        var info = Require(target, member);
        if (info is FieldInfo field) return field.GetValue(target);
        if (info is PropertyInfo prop) return prop.GetValue(target);
        throw new MissingMemberException("not a field/property: " + member);
    }

    private static bool InvokeBool(object target, string method, params object[] args)
    {
        var info = Require(target, method);
        if (!(info is MethodInfo call)) throw new MissingMemberException("not a method: " + method);
        return call.Invoke(target, args) is bool result && result;
    }

    private static void InvokeVoid(object target, string method, params object[] args)
    {
        var info = Require(target, method);
        if (!(info is MethodInfo call)) throw new MissingMemberException("not a method: " + method);
        call.Invoke(target, args);
    }

    /// <summary>The real UnitRestraint component (p7c-only type), or a loud failure.</summary>
    private static object GetRestraint(Unit unit)
    {
        const string typeName = "Zombera.Combat.UnitRestraint";
        var type = ResolveType(typeName);
        var method = Require(typeName, type, "GetOrAdd") as MethodInfo;
        if (method == null) throw new MissingMemberException(typeName + ".GetOrAdd");
        return method.Invoke(null, new object[] { unit });
    }

    private static string ReflectionJson()
    {
        return "{ \"checked\": " + _preflightChecked + ", \"missing\": " + _preflightMissing +
               ", \"summary\": \"" + Escape(_preflightSummary) + "\" }";
    }
}
