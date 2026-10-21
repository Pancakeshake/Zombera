using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Answers whether the ORIGINAL Nurse_Zombie can be driven by Humanoid clips at all, by building an
///     Avatar from its own skeleton and asking Unity whether that Avatar is valid.
/// </summary>
/// <remarks>
///     <para>
///         The interesting claim is not "does the FBX import as Humanoid" - it is <b>Generic with NoAvatar</b>,
///         measured earlier - but whether a Humanoid Avatar can exist over this skeleton. Unity fails an
///         Avatar build <i>silently</i>: <c>BuildHumanAvatar</c> returns a non-null Avatar whose <c>isValid</c>
///         is false, and an invalid Avatar makes the Animator play nothing rather than throw. So the verdict
///         has to be read, not inferred from a successful call.
///     </para>
///     <para>
///         Runs in a preview scene so the real ZombieTest is not touched, and so a failed experiment leaves no
///         component behind on an object that is now saved in the scene.
///     </para>
/// </remarks>
public static class ProbeOriginalNurseAvatar
{
    private const string OriginalFbx = "Assets/01_Game/04_Zombies/Assets/Nurse/Nurse_Zombie.fbx";
    private const string RetopoFbx = "Assets/00_Inbox/Models/Nurse_Retopo.fbx";
    private const string RetopoAvatarName = "Nurse_RetopoAvatar";
    private const string ShirtlessFbx =
        "Assets/03_ThirdParty/NewPunch/ShirtlessZombieFree/Models/ShirtlessZombie_FREE.fbx";

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var original = AssetDatabase.LoadAssetAtPath<GameObject>(OriginalFbx);
        var retopoAvatar = LoadAvatar(RetopoFbx, RetopoAvatarName);
        if (original == null)
        {
            sb.AppendLine($"[FAIL] no model at {OriginalFbx}");
            return Finish(sb);
        }

        sb.AppendLine($"retopo avatar '{RetopoAvatarName}' loaded={retopoAvatar != null} " +
                      $"isValid={(retopoAvatar != null && retopoAvatar.isValid)} " +
                      $"isHuman={(retopoAvatar != null && retopoAvatar.isHuman)}");
        if (retopoAvatar != null)
        {
            var hb = retopoAvatar.humanDescription.human;
            sb.AppendLine($"  humanDescription.human entries={hb.Length}");
            sb.AppendLine($"  rootBone='{(string.IsNullOrEmpty(retopoAvatar.humanDescription.skeleton.FirstOrDefault().name) ? "?" : "")}' " +
                          $"skeleton entries={retopoAvatar.humanDescription.skeleton.Length}");
        }

        var scene = EditorSceneManager.NewPreviewScene();
        GameObject instance = null;
        try
        {
            instance = (GameObject)PrefabUtility.InstantiatePrefab(original, scene);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr == null)
            {
                sb.AppendLine("[FAIL] original has no SkinnedMeshRenderer");
                return Finish(sb);
            }

            var bones = smr.bones;
            sb.AppendLine();
            sb.AppendLine($"original mesh='{smr.sharedMesh.name}' bones={bones.Length} " +
                          $"rootBone={(smr.rootBone == null ? "none" : smr.rootBone.name)}");
            sb.AppendLine($"  first bones: {string.Join(", ", bones.Take(6).Select(b => b.name))}");

            // 1. Can the RETOPO avatar drive this mesh's skeleton? Same 24 bone names, but an avatar is built
            // against specific transforms - borrowing one across models is exactly what the shipping prefab
            // does, so test it rather than assume either way.
            TestAvatar(sb, "borrowed Nurse_RetopoAvatar", retopoAvatar, smr, instance);

            // 2. The avatar the SHIPPING prefab already pairs with this exact mesh. If the retopo avatar's
            // collapse is an avatar/armature-scale mismatch, this one is the control that shows it - it is
            // known to be the pairing the game ships, so a sane pose here indicts the borrowed avatar.
            TestAvatar(sb, "borrowed ShirtlessZombie_FREEAvatar (what the prefab uses)",
                LoadAvatar(ShirtlessFbx, "ShirtlessZombie_FREEAvatar"), smr, instance);

