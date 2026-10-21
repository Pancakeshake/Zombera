// Probe: build ONE randomised UMA civilian through the game's own spawn path and dump the exact
// mesh / submesh / material / texture state, without writing any assets.
//
// WHY THE GAME'S OWN PATH: SpawnAppearanceStylingService.ApplySelectedAppearanceProfile(go, null, null)
// is literally what PlayerSpawner runs for a profile-less NPC - it generates a random profile and
// applies it. Baking through it means the baked prefab is the character the game would have spawned,
// not a hand-built approximation.
//
// NO ASSETS ARE WRITTEN HERE. This exists to answer three questions the bake depends on:
//   1. Is the generated mesh readable at all (markNotReadable must be false BEFORE build)?
//   2. How many submeshes, and do they use distinct materials or the same one repeated?
//   3. Are the atlases RenderTextures (have to be read back) or Texture2D assets already?
//
// Run: unity command run_script --file AgentScripts/UmaCivilianProbe.cs --entry UmaCivilianProbe.Run

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

internal static class UmaCivilianProbe
{
    private const string GeneratorPrefabPath = "Assets/02_Shared/Prefabs/Systems/UMA_GLIB_Runtime.prefab";
    private const string OutPath = @"A:\Zombera\artifacts\uma-civilian\probe.txt";

    public static string Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("UMA CIVILIAN PROBE");
        sb.AppendLine("unity=" + Application.unityVersion);

        // One temp root for the whole run so cleanup is a single DestroyImmediate and nothing here can
        // be mistaken for scene content or saved into the (possibly dirty) open scene.
        var root = new GameObject("~UmaCivilianProbe");
        root.hideFlags = HideFlags.DontSave;

        try
        {
            var generator = EnsureGenerator(root, sb);
            if (generator == null)
            {
                Write(sb);
                return "FAILED: no UMA generator\n" + Tail(sb);
            }

            var go = new GameObject("Uma_Civilian");
            go.transform.SetParent(root.transform, false);
            go.AddComponent<Animator>();
            var avatar = go.AddComponent<DynamicCharacterAvatar>();

            // THE ONE SWITCH THAT MATTERS: UMA frees the CPU-side mesh by default, and every read after
            // that throws. See UmaRaceBodyExporter's header.
            avatar.markNotReadable = false;
            avatar.keepAvatar = true;
            avatar.RecreateAnimatorOnRaceChange = false;

            avatar.Initialize();
            UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
            UmaAnimationControllerUtility.EnsureAnimationController(avatar);

            sb.AppendLine();
            sb.AppendLine("--- build ---");
            sb.AppendLine("umaDataAfterInitialize=" + (avatar.umaData != null));

            // The game's own randomise-and-apply: null profile => GenerateRandomProfile("HumanMale").
            SpawnAppearanceStylingService.ApplySelectedAppearanceProfile(go, null, null);

            var umaData = avatar.umaData;
            sb.AppendLine("race=" + (avatar.activeRace != null ? avatar.activeRace.name : "(null)"));
            if (umaData == null)
            {
                Write(sb);
                return "FAILED: apply produced no UMAData\n" + Tail(sb);
            }

            // BuildCharacter only marks the UMAData dirty; the generator normally picks it up on a later
            // frame, which never happens in edit mode. Drive it to completion synchronously.
            generator.GenerateSingleUMA(umaData, true);

            sb.AppendLine("stillDirty mesh=" + umaData.isMeshDirty +
                          " texture=" + umaData.isTextureDirty +
                          " shape=" + umaData.isShapeDirty);

            var renderers = umaData.GetRenderers();
            if (renderers == null || renderers.Length == 0)
            {
                Write(sb);
                return "FAILED: no SkinnedMeshRenderers\n" + Tail(sb);
            }

            DescribeRenderers(renderers, sb);
        }
        catch (System.Exception exception)
        {
            sb.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
            sb.AppendLine(exception.StackTrace ?? "(no stack)");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }

