// Editor probe for direct-control firearms: EquipFirearm / FireOn-FireOff / AimOn-AimOff / AimAhead / Status / Clear.
// One run_script call per entry; synthetic flags are set by name (reflection) so this compiles standalone.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Data;
using Zombera.Systems;

namespace AgentScripts
{
    public static class DirectFirearmProbe
    {
        private const string RegistryTypeName = "Zombera.Characters.DirectControl.DirectControlRegistry";
        private const string DefenseTypeName = "Zombera.Characters.DirectControl.UnitDirectDefense";
        private const string SyntheticTypeName = "Zombera.World.Input.DirectControlSyntheticInput";
        private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        public static string EquipFirearm()
        {
            var refusal = RequirePlayMode();
            if (refusal != null) return refusal;
            var unit = ResolveControlledUnit();
            if (unit == null) return "[FAIL] no controlled unit: select one and enter direct control first (SelectOne)";
            var weapon = unit.GetComponent<WeaponSystem>();
            if (weapon == null) return $"[FAIL] controlled unit '{unit.name}' has no WeaponSystem";

            var path = FindFirstFirearmAssetPath();
            if (path == null) return "[FAIL] no WeaponData asset with IsFirearm in the project";
            var asset = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
            if (asset == null) return $"[FAIL] could not load WeaponData at '{path}'";

            weapon.EquipWeapon(asset);
            return $"equipped '{asset.name}' from '{path}' -> HasFirearmEquipped={weapon.HasFirearmEquipped}";
        }

        public static string FireOn() => SetSynthetic("FireOn: Enabled=true FireHeld=true",
            ("Enabled", true), ("FireHeld", true));
        public static string FireOff() => SetSynthetic("FireOff: Enabled=true FireHeld=false",
            ("Enabled", true), ("FireHeld", false));
        public static string AimOn() => SetSynthetic("AimOn: Enabled=true BlockHeld=true",
            ("Enabled", true), ("BlockHeld", true));
        public static string AimOff() => SetSynthetic("AimOff: Enabled=true BlockHeld=false",
            ("Enabled", true), ("BlockHeld", false));

        /// <summary>Deterministic aim: 15 m straight ahead of the unit instead of wherever the OS cursor is.</summary>
        public static string AimAhead()
        {
            var refusal = RequirePlayMode();
            if (refusal != null) return refusal;
            var unit = ResolveControlledUnit();
            if (unit == null) return "[FAIL] no controlled unit: select one and enter direct control first (SelectOne)";

            var aimPoint = unit.transform.position + unit.transform.forward * 15f;
            return SetSynthetic($"AimAhead: Enabled=true AimOverride=true AimPoint={Format(aimPoint)} (forward 15 m)",
                ("Enabled", true), ("AimOverride", true), ("AimPoint", aimPoint));
        }

        public static string Clear() => SetSynthetic("Clear: FireHeld=false BlockHeld=false AimOverride=false",
            ("FireHeld", false), ("BlockHeld", false), ("AimOverride", false));

        public static string Status()
        {
            var sb = new StringBuilder(512);
            var unit = ResolveControlledUnit();
            if (unit == null) return "[FAIL] no controlled unit: select one and enter direct control first (SelectOne)";

            var weapon = unit.GetComponent<WeaponSystem>();
            if (weapon == null) sb.AppendLine("[firearm] <no WeaponSystem>");
            else sb.AppendLine($"[firearm] has={weapon.HasFirearmEquipped} aiming={weapon.IsAiming} " +
                               $"reloading={weapon.IsReloading} loaded={weapon.LoadedRounds} " +
                               $"reserve={weapon.ReserveRounds} aimMult={weapon.AimMoveSpeedMultiplier:F2}");

            sb.AppendLine($"[defense] IsBlocking={Describe(ReadDefenseBlocking(unit))}");
            sb.AppendLine($"[agent] speed={AgentSpeed(unit):F2}");
            sb.AppendLine($"[facing] delta={FacingDelta(unit, weapon):F1}");
            return sb.ToString().TrimEnd();
        }

