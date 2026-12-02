// GodotGarmentLibrary.cs — Parses uma_garments_manifest.json and caches skinned garment
// Mesh/Skin/Material templates + exact 10-zone anatomical hide masks from uma_garments_male.glb
// & uma_garments_female.glb, binding every garment via verified UMA Skeleton3D bone remapping.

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
            public bool IsFemale;
            public UmaHideZone HideMask;
            public bool IsOpenFront;
            public bool IsBoot;
            public string[] SourceBoneNames;
            public Mesh Mesh;
            public Skin Skin;
            public Transform3D Transform;
            public Material Material;
        }

        private readonly Dictionary<string, GarmentTemplate> _maleTemplates = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GarmentTemplate> _femaleTemplates = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _maleBySlot = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _femaleBySlot = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _manifestHideSpecs = new(StringComparer.OrdinalIgnoreCase);

        public int LoadedTemplateCount => _maleTemplates.Count + _femaleTemplates.Count;
        public int MappedGarmentCount => Math.Max(
            GodotCharacterRigPool.ExactMappedGarmentCount,
            Math.Max(_maleTemplates.Count, _femaleTemplates.Count));

        public void Initialize(ZomberaAssetPaths paths)
        {
            if (paths == null) return;
            ParseManifest(paths.GarmentsManifestPath);
            CacheGarmentGlb(paths.MaleGarmentsGlbPath, isFemale: false, _maleTemplates, _maleBySlot);
            CacheGarmentGlb(paths.FemaleGarmentsGlbPath, isFemale: true, _femaleTemplates, _femaleBySlot);
        }

        public int AttachOutfit(
            Skeleton3D skeleton,
            bool isFemale,
            string[] preferredMeshNames,
            List<MeshInstance3D> outAttached = null)
        {
            if (skeleton == null || preferredMeshNames == null) return 0;

            var primary = isFemale && _femaleTemplates.Count > 0 ? _femaleTemplates : _maleTemplates;
            var fallback = isFemale ? _maleTemplates : _femaleTemplates;
            var attached = 0;

            for (var i = 0; i < preferredMeshNames.Length; i++)
            {
                var meshName = preferredMeshNames[i];
                if (string.IsNullOrWhiteSpace(meshName)) continue;
                if (!TryLookupTemplate(primary, fallback, meshName, out var tpl)) continue;
                if (skeleton.GetNodeOrNull<MeshInstance3D>(tpl.MeshName) != null) continue;

                var inst = GodotCharacterRigPool.BindAndAttachGarment(skeleton, tpl, isFemale);
                if (inst == null) continue;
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
            var primary = isFemale && _femaleTemplates.Count > 0 ? _femaleTemplates : _maleTemplates;
            var fallback = isFemale ? _maleTemplates : _femaleTemplates;
            return TryLookupTemplate(primary, fallback, meshName, out tpl);
        }

        public UmaHideZone GetGarmentHideMask(string meshName, bool isFemale = false)
        {
            if (TryGetTemplate(isFemale, meshName, out var tpl)) return tpl.HideMask;
            _manifestHideSpecs.TryGetValue(meshName ?? "", out var spec);
            return GodotCharacterRigPool.ResolveGarmentHideMask(meshName, spec);
        }

        private static bool TryLookupTemplate(
            Dictionary<string, GarmentTemplate> primary,
            Dictionary<string, GarmentTemplate> fallback,
            string meshName,
            out GarmentTemplate tpl)
        {
            if (primary.TryGetValue(meshName, out tpl) && tpl?.Mesh != null) return true;
            if (fallback != primary && fallback.TryGetValue(meshName, out tpl) && tpl?.Mesh != null) return true;
            tpl = null;
            return false;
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

        private void ParseGenderArray(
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
                if (item.TryGetProperty("hideBodyZones", out var hz) && hz.ValueKind == JsonValueKind.String)
                    _manifestHideSpecs[meshName] = hz.GetString() ?? "";

                EnsureSlotEntry(slotMap, slot, meshName);
            }
        }

        private void CacheGarmentGlb(
            string glbPath,
            bool isFemale,
            Dictionary<string, GarmentTemplate> targetMap,
            Dictionary<string, List<string>> slotMap)
        {
            var root = GodotGlbMeshExtractor.LoadScene(glbPath);
            if (root == null) return;

            try
            {
                var sourceBoneNames = ExtractBoneNames(GodotGlbMeshExtractor.FindFirst<Skeleton3D>(root));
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
                    _manifestHideSpecs.TryGetValue(name, out var hideSpec);

                    targetMap[name] = new GarmentTemplate
                    {
                        MeshName = name,
                        Slot = slot,
                        IsFemale = isFemale,
                        HideMask = GodotCharacterRigPool.ResolveGarmentHideMask(name, hideSpec),
                        IsOpenFront = GodotCharacterRigPool.IsOpenFrontGarment(name),
                        IsBoot = GodotCharacterRigPool.IsBootGarment(name),
                        SourceBoneNames = sourceBoneNames,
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

        private static string[] ExtractBoneNames(Skeleton3D skel)
        {
            if (skel == null || skel.GetBoneCount() <= 0) return Array.Empty<string>();
            var names = new string[skel.GetBoneCount()];
            for (var i = 0; i < names.Length; i++) names[i] = skel.GetBoneName(i);
            return names;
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