        Write(sb);
        return Tail(sb);
    }

    private static UMAGeneratorBuiltin EnsureGenerator(GameObject root, StringBuilder sb)
    {
        var existing = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include);
        if (existing is UMAGeneratorBuiltin reused)
        {
            sb.AppendLine("generator=reused name=" + reused.name + " scene=" + reused.gameObject.scene.name);
            return reused;
        }

        // Do NOT hand-build one with AddComponent: the generator carries serialized dependencies
        // (textureMerge et al) that AddComponent leaves null, and UMA only LOGS the missing one before
        // dying later on an NRE naming neither the generator nor the field.
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GeneratorPrefabPath);
        if (prefab == null)
        {
            sb.AppendLine("FAILED: no generator in scene and prefab missing: " + GeneratorPrefabPath);
            return null;
        }

        var instance = UnityEngine.Object.Instantiate(prefab, root.transform, false);
        instance.name = "UMA_GLIB (probe)";
        instance.hideFlags = HideFlags.DontSave;
        var created = instance.GetComponentInChildren<UMAGeneratorBuiltin>(true);
        sb.AppendLine("generator=instantiated " + GeneratorPrefabPath);
        return created;
    }

    private static void DescribeRenderers(SkinnedMeshRenderer[] renderers, StringBuilder sb)
    {
        sb.AppendLine("renderers=" + renderers.Length.ToString(CultureInfo.InvariantCulture));
        var totalTris = 0;

        for (var i = 0; i < renderers.Length; i++)
        {
            var smr = renderers[i];
            var mesh = smr != null ? smr.sharedMesh : null;
            if (mesh == null)
            {
                sb.AppendLine("  [" + i + "] null mesh");
                continue;
            }

            sb.AppendLine();
            sb.AppendLine("  [" + i + "] name=" + smr.name +
                          " readable=" + mesh.isReadable +
                          " verts=" + mesh.vertexCount +
                          " subMeshes=" + mesh.subMeshCount +
                          " bones=" + (smr.bones != null ? smr.bones.Length : 0) +
                          " rootBone=" + (smr.rootBone != null ? smr.rootBone.name : "(null)") +
                          " weighted=" + CountWeightedVertices(mesh) +
                          " lossyScale=" + smr.transform.lossyScale.ToString("F4"));

            var bones = smr.bones;
            if (bones != null)
            {
                var distinct = new HashSet<Transform>();
                for (var b = 0; b < bones.Length; b++)
                    if (bones[b] != null) distinct.Add(bones[b]);
                sb.AppendLine("      distinctBones=" + distinct.Count);
            }

            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                var tris = (int)(mesh.GetIndexCount(s) / 3);
                totalTris += tris;
                sb.AppendLine("      sub[" + s + "] tris=" + tris);
            }

            DescribeMaterials(smr, sb);
        }

        sb.AppendLine();
        sb.AppendLine("TOTAL_TRIS=" + totalTris.ToString(CultureInfo.InvariantCulture));
    }

    private static void DescribeMaterials(SkinnedMeshRenderer smr, StringBuilder sb)
    {
        var materials = smr.sharedMaterials;
        if (materials == null)
        {
            sb.AppendLine("      materials=(null)");
            return;
        }

        // DISTINCT vs REPEATED is the whole question for the material merge: if the submeshes share one
        // material, merging is just concatenating submeshes. If they are distinct, the merge also needs
        // the atlases packed and every submesh's UVs repointed - a different job entirely.
        var distinct = new HashSet<Material>();
        for (var m = 0; m < materials.Length; m++)
            if (materials[m] != null) distinct.Add(materials[m]);

        sb.AppendLine("      materials=" + materials.Length + " distinct=" + distinct.Count);

        for (var m = 0; m < materials.Length; m++)
        {
            var mat = materials[m];
            if (mat == null)
            {
                sb.AppendLine("      mat[" + m + "]=null");
                continue;
            }

            sb.AppendLine("      mat[" + m + "] name=" + mat.name + " shader=" + mat.shader.name +
                          " assetPath='" + AssetDatabase.GetAssetPath(mat) + "'");

            var shader = mat.shader;
            var count = ShaderUtil.GetPropertyCount(shader);
            for (var p = 0; p < count; p++)
            {
                if (ShaderUtil.GetPropertyType(shader, p) != ShaderUtil.ShaderPropertyType.TexEnv)
                    continue;

                var propName = ShaderUtil.GetPropertyName(shader, p);
                var texture = mat.GetTexture(propName);
                if (texture == null) continue;

                var asTex2D = texture as Texture2D;
                var asRT = texture as RenderTexture;
                sb.AppendLine("        tex[" + propName + "] name=" + texture.name +
                              " type=" + texture.GetType().Name +
                              " size=" + texture.width + "x" + texture.height +
                              " readable=" + (asTex2D != null ? asTex2D.isReadable.ToString() : (asRT != null ? "RT" : "?")) +
                              " assetPath='" + AssetDatabase.GetAssetPath(texture) + "'");
            }
        }
    }

    private static int CountWeightedVertices(Mesh mesh)
    {
        if (mesh == null || !mesh.isReadable) return -1;
        var weights = mesh.boneWeights;
        if (weights == null) return -1;

        var weighted = 0;
        for (var i = 0; i < weights.Length; i++)
        {
            var w = weights[i];
            if (w.weight0 > 0f || w.weight1 > 0f || w.weight2 > 0f || w.weight3 > 0f) weighted++;
        }
        return weighted;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OutPath));
        File.WriteAllText(OutPath, sb.ToString(), new UTF8Encoding(false));
    }

    private static string Tail(StringBuilder sb)
    {
        var text = sb.ToString();
        return text.Length <= 4000 ? text : text.Substring(text.Length - 4000);
    }
}
