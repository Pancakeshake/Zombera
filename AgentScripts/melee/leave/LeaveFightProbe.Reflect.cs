// LeaveFightProbe.Reflect.cs - the one manifest of members the probe reaches by reflection (the click's
// internal disengage entry, the p8-only selection helper, the auto-engage suppression field the setup must
// hold, and the two animator-state reads that are reported but not limited). Preflight resolves EVERY
// entry at Start and returns the missing names, so a rename is a loud error report, never a silent false /
// skip. Runtime helpers throw MissingMemberException instead of returning null.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Zombera.Characters;
using Zombera.Systems;

public static partial class LeaveFightProbe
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

    // Keep in sync with tools/offline-melee/p7/reflectioncheck, which resolves the same manifest offline
    // against the assemblies compiled from the p8 tree.
    private static readonly ReflectedMember[] Reflected =
    {
        new("Zombera.Systems.PlayerInputController", "HandleDiscreteClickMoveStart", MemberKind.Method),
        new("Zombera.Systems.PlayerInputController", "TryDisengageSelectedMembersForMovement", MemberKind.Method),
        new("Zombera.Systems.PlayerInputController", "_suppressAutoEngageUntilAt", MemberKind.Field),
        new("Zombera.Combat.CombatEncounterManager", "TryGetEncounterOpponent", MemberKind.Method),
        new("Zombera.Characters.PlayerAnimationController", "isInCombatParameter", MemberKind.Field),
        new("Zombera.Characters.PlayerAnimationController", "_smoothedCombatLookAtWeight", MemberKind.Field),
        new("Zombera.Editor.PlayTest.PlayTestHarness", "Arm", MemberKind.Method),
        new("Zombera.Editor.PlayTest.PlayTestHarness", "Abort", MemberKind.Method)
    };

    private static readonly Dictionary<string, MemberInfo> Resolved = new Dictionary<string, MemberInfo>(8);
    private static readonly Dictionary<string, Type> ResolvedTypes = new Dictionary<string, Type>(4);
    private static string _preflightSummary = "not run";
    private static int _preflightChecked, _preflightMissing;

    /// <summary>Resolves every manifest entry, logs each, returns the missing "Type.Member" names.</summary>
    private static List<string> Preflight()
    {
        var missing = new List<string>(2);
        Resolved.Clear();
        ResolvedTypes.Clear();
        for (var i = 0; i < Reflected.Length; i++)
        {
            var entry = Reflected[i];
            var type = ResolveType(entry.TypeName);
            if (type == null)
            {
                missing.Add(entry.TypeName + " (type)");
                Debug.LogError("[LeaveFightProbe] preflight type MISSING " + entry.TypeName);
                continue;
            }
            var info = ResolveMember(type, entry);
            if (info == null)
            {
                missing.Add(entry.Key);
                Debug.LogError("[LeaveFightProbe] preflight member MISSING " + entry.Key + " (" + entry.Kind + ")");
                continue;
            }
            Resolved[entry.Key] = info;
            Debug.Log("[LeaveFightProbe] preflight ok " + entry.Key + " (" + entry.Kind + ")");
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
        var typeName = target != null ? target.GetType().FullName : "<null>";
        var key = typeName + "." + member;
        if (Resolved.TryGetValue(key, out var known)) return known;
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var info = target != null ? target.GetType().GetMember(member, all) : null;
        if (info == null || info.Length == 0)
            throw new MissingMemberException("reflected member missing (preflight did not cover it): " + key);
        return info[0];
    }

    /// <summary>The click's own disengage entry for the local path; the probe then issues MoveTo in the same order.</summary>
    private static void InvokeClickEntry(Vector3 groundPoint)
    {
        var info = Require(_input, "HandleDiscreteClickMoveStart");
        if (!(info is MethodInfo call)) throw new MissingMemberException("not a method: HandleDiscreteClickMoveStart");
        call.Invoke(_input, new object[] { groundPoint });
    }

    /// <summary>The p8 helper a selection click reaches after the squad order has been issued.</summary>
    private static void InvokeSelectionDisengage()
    {
        var info = Require(_input, "TryDisengageSelectedMembersForMovement");
        if (!(info is MethodInfo call)) throw new MissingMemberException("not a method: TryDisengageSelectedMembersForMovement");
        call.Invoke(_input, null);
    }

    private static float GetAutoEngageSuppress()
    {
        var info = Require(_input, "_suppressAutoEngageUntilAt");
        if (!(info is FieldInfo field)) throw new MissingMemberException("not a field: _suppressAutoEngageUntilAt");
        return field.GetValue(_input) is float value ? value : 0f;
    }

    private static void SetAutoEngageSuppress(float value)
    {
        if (_input == null) return;
        var info = Require(_input, "_suppressAutoEngageUntilAt");
        if (!(info is FieldInfo field)) throw new MissingMemberException("not a field: _suppressAutoEngageUntilAt");
        field.SetValue(_input, value);
    }

    /// <summary>
    ///     The encounter's other side: CombatEncounterManager.TryGetEncounterOpponent(unit, out opponent)
    ///     reads EncounterState.UnitA/UnitB (CombatEncounterManager.cs:201-218). For the initiator zombie it
    ///     is exactly the unit the fight was opened on; null means the zombie is not in a readable encounter.
    /// </summary>
    private static Unit EncounterOpponent(Unit unit)
    {
        if (_manager == null || unit == null) return null;
        var info = Require(_manager, "TryGetEncounterOpponent");
        if (!(info is MethodInfo call)) throw new MissingMemberException("not a method: TryGetEncounterOpponent");
        var args = new object[] { unit, null };
        var resolved = call.Invoke(_manager, args) is bool value && value;
        return resolved ? args[1] as Unit : null;
    }

    private static string GetInCombatParameter(PlayerAnimationController controller)
    {
        var info = Require(controller, "isInCombatParameter");
        if (!(info is FieldInfo field)) throw new MissingMemberException("not a field: isInCombatParameter");
        return field.GetValue(controller) as string;
    }

    private static float GetLookWeight(PlayerAnimationController controller)
    {
        var info = Require(controller, "_smoothedCombatLookAtWeight");
        if (!(info is FieldInfo field)) throw new MissingMemberException("not a field: _smoothedCombatLookAtWeight");
        return field.GetValue(controller) is float value ? value : -1f;
    }

    /// <summary>Animator combat-stance bool; REPORTED, not a pass criterion (initiator-only map).</summary>
    private static string StanceOf(Unit unit)
    {
        if (unit == null) return "notAvailable";
        var controller = unit.GetComponent<PlayerAnimationController>();
        if (controller == null) return "notApplicable";
        try
        {
            var parameter = GetInCombatParameter(controller);
            var animator = unit.GetComponentInChildren<Animator>();
            if (animator == null || string.IsNullOrEmpty(parameter)) return "notAvailable";
            return animator.GetBool(parameter) ? "true" : "false";
        }
        catch (Exception error) { return "error:" + error.GetType().Name; }
    }

    /// <summary>Combat look-at weight; REPORTED, not a pass criterion. -1 means not readable.</summary>
    private static float LookWeightOf(Unit unit)
    {
        if (unit == null) return -1f;
        var controller = unit.GetComponent<PlayerAnimationController>();
        if (controller == null) return -1f;
        try { return GetLookWeight(controller); }
        catch (Exception) { return -1f; }
    }


    /// <summary>
    ///     The harness entry points. Reached by reflection so the same merged probe compiles in
    ///     Assembly-CSharp-Editor, whose LIVE template has no ProjectReference to Zombera.Editor.
    /// </summary>
    private static string ArmHarness()
    {
        var type = ResolveType("Zombera.Editor.PlayTest.PlayTestHarness");
        if (type == null) throw new MissingMemberException("type missing: Zombera.Editor.PlayTest.PlayTestHarness");
        var method = type.GetMethod("Arm", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
            new[] { typeof(string), typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool) }, null);
        if (method == null) throw new MissingMemberException("PlayTestHarness.Arm(string,int,bool,bool,bool,bool)");
        return method.Invoke(null, new object[] { RunLabel, 5, false, false, false, true }) as string;
    }

    private static string AbortHarness()
    {
        var type = ResolveType("Zombera.Editor.PlayTest.PlayTestHarness");
        if (type == null) throw new MissingMemberException("type missing: Zombera.Editor.PlayTest.PlayTestHarness");
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        for (var i = 0; i < methods.Length; i++)
        {
            if (!string.Equals(methods[i].Name, "Abort", StringComparison.Ordinal) || methods[i].GetParameters().Length != 0) continue;
            return methods[i].Invoke(null, null) as string;
        }
        throw new MissingMemberException("PlayTestHarness.Abort()");
    }
    private static string ReflectionJson()
    {
        return "{ \"checked\": " + _preflightChecked + ", \"missing\": " + _preflightMissing +
               ", \"summary\": \"" + Escape(_preflightSummary) + "\" }";
    }
}
