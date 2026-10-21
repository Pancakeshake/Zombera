using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
///     Reports the open scenes and every GameObject in them that is or contains a Nurse, so the retopo
///     asset can be wired next to the existing character instead of guessing where it lives.
/// </summary>
/// <remarks>
///     <c>EditorSceneManager.GetSceneManagerSetup()</c> rather than <c>SceneManager.GetSceneAt</c>: the
///     latter includes scenes that are in the manager but NOT loaded, and calling
///     <c>GetRootGameObjects()</c> on one throws "The scene is not loaded" — which aborted the previous
///     version of this listing entirely rather than skipping the entry.
/// </remarks>
public static class NurseSceneState
{
    public static string Run()
    {
        var sb = new StringBuilder(4096);

        sb.AppendLine("=== open scenes ===");
        var setups = EditorSceneManager.GetSceneManagerSetup();
        foreach (var s in setups)
            sb.AppendLine($"  loaded={s.isLoaded,-5} active={s.isActive,-5} path='{s.path}'");

        sb.AppendLine();
        sb.AppendLine("=== Nurse objects in loaded scenes ===");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;

            foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var smr = t.GetComponent<SkinnedMeshRenderer>();
                if (smr == null)
                    continue;

                var mesh = smr.sharedMesh;
                sb.AppendLine($"  {scene.name} :: {Path(t)}");
                sb.AppendLine($"      mesh={Describe(mesh)}");
                sb.AppendLine($"      bones={(smr.bones == null ? 0 : smr.bones.Length)} " +
                              $"rootBone={smr.rootBone?.name} " +
                              $"localBounds={smr.localBounds.center}/{smr.localBounds.size}");
                var animator = t.GetComponentInParent<Animator>();
                sb.AppendLine($"      animator={(animator == null ? "none" : animator.name)} " +
                              $"avatar={(animator == null || animator.avatar == null ? "none" : animator.avatar.name)} " +
                              $"isHuman={(animator != null && animator.avatar != null && animator.avatar.isHuman)} " +
                              $"controller={(animator == null || animator.runtimeAnimatorController == null ? "none" : animator.runtimeAnimatorController.name)}");
                var mat = smr.sharedMaterial;
                sb.AppendLine($"      material={(mat == null ? "none" : mat.name)} " +
                              $"shader={(mat == null ? "-" : mat.shader.name)}");
                if (mat != null)
                {
                    var tex = mat.GetTexture("_BaseMap") ?? mat.GetTexture("_MainTex");
                    sb.AppendLine($"      baseMap={(tex == null ? "none" : tex.name)}");
                }
            }
        }

        sb.AppendLine();
        sb.AppendLine("=== prefab reference ===");
        const string Prefab = "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab";
        var prefabRoot = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        sb.AppendLine($"  {Prefab} loaded={prefabRoot != null}");
        if (prefabRoot != null)
        {
            var smr = prefabRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null)
            {
                sb.AppendLine($"      mesh={Describe(smr.sharedMesh)} bones={smr.bones?.Length} " +
                              $"rootBone={smr.rootBone?.name}");
            }

            var animator = prefabRoot.GetComponentInChildren<Animator>(true);
            if (animator != null)
                sb.AppendLine($"      animator.avatar={Describe(animator.avatar)} " +
                              $"controller={Describe(animator.runtimeAnimatorController)}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static string Path(Transform t)
    {
        var s = t.name;
        for (var p = t.parent; p != null; p = p.parent)
            s = p.name + "/" + s;
        return s;
    }

    private static string Describe(Object o)
    {
        if (o == null)
            return "none";
        var p = AssetDatabase.GetAssetPath(o);
        return string.IsNullOrEmpty(p) ? o.name : $"{o.name} [{p}]";
    }
}