        private static Unit ResolveControlledUnit()
        {
            var registry = FindType(RegistryTypeName);
            if (registry != null && ReadStaticBool(registry, "HasActive") == true &&
                ReadStaticMember(registry, "Current") is Unit current && current != null) return current;

            var manager = SquadManager.HasInstance
                ? SquadManager.Instance
                : UnityEngine.Object.FindFirstObjectByType<SquadManager>(FindObjectsInactive.Include);
            if (manager == null) return null;

            var selected = manager.SelectedMembers;
            return selected.Count == 1 && selected[0] != null ? selected[0].Unit : null;
        }

        private static string FindFirstFirearmAssetPath()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:WeaponData"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var data = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
                if (data != null && data.IsFirearm) return path;
            }

            return null;
        }

        private static bool? ReadDefenseBlocking(Unit unit)
        {
            var type = FindType(DefenseTypeName);
            if (type == null) return null;
            return ReadBoolMember(unit.GetComponent(type), "IsBlocking");
        }

        private static float AgentSpeed(Unit unit)
        {
            var agent = unit.GetComponent<UnityEngine.AI.NavMeshAgent>();
            return agent != null ? agent.velocity.magnitude : 0f;
        }

        /// <summary>Signed yaw from the unit's forward to the flat direction of the weapon's current aim point.</summary>
        private static float FacingDelta(Unit unit, WeaponSystem weapon)
        {
            if (weapon == null) return 0f;
            var toAim = weapon.AimPoint - unit.transform.position;
            toAim.y = 0f;
            if (toAim.sqrMagnitude <= 0.0001f) return 0f;
            return Vector3.SignedAngle(unit.transform.forward, toAim, Vector3.up);
        }

        private static string SetSynthetic(string summary, params (string Field, object Value)[] fields)
        {
            var refusal = RequirePlayMode();
            if (refusal != null) return refusal;
            var type = FindType(SyntheticTypeName);
            if (type == null) return $"[FAIL] type '{SyntheticTypeName}' not in any loaded assembly";
            foreach (var (field, value) in fields)
            {
                var info = type.GetField(field, StaticFlags);
                if (info == null) return $"[FAIL] field '{field}' not found on {SyntheticTypeName}";
                info.SetValue(null, value);
            }

            return "synthetic " + summary;
        }

        private static string RequirePlayMode() => Application.isPlaying ? null : "[FAIL] not in play mode";
        private static string Describe(bool? value) => value.HasValue ? value.Value.ToString() : "?";
        private static string Format(Vector3 value) => value.ToString("F2");

        private static Type FindType(string fullName)
        {
            Type match = null;
            var leaf = fullName.Substring(fullName.LastIndexOf('.') + 1);
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var exact = assembly.GetType(fullName, false);
                if (exact != null) return exact;
                if (match != null) continue;
                foreach (var candidate in SafeGetTypes(assembly))
                    if (candidate != null && candidate.Name == leaf) { match = candidate; break; }
            }

            return match;
        }

        private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException exception) { return Array.FindAll(exception.Types, type => type != null); }
        }

        private static object ReadStaticMember(Type type, string member)
        {
            var property = type.GetProperty(member, StaticFlags);
            if (property != null && property.CanRead) return property.GetValue(null);
            var field = type.GetField(member, StaticFlags);
            return field != null ? field.GetValue(null) : null;
        }

        private static bool? ReadStaticBool(Type type, string member) => AsBool(ReadStaticMember(type, member));
        private static bool? ReadBoolMember(object target, string member)
        {
            if (target == null) return null;
            var type = target.GetType();
            var property = type.GetProperty(member, InstanceFlags);
            if (property != null && property.CanRead) return AsBool(property.GetValue(target));
            var field = type.GetField(member, InstanceFlags);
            return field != null ? AsBool(field.GetValue(target)) : null;
        }

        private static bool? AsBool(object value) => value is bool flag ? flag : null;
    }
}
