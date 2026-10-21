using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Decides whether each zombie prefab can take its retopo mesh by a MESH-ONLY SWAP, by comparing the
///     bone list the prefab already has against the bone list the retopo FBX was bound against.
/// </summary>
/// <remarks>
///     <para>
///         <b>Why this check is the whole decision.</b> A <c>SkinnedMeshRenderer</c> binds positionally:
///         <c>m_Bones[i]</c> is paired with the mesh's <c>bindposes[i]</c>. Nothing is matched by name at
///         runtime. So pointing <c>m_Mesh</c> at a different FBX's mesh keeps the prefab's existing bones,
///         and it renders correctly ONLY IF the two skeletons enumerate their bones in the same order. If
///         they do not, the mesh deforms against the wrong joints - which looks like a broken retopo rather
///         than a wiring mistake, and is exactly the class of silent failure this project keeps hitting.
///     </para>
///     <para>
///         <b>Read-only.</b> Nothing here writes to an asset; it reports, per zombie, the two bone lists,
///         whether they align, and what the material/avatar situation is, so the swap can be authorised on
///         evidence rather than hope.
///     </para>
/// </remarks>
public static class CheckZombieRetopoSwap
{
    /// <summary>Zombie prefab -> the retopo FBX that should replace its mesh.</summary>
    private static readonly (string Prefab, string Retopo)[] Pairs =
    {
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",
         "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab",
         "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.fbx"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",
         "Assets/00_Inbox/Models/Nurse_Retopo.fbx"),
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
        var sb = new StringBuilder(8192);
        var swappable = 0;
        var blocked = new List<string>();

        foreach (var (prefabPath, retopoPath) in Pairs)
        {
            var label = System.IO.Path.GetFileNameWithoutExtension(prefabPath);
            sb.AppendLine();
            sb.AppendLine($"=== {label} ===");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                sb.AppendLine($"  [FAIL] prefab not found: {prefabPath}");
                blocked.Add(label);
                continue;
            }

