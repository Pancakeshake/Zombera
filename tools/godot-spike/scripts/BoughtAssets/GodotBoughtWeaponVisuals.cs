// GodotBoughtWeaponVisuals.cs — Reusable runtime visual catalog binding all 14 bought 3D weapon
// .glb models (firearms, crossbow, RPG, melee) via GodotBoughtGlbLoader with real-world metric scale.
// Lives in BoughtAssets/ so G49 AdvancedCombat and melee/ranged renderers share it without touching Ballistics/.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct BoughtWeaponSpec
    {
        public readonly string Id;
        public readonly float TargetHeightM;
        public readonly float YawDeg;

        public BoughtWeaponSpec(string id, float targetHeightM, float yawDeg = 0f)
        {
            Id = id;
            TargetHeightM = targetHeightM;
            YawDeg = yawDeg;
        }
    }

    public static class GodotBoughtWeaponVisuals
    {
        private static readonly BoughtWeaponSpec[] Specs =
        {
            new("glock", 0.14f),
            new("revolver", 0.15f),
            new("shotgun", 0.20f),
            new("uzi", 0.24f),
            new("m14", 0.22f),
            new("lmg", 0.36f),
            new("50_cal", 0.42f),
            new("rocket_propelled_rifl", 0.30f),
            new("crossbow", 0.30f),
            new("katana", 1.05f),
            new("fire_axe", 0.78f),
            new("sledgehammer", 0.90f),
            new("fryingpan", 0.10f),
            new("pool_cue", 1.35f)
        };

        private static readonly Dictionary<string, BoughtWeaponSpec> SpecById = BuildSpecMap();
        private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["pistol"] = "glock",
            ["9mm"] = "glock",
            ["handgun"] = "glock",
            ["magnum"] = "revolver",
            ["pump_shotgun"] = "shotgun",
            ["smg"] = "uzi",
            ["rifle"] = "m14",
            ["assault_rifle"] = "m14",
            ["machinegun"] = "lmg",
            ["sniper"] = "50_cal",
            ["50cal"] = "50_cal",
            ["rpg"] = "rocket_propelled_rifl",
            ["launcher"] = "rocket_propelled_rifl",
            ["bow"] = "crossbow",
            ["compound_bow"] = "crossbow",
            ["sword"] = "katana",
            ["axe"] = "fire_axe",
            ["hammer"] = "sledgehammer",
            ["pan"] = "fryingpan",
            ["cue"] = "pool_cue"
        };

        public static int CatalogCount => Specs.Length;
        public static IReadOnlyList<BoughtWeaponSpec> AllSpecs => Specs;

        public static string ResolveWeaponId(string weaponId)
        {
            if (string.IsNullOrWhiteSpace(weaponId)) return "";
            var key = weaponId.Trim().ToLowerInvariant();
            if (SpecById.ContainsKey(key)) return key;
            return Aliases.TryGetValue(key, out var mapped) ? mapped : key;
        }

        public static bool TryGetWeaponMesh(ZomberaAssetPaths paths, string weaponId, out ArrayMesh mesh)
        {
            mesh = null;
            var id = ResolveWeaponId(weaponId);
            if (!SpecById.TryGetValue(id, out var spec)) return false;
            return GodotBoughtGlbLoader.TryGetNormalizedMesh(paths, "weapons", spec.Id, spec.TargetHeightM, out mesh, spec.YawDeg);
        }

        public static bool TryAttachWeaponNode(
            ZomberaAssetPaths paths, Node3D parent, string weaponId, out Node3D node, bool castShadow = false)
        {
            node = null;
            if (parent == null) return false;
            var id = ResolveWeaponId(weaponId);
            if (!SpecById.TryGetValue(id, out var spec)) return false;
            if (!GodotBoughtGlbLoader.TryInstantiateNormalizedNode(
                paths, "weapons", spec.Id, spec.TargetHeightM, out node, spec.YawDeg, castShadow))
                return false;
            parent.AddChild(node);
            return true;
        }

        public static int PreloadAllWeapons(ZomberaAssetPaths paths)
        {
            var loaded = 0;
            for (var i = 0; i < Specs.Length; i++)
            {
                if (GodotBoughtGlbLoader.TryGetNormalizedMesh(
                    paths, "weapons", Specs[i].Id, Specs[i].TargetHeightM, out _, Specs[i].YawDeg))
                    loaded++;
            }
            return loaded;
        }

        private static Dictionary<string, BoughtWeaponSpec> BuildSpecMap()
        {
            var map = new Dictionary<string, BoughtWeaponSpec>(Specs.Length, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < Specs.Length; i++) map[Specs[i].Id] = Specs[i];
            return map;
        }
    }
}
