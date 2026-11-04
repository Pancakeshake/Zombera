// CraftedItemsProbe.Reflect.cs - the one manifest of names this probe depends on, resolved at Start.
// A rename is a loud LogError plus `errors` naming it, never a silent false. The harness is reflected
// because Assembly-CSharp-Editor has no ProjectReference to Zombera.Editor in this compile base.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

public static partial class CraftedItemsProbe
{
    private enum MemberKind { Method, Property, Field }

    private sealed class ReflectedMember
    {
        public readonly string TypeName, Member;
        public readonly MemberKind Kind;
        public ReflectedMember(string typeName, string member, MemberKind kind) { TypeName = typeName; Member = member; Kind = kind; }
        public string Key => TypeName + "." + Member;
    }

    private static readonly ReflectedMember[] Reflected =
    {
        new("Zombera.Inventory.EquipmentSystem", "Equip", MemberKind.Method),
        new("Zombera.Inventory.EquipmentSystem", "Unequip", MemberKind.Method),
        new("Zombera.Inventory.EquipmentSystem", "GetEquippedItem", MemberKind.Method),
        new("Zombera.Combat.CombatEncounterManager", "TryRequestSwing", MemberKind.Method),
        new("Zombera.Combat.Melee.MeleeClassProfiles", "For", MemberKind.Method),
        new("Zombera.Data.MeleeWeaponData", "ResolveProfile", MemberKind.Method),
        new("Zombera.Inventory.ItemDefinition", "equippedWeaponData", MemberKind.Field),
        new("Zombera.Data.WeaponData", "meleeWeaponData", MemberKind.Field),
        new("Zombera.Data.MeleeWeaponData", "meleeClass", MemberKind.Field),
        new("Zombera.Characters.UnitHealth", "CurrentHealth", MemberKind.Property),
        new("Zombera.Systems.ZombieManager", "SpawnZombieWave", MemberKind.Method),
        new("Zombera.Systems.ZombieManager", "ResolveAmbientZombieTypeForSpawn", MemberKind.Method),
        new("Zombera.Systems.PlayerInputController", "_suppressAutoEngageUntilAt", MemberKind.Field),
        new("Zombera.Editor.PlayTest.PlayTestHarness", "Arm", MemberKind.Method),
        new("Zombera.Editor.PlayTest.PlayTestHarness", "Abort", MemberKind.Method)
    };

    private static readonly Dictionary<string, MemberInfo> Resolved = new Dictionary<string, MemberInfo>(16);
    private static readonly Dictionary<string, Type> ResolvedTypes = new Dictionary<string, Type>(8);

    private static List<string> Preflight()
    {
        var missing = new List<string>(2);
        Resolved.Clear();
        ResolvedTypes.Clear();
        for (var i = 0; i < Reflected.Length; i++)
        {
            var entry = Reflected[i];
            var type = ResolveType(entry.TypeName);
            if (type == null) { missing.Add(entry.TypeName + " (type)"); Debug.LogError("[CraftedItemsProbe] preflight type MISSING " + entry.TypeName); continue; }
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MemberInfo info = entry.Kind == MemberKind.Method ? type.GetMethod(entry.Member, all)
                : entry.Kind == MemberKind.Property ? type.GetProperty(entry.Member, all)
                : type.GetField(entry.Member, all);
            if (info == null) { missing.Add(entry.Key); Debug.LogError("[CraftedItemsProbe] preflight member MISSING " + entry.Key); continue; }
            Resolved[entry.Key] = info;
            Debug.Log("[CraftedItemsProbe] preflight ok " + entry.Key + " (" + entry.Kind + ")");
        }
        ResolveAutoEngageField(missing); // the one reflected field must also be a float, or the run refuses
        _preflightChecked = Reflected.Length;
        _preflightMissing = missing.Count;
        _preflightSummary = Reflected.Length + " members checked, " + missing.Count + " missing";
        return missing;
    }

    private static Type ResolveType(string name)
    {
        if (ResolvedTypes.TryGetValue(name, out var cached)) return cached;
        var type = Type.GetType(name + ", Zombera.Gameplay") ?? Type.GetType(name + ", Zombera.Core") ??
                   Type.GetType(name + ", Zombera.World") ?? Type.GetType(name + ", Assembly-CSharp") ?? FindInDomain(name);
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
            if (string.Equals(methods[i].Name, "Abort", StringComparison.Ordinal) && methods[i].GetParameters().Length == 0)
                return methods[i].Invoke(null, null) as string;
        throw new MissingMemberException("PlayTestHarness.Abort()");
    }

    /// <summary>
    ///     run_script compiles a fresh assembly per call; forward Collect/Stop/Start to the loaded
    ///     CraftedItemsProbe that owns the armed/recording run (p6 contract). A finished run is not a target.
    /// </summary>
    private static bool TryForwardToLiveRecorder(string method, out string result)
    {
        result = null;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        Type live = null;
        var liveAt = float.MinValue;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("CraftedItemsProbe", false);
            if (type == null || type == typeof(CraftedItemsProbe)) continue;
            var recording = type.GetField("_recording", statics);
            var started = type.GetField("_startedAt", statics);
            var stopped = type.GetField("_stopped", statics);
            var armedField = type.GetField("_armed", statics);
            var isRecording = recording != null && (bool)recording.GetValue(null);
            var startedAt = started != null ? (float)started.GetValue(null) : 0f;
            var isStopped = stopped != null && (bool)stopped.GetValue(null);
            var isArmed = armedField != null && (bool)armedField.GetValue(null);
            if (!(isRecording || (startedAt > 0f && !isStopped) || isArmed) || startedAt <= liveAt) continue;
            live = type;
            liveAt = startedAt;
        }
        if (live == null) return false;
        var call = live.GetMethod(method, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
        result = call == null
            ? "FORWARD FAILED: live recorder has no public static " + method + "()"
            : "FORWARDED to " + live.Assembly.GetName().Name + ": " + call.Invoke(null, null);
        return true;
    }
}