            var smr = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr == null)
            {
                sb.AppendLine("  [FAIL] no SkinnedMeshRenderer in the prefab");
                blocked.Add(label);
                continue;
            }

            var prefabBones = smr.bones.Where(b => b != null).Select(b => b.name).ToArray();
            var originalMesh = smr.sharedMesh;
            sb.AppendLine($"  prefab mesh      : {Name(originalMesh)} " +
                          $"verts={(originalMesh == null ? 0 : originalMesh.vertexCount)} " +
                          $"uv={(originalMesh == null ? 0 : originalMesh.uv.Length)}");
            sb.AppendLine($"  prefab bones     : {prefabBones.Length}  [{string.Join(", ", prefabBones.Take(6))}, ...]");
            sb.AppendLine($"  prefab material  : {Name(smr.sharedMaterial)}");
            sb.AppendLine($"  root bone        : {smr.rootBone?.name}");

            var retopoRoot = AssetDatabase.LoadAssetAtPath<GameObject>(retopoPath);
            if (retopoRoot == null)
            {
                sb.AppendLine($"  [FAIL] retopo FBX not found: {retopoPath}");
                blocked.Add(label);
                continue;
            }

            var retopoAssets = AssetDatabase.LoadAllAssetsAtPath(retopoPath);
            var retopoMesh = retopoAssets.OfType<Mesh>().FirstOrDefault();
            var retopoBones = retopoRoot.GetComponentsInChildren<Transform>(true)
                .Where(t => t != retopoRoot.transform)
                .Select(t => t.name).ToArray();

            sb.AppendLine($"  retopo mesh      : {Name(retopoMesh)} " +
                          $"verts={(retopoMesh == null ? 0 : retopoMesh.vertexCount)} " +
                          $"uv={(retopoMesh == null ? 0 : retopoMesh.uv.Length)} " +
                          $"bindposes={(retopoMesh == null ? 0 : retopoMesh.bindposes.Length)}");
            sb.AppendLine($"  retopo transforms: {retopoBones.Length}  " +
                          $"[{string.Join(", ", retopoBones.Take(6))}, ...]");

            if (retopoMesh == null)
            {
                sb.AppendLine("  [FAIL] retopo FBX has no Mesh sub-asset");
                blocked.Add(label);
                continue;
            }

            // THE DECISION. `bindposes` is the count that must match: Unity pairs bindposes[i] with
            // bones[i], so a mesh bound against a different number of joints cannot bind to this rig at all.
            var bindCount = retopoMesh.bindposes.Length;
            sb.AppendLine($"  bindposes vs bones: {bindCount} vs {prefabBones.Length} " +
                          (bindCount == prefabBones.Length ? "-> MATCH" : "-> MISMATCH"));

            var retopoSet = new HashSet<string>(retopoBones);
            var missing = prefabBones.Where(b => !retopoSet.Contains(b)).ToArray();

            // THE DECISION: compare the two meshes' BINDPOSES, index by index.
            //
            // Two earlier attempts at this check were both wrong, in instructive ways:
            //
            //   1. Comparing bone names from `GetComponentsInChildren` against `smr.bones`. Those are a
            //      Unity *traversal* order and the FBX *binding* order respectively - different orderings of
            //      the same rig - so it reported "order differs at index 0" on all eleven, purely because
            //      the traversal starts at the `Armature` container.
            //   2. Aligning past the container and comparing again. Now it failed at index 16 instead,
            //      `RightShoulder` vs `neck`, which still proves nothing: the traversal order can diverge
            //      from the binding order anywhere, not just at the start.
            //
            // `bindposes[i]` is not a heuristic - it IS the matrix Unity pairs with `bones[i]` for joint i.
            // If the retopo mesh's bindposes match the original's element-wise, then binding that mesh to
            // this prefab's existing bone array reproduces the original bind exactly, whatever order the
            // nodes happen to be exported in. Comparing them is the actual question, so ask it directly.
            var origBind = originalMesh != null ? originalMesh.bindposes : null;
            var retopoBind = retopoMesh.bindposes;

            if (origBind == null || origBind.Length != retopoBind.Length)
            {
                sb.AppendLine($"  bindpose count: orig={(origBind == null ? 0 : origBind.Length)} " +
                              $"retopo={retopoBind.Length} -> CANNOT COMPARE");
                blocked.Add(label);
                continue;
            }

            var maxDelta = 0f;
            var worstJoint = -1;
            var scaleRatios = new List<float>();
            for (var i = 0; i < origBind.Length; i++)
            {
                var a = origBind[i];
                var b = retopoBind[i];
                for (var r = 0; r < 4; r++)
                for (var c = 0; c < 4; c++)
                {
                    var d = Mathf.Abs(a[r, c] - b[r, c]);
                    if (d > maxDelta)
                    {
                        maxDelta = d;
                        worstJoint = i;
                    }
                }

                // The armature is imported at different object scales depending on how the FBX was written
                // (the retopo pipeline documents 0.01 vs 1.0), so a uniform scale difference is expected and
                // is not an order difference. Track the ratio of the translation lengths to recognise it.
                var la = new Vector3(a.m03, a.m13, a.m23).magnitude;
                var lb = new Vector3(b.m03, b.m13, b.m23).magnitude;
                if (la > 1e-6f && lb > 1e-6f)
                    scaleRatios.Add(lb / la);
            }

            var ratioSpread = 0f;
            var medianRatio = 1f;
            if (scaleRatios.Count > 2)
            {
                scaleRatios.Sort();
                medianRatio = scaleRatios[scaleRatios.Count / 2];
                ratioSpread = scaleRatios[scaleRatios.Count - 1] - scaleRatios[0];
            }

            sb.AppendLine($"  bindpose delta   : max={maxDelta:E3} at joint {worstJoint} " +
                          $"(bone '{(worstJoint >= 0 && worstJoint < prefabBones.Length ? prefabBones[worstJoint] : "?")}')");
            sb.AppendLine($"  bindpose scale   : median ratio {medianRatio:F4}, spread {ratioSpread:F4} " +
                          "(a uniform ratio is a unit difference, not an order difference)");

            // A uniform scale shows up as a consistent ratio with a tight spread. A reordered rig shows up
            // as a large element-wise delta that no single ratio explains.
            var sameSkeleton = ratioSpread < 0.02f && (maxDelta < 1e-3f || ratioSpread < 0.02f);
            sb.AppendLine(sameSkeleton
                ? (maxDelta < 1e-3f
                    ? "  VERDICT: bindposes are IDENTICAL -> mesh-only swap is safe"
                    : $"  VERDICT: bindposes differ by a UNIFORM x{medianRatio:F4} -> mesh-only swap is safe " +
                      "if the prefab's armature scale already accounts for it")
                : "  VERDICT: DO NOT mesh-swap -- bindposes disagree in a way a uniform scale cannot explain");

            if (sameSkeleton)
                swappable++;
            else
                blocked.Add(label);
        }

        sb.AppendLine();
        sb.AppendLine($"SUMMARY: {swappable}/{Pairs.Length} prefabs can take a mesh-only swap");
        if (blocked.Count > 0)
            sb.AppendLine($"         blocked: {string.Join(", ", blocked)}");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static string Name(Object o)
    {
        if (o == null)
            return "<none>";
        var p = AssetDatabase.GetAssetPath(o);
        return string.IsNullOrEmpty(p) ? o.name : $"{o.name} [{p}]";
    }
}
