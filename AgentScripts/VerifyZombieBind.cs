using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Answers the only question that matters for a mesh swap: <b>does this mesh bind correctly to the
///     bones the prefab already has?</b>
/// </summary>
/// <remarks>
///     <para>
///         Skinning evaluates <c>boneMatrix_i * bindpose_i</c> per joint, and that product equals identity
///         only when the bones and the bindposes are expressed in the SAME unit. Three earlier attempts to
///         decide this statically all failed to settle it:
///     </para>
///     <list type="number">
///         <item>comparing bone names from <c>GetComponentsInChildren</c> against <c>smr.bones</c> — those
///         are a traversal order and a binding order, so they differ by construction;</item>
///         <item>aligning past the container object and comparing again — still two different orderings;</item>
///         <item>comparing bindposes index by index — genuinely order-sensitive, and it showed the retopo
///         meshes bind at a <b>uniform x0.01</b> of the originals, which the check then waved through as "a
///         unit difference, not an order difference". That is a unit difference, and a unit difference is
///         exactly what breaks the product above.</item>
///     </list>
///     <para>
///         So this measures the product instead of arguing about it. The prefab is instantiated in a preview
///         scene, and for each candidate mesh the script reports how far
///         <c>bone.localToWorldMatrix * bindpose_i</c> departs from identity, with the ORIGINAL mesh as the
///         control — a swap is safe when the retopo's deviation is no worse than the original's. Read-only:
///         nothing is assigned or saved.
///     </para>
/// </remarks>
public static class VerifyZombieBind
{
    private static readonly (string Prefab, string Retopo)[] Pairs =
    {
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab", "Assets/00_Inbox/Models/Nurse_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",
         "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab",
         "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab",
         "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
         "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
         "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
         "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
         "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab",
         "Assets/01_Game/04_Zombies/Assets/Mechanic/Retopo/Mechanic_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab",
         "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab",
         "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.fbx"),
    };

    public static string Run()
    {
        var sb = new StringBuilder(6144);
        var safe = 0;
        var unsafeNames = new List<string>();

        foreach (var (prefabPath, retopoPath) in Pairs)
        {
            var label = System.IO.Path.GetFileNameWithoutExtension(prefabPath);
            sb.AppendLine();
            sb.AppendLine($"=== {label} ===");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var retopoMesh = AssetDatabase.LoadAllAssetsAtPath(retopoPath).OfType<Mesh>().FirstOrDefault();
            if (prefab == null || retopoMesh == null)
            {
                sb.AppendLine($"  [FAIL] prefab={prefab != null} retopoMesh={retopoMesh != null}");
                unsafeNames.Add(label);
                continue;
            }

            var scene = EditorSceneManager.NewPreviewScene();
            GameObject instance = null;
            try
            {
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr == null)
                {
                    sb.AppendLine("  [FAIL] no SkinnedMeshRenderer");
                    unsafeNames.Add(label);
                    continue;
                }

                var original = smr.sharedMesh;
                sb.AppendLine($"  bones={smr.bones.Length}  original='{original.name}' " +
                              $"retopo='{retopoMesh.name}'");

                var origDev = BindDeviation(smr, original);
                var retopoDev = BindDeviation(smr, retopoMesh);

                // World bounds through each mesh, so a wrong unit shows up as a wrong-size character rather
                // than only as a matrix number.
                var origBounds = BoundsWith(smr, original);
                var retopoBounds = BoundsWith(smr, retopoMesh);

                sb.AppendLine($"  bind deviation   : original={origDev:E3}  retopo={retopoDev:E3}");
                sb.AppendLine($"  world height     : original={origBounds.size.y:F4}  retopo={retopoBounds.size.y:F4}");
                sb.AppendLine($"  world y range    : original {origBounds.min.y:F3}..{origBounds.max.y:F3}  " +
                              $"retopo {retopoBounds.min.y:F3}..{retopoBounds.max.y:F3}");

                // Safe = the retopo binds as tightly as the original does, and the character stays the same
                // size. A 100x unit error fails both by orders of magnitude, so the margins are generous on
                // purpose: this is looking for a wrong answer, not a small one.
                var devOk = retopoDev <= Mathf.Max(origDev * 10f, 0.05f);
                var sizeOk = Mathf.Abs(retopoBounds.size.y - origBounds.size.y) <= origBounds.size.y * 0.1f;
                sb.AppendLine($"  deviation ok={devOk}  size ok={sizeOk}");
                sb.AppendLine(devOk && sizeOk
                    ? "  VERDICT: SAFE to swap the mesh"
                    : "  VERDICT: NOT SAFE -- the retopo mesh does not bind to these bones as-is");

                if (devOk && sizeOk)
                    safe++;
                else
                    unsafeNames.Add(label);
            }
            finally
            {
                if (instance != null)
                    Object.DestroyImmediate(instance);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        sb.AppendLine();
        sb.AppendLine($"SUMMARY: {safe}/{Pairs.Length} prefabs bind the retopo mesh correctly as-is");
        if (unsafeNames.Count > 0)
            sb.AppendLine($"         not safe: {string.Join(", ", unsafeNames)}");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     Largest departure from identity of <c>bone.localToWorldMatrix * bindpose[i]</c> across joints.
    /// </summary>
    private static float BindDeviation(SkinnedMeshRenderer smr, Mesh mesh)
    {
        if (mesh == null)
            return float.MaxValue;
        var bind = mesh.bindposes;
        if (bind.Length != smr.bones.Length)
            return float.MaxValue;

        var worst = 0f;
        for (var i = 0; i < bind.Length; i++)
        {
            if (smr.bones[i] == null)
                continue;
            var product = smr.bones[i].localToWorldMatrix * bind[i];
            for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
            {
                var expected = r == c ? 1f : 0f;
                worst = Mathf.Max(worst, Mathf.Abs(product[r, c] - expected));
            }
        }

        return worst;
    }

    /// <summary>World bounds of the skinned mesh bound to <paramref name="mesh" />.</summary>
    private static Bounds BoundsWith(SkinnedMeshRenderer smr, Mesh mesh)
    {
        var previous = smr.sharedMesh;
        smr.sharedMesh = mesh;
        var probe = new Mesh();
        try
        {
            smr.BakeMesh(probe, true);
            var v = probe.vertices;
            if (v.Length == 0)
                return new Bounds();
            var b = new Bounds(smr.transform.TransformPoint(v[0]), Vector3.zero);
            for (var i = 1; i < v.Length; i++)
                b.Encapsulate(smr.transform.TransformPoint(v[i]));
            return b;
        }
        finally
        {
            Object.DestroyImmediate(probe);
            smr.sharedMesh = previous;
        }
    }
}
