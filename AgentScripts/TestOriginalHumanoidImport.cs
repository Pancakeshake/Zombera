using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Tests whether the ORIGINAL Nurse_Zombie can be made animatable by importing it as Humanoid, then
///     restores the importer unless told to keep the change.
/// </summary>
/// <remarks>
///     <para>
///         Three avatars were measured against this mesh and all three fail: the borrowed
///         <c>Nurse_RetopoAvatar</c> drives it but collapses a 1.71 m figure to 0.53 m (the two armatures
///         import at scale 100 vs 0.01 - a 10,000x mismatch); the third-party
///         <c>ShirtlessZombie_FREEAvatar</c> that the shipping prefab pairs with this exact mesh produces
///         <b>no movement at all</b>; and an avatar built from the model's own skeleton is invalid, because a
///         Generic import generates an empty humanDescription.
///     </para>
///     <para>
///         The untested route is the obvious one: let Unity build an avatar from this skeleton at its OWN
///         scale, by switching the import to Humanoid. That is a real change to a shipped asset, so this
///         measures it first and puts the importer back afterwards - <c>KeepImportSetting = true</c> is the
///         opt-in to actually keep it.
///     </para>
/// </remarks>
public static class TestOriginalHumanoidImport
{
    private const string OriginalFbx = "Assets/01_Game/04_Zombies/Assets/Nurse/Nurse_Zombie.fbx";

    /// <summary>When true the Humanoid import setting is left in place; otherwise it is restored.</summary>
    public static bool KeepImportSetting;

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var importer = AssetImporter.GetAtPath(OriginalFbx) as ModelImporter;
        if (importer == null)
            return $"[FAIL] no ModelImporter at {OriginalFbx}";

        var originalType = importer.animationType;
        var originalSetup = importer.avatarSetup;
        sb.AppendLine($"BEFORE animationType={originalType} avatarSetup={(int)originalSetup}");

        Avatar built = null;
        try
        {
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.SaveAndReimport();

            var reloaded = (ModelImporter)AssetImporter.GetAtPath(OriginalFbx);
            sb.AppendLine($"AFTER  animationType={reloaded.animationType} " +
                          $"avatarSetup={(int)reloaded.avatarSetup}");

            built = AssetDatabase.LoadAllAssetsAtPath(OriginalFbx).OfType<Avatar>().FirstOrDefault();
            sb.AppendLine($"avatar sub-asset={(built == null ? "NONE" : built.name)} " +
                          $"isValid={(built != null && built.isValid)} " +
                          $"isHuman={(built != null && built.isHuman)}");
            if (built != null)
                sb.AppendLine($"  mapped human bones={built.humanDescription.human.Length}");

            if (built == null)
            {
                sb.AppendLine("[FAIL] Humanoid import produced no avatar");
                return sb.ToString();
            }

            AppendDeformCheck(sb, built);
        }
        finally
        {
            if (!KeepImportSetting)
            {
                var restore = (ModelImporter)AssetImporter.GetAtPath(OriginalFbx);
                restore.animationType = originalType;
                restore.avatarSetup = originalSetup;
                restore.SaveAndReimport();
                var back = (ModelImporter)AssetImporter.GetAtPath(OriginalFbx);
                sb.AppendLine();
                sb.AppendLine($"RESTORED animationType={back.animationType} " +
                              $"avatarSetup={(int)back.avatarSetup} " +
                              $"(avatar sub-asset now=" +
                              $"{AssetDatabase.LoadAllAssetsAtPath(OriginalFbx).OfType<Avatar>().Count()})");
            }
            else
            {
                sb.AppendLine();
                sb.AppendLine("KEPT the Humanoid import setting (KeepImportSetting = true)");
            }
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     Samples a clip onto the original rig with its own new avatar and reports whether the pose is sane.
    /// </summary>
    /// <remarks>
    ///     "MOVES" is not the verdict - the borrowed retopo avatar also moved the mesh, into a half-metre
    ///     crouch. The height is compared against the rest height for that reason: a correct retarget keeps a
    ///     1.7 m biped within a few tens of centimetres of standing, while a scale mismatch collapses it.
    /// </remarks>
    private static void AppendDeformCheck(StringBuilder sb, Avatar avatar)
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(OriginalFbx);
        var scene = EditorSceneManager.NewPreviewScene();
        GameObject instance = null;
        try
        {
            instance = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr == null)
            {
                sb.AppendLine("[FAIL] no SkinnedMeshRenderer on the original");
                return;
            }

            var animator = instance.GetComponent<Animator>();
            if (animator == null)
                animator = instance.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.applyRootMotion = false;

            var rest = WorldBounds(smr);
            sb.AppendLine();
            sb.AppendLine($"rest size={rest.size} y {rest.min.y:F3}..{rest.max.y:F3}");

            foreach (var clipName in new[]
                         { "Armature|Zombie_Idle_Loop", "Zombie_Walk_Fwd_Loop", "Armature_Death01" })
            {
                var clip = LoadClip(clipName);
                if (clip == null)
                {
                    sb.AppendLine($"  {clipName,-26} NOT FOUND");
                    continue;
                }

                AnimationMode.StartAnimationMode();
                Bounds posed;
                try
                {
                    AnimationMode.BeginSampling();
                    AnimationMode.SampleAnimationClip(instance, clip, Mathf.Clamp(clip.length * 0.5f, 0f, clip.length));
                    AnimationMode.EndSampling();
                    posed = WorldBounds(smr);
                }
                finally
                {
                    AnimationMode.StopAnimationMode();
                }

                var moved = (posed.center - rest.center).magnitude > 1e-4f ||
                            (posed.size - rest.size).magnitude > 1e-4f;
                var heightRatio = rest.size.y > 1e-4f ? posed.size.y / rest.size.y : 0f;
                sb.AppendLine($"  {clipName,-26} size={posed.size} heightRatio={heightRatio:F3} " +
                              $"{(moved ? "MOVES" : "static")} " +
                              $"{(heightRatio is > 0.55f and < 1.8f ? "PLAUSIBLE" : "IMPLAUSIBLE POSE")}");
            }
        }
        finally
        {
            if (instance != null)
                Object.DestroyImmediate(instance);
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    private static AnimationClip LoadClip(string name)
    {
        foreach (var g in AssetDatabase.FindAssets($"t:AnimationClip {name}"))
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(g));
            if (clip != null && clip.name == name)
                return clip;
        }

        return null;
    }

    private static Bounds WorldBounds(SkinnedMeshRenderer smr)
    {
        var mesh = new Mesh();
        try
        {
            smr.BakeMesh(mesh, true);
            var v = mesh.vertices;
            if (v.Length == 0)
                return new Bounds();
            var toWorld = smr.transform.localToWorldMatrix;
            var b = new Bounds(toWorld.MultiplyPoint3x4(v[0]), Vector3.zero);
            for (var i = 1; i < v.Length; i++)
                b.Encapsulate(toWorld.MultiplyPoint3x4(v[i]));
            return b;
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }
}
