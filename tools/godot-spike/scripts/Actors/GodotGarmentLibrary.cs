// GodotGarmentLibrary.cs — Parses uma_garments_manifest.json and caches skinned garment
// Mesh/Skin/Material templates from uma_garments_male.glb & uma_garments_female.glb so
// outfits attach cleanly to UMA Skeleton3D instances with zero per-frame allocation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotGarmentLibrary
    {
        public sealed class GarmentTemplate
        {
            public string MeshName;
            public string Slot;
            public Mesh Mesh;
            public Skin Skin;
            public Transform3D Transform;
            public Material Material;
        }

        private readonly Dictionary<string, GarmentTemplate> _maleTemplates = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GarmentTemplate> _femaleTemplates = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _maleBySlot = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _femaleBySlot = new(StringComparer.OrdinalIgnoreCase);

        public int LoadedTemplateCount => _maleTemplates.Count + _femaleTemplates.Count;

        public void Initialize(ZomberaAssetPaths paths)
        {
            if (paths == null) return;
            ParseManifest(paths.GarmentsManifestPath);
            CacheGarmentGlb(paths.MaleGarmentsGlbPath, _maleTemplates, _maleBySlot);
            CacheGarmentGlb(paths.FemaleGarmentsGlbPath, _femaleTemplates, _femaleBySlot);
        }

        public int AttachOutfit(
            Skeleton3D skeleton,
            bool isFemale,
            string[] preferredMeshNames,
            List<MeshInstance3D> outAttached = null)
        {
            if (skeleton == null || preferredMeshNames == null) return 0;

            var templates = isFemale && _femaleTemplates.Count > 0 ? _femaleTemplates : _maleTemplates;
            var attached = 0;

            for (var i = 0; i < preferredMeshNames.Length; i++)
            {
                if (!templates.TryGetValue(preferredMeshNames[i], out var tpl) || tpl.Mesh == null)
                    continue;

                var inst = CreateGarmentInstance(tpl);
                skeleton.AddChild(inst);
                inst.Skeleton = new NodePath("..");
                outAttached?.Add(inst);
                attached++;
            }

            return attached;
        }

        public string PickSlotMesh(bool isFemale, string slot, int seedIndex)
        {
            var dict = isFemale && _femaleBySlot.Count > 0 ? _femaleBySlot : _maleBySlot;
            if (!dict.TryGetValue(slot, out var list) || list.Count == 0)
                return null;
            return list[Math.Abs(seedIndex) % list.Count];
        }

        public bool TryGetTemplate(bool isFemale, string meshName, out GarmentTemplate tpl)
        {
            tpl = null;
            if (string.IsNullOrWhiteSpace(meshName)) return false;
            var map = isFemale && _femaleTemplates.Count > 0 ? _femaleTemplates : _maleTemplates;
            return map.TryGetValue(meshName, out tpl) && tpl?.Mesh != null;
        }

        private static MeshInstance3D CreateGarmentInstance(GarmentTemplate tpl)
        {
            var inst = new MeshInstance3D
            {
                Name = tpl.MeshName,
                Mesh = tpl.Mesh,
                Skin = tpl.Skin,
                Transform = tpl.Transform,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            if (tpl.Material != null && tpl.Mesh.GetSurfaceCount() > 0)
                inst.SetSurfaceOverrideMaterial(0, tpl.Material);
            return inst;
        }

        private void ParseManifest(string manifestPath)
        {
            if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
                return;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                ParseGenderArray(doc.RootElement, "male", _maleBySlot);
                ParseGenderArray(doc.RootElement, "female", _femaleBySlot);
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[GodotGarmentLibrary] Failed parsing manifest {manifestPath}: {ex.Message}");
            }
        }

        private static void ParseGenderArray(
            JsonElement root,
            string propName,
            Dictionary<string, List<string>> slotMap)
        {
            if (!root.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array)
                return;

            foreach (var item in arr.EnumerateArray())
            {
                var meshName = item.TryGetProperty("meshName", out var m) ? m.GetString() : null;
                var slot = item.TryGetProperty("slot", out var s) ? s.GetString() : null;
                if (string.IsNullOrWhiteSpace(meshName) || string.IsNullOrWhiteSpace(slot))
                    continue;

                if (!slotMap.TryGetValue(slot, out var list))
                {
                    list = new List<string>(16);
                    slotMap[slot] = list;
                }
                list.Add(meshName);
            }
        }

        private static void CacheGarmentGlb(
            string glbPath,
            Dictionary<string, GarmentTemplate> targetMap,
            Dictionary<string, List<string>> slotMap)
        {
            var root = GodotGlbMeshExtractor.LoadScene(glbPath);
            if (root == null) return;

            try
            {
                var meshes = new List<MeshInstance3D>(48);
                GodotGlbMeshExtractor.CollectAll(root, meshes);

                for (var i = 0; i < meshes.Count; i++)
                {
                    var mi = meshes[i];
                    if (mi.Mesh == null) continue;

                    var name = mi.Name.ToString();
                    if (!name.StartsWith("G_", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var mat = mi.Mesh.GetSurfaceCount() > 0
                        ? (mi.GetActiveMaterial(0) ?? mi.Mesh.SurfaceGetMaterial(0))
                        : null;

                    var slot = InferSlotFromName(name);
                    targetMap[name] = new GarmentTemplate
                    {
                        MeshName = name,
                        Slot = slot,
                        Mesh = mi.Mesh,
                        Skin = mi.Skin,
                        Transform = mi.Transform,
                        Material = mat
                    };

                    EnsureSlotEntry(slotMap, slot, name);
                }
            }
            finally
            {
                root.Free();
            }
        }

        private static string InferSlotFromName(string meshName)
        {
            var parts = meshName.Split('_');
            return parts.Length >= 2 ? parts[1] : "Chest";
        }

        private static void EnsureSlotEntry(Dictionary<string, List<string>> slotMap, string slot, string meshName)
        {
            if (!slotMap.TryGetValue(slot, out var list))
            {
                list = new List<string>(16);
                slotMap[slot] = list;
            }
            if (!list.Contains(meshName))
                list.Add(meshName);
        }
    }
}
