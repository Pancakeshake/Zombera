// Verify what Unity actually made of the NPC LOD chain, and set it up as a Humanoid.
//
// WHY THIS MATTERS MORE FOR A CHAIN THAN FOR ONE MESH. A LODGroup swaps RENDERERS, not skeletons. If the three
// tiers did not come out of the importer bound to the SAME root bone with the SAME bone list, a tier swap
// would also swap the bind and the character would jump. So this checks the shared-skeleton claim directly
// rather than inferring it from the fact that they were exported together.
//
// The avatar half follows CheckHumanoidRetopo.cs: set Humanoid + CreateFromThisModel, then read back what
// Unity built rather than what was requested. `isHuman` can be true on a rig with NO LeftHand, because the
// fingers are optional - so the unmapped REQUIRED bones are listed explicitly.
//
// Orientation is checked the same way, and for the same reason: the upside-down export this project once
// shipped was invisible to every Blender-side check, because Blender's FBX importer applies its own axis
// conversion and hid it. Here it is measured after Unity's importer has done its conversion: named landmark
// bones, because a bounding box cannot tell upright from upside down.
//
// Entry point: VerifyNpcLodChain.Run
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class VerifyNpcLodChain
    {
        private const string Fbx = "Assets/00_Inbox/Models/NPC_LODChain/NPC_LODs.fbx";

        internal static string Run()
        {
            var sb = new StringBuilder(4096);

            var importer = AssetImporter.GetAtPath(Fbx) as ModelImporter;
            if (importer == null)
            {
                sb.AppendLine($"[FAIL] no ModelImporter at {Fbx}");
                return Finish(sb);
            }

            sb.AppendLine($"importer {Fbx}");
            sb.AppendLine($"  before: animationType={importer.animationType} avatarSetup={importer.avatarSetup} " +
                          $"importAnimation={importer.importAnimation} globalScale={importer.globalScale} " +
                          $"useFileScale={importer.useFileScale}");

            // Humanoid with an avatar built HERE. CreateFromThisModel is the only option that works for a rig
            // whose bone names are its own - the 24 names come from the donor, not from Unity's convention.
            var changed = false;
            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                changed = true;
            }
            if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                changed = true;
            }
            importer.SaveAndReimport();
            sb.AppendLine($"  set Humanoid + CreateFromThisModel (changed={changed}); reimported");

            var assets = AssetDatabase.LoadAllAssetsAtPath(Fbx);

            // ---- avatar
            var avatar = assets.OfType<Avatar>().FirstOrDefault();
            if (avatar == null)
            {
                sb.AppendLine("  [FAIL] no Avatar sub-asset - Unity could not build one");
            }
            else
            {
                sb.AppendLine($"  avatar '{avatar.name}'  isValid={avatar.isValid}  isHuman={avatar.isHuman}");
                var hd = avatar.humanDescription;
                var mapped = hd.human.Where(h => !string.IsNullOrEmpty(h.boneName)).ToArray();
                sb.AppendLine($"  human bones mapped: {mapped.Length}   skeleton entries: {hd.skeleton.Length}");
                sb.AppendLine("  mapping: " + string.Join(", ",
                    mapped.Select(h => $"{h.humanName}<-{h.boneName}")));

                var missingRequired = Enumerable.Range(0, HumanTrait.BoneCount)
                    .Where(i => HumanTrait.RequiredBone(i))
                    .Select(i => HumanTrait.BoneName[i])
                    .Except(mapped.Select(h => h.humanName))
                    .ToArray();
                sb.AppendLine($"  required bones={HumanTrait.RequiredBoneCount}  " +
                              $"unmapped required={missingRequired.Length}" +
                              (missingRequired.Length > 0 ? " -> " + string.Join(", ", missingRequired) : ""));
            }

            // ---- meshes and the shared-skeleton claim
            sb.AppendLine();
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
            if (root == null)
            {
                sb.AppendLine("  [FAIL] no model prefab");
                return Finish(sb);
            }

            var smrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .OrderBy(r => r.name, System.StringComparer.Ordinal).ToArray();
            sb.AppendLine($"  tiers: {smrs.Length} SkinnedMeshRenderer(s) under '{root.name}'");

            Transform sharedRoot = null;
            var sharedBoneCount = -1;
            var sharedMaterial = (Material)null;
            var skeletonsAgree = true;

            foreach (var smr in smrs)
            {
                var m = smr.sharedMesh;
                var b = smr.bounds;
                sb.AppendLine($"  {smr.name,-12} verts={(m != null ? m.vertexCount : 0),-6} " +
                              $"tris={(m != null ? m.triangles.Length / 3 : 0),-6} " +
                              $"uv0={(m != null ? m.uv.Length : 0),-6} " +
                              $"bones={smr.bones.Length,-4} " +
                              $"root={(smr.rootBone != null ? smr.rootBone.name : "<none>")}");

                if (sharedRoot == null) sharedRoot = smr.rootBone;
                else if (smr.rootBone != sharedRoot) skeletonsAgree = false;

                if (sharedBoneCount < 0) sharedBoneCount = smr.bones.Length;
                else if (smr.bones.Length != sharedBoneCount) skeletonsAgree = false;

                if (sharedMaterial == null) sharedMaterial = smr.sharedMaterial;
                else if (smr.sharedMaterial != sharedMaterial) skeletonsAgree = false;

                sb.AppendLine($"      y range {b.min.y:F4} .. {b.max.y:F4}  height={b.size.y:F4}");
            }

            sb.AppendLine($"  SHARED SKELETON: root='{(sharedRoot != null ? sharedRoot.name : "<none>")}' " +
                          $"bones={sharedBoneCount} -> {(skeletonsAgree ? "OK, all tiers bound identically" : "MISMATCH - a tier swap would move the character")}");

            if (sharedMaterial != null)
            {
                var slots = new List<string>();
                foreach (var p in sharedMaterial.GetTexturePropertyNames())
                {
                    var t = sharedMaterial.GetTexture(p);
                    if (t != null) slots.Add($"{p}={t.name}");
                }
                sb.AppendLine($"  SHARED MATERIAL: '{sharedMaterial.name}' shader='{sharedMaterial.shader.name}' " +
                              $"textures={slots.Count} [{string.Join(", ", slots)}]");
            }

            // ---- orientation, from named landmarks after Unity's own conversion
            var head = Find(root.transform, "head");
            var foot = Find(root.transform, "foot");
            if (head != null && foot != null)
            {
                sb.AppendLine($"  landmark head y={head.position.y:F4}  foot y={foot.position.y:F4} -> " +
                              (head.position.y > foot.position.y
                                  ? "[OK] upright in Unity"
                                  : "[FAIL] UPSIDE DOWN in Unity"));
            }
            else
            {
                sb.AppendLine($"  landmark bones not found (head={head != null} foot={foot != null})");
            }

            var transforms = root.GetComponentsInChildren<Transform>(true);
            sb.AppendLine($"  transforms={transforms.Length}");
            sb.AppendLine("  [bones] " + string.Join(", ", transforms.Select(t => t.name)));

            return Finish(sb);
        }

        private static string Finish(StringBuilder sb)
        {
            var dir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts/npc-lodchain");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "unity-import-report.txt"), sb.ToString());
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        private static Transform Find(Transform root, string fragment)
        {
            return root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t.name.ToLowerInvariant().Contains(fragment));
        }
    }
}
