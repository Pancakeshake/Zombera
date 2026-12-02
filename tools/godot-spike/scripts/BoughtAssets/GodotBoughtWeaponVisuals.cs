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

        // Forensically measured post-GodotBoughtGlbLoader (XZ-centered, minY=0, height=TargetHeightM) calibrations
        // mapping all 14 bought-assets weapon GLBs into canonical weapon space (+Y barrel/shaft, +X slide-up/edge).
        private static readonly Dictionary<string, WeaponAxisCalibration> BoughtCalibrations = new(StringComparer.OrdinalIgnoreCase)
        {
            ["glock"] = new(Vector3.Left, Vector3.Up, new(0.095f, 0.055f, 0f), new(0.092f, 0.234f, 0f), Vector3.Zero, true, false),
            ["revolver"] = new(Vector3.Left, Vector3.Up, new(0.140f, 0.058f, 0f), new(0.098f, 0.353f, 0f), Vector3.Zero, true, false),
            ["uzi"] = new(Vector3.Left, Vector3.Up, new(0.040f, 0.075f, 0f), new(0.125f, 0.288f, 0f), Vector3.Zero, true, false),
            ["shotgun"] = new(Vector3.Left, Vector3.Up, new(0.280f, 0.085f, 0f), new(0.115f, 1.007f, 0f), Vector3.Zero, true, false),
            ["m14"] = new(Vector3.Left, Vector3.Up, new(0.260f, 0.090f, 0f), new(0.115f, 0.967f, 0f), Vector3.Zero, true, false),
            ["lmg"] = new(Vector3.Left, Vector3.Up, new(0.160f, 0.140f, 0f), new(0.155f, 0.647f, 0f), Vector3.Zero, true, false),
            ["50_cal"] = new(Vector3.Left, Vector3.Up, new(0.240f, 0.160f, 0f), new(0.130f, 0.915f, 0f), Vector3.Zero, true, false),
            ["crossbow"] = new(Vector3.Left, Vector3.Up, new(0.180f, 0.110f, 0f), new(0.095f, 0.662f, 0f), Vector3.Zero, true, false),
            ["rocket_propelled_rifl"] = new(Vector3.Left, Vector3.Up, new(0.020f, 0.070f, 0f), new(0.125f, 0.840f, 0f), Vector3.Zero, true, false),
            ["fryingpan"] = new(Vector3.Left, Vector3.Up, new(0.250f, 0.080f, 0f), new(0f, 0.610f, 0f), new(0f, 0.250f, 0f), false, true),
            ["fire_axe"] = new(Vector3.Up, Vector3.Left, new(0f, 0.280f, 0f), new(0.140f, 0.600f, 0f), new(0f, 0.420f, 0f), false, true),
            ["katana"] = new(Vector3.Up, Vector3.Back, new(0f, 0.180f, 0f), new(0f, 0.870f, 0f), new(0f, 0.200f, 0f), false, true),
            ["sledgehammer"] = new(Vector3.Up, Vector3.Right, new(0f, 0.280f, 0f), new(0f, 0.640f, 0f), new(0f, 0.440f, 0f), false, true),
            ["pool_cue"] = new(new Vector3(0f, 0.794f, -0.608f), Vector3.Right, new(0f, 0.300f, 0.230f), new(0f, 1.150f, 0f), new(0f, 0.700f, 0f), false, true)
        };

        public static IReadOnlyDictionary<string, WeaponAxisCalibration> AllBoughtCalibrations => BoughtCalibrations;

        public static bool TryGetBoughtCalibration(string weaponId, out WeaponAxisCalibration cal)
        {
            var id = ResolveWeaponId(weaponId);
            if (!string.IsNullOrEmpty(id) && BoughtCalibrations.TryGetValue(id, out cal)) return true;
            cal = default;
            return false;
        }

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
            var usedBought = GodotBoughtGlbLoader.TryInstantiateNormalizedNode(paths, "weapons", spec.Id, spec.TargetHeightM, out var rawNode, spec.YawDeg, castShadow);
            if (!usedBought && !TryInstantiateCombatWeaponFallback(paths, spec, out rawNode, castShadow))
                return false;
            GodotOrchWeaponCatalog.ApplyWeaponPbrMaterials(rawNode, spec.Id);
            if (usedBought && BoughtCalibrations.TryGetValue(spec.Id, out var boughtCal))
                node = GodotWeaponGripModifier.WrapCanonicalWeapon(rawNode, $"BoughtWpn_{spec.Id}", boughtCal, 1f);
            else if (!usedBought && GodotOrchWeaponCatalog.TryGetCalibration(spec.Id, out var orchCal))
                node = GodotWeaponGripModifier.WrapCanonicalWeapon(rawNode, $"CombatWpn_{spec.Id}", orchCal, 1f);
            else
                node = rawNode;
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
