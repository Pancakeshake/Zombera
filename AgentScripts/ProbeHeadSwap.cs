// ProbeHeadSwap.cs
// Close the female mouth by swapping the HEAD SLOT, and look at every candidate.
//
// WHAT IS NOW ESTABLISHED. `F_High poly head` (the slot the female base recipe wears) is
// `UMA_Human_Female_Head_Mid_Slot.asset` - 3,033 vertices. Separately, posing every bone that could open a
// mouth does nothing: correcting `Mandible` 310.65 -> 300.37 and regenerating produced a BYTE-IDENTICAL
// render, and DNA, the T-pose, the skeleton modifiers and every garment were all measured identical or
// irrelevant. So the parting is in that mesh.
//
// WHICH MAKES THE FIX A CONTENT CHOICE, NOT A POSE. Five head assets exist for the female body, so the
// question "which one has its lips shut" is answerable by rendering them on the same avatar, from the same
// camera, and picking. Each candidate replaces the head slot in the recipe and the mesh is regenerated, so
// everything else about the character - body, DNA, eyes, inner mouth - is held constant.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeHeadSwap.cs --entry ProbeHeadSwap.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeHeadSwap
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    private const string FemaleRoot = "Assets/UMA/Content/Core/HumanFemale/Slots/";

    /// <summary>Head slot assets to try, with a short file-friendly label. The first is the current one.</summary>
    private static readonly string[,] Candidates =
    {
        { "current-mid", FemaleRoot + "UMA_Human_Female_Head_Mid_Slot.asset" },
        { "face-785", FemaleRoot + "UMA_Human_Female_Face_Slot.asset" },
        { "high-face-3126", FemaleRoot + "Female_High_Face_Slot.asset" },
        { "high-face-reweight", FemaleRoot + "Female_High_Face_Slot_Reweight.asset" },
        { "head-422", FemaleRoot + "UMA_Human_Female_Head_Head_Slot.asset" }
    };

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before head swap");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene";

        var log = new StringBuilder("=== female head candidates ===\n");

        for (var c = 0; c < Candidates.GetLength(0); c++)
            Swap(generator, Candidates[c, 0], Candidates[c, 1], log);

        SceneDirtiness.ClearForTests("after head swap");
        return log.ToString();
    }

    private static void Swap(UMAGeneratorBuiltin generator, string label, string slotPath, StringBuilder log)
    {
        var candidate = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(slotPath);
        if (candidate == null)
        {
            log.AppendLine(label + ": slot asset not found at " + slotPath);
            return;
        }

        var root = new GameObject("~HeadSwap");
        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, label, "HumanFemale",
                new List<UMAWardrobeRecipe>(), generator, null, false);
            if (avatar == null)
            {
                log.AppendLine(label + ": build failed");
                return;
            }

            var dca = avatar.GetComponent<DynamicCharacterAvatar>();
            if (dca == null || dca.umaData == null || dca.umaData.umaRecipe == null)
            {
                log.AppendLine(label + ": no uma data");
                return;
            }

            var slots = dca.umaData.umaRecipe.slotDataList;
            var rebuilt = new List<SlotData>(slots.Length);
            var replaced = 0;
            for (var i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null || slots[i].asset == null)
                {
                    rebuilt.Add(slots[i]);
                    continue;
                }

                // Replace ONLY the head; every other slot (eyes, inner mouth, body) stays put so the mouth is
                // the sole variable.
                var current = slots[i].asset.slotName;
                if (current == "F_High poly head" || current == "FR_High_FemaleFace"
                    || current == "FemaleFace" || current == "FemaleHead_Head")
                {
                    rebuilt.Add(new SlotData(candidate));
                    replaced++;
                    continue;
                }

                rebuilt.Add(slots[i]);
            }

            if (replaced == 0)
            {
                log.AppendLine(label + ": no head slot to replace");
                return;
            }

            // ASSIGN A NEW ARRAY, do not mutate the old one. `UmaDressedAvatar` replaces the list wholesale for
            // its garment-only filter, and an in-place edit is measurably ignored: the first version of this
            // probe swapped the slot in place and every candidate still produced the SAME 6,429 vertices.
            dca.umaData.umaRecipe.slotDataList = rebuilt.ToArray();

            generator.GenerateSingleUMA(dca.umaData, false);

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform head = null;
            for (var i = 0; i < transforms.Length; i++)
                if (transforms[i].name == "Head") { head = transforms[i]; break; }

            if (head == null)
            {
                log.AppendLine(label + ": no Head bone after swap");
                return;
            }

            var renderers = avatar.GetComponentsInChildren<Renderer>(true);
            var verts = 0;
            for (var i = 0; i < renderers.Length; i++)
                verts += renderers[i] is SkinnedMeshRenderer skinned && skinned.sharedMesh != null
                    ? skinned.sharedMesh.vertexCount
                    : 0;

            log.AppendLine(label.PadRight(18) + " slot=" + candidate.slotName.PadRight(22)
                           + " replaced=" + replaced + " verts=" + verts);
            Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, "head-swap-" + label + ".png");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName)
    {
        var cameraObject = new GameObject("~HeadCam");
        var target = new RenderTexture(600, 600, 24, RenderTextureFormat.ARGB32);
        var previousActive = RenderTexture.active;
        try
        {
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = orthoSize;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.13f, 0.13f, 0.14f, 1f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 60f;

            var rotation = Quaternion.Euler(2f, 180f, 0f);
            camera.transform.rotation = rotation;
            camera.transform.position = centre - rotation * Vector3.forward * 6f;

            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;

            var texture = new Texture2D(600, 600, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, 600, 600), 0, 0);
            texture.Apply();

            var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
            var absolute = System.IO.Path.Combine(projectRoot ?? ".",
                ("artifacts/uma-export/" + fileName).Replace('/', System.IO.Path.DirectorySeparatorChar));
            System.IO.File.WriteAllBytes(absolute, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
        }
        finally
        {
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }
    }
}
