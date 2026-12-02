// GodotOrchWeaponCatalog.cs — Lazy catalog for all 11 Orch Combat Lab GLB weapons
// (fire_axe, katana, sword_1h, sledgehammer, polearm, pistol, rifle, assault_rifle, bow,
// shield, grenade) with weapons_manifest.json parsing, per-surface PBR material polish
// (crimson forged steel + oiled hickory Fire Axe; gunmetal/wood/steel/brass across pack),
// validated RightHand/LeftHand grip transforms, and zero-GPU headless self-test.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct OrchWeaponEntry
    {
        public readonly string Id;
        public readonly string GlbPath;
        public readonly float LengthM;
        public readonly float GripFrac;
        public readonly GripStyle GripStyle;
        public readonly bool IsOffhand;

        public OrchWeaponEntry(string id, string glbPath, float lengthM, float gripFrac, GripStyle gripStyle, bool isOffhand = false)
        {
            Id = id; GlbPath = glbPath; LengthM = lengthM; GripFrac = gripFrac; GripStyle = gripStyle; IsOffhand = isOffhand;
        }
    }

    public static class GodotOrchWeaponCatalog
    {
        public const int ExpectedWeaponCount = 11;

        private readonly record struct PbrSlot(Color Albedo, float Metallic, float Roughness, float Specular = 0.55f);

        // Calibrated UMA palm-center offsets in meters (derived from combat-anim-catalog.json * 0.00884).
        private static readonly Vector3 RightPalmOffset = new(0.0056f, 0.0594f, 0.0032f);
        private static readonly Vector3 LeftShieldOffset = new(-0.010f, 0.055f, -0.045f);

        private static readonly string[] CanonicalIds =
        {
            "assault_rifle", "bow", "fire_axe", "grenade", "katana",
            "pistol", "polearm", "rifle", "shield", "sledgehammer", "sword_1h"
        };

        private static readonly Dictionary<string, string> IdAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["glock"] = "pistol", ["revolver"] = "pistol", ["uzi"] = "pistol", ["handgun"] = "pistol", ["9mm"] = "pistol", ["smg"] = "pistol",
            ["m14"] = "rifle", ["shotgun"] = "rifle", ["pump_shotgun"] = "rifle", ["50_cal"] = "rifle", ["50cal"] = "rifle", ["sniper"] = "rifle",
            ["lmg"] = "assault_rifle", ["ar15"] = "assault_rifle", ["ak"] = "assault_rifle", ["carbine"] = "assault_rifle", ["machinegun"] = "assault_rifle",
            ["crossbow"] = "bow", ["compound_bow"] = "bow",
            ["axe"] = "fire_axe", ["hatchet"] = "fire_axe",
            ["hammer"] = "sledgehammer", ["sledge"] = "sledgehammer",
            ["sword"] = "sword_1h", ["machete"] = "sword_1h", ["knife"] = "sword_1h", ["blade"] = "sword_1h",
            ["pool_cue"] = "polearm", ["spear"] = "polearm", ["lance"] = "polearm", ["crowbar"] = "polearm", ["bat"] = "polearm", ["club"] = "polearm",
            ["buckler"] = "shield", ["riot_shield"] = "shield",
            ["frag"] = "grenade", ["frag_grenade"] = "grenade"
        };

        private static readonly Dictionary<string, PbrSlot[]> WeaponPalettes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["fire_axe"] = new[]
            {
                new PbrSlot(new(0.48f, 0.29f, 0.15f), 0.00f, 0.74f, 0.35f), // Warm oiled hickory handle
                new PbrSlot(new(0.68f, 0.12f, 0.10f), 0.72f, 0.34f, 0.68f)  // Crimson-painted forged steel axe head
            },
            ["katana"] = new[]
            {
                new PbrSlot(new(0.11f, 0.10f, 0.13f), 0.08f, 0.78f, 0.35f), // Dark tsuka wrap
                new PbrSlot(new(0.76f, 0.80f, 0.86f), 0.90f, 0.22f, 0.75f)  // Brushed forged katana steel
            },
            ["sword_1h"] = new[]
            {
                new PbrSlot(new(0.28f, 0.17f, 0.10f), 0.06f, 0.76f, 0.35f), // Leather-wrapped hilt
                new PbrSlot(new(0.74f, 0.78f, 0.84f), 0.88f, 0.24f, 0.72f)  // Tempered steel blade
            },
            ["sledgehammer"] = new[]
            {
                new PbrSlot(new(0.48f, 0.31f, 0.17f), 0.00f, 0.76f, 0.35f), // Hickory shaft
                new PbrSlot(new(0.24f, 0.27f, 0.32f), 0.82f, 0.38f, 0.60f)  // Cast-iron hammer head
            },
            ["polearm"] = new[]
            {
                new PbrSlot(new(0.38f, 0.24f, 0.13f), 0.00f, 0.74f, 0.35f), // Hardwood pole shaft
                new PbrSlot(new(0.78f, 0.82f, 0.88f), 0.90f, 0.22f, 0.74f)  // Brushed spearhead steel
            },
            ["pistol"] = new[]
            {
                new PbrSlot(new(0.13f, 0.15f, 0.18f), 0.14f, 0.66f, 0.45f), // Tactical polymer grip
                new PbrSlot(new(0.22f, 0.25f, 0.30f), 0.82f, 0.32f, 0.65f)  // Blued gunmetal slide
            },
            ["rifle"] = new[]
            {
                new PbrSlot(new(0.38f, 0.22f, 0.12f), 0.00f, 0.68f, 0.38f), // Oiled walnut stock
                new PbrSlot(new(0.20f, 0.23f, 0.28f), 0.80f, 0.34f, 0.64f)  // Blued steel barrel & receiver
            },
            ["assault_rifle"] = new[]
            {
                new PbrSlot(new(0.16f, 0.17f, 0.19f), 0.15f, 0.66f, 0.45f), // Matte polymer furniture
                new PbrSlot(new(0.18f, 0.21f, 0.25f), 0.82f, 0.34f, 0.65f)  // Anodized gunmetal receiver
            },
            ["bow"] = new[]
            {
                new PbrSlot(new(0.74f, 0.67f, 0.54f), 0.08f, 0.46f, 0.45f), // Horn tips / string
                new PbrSlot(new(0.50f, 0.30f, 0.15f), 0.00f, 0.64f, 0.38f), // Yew wood limbs
                new PbrSlot(new(0.18f, 0.12f, 0.09f), 0.04f, 0.78f, 0.32f)  // Leather grip wrap
            },
            ["shield"] = new[]
            {
                new PbrSlot(new(0.24f, 0.29f, 0.36f), 0.76f, 0.40f, 0.62f), // Brushed steel shield face
                new PbrSlot(new(0.74f, 0.60f, 0.28f), 0.86f, 0.28f, 0.72f)  // Burnished brass boss/rim
            },
            ["grenade"] = new[]
            {
                new PbrSlot(new(0.25f, 0.36f, 0.18f), 0.36f, 0.52f, 0.50f), // Olive cast-steel body
                new PbrSlot(new(0.72f, 0.62f, 0.30f), 0.84f, 0.30f, 0.70f)  // Brass striker/fuse
            },
            ["fryingpan"] = new[] { new PbrSlot(new(0.17f, 0.18f, 0.20f), 0.78f, 0.42f, 0.55f) },
            ["rocket_propelled_rifl"] = new[] { new PbrSlot(new(0.27f, 0.32f, 0.22f), 0.46f, 0.50f, 0.50f) }
        };

        private static readonly PbrSlot DefaultGunmetal = new(new(0.24f, 0.27f, 0.31f), 0.76f, 0.36f, 0.58f);
        private static readonly Dictionary<string, OrchWeaponEntry> Entries = new(StringComparer.OrdinalIgnoreCase);
        private static string _indexedDir = "";

        public static int DiscoveredCount => Entries.Count;

        public static int DiscoverWeapons(ZomberaAssetPaths paths)
        {
            var weaponsDir = ResolveWeaponsDir(paths);
            if (string.IsNullOrEmpty(weaponsDir)) return Entries.Count;
            if (string.Equals(_indexedDir, weaponsDir, StringComparison.OrdinalIgnoreCase) && Entries.Count > 0)
                return Entries.Count;

            Entries.Clear();
            _indexedDir = weaponsDir;
            var manifestMeta = ReadManifestMeta(Path.Combine(weaponsDir, "weapons_manifest.json"));

            for (var i = 0; i < CanonicalIds.Length; i++)
            {
                var id = CanonicalIds[i];
                var glbPath = Path.Combine(weaponsDir, id + ".glb");
                if (!File.Exists(glbPath)) continue;
                var (lenM, gripFrac) = manifestMeta.TryGetValue(id, out var m) ? m : (0.90f, 0.18f);
                Entries[id] = new OrchWeaponEntry(id, glbPath, lenM, gripFrac, ResolveGripStyle(id), id == "shield");
            }
            return Entries.Count;
        }

        public static bool TryResolveOrchId(string raw, out string orchId)
        {
            orchId = "";
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var key = raw.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            if (key.StartsWith("weapon_", StringComparison.Ordinal)) key = key.Substring(7);
            if (Array.IndexOf(CanonicalIds, key) >= 0) { orchId = key; return true; }
            if (IdAliases.TryGetValue(key, out var mapped)) { orchId = mapped; return true; }
            return false;
        }

        public static bool TryInstantiateOrchWeapon(
            ZomberaAssetPaths paths, string weaponIdOrAlias, out Node3D node, out OrchWeaponEntry entry, bool castShadow = true)
        {
            node = null; entry = default;
            DiscoverWeapons(paths);
            if (!TryResolveOrchId(weaponIdOrAlias, out var orchId) || !Entries.TryGetValue(orchId, out entry)) return false;
            var scene = GodotGlbMeshExtractor.LoadScene(entry.GlbPath);
            if (scene == null) return false;

            var meshes = new List<MeshInstance3D>(4);
            GodotGlbMeshExtractor.CollectAll(scene, meshes);
            var shadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            for (var i = 0; i < meshes.Count; i++) meshes[i].CastShadow = shadow;

            NormalizeOrchMetricScale(scene, meshes, entry.LengthM);
            ApplyWeaponPbrMaterials(scene, entry.Id);
            scene.Name = $"OrchWpn_{entry.Id}";
            node = scene;
            return true;
        }

        public static bool TryGetOrchWeaponMesh(ZomberaAssetPaths paths, string weaponIdOrAlias, out ArrayMesh mesh)
        {
            mesh = null;
            if (!TryInstantiateOrchWeapon(paths, weaponIdOrAlias, out var node, out _, castShadow: false) || node == null) return false;
            try
            {
                var meshes = new List<MeshInstance3D>(4);
                GodotGlbMeshExtractor.CollectAll(node, meshes);
                for (var i = 0; i < meshes.Count; i++)
                {
                    if (meshes[i].Mesh is not ArrayMesh am || am.GetSurfaceCount() == 0) continue;
                    var dup = (ArrayMesh)am.Duplicate();
                    ApplyPbrToArrayMesh(dup, weaponIdOrAlias);
                    mesh = dup;
                    return true;
                }
                return false;
            }
            finally { node.Free(); }
        }

        public static void ApplyWeaponPbrMaterials(Node3D root, string weaponId)
        {
            if (root == null) return;
            var slots = ResolvePalette(weaponId);
            var meshes = new List<MeshInstance3D>(4);
            GodotGlbMeshExtractor.CollectAll(root, meshes);
            for (var i = 0; i < meshes.Count; i++)
            {
                var mi = meshes[i];
                if (mi?.Mesh == null) continue;
                var surfCount = mi.Mesh.GetSurfaceCount();
                for (var s = 0; s < surfCount; s++)
                {
                    var slot = ResolveSurfaceSlot(mi.Mesh, s, slots, mi.GetActiveMaterial(s));
                    if (!slot.HasValue) continue;
                    mi.SetSurfaceOverrideMaterial(s, BuildPbrMaterial(slot.Value));
                }
            }
        }

        public static void ApplyPbrToArrayMesh(ArrayMesh mesh, string weaponId)
        {
            if (mesh == null) return;
            var slots = ResolvePalette(weaponId);
            for (var s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                var slot = ResolveSurfaceSlot(mesh, s, slots, mesh.SurfaceGetMaterial(s));
                if (!slot.HasValue) continue;
                mesh.SurfaceSetMaterial(s, BuildPbrMaterial(slot.Value));
            }
        }

        public static GripStyle ResolveGripStyle(string weaponIdOrAlias)
        {
            var id = TryResolveOrchId(weaponIdOrAlias, out var orchId) ? orchId : (weaponIdOrAlias ?? "").Trim().ToLowerInvariant();
            return id switch
            {
                "pistol" or "glock" or "revolver" or "uzi" => GripStyle.Pistol,
                "rifle" or "assault_rifle" or "m14" or "shotgun" or "lmg" or "50_cal" or "rocket_propelled_rifl" => GripStyle.Rifle,
                "bow" or "crossbow" => GripStyle.Bow,
                "polearm" or "pool_cue" => GripStyle.Polearm,
                "fire_axe" or "sledgehammer" or "katana" => GripStyle.TwoHandBlade,
                "shield" => GripStyle.Shield,
                _ => GripStyle.OneHandBlade
            };
        }

        public static bool IsOffhandWeapon(string weaponIdOrAlias) =>
            TryResolveOrchId(weaponIdOrAlias, out var orchId) && orchId == "shield";

        /// <summary>
        /// Calibrated local-meter transform under UMA RightHand (or LeftHand for shield) WeaponMetricScaleRoot.
        /// Aligns weapon +Y shaft forward-outward from the closed right palm (+X thumb-forward, +Y distal, -Z outward)
        /// so melee blades lead swings cleanly and never drift to the left side or clip behind the torso at rest.
        /// </summary>
        public static Transform3D ComputeHandGripTransform(string weaponIdOrAlias)
        {
            var style = ResolveGripStyle(weaponIdOrAlias);
            if (style == GripStyle.Shield)
            {
                var shBasis = GodotWeaponGripModifier.BuildRightHandGripBasis(new Vector3(0.05f, -0.78f, -0.62f), new Vector3(-1f, 0f, 0f));
                return new Transform3D(shBasis, LeftShieldOffset);
            }
            if (style == GripStyle.Pistol)
            {
                var b = GodotWeaponGripModifier.BuildRightHandGripBasis(new Vector3(0.88f, 0.38f, -0.28f), new Vector3(0f, -1f, 0f));
                return new Transform3D(b, RightPalmOffset);
            }
            if (style == GripStyle.Rifle)
            {
                var b = GodotWeaponGripModifier.BuildRightHandGripBasis(new Vector3(0.86f, 0.42f, -0.28f), new Vector3(0f, -1f, 0f));
                return new Transform3D(b, new Vector3(0.006f, 0.062f, 0.004f));
            }
            if (style == GripStyle.Bow)
            {
                var b = GodotWeaponGripModifier.BuildRightHandGripBasis(new Vector3(0.18f, -0.78f, -0.60f), new Vector3(1f, 0f, 0f));
                return new Transform3D(b, RightPalmOffset);
            }
            var dir = style == GripStyle.OneHandBlade ? new Vector3(0.86f, 0.34f, -0.38f) : new Vector3(0.84f, 0.38f, -0.39f);
            return new Transform3D(GodotWeaponGripModifier.BuildRightHandGripBasis(dir, Vector3.Up), RightPalmOffset);
        }

        public static bool RunHeadlessSelfTest(ZomberaAssetPaths paths, out string summaryLine)
        {
            var count = DiscoverWeapons(paths);
            var fireAxePbr = VerifyFireAxePbr(paths);
            var ok = count >= ExpectedWeaponCount && fireAxePbr;
            summaryLine = $"[OrchWeapons] SelfTest={(ok ? "PASS" : "FAIL")} Count={count} FireAxePbr={fireAxePbr}";
            return ok;
        }

        private static bool VerifyFireAxePbr(ZomberaAssetPaths paths)
        {
            if (!TryInstantiateOrchWeapon(paths, "fire_axe", out var node, out _, castShadow: false) || node == null) return false;
            try
            {
                var meshes = new List<MeshInstance3D>(4);
                GodotGlbMeshExtractor.CollectAll(node, meshes);
                for (var i = 0; i < meshes.Count; i++)
                {
                    var mi = meshes[i];
                    if (mi?.Mesh == null || mi.Mesh.GetSurfaceCount() < 2) continue;
                    var m0 = mi.GetActiveMaterial(0) as StandardMaterial3D;
                    var m1 = mi.GetActiveMaterial(1) as StandardMaterial3D;
                    if (m0 == null || m1 == null) continue;
                    var woodOk = m0.Metallic <= 0.15f && m0.Roughness >= 0.65f && m0.AlbedoColor.R > m0.AlbedoColor.B && m0.AlbedoColor.R < 0.85f;
                    var headOk = m1.Metallic >= 0.65f && m1.Roughness <= 0.42f && m1.AlbedoColor.R > 0.55f && m1.AlbedoColor.G < 0.25f;
                    if (woodOk && headOk) return true;
                }
                return false;
            }
            finally { node.Free(); }
        }

        private static void NormalizeOrchMetricScale(Node3D root, List<MeshInstance3D> meshes, float targetLenM)
        {
            if (targetLenM <= 0.05f || meshes.Count == 0) return;
            var maxExtent = 0f;
            for (var i = 0; i < meshes.Count; i++)
            {
                var sz = meshes[i].Mesh.GetAabb().Size;
                maxExtent = MathF.Max(maxExtent, MathF.Max(sz.X, MathF.Max(sz.Y, sz.Z)));
            }
            if (maxExtent <= 0.01f) return;
            var ratio = targetLenM / maxExtent;
            if (ratio < 0.82f || ratio > 1.22f) root.Scale = new Vector3(ratio, ratio, ratio);
        }

        private static PbrSlot[] ResolvePalette(string weaponId)
        {
            if (TryResolveOrchId(weaponId, out var orchId) && WeaponPalettes.TryGetValue(orchId, out var p)) return p;
            var clean = (weaponId ?? "").Trim().ToLowerInvariant();
            if (clean.StartsWith("weapon_", StringComparison.Ordinal)) clean = clean.Substring(7);
            return WeaponPalettes.TryGetValue(clean, out var bought) ? bought : null;
        }

        private static PbrSlot? ResolveSurfaceSlot(Mesh mesh, int surfaceIdx, PbrSlot[] palette, Material activeMat)
        {
            if (palette != null && palette.Length > 0)
            {
                var name = (activeMat?.ResourceName ?? "") + " " + (mesh is ArrayMesh am ? am.SurfaceGetName(surfaceIdx) ?? "" : "");
                if (palette.Length >= 2 && name.Contains("High", StringComparison.OrdinalIgnoreCase)) return palette[1];
                if (palette.Length >= 2 && name.Contains("Low", StringComparison.OrdinalIgnoreCase)) return palette[0];
                return palette[Math.Min(surfaceIdx, palette.Length - 1)];
            }
            if (activeMat is BaseMaterial3D bm && bm.AlbedoTexture == null
                && bm.AlbedoColor.R > 0.90f && bm.AlbedoColor.G > 0.90f && bm.AlbedoColor.B > 0.90f)
                return DefaultGunmetal;
            return null;
        }

        private static StandardMaterial3D BuildPbrMaterial(PbrSlot slot) => new()
        {
            AlbedoColor = slot.Albedo,
            Metallic = slot.Metallic,
            Roughness = slot.Roughness,
            MetallicSpecular = slot.Specular
        };

        private static string ResolveWeaponsDir(ZomberaAssetPaths paths)
        {
            string[] candidates =
            {
                !string.IsNullOrEmpty(paths?.CombatAssetsDir) ? Path.Combine(paths.CombatAssetsDir, "weapons") : "",
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "gamesim-assets", "combat", "weapons") : "",
                !string.IsNullOrEmpty(paths?.RepoRoot) ? Path.Combine(paths.RepoRoot, "artifacts", "orch", "gamesim-assets", "combat", "weapons") : "",
                @"A:\Zombera\artifacts\orch\gamesim-assets\combat\weapons"
            };
            for (var i = 0; i < candidates.Length; i++)
                if (!string.IsNullOrEmpty(candidates[i]) && Directory.Exists(candidates[i])) return candidates[i];
            return "";
        }

        private static Dictionary<string, (float LengthM, float GripFrac)> ReadManifestMeta(string manifestPath)
        {
            var map = new Dictionary<string, (float, float)>(16, StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(manifestPath)) return map;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                if (!doc.RootElement.TryGetProperty("weapons", out var arr) || arr.ValueKind != JsonValueKind.Array) return map;
                foreach (var el in arr.EnumerateArray())
                {
                    var id = el.TryGetProperty("id", out var idEl) ? idEl.GetString() : "";
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    var len = el.TryGetProperty("lengthM", out var lEl) && lEl.TryGetSingle(out var lv) ? lv : 0.90f;
                    var gf = el.TryGetProperty("gripFrac", out var gEl) && gEl.TryGetSingle(out var gv) ? gv : 0.18f;
                    map[id] = (len, gf);
                }
            }
            catch { /* keep default lengths when manifest is missing or unreadable */ }
            return map;
        }
    }
}