            // 3. Build an avatar FROM this model's own skeleton and judge it on its own merits.
            var own = BuildOwnAvatar(original, sb);
            TestAvatar(sb, "built from this model", own, smr, instance);
        }
        finally
        {
            if (instance != null)
                Object.DestroyImmediate(instance);
            EditorSceneManager.ClosePreviewScene(scene);
        }

        return Finish(sb);
    }

    /// <summary>
    ///     Builds a Humanoid avatar from the model's own skeleton via the importer's auto-mapping.
    /// </summary>
    /// <remarks>
    ///     <c>AvatarBuilder.BuildHumanAvatar</c> is the same entry point the model importer uses when set to
    ///     Humanoid, so its verdict is the verdict the importer would reach - without changing the import
    ///     setting on an asset the game already ships.
    /// </remarks>
    private static Avatar BuildOwnAvatar(GameObject model, StringBuilder sb)
    {
        var importer = AssetImporter.GetAtPath(OriginalFbx) as ModelImporter;
        if (importer == null)
        {
            sb.AppendLine("  [warn] no ModelImporter; cannot read the auto-generated human description");
            return null;
        }

        var description = importer.humanDescription;
        sb.AppendLine();
        sb.AppendLine($"importer animationType={importer.animationType} " +
                      $"avatarSetup={(int)importer.avatarSetup} " +
                      $"sourceAvatar={(importer.sourceAvatar == null ? "none" : importer.sourceAvatar.name)}");
        sb.AppendLine($"  importer humanDescription.human={description.human.Length} " +
                      $"skeleton={description.skeleton.Length}");

        try
        {
            return AvatarBuilder.BuildHumanAvatar(model, description);
        }
        catch (System.Exception e)
        {
            sb.AppendLine($"  [warn] BuildHumanAvatar threw: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    /// <summary>
    ///     Attaches an Animator with the given avatar and reports whether clips actually deform the mesh.
    /// </summary>
    /// <remarks>
    ///     Validity flags are the cheap verdict; the deform check is the real one. An Animator whose avatar is
    ///     structurally wrong still reports a non-null avatar and simply refuses to retarget, which reads as
    ///     "the rig does not move" rather than "the avatar is wrong".
    /// </remarks>
    private static void TestAvatar(StringBuilder sb, string label, Avatar avatar, SkinnedMeshRenderer smr,
        GameObject root)
    {
        sb.AppendLine();
        sb.AppendLine($"--- {label} ---");
        if (avatar == null)
        {
            sb.AppendLine("  avatar=NULL - cannot drive anything");
            return;
        }

        sb.AppendLine($"  isValid={avatar.isValid} isHuman={avatar.isHuman} name='{avatar.name}'");
        if (avatar.humanDescription.human != null)
            sb.AppendLine($"  mapped human bones={avatar.humanDescription.human.Length}");

        var animator = root.GetComponent<Animator>();
        if (animator == null)
            animator = root.AddComponent<Animator>();
        animator.avatar = avatar;
        animator.applyRootMotion = false;

        var clip = LoadClip("Armature|Zombie_Idle_Loop") ?? LoadClip("Zombie_Walk_Fwd_Loop");
        if (clip == null)
        {
            sb.AppendLine("  [warn] no probe clip found in the project");
            return;
        }

        var rest = WorldBounds(smr);
        var posed = rest;
        AnimationMode.StartAnimationMode();
        try
        {
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(root, clip, Mathf.Clamp(clip.length * 0.5f, 0f, clip.length));
            AnimationMode.EndSampling();
            posed = WorldBounds(smr);
        }
        finally
        {
            AnimationMode.StopAnimationMode();
        }

        var moved = (posed.center - rest.center).magnitude > 1e-4f ||
                    (posed.size - rest.size).magnitude > 1e-4f;
        sb.AppendLine($"  clip='{clip.name}' rest size={rest.size} -> posed size={posed.size}");
        sb.AppendLine($"  => {(moved ? "MOVES - this avatar can drive the mesh" : "NO MOVEMENT - clips cannot drive this rig")}");
    }

    private static AnimationClip LoadClip(string name)
    {
        var guids = AssetDatabase.FindAssets($"t:AnimationClip {name}");
        foreach (var g in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip != null && clip.name == name)
                return clip;
        }

        return null;
    }

    private static Avatar LoadAvatar(string fbxPath, string avatarName)
    {
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            if (o is Avatar a && a.name == avatarName)
                return a;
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

    private static string Finish(StringBuilder sb)
    {
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
