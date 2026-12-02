// GodotBoughtWeaponVisuals.cs — Reusable runtime visual catalog binding all 14 bought 3D weapon
// .glb models (firearms, crossbow, RPG, melee) via GodotBoughtGlbLoader with real-world metric scale.
// Lives in BoughtAssets/ so G49 AdvancedCombat and melee/ranged renderers share it without touching Ballistics/.

using System;
using System.Collections.Generic;
using System.IO;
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
            new("glock", 0.18f),
            new("revolver", 0.19f),
            new("shotgun", 0.24f),
            new("uzi", 0.25f),
            new("m14", 0.26f),
            new("lmg", 0.36f),
            new("50_cal", 0.42f),
            new("rocket_propelled_rifl", 0.32f),
            new("crossbow", 0.32f),
            new("katana", 1.05f),
            new("fire_axe", 0.88f),
            new("sledgehammer", 0.92f),
            new("fryingpan", 0.14f),
            new("pool_cue", 1.35f)
        };

        private static readonly Dictionary<string, string> CombatFallbackFiles = new(StringComparer.OrdinalIgnoreCase)
        {
            ["glock"] = "pistol.glb", ["revolver"] = "pistol.glb", ["uzi"] = "pistol.glb",
            ["m14"] = "rifle.glb", ["shotgun"] = "rifle.glb", ["lmg"] = "assault_rifle.glb", ["50_cal"] = "rifle.glb",
            ["crossbow"] = "bow.glb", ["fire_axe"] = "fire_axe.glb", ["katana"] = "katana.glb",
            ["sledgehammer"] = "sledgehammer.glb", ["pool_cue"] = "polearm.glb"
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
            ["assault_rifle"] = "assault_rifle",
            ["machinegun"] = "lmg",
            ["sniper"] = "50_cal",
            ["50cal"] = "50_cal",
            ["rpg"] = "rocket_propelled_rifl",
            ["launcher"] = "rocket_propelled_rifl",
            ["bow"] = "crossbow",
            ["compound_bow"] = "crossbow",
            ["sword"] = "sword_1h",
            ["sword_1h"] = "sword_1h",
            ["axe"] = "fire_axe",
            ["hammer"] = "sledgehammer",
            ["pan"] = "fryingpan",
            ["cue"] = "pool_cue",
            ["polearm"] = "polearm",
            ["shield"] = "shield",
            ["grenade"] = "grenade"
        };

        public static int CatalogCount => Specs.Length;
        public static IReadOnlyList<BoughtWeaponSpec> AllSpecs => Specs;

        public static string ResolveWeaponId(string weaponId)
        {
            if (string.IsNullOrWhiteSpace(weaponId)) return "";
            var key = weaponId.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            if (key.StartsWith("weapon_", StringComparison.Ordinal)) key = key.Substring(7);
            if (SpecById.ContainsKey(key)) return key;
            return Aliases.TryGetValue(key, out var mapped) ? mapped : key;
        }

        public static bool TryGetWeaponMesh(ZomberaAssetPaths paths, string weaponId, out ArrayMesh mesh)
        {
            mesh = null;
            var id = ResolveWeaponId(weaponId);
            if (SpecById.TryGetValue(id, out var spec)
                && GodotBoughtGlbLoader.TryGetNormalizedMesh(paths, "weapons", spec.Id, spec.TargetHeightM, out mesh, spec.YawDeg)
                && mesh != null)
            {
                GodotOrchWeaponCatalog.ApplyPbrToArrayMesh(mesh, id);
                return true;
            }
            return GodotOrchWeaponCatalog.TryGetOrchWeaponMesh(paths, weaponId, out mesh);
        }

        public static bool TryAttachWeaponNode(
            ZomberaAssetPaths paths, Node3D parent, string weaponId, out Node3D node, bool castShadow = false)
        {
            node = null;
            if (parent == null) return false;
            var id = ResolveWeaponId(weaponId);
            // Prefer dual-surface PBR grip-pivoted Orch Combat Lab GLBs (fire_axe, katana, sword_1h, etc.)
            // over untextured flat-white single-surface bought-assets weapon GLBs.
            if (GodotOrchWeaponCatalog.TryInstantiateOrchWeapon(paths, weaponId, out node, out _, castShadow) && node != null)
            {
                parent.AddChild(node);
                return true;
            }
            if (!SpecById.TryGetValue(id, out var spec)) return false;
            if (!GodotBoughtGlbLoader.TryInstantiateNormalizedNode(paths, "weapons", spec.Id, spec.TargetHeightM, out node, spec.YawDeg, castShadow)
                && !TryInstantiateCombatWeaponFallback(paths, spec, out node, castShadow))
                return false;
            GodotOrchWeaponCatalog.ApplyWeaponPbrMaterials(node, spec.Id);
            parent.AddChild(node);
            return true;
        }

        private static bool TryInstantiateCombatWeaponFallback(ZomberaAssetPaths paths, BoughtWeaponSpec spec, out Node3D node, bool castShadow)
        {
            node = null;
            if (string.IsNullOrWhiteSpace(paths?.CombatAssetsDir) || !CombatFallbackFiles.TryGetValue(spec.Id, out var file)) return false;
            var glbPath = Path.Combine(paths.CombatAssetsDir, "weapons", file);
            if (!File.Exists(glbPath)) return false;
            var scene = GodotGlbMeshExtractor.LoadScene(glbPath);
            if (scene == null) return false;
            var meshes = new List<MeshInstance3D>(4);
            GodotGlbMeshExtractor.CollectAll(scene, meshes);
            var shadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            for (var i = 0; i < meshes.Count; i++) meshes[i].CastShadow = shadow;
            GodotOrchWeaponCatalog.ApplyWeaponPbrMaterials(scene, spec.Id);
            scene.Name = $"CombatWpn_{spec.Id}";
            node = scene;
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
