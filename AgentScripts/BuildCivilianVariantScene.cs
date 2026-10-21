using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.Characters
{
    /// <summary>
    /// Builds a saved comparison scene showing the Civilian zombie under every material variant.
    /// </summary>
    /// <remarks>
    /// A RENDER PROVES THE SHADER; IT DOES NOT LET YOU LOOK AT IT. The variant renders live in
    /// <c>artifacts/</c>, outside the project, and nothing in Unity referenced the new materials - so
    /// there was no way to orbit one, inspect it in the Inspector, or check it under the game's own
    /// lighting. This scene is the deliverable a person can actually open.
    ///
    /// THE SCENE OWNS ITS LIGHTING deliberately. Lighting the lineup from the game's scene would make
    /// every variant's appearance depend on whatever else is open, and the point is to compare variants
    /// against each other, where only the material may differ.
    /// </remarks>
    internal static class BuildCivilianVariantScene
    {
        private const string Folder = "Assets/01_Game/04_Zombies/Assets/Civilian Zombie";
        private const string PrefabPath = Folder + "/Zombie_Civilian_Zombie.prefab";
        private const string ScenePath = "Assets/00_Scenes/CivilianVariants.unity";
        private const string VariantFolder = Folder + "/Variants";

        private const float Spacing = 1.05f;
        private const float RowSpacing = 2.9f;
        private const int PerRow = 4;

        /// <summary>Trims a material name to something that fits under one character.</summary>
        private static string ShortLabel(string materialName)
        {
            var s = materialName.Replace("Civilian_", string.Empty);
            return s switch
            {
                "Hair_Ginger_Cloth_Blue" => "Ginger+Blue",
                "Hair_Blonde" => "Blonde",
                "Hair_Ginger" => "Ginger",
                "Hair_Black" => "Black",
                "Cloth_Olive" => "Olive",
                _ => s,
            };
        }

        public static void Apply()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { Debug.LogError($"[variant-scene] prefab missing: {PrefabPath}"); return; }

            var guids = AssetDatabase.FindAssets("t:Material", new[] { VariantFolder });
            var mats = new List<Material>();
            foreach (var g in guids)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g));
                if (m != null) mats.Add(m);
            }
            if (mats.Count == 0) { Debug.LogError("[variant-scene] no variant materials found"); return; }
            mats.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // ---- ground ---------------------------------------------------------------------------
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Ground";
            ground.transform.position = new Vector3(0f, -0.02f, 0f);
            ground.transform.localScale = new Vector3(20f, 0.04f, 8f);

            // ---- lighting -------------------------------------------------------------------------
            var keyGo = new GameObject("Key Light");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.4f;
            key.color = new Color(1f, 0.97f, 0.92f);
            keyGo.transform.rotation = Quaternion.Euler(48f, 34f, 0f);

            var fillGo = new GameObject("Fill Light");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.55f;
            fill.color = new Color(0.82f, 0.88f, 1f);
            fillGo.transform.rotation = Quaternion.Euler(70f, -125f, 0f);

            // ---- one instance per variant, laid out in rows facing the camera -----------------------
            // A SINGLE ROW DOES NOT WORK for eight characters. Measured: one row of eight spans 10.4 m,
            // which forces the camera back to z=-17.75 and leaves each figure about 8% of the frame
            // height - identifiable by colour and nothing else. Two rows of four halve the width, so the
            // camera comes in roughly twice as close and the faces are legible.
            var count = mats.Count;
            var rows = (count + PerRow - 1) / PerRow;
            for (var i = 0; i < count; i++)
            {
                var row = i / PerRow;
                var col = i % PerRow;
                var inRow = Mathf.Min(PerRow, count - row * PerRow);
                var x = (col - (inRow - 1) * 0.5f) * Spacing;
                // NO STAGGER. Offsetting the back row by half a cell to un-occlude the characters put
                // their LABELS directly above the front row's, and the two lines merged into a single
                // unreadable strip - a worse outcome than the occlusion it fixed. Rows are aligned and
                // separated in depth instead, so each row owns one clear line of labels.
                var z = row * RowSpacing;

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                instance.name = mats[i].name;
                instance.transform.position = new Vector3(x, 0f, z);
                instance.transform.rotation = Quaternion.Euler(0f, 180f, 0f);  // face the camera

                foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    var arr = new Material[r.sharedMaterials.Length];
                    for (var s = 0; s < arr.Length; s++) arr[s] = mats[i];
                    r.sharedMaterials = arr;
                }

                // Floating label so a screenshot is self-describing.
                var labelGo = new GameObject($"Label_{mats[i].name}");
                var label = labelGo.AddComponent<TextMesh>();
                // SHORT LABELS ON THE BACK ROW. `Hair_Ginger_Cloth_Blue` is 22 characters and at this cell
                // width runs into its neighbours, printing as "Hair_GingGinger_Cloth_BlOriginal". The
                // front row's names fit, so only the over-long ones are abbreviated - the full material
                // name remains on the GameObject and in the Inspector.
                label.text = ShortLabel(mats[i].name);
                label.characterSize = 0.02f;
                label.fontSize = 90;
                label.anchor = TextAnchor.MiddleCenter;
                label.color = Color.white;
                // Lift alternating rows so their labels cannot collide. The staggered rows overlap in X
                // by half a cell, so at one height the back row's label lands on the front row's and the
                // three merge into a single unreadable strip.
                labelGo.transform.position = new Vector3(x, 2.02f, z);
                labelGo.transform.rotation = Quaternion.identity;
            }

            // ---- camera ---------------------------------------------------------------------------
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.13f, 0.14f, 0.16f);
            cam.fieldOfView = 34f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 60f;

            // Frame the whole block: width from the columns, depth from the rows.
            var totalWidth = Mathf.Min(count, PerRow) * Spacing;
            var totalDepth = (rows - 1) * RowSpacing;
            var distByWidth = (totalWidth * 0.5f) / Mathf.Tan(Mathf.Deg2Rad * cam.fieldOfView * 0.5f);
            var dist = distByWidth * 1.16f + totalDepth * 0.5f;
            var midZ = totalDepth * 0.5f;
            camGo.transform.position = new Vector3(0f, 1.05f, midZ - dist);
            camGo.transform.LookAt(new Vector3(0f, 0.98f, midZ));

            Directory.CreateDirectory(Path.GetDirectoryName(
                Path.Combine(Application.dataPath, "..", ScenePath))!);
            EditorSceneManager.SaveScene(scene, ScenePath);

            Debug.Log($"[variant-scene] saved {ScenePath} with {count} variants, camera at z=-{dist:F2}");
            foreach (var m in mats) Debug.Log($"[variant-scene]   {m.name}");
            Debug.Log("DONE_VARIANT_SCENE");
        }
    }
}
