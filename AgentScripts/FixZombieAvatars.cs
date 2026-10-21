using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Ensures every rebuilt zombie prefab has a HUMANOID avatar on its Animator.
/// </summary>
/// <remarks>
///     <para>
///         The zombie controller is <c>Zombie_Default</c>, whose clips are Humanoid muscle curves. Unity only
///         retargets those onto an <c>Animator</c> whose avatar is Humanoid - with anything else the clips
///         bind to nothing and the zombie stands in its bind pose, which looks like a broken rig rather than
///         a broken avatar.
///     </para>
///     <para>
///         Measured after the rebuild: ten of the eleven copied a Humanoid avatar across and reported
///         <c>isHuman=True</c>, but <c>Zombie_Hospital_patient</c> came out with
///         <c>UMA_HumanFemaleToToon-Blender-269ExportAvatar</c> and <c>isHuman=False</c>, because that is
///         what its old prefab carried. All eleven rigs are the same 24-joint skeleton with the same bone
///         names - that is what makes one Humanoid avatar valid for all of them - so a single known-good
///         Humanoid avatar is the right answer for any that is not already Humanoid.
///     </para>
///     <para>Read-only for prefabs that already pass; only non-Humanoid ones are rewritten.</para>
/// </remarks>
public static class FixZombieAvatars
{
    private const string ReferenceAvatarFbx =
        "Assets/03_ThirdParty/NewPunch/ShirtlessZombieFree/Models/ShirtlessZombie_FREE.fbx";

    private static readonly string[] Prefabs =
    {
        "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",
        "Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",
        "Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab",
        "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab",
        "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
        "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
        "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
        "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
        "Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab",
        "Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab",
        "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab",
    };

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var referenceAvatar = AssetDatabase.LoadAllAssetsAtPath(ReferenceAvatarFbx)
            .OfType<Avatar>().FirstOrDefault();
        sb.AppendLine($"reference avatar: {(referenceAvatar == null ? "<none>" : referenceAvatar.name)} " +
                      $"isValid={(referenceAvatar != null && referenceAvatar.isValid)} " +
                      $"isHuman={(referenceAvatar != null && referenceAvatar.isHuman)}");

        if (referenceAvatar == null || !referenceAvatar.isHuman)
        {
            sb.AppendLine("[FAIL] the reference avatar is not usable - nothing changed");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        var fixedCount = 0;
        foreach (var path in Prefabs)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var label = System.IO.Path.GetFileNameWithoutExtension(path);
            if (prefab == null)
            {
                sb.AppendLine($"{label,-32} [FAIL] not found");
                continue;
            }

            var animator = prefab.GetComponent<Animator>();
            if (animator == null)
            {
                sb.AppendLine($"{label,-32} [WARN] no Animator on the root");
                continue;
            }

            var before = animator.avatar;
            if (before != null && before.isHuman)
            {
                sb.AppendLine($"{label,-32} ok      avatar={before.name} isHuman=True");
                continue;
            }

            // LoadPrefabContents gives a writable copy of the prefab; SaveAsPrefabAsset writes it back
            // under the SAME path, which preserves the GUID every reference depends on.
            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var a = contents.GetComponent<Animator>();
                a.avatar = referenceAvatar;
                PrefabUtility.SaveAsPrefabAsset(contents, path);
                fixedCount++;
                sb.AppendLine($"{label,-32} FIXED   avatar={before?.name ?? "<none>"} (isHuman=False) " +
                              $"-> {referenceAvatar.name}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        sb.AppendLine();
        sb.AppendLine($"fixed {fixedCount} prefab(s)");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
