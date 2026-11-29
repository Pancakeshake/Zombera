using System;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Characters.Modular;

namespace Zombera.Editor.ModularRig
{
    /// <summary>
    ///     Builds <c>Assets/00_Scenes/ModularCharacterDojo.unity</c> and captures offline verification renders
    ///     (bare, dressed, morphed, posed, and 5-zone dismembered) without touching live UMA scenes.
    /// </summary>
    public static class BuildModularCharacterDojo
    {
        public const string DojoScenePath = "Assets/00_Scenes/ModularCharacterDojo.unity";
        public const string DojoControllerPath = "Assets/02_Shared/Prefabs/ModularCharacters/ModularDojoAnimator.controller";
        public const string DefaultCombatClipPath =
            "Assets/02_Shared/Animations/Animation Packs/ExtractedClips/Combat/Animation_Attack.anim";

        [MenuItem("Tools/Zombera/Modular Rig/Build Prototype & Dojo Scene")]
        public static void BuildAllAndOpenDojo()
        {
            ModularRigAssetImporter.ImportAllPrototypeAssets();
            BuildDojoScene(openSceneAfter: true);
        }

        public static void BuildDojoScene(bool openSceneAfter = false)
        {
            var malePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModularRigAssetImporter.PrefabsRoot + "/Base_Male.prefab");
            var femalePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModularRigAssetImporter.PrefabsRoot + "/Base_Female.prefab");
            var catalog = AssetDatabase.LoadAssetAtPath<ModularCharacterCatalog>(ModularRigAssetImporter.CatalogAssetPath);

            if (malePrefab == null || femalePrefab == null || catalog == null)
                throw new InvalidOperationException("Run ModularRigAssetImporter.ImportAllPrototypeAssets() first.");

