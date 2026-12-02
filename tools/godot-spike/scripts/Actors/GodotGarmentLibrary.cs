// GodotGarmentLibrary.cs — Parses uma_garments_manifest.json and caches skinned garment
// Mesh/Skin/Material templates + exact 10-zone anatomical hide masks from uma_garments_male.glb
// & uma_garments_female.glb, applying ankle-cuff leveling & sneaker collar clearance on long pants.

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
                    var hideMask = GodotCharacterRigPool.ResolveGarmentHideMask(name, hideSpec);
                    var finalMesh = ShouldSmoothPantCuffs(slot, hideMask)
                        ? SmoothLongPantAnkleCuffs(mi.Mesh, isFemale)
                        : mi.Mesh;

                    targetMap[name] = new GarmentTemplate
                    {
                        MeshName = name,
                        Slot = slot,
                        IsFemale = isFemale,
                        HideMask = hideMask,
                        IsOpenFront = GodotCharacterRigPool.IsOpenFrontGarment(name),
                        IsBoot = GodotCharacterRigPool.IsBootGarment(name),
                        SourceBoneNames = sourceBoneNames,
                        Mesh = finalMesh,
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

        private static bool ShouldSmoothPantCuffs(string slot, UmaHideZone hideMask) =>
            slot.Equals("Legs", StringComparison.OrdinalIgnoreCase)
            && (hideMask & UmaHideZone.Calves) != 0;

        // Levels asymmetric lower pant cuffs (e.g. Cargo BDU Camo_Pants L/R 4 cm height skew) and
        // gently flares/centers the ankle ring over sneakers so cuffs meet shoes with zero clipping.
        private static Mesh SmoothLongPantAnkleCuffs(Mesh srcMesh, bool isFemale)
        {
            if (srcMesh is not ArrayMesh src || src.GetSurfaceCount() <= 0 || src.GetBlendShapeCount() > 0)
                return srcMesh;

            var targetHemX = isFemale ? -98.4f : -93.8f;
            var fadeTopX = isFemale ? -74.0f : -70.0f;
            var targetCy = isFemale ? 6.0f : 5.8f;
            var targetAbsCz = isFemale ? 21.2f : 23.0f;
            var minRadius = isFemale ? 7.0f : 7.6f;

            var dst = new ArrayMesh();
            var anyModified = false;

            for (var s = 0; s < src.GetSurfaceCount(); s++)
            {
                var arrays = src.SurfaceGetArrays(s);
                if (arrays == null || arrays.Count <= (int)Mesh.ArrayType.Vertex) continue;
                var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (verts != null && verts.Length > 0)
                {
                    anyModified |= FlareLegCuffSide(verts, -1f, targetHemX, fadeTopX, targetCy, targetAbsCz, minRadius);
                    anyModified |= FlareLegCuffSide(verts, +1f, targetHemX, fadeTopX, targetCy, targetAbsCz, minRadius);
                    arrays[(int)Mesh.ArrayType.Vertex] = verts;
                }

                var flags = src.SurfaceGetFormat(s) & Mesh.ArrayFormat.FlagUse8BoneWeights;
                dst.AddSurfaceFromArrays(src.SurfaceGetPrimitiveType(s), arrays, null, null, flags);
                var surfMat = src.SurfaceGetMaterial(s);
                if (surfMat != null) dst.SurfaceSetMaterial(s, surfMat);
            }

            return anyModified && dst.GetSurfaceCount() == src.GetSurfaceCount() ? dst : srcMesh;
        }

        private static bool FlareLegCuffSide(
            Vector3[] verts, float zSign,
            float targetHemX, float fadeTopX, float targetCy, float targetAbsCz, float minRadius)
        {
            var legMinX = float.MaxValue;
            for (var i = 0; i < verts.Length; i++)
            {
                if ((zSign < 0f ? verts[i].Z < 0f : verts[i].Z > 0f) && verts[i].X < legMinX)
                    legMinX = verts[i].X;
            }
            if (legMinX > fadeTopX - 8.0f) return false;

            float sumY = 0f, sumZ = 0f;
            var ringCount = 0;
            for (var i = 0; i < verts.Length; i++)
            {
                var p = verts[i];
                if ((zSign < 0f ? p.Z < 0f : p.Z > 0f) && p.X <= legMinX + 6.5f)
                {
                    sumY += p.Y; sumZ += p.Z; ringCount++;
                }
            }
            if (ringCount == 0) return false;

            var cy = sumY / ringCount;
            var cz = sumZ / ringCount;
            var dyShift = MathF.Max(0f, targetCy - cy);
            var dzShift = (zSign * targetAbsCz - cz) * 0.65f;
            var hemDelta = targetHemX - legMinX;

            for (var i = 0; i < verts.Length; i++)
            {
                var p = verts[i];
                if ((zSign < 0f ? p.Z >= 0f : p.Z <= 0f) || p.X >= fadeTopX) continue;
                var u = Math.Clamp((fadeTopX - p.X) / MathF.Max(fadeTopX - legMinX, 0.01f), 0f, 1f);
                var t = u * u * (3f - 2f * u);
                var dy = p.Y - cy;
                var dz = p.Z - cz;
                var r = MathF.Sqrt(dy * dy + dz * dz);
                if (r > 0.5f && r < minRadius)
                {
                    var scale = (r + (minRadius - r) * (t * 0.95f)) / r;
                    dy *= scale;
                    dz *= scale;
                }
                verts[i] = new Vector3(
                    p.X + hemDelta * t,
                    cy + dy + dyShift * (t * 0.90f),
                    cz + dz + dzShift * (t * 0.85f));
            }
            return true;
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