            var controller = BuildOrLoadDojoAnimatorController();
            var previousScenePath = SceneManager.GetActiveScene().path;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try
            {
                SetupLightingAndStage();

                var maleGo = (GameObject)PrefabUtility.InstantiatePrefab(malePrefab);
                maleGo.name = "Modular_Male";
                maleGo.transform.position = new Vector3(-0.85f, 0f, 0f);
                var maleRig = maleGo.GetComponent<ModularCharacterRig>();
                if (maleRig.Animator != null && controller != null)
                    maleRig.Animator.runtimeAnimatorController = controller;

                var femaleGo = (GameObject)PrefabUtility.InstantiatePrefab(femalePrefab);
                femaleGo.name = "Modular_Female";
                femaleGo.transform.position = new Vector3(0.85f, 0f, 0f);
                var femaleRig = femaleGo.GetComponent<ModularCharacterRig>();
                if (femaleRig.Animator != null && controller != null)
                    femaleRig.Animator.runtimeAnimatorController = controller;

                var harnessGo = new GameObject("ModularDojoHarness");
                var harness = harnessGo.AddComponent<ModularDojoHarness>();
                harness.Configure(maleRig, femaleRig, catalog);

                EditorSceneManager.SaveScene(scene, DojoScenePath);
                Debug.Log($"[BuildModularCharacterDojo] Saved '{DojoScenePath}'.");
            }
            finally
            {
                if (!openSceneAfter && !string.IsNullOrEmpty(previousScenePath) && File.Exists(previousScenePath))
                    EditorSceneManager.OpenScene(previousScenePath, OpenSceneMode.Single);
            }
        }

        /// <summary>
        ///     Renders 4 deterministic PNG verification snapshots (bare, dressed, morphed, dismembered) into
        ///     <paramref name="outputDir"/> using an isolated temporary preview camera in ModularCharacterDojo.
        /// </summary>
        public static string CaptureVerificationSnapshots(string outputDir)
        {
            Directory.CreateDirectory(outputDir);

            var prevScene = SceneManager.GetActiveScene().path;
            var tempScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try
            {
                // Load assets AFTER NewScene() so UnloadUnusedAssets cannot destroy unreferenced ScriptableObjects.
                var malePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModularRigAssetImporter.PrefabsRoot + "/Base_Male.prefab");
                var femalePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModularRigAssetImporter.PrefabsRoot + "/Base_Female.prefab");
                var catalog = AssetDatabase.LoadAssetAtPath<ModularCharacterCatalog>(ModularRigAssetImporter.CatalogAssetPath);

                var cam = SetupLightingAndStage();

                var male = (GameObject)PrefabUtility.InstantiatePrefab(malePrefab);
                male.transform.position = new Vector3(-0.72f, 0f, 0f);
                var maleRig = male.GetComponent<ModularCharacterRig>();
                maleRig.EnsureInitialized();

                var female = (GameObject)PrefabUtility.InstantiatePrefab(femalePrefab);
                female.transform.position = new Vector3(0.72f, 0f, 0f);
                var femaleRig = female.GetComponent<ModularCharacterRig>();
                femaleRig.EnsureInitialized();

                // 1. Bare base bodies (verify seamless splits, closed female jaw, ground contact)
                RenderCameraToPng(cam, Path.Combine(outputDir, "01_bare.png"), 1280, 720);

                // 2. Synchronous full outfit equip (verify bone binding & BodyHideZone shader mask)
                EquipAllFromCatalog(maleRig, catalog);
                EquipAllFromCatalog(femaleRig, catalog);
                RenderCameraToPng(cam, Path.Combine(outputDir, "02_dressed.png"), 1280, 720);

                // 3. Curated BlendShapes + Infected Rot (verify garment BlendShape follow)
                maleRig.SetMorphWeight("belly", 90f);
                maleRig.SetMorphWeight("upperMuscle", 95f);
                maleRig.SetMorphWeight("shoulderWidth", 85f);
                femaleRig.SetMorphWeight("hipWidth", 85f);
                femaleRig.SetMorphWeight("upperMuscle", 70f);
                femaleRig.SetInfectedProgress(0.65f);
                RenderCameraToPng(cam, Path.Combine(outputDir, "03_morphed_infected.png"), 1280, 720);

                // 4. 5-zone dismemberment (Male: Head + LeftArm; Female: RightArm + LeftLeg)
                maleRig.ResetAllMorphs();
                femaleRig.ResetAllMorphs();
                femaleRig.SetInfectedProgress(0.25f);
                maleRig.TrySever(DismemberZone.Head, Vector3.up, bypassGoreSetting: true);
                maleRig.TrySever(DismemberZone.LeftArm, Vector3.left, bypassGoreSetting: true);
                femaleRig.TrySever(DismemberZone.RightArm, Vector3.right, bypassGoreSetting: true);
                femaleRig.TrySever(DismemberZone.LeftLeg, Vector3.left, bypassGoreSetting: true);
                RenderCameraToPng(cam, Path.Combine(outputDir, "04_dismembered.png"), 1280, 720);

                // 5. Humanoid animation pose test via real Mecanim Animator retargeting (NOT SampleAnimation!)
                maleRig.ResetGore();
                femaleRig.ResetGore();
                var controller = BuildOrLoadDojoAnimatorController();
                if (controller != null)
                {
                    EvaluateHumanoidPose(maleRig.Animator, controller, 0.45f);
                    EvaluateHumanoidPose(femaleRig.Animator, controller, 0.45f);
                }
                RenderCameraToPng(cam, Path.Combine(outputDir, "05_posed_combat.png"), 1280, 720);

                return $"Captured 5 snapshots to {outputDir} (maleBones={maleRig.BoneMap.Count}, femaleBones={femaleRig.BoneMap.Count}, " +
                       $"maleHuman={maleRig.Animator?.avatar?.isHuman}, femaleHuman={femaleRig.Animator?.avatar?.isHuman})";
            }
            finally
            {
                if (!string.IsNullOrEmpty(prevScene) && File.Exists(prevScene))
                    EditorSceneManager.OpenScene(prevScene, OpenSceneMode.Single);
                else
                    EditorSceneManager.CloseScene(tempScene, false);
            }
        }

        private static Camera SetupLightingAndStage()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "DojoGround";
            ground.transform.localScale = new Vector3(2f, 1f, 2f);
            var groundMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            groundMat.color = new Color(0.22f, 0.24f, 0.26f, 1f);
            ground.GetComponent<MeshRenderer>().sharedMaterial = groundMat;

            var keyGo = new GameObject("KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.6f;
            key.shadows = LightShadows.Soft;
            keyGo.transform.rotation = Quaternion.Euler(38f, 148f, 0f);

            var fillGo = new GameObject("FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.55f;
            fill.color = new Color(0.75f, 0.85f, 1f, 1f);
            fillGo.transform.rotation = Quaternion.Euler(20f, -35f, 0f);

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.11f, 0.12f, 0.14f, 1f);
            cam.fieldOfView = 38f;
            cam.transform.position = new Vector3(0f, 1.25f, 3.65f);
            cam.transform.LookAt(new Vector3(0f, 1.02f, 0f));
            return cam;
        }

        private static AnimatorController BuildOrLoadDojoAnimatorController()
        {
            var existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(DojoControllerPath);
            if (existing != null)
            {
                var states = existing.layers[0].stateMachine.states;
                for (var i = 0; i < states.Length; i++)
                    states[i].state.iKOnFeet = true;
                return existing;
            }

            var controller = AnimatorController.CreateAnimatorControllerAtPath(DojoControllerPath);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(DefaultCombatClipPath);
            if (clip != null)
            {
                var state = controller.layers[0].stateMachine.AddState("CombatSample");
                state.motion = clip;
                state.iKOnFeet = true;
                controller.layers[0].stateMachine.defaultState = state;
            }

            EditorUtility.SetDirty(controller);
            return controller;
        }

        private static void EvaluateHumanoidPose(
            Animator animator,
            RuntimeAnimatorController controller,
            float sampleSeconds)
        {
            if (animator == null || controller == null) return;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.applyRootMotion = false;
            animator.runtimeAnimatorController = controller;
            animator.Rebind();
            animator.Update(0f);
            animator.Update(sampleSeconds);

            // Ground the lowest supporting sole cleanly onto y=0 for clips whose authored root dips.
            var leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            var rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            var lowestSole = float.MaxValue;
            if (leftFoot != null) lowestSole = Mathf.Min(lowestSole, leftFoot.position.y - animator.leftFeetBottomHeight);
            if (rightFoot != null) lowestSole = Mathf.Min(lowestSole, rightFoot.position.y - animator.rightFeetBottomHeight);
            if (lowestSole < float.MaxValue && Mathf.Abs(lowestSole) > 0.002f)
            {
                var p = animator.transform.position;
                p.y -= lowestSole;
                animator.transform.position = p;
            }
        }

        private static readonly string[] DojoStarterIds =
        {
            "White_Shirt",
            "Camo_Pants",
            "Camo_Boots",
            "Camo_Hat",
            "Backpack"
        };

        private static void EquipAllFromCatalog(ModularCharacterRig rig, ModularCharacterCatalog catalog)
        {
            if (rig == null || catalog == null) return;
            for (var i = 0; i < DojoStarterIds.Length; i++)
            {
                if (catalog.TryResolveGarment(DojoStarterIds[i], out var def))
                    rig.EquipGarment(def);
            }
        }

        private static void RenderCameraToPng(Camera cam, string pngPath, int width, int height)
        {
            // Force Edit-Mode SkinnedMeshRenderers to recalculate bone matrices for every snapshot
            // so newly posed rigs & garments never display stale cached A-pose skinning.
            var allSmrs = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None);
            for (var i = 0; i < allSmrs.Length; i++)
                allSmrs[i].forceMatrixRecalculationPerRender = true;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            var prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(pngPath, tex.EncodeToPNG());
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }
    }
}
