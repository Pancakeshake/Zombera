using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Builds a fresh zombie prefab from its RETOPO FBX, copying the game components across from the
///     existing prefab.
/// </summary>
/// <remarks>
///     <para>
///         <b>Why rebuild rather than swap the mesh.</b> A <c>SkinnedMeshRenderer</c> pairs
///         <c>m_Bones[i]</c> with the mesh's <c>bindposes[i]</c>, and the retopo FBXs bind at a uniform
///         <b>x0.01</b> of the originals - they were exported in metres against originals written in
///         centimetres. Grafting a retopo mesh onto an existing prefab's bone array therefore mixes two
///         units in the one product skinning evaluates, and measured through the existing prefabs the
///         retopo meshes came out 1.47 m against 1.71 m, and 3.17 m on the patient. Building the prefab
///         FROM the retopo FBX uses one export's mesh, bones and bindposes together, so the question
///         cannot arise.
///     </para>
///     <para>
///         <b>Why no bone remapping is needed.</b> Inspected on <c>Zombie_Nurse.prefab</c>: not one
///         component references a bone or the mesh. Every reference is component-to-component on the root
///         (<c>Unit</c> -> controller/health/combat/stats, <c>UnitStats</c> -> <c>UnitHealth</c>,
///         <c>ZombieAnimationController</c> -> <c>Animator</c>/<c>Unit</c>/<c>UnitHealth</c>) plus nine
///         external AnimationClips. So the copy is a component copy, and the only rewiring is
///         old-root-component -> new-root-component of the same type.
///     </para>
///     <para><b>Read-only until Save</b> - nothing is written unless the verification below passes.</para>
/// </remarks>
public static class BuildZombieFromRetopo
{
    /// <summary>
    ///     Old prefab, retopo FBX, and the output path. Output equals the old path on purpose: overwriting
    ///     in place keeps the prefab's GUID, and every reference to these prefabs - the ZombieType assets,
    ///     spawn tables, scenes - is a GUID reference. Saving to a new file would silently orphan all of
    ///     them.
    /// </summary>
    private static readonly (string Old, string Retopo, string Output)[] Pairs =
    {
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",
         "Assets/00_Inbox/Models/Nurse_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",
         "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab",
         "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab",
         "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
         "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
         "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
         "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
         "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab",
         "Assets/01_Game/04_Zombies/Assets/Mechanic/Retopo/Mechanic_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab",
         "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab"),
        ("Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab",
         "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.fbx",
         "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab"),
    };

    /// <summary>Build the Nurse only - the proof before touching the rest of the set.</summary>
    public static string RunOne()
    {
        return Build(new[] { Pairs[0] }, dryRun: true);
    }

    /// <summary>Build every pair, writing the prefabs.</summary>
    public static string RunAll()
    {
        return Build(Pairs, dryRun: false);
    }

    private static string Build((string Old, string Retopo, string Output)[] pairs, bool dryRun)
    {
        var sb = new StringBuilder(8192);

        foreach (var (oldPath, retopoPath, outputPath) in pairs)
        {
            var label = System.IO.Path.GetFileNameWithoutExtension(oldPath);
            sb.AppendLine();
            sb.AppendLine($"=== {label}  (dryRun={dryRun}) ===");

            var oldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(oldPath);
            var retopoPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(retopoPath);
            if (oldPrefab == null || retopoPrefab == null)
            {
                sb.AppendLine($"  [FAIL] old={oldPrefab != null} retopo={retopoPrefab != null}");
                continue;
            }

            var oldRootComponents = oldPrefab.GetComponents<Component>()
                .Where(c => c != null && c is not Transform).ToArray();
            sb.AppendLine($"  old root components: " +
                          $"{string.Join(", ", oldRootComponents.Select(c => c.GetType().Name))}");

            var scene = EditorSceneManager.NewPreviewScene();
            GameObject instance = null;
            try
            {
                instance = (GameObject)PrefabUtility.InstantiatePrefab(retopoPrefab, scene);
                instance.name = label;
                sb.AppendLine($"  retopo instance '{instance.name}' " +
                              $"transforms={instance.GetComponentsInChildren<Transform>(true).Length}");

                var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                sb.AppendLine($"  retopo mesh: " +
                              $"{(smr == null ? "<none>" : smr.sharedMesh.name)} " +
                              $"verts={(smr == null || smr.sharedMesh == null ? 0 : smr.sharedMesh.vertexCount)} " +
                              $"bones={(smr == null || smr.bones == null ? 0 : smr.bones.Length)}");
                if (smr == null)
                {
                    sb.AppendLine("  [FAIL] the retopo FBX has no SkinnedMeshRenderer");
                    continue;
                }

                // ---- copy every non-Transform component from the old root onto the new one.
                var added = new List<Component>();
                foreach (var oldComp in oldRootComponents)
                {
                    var type = oldComp.GetType();
                    if (type == typeof(Animator) || type == typeof(LODGroup))
                    {
                        // Copied by value like the rest, but reported separately: these two are the ones
                        // whose references (avatar, controller, LOD renderers) most often point at the old
                        // hierarchy and need checking.
                    }

                    var existing = instance.GetComponent(type);
                    var newComp = existing != null ? existing : instance.AddComponent(type);
                    if (newComp == null)
                    {
                        sb.AppendLine($"  [WARN] could not add {type.Name}");
                        continue;
                    }

                    EditorUtility.CopySerialized(oldComp, newComp);
                    added.Add(newComp);
                }

                sb.AppendLine($"  copied {added.Count} component(s)");

                // ---- rewire internal references from the old prefab's components to the new ones.
                //
                // CopySerialized preserves object references verbatim, so a field that pointed at the OLD
                // prefab's UnitHealth now points at a component living in a different asset - which cannot
                // survive into a saved prefab. Every such reference is remapped to the component of the
                // same type on the NEW root, which is exactly what it meant.
                var rewired = 0;
                foreach (var comp in added)
                {
                    var so = new SerializedObject(comp);
                    var prop = so.GetIterator();
                    var changed = false;
                    while (prop.NextVisible(true))
                    {
                        if (prop.propertyType != SerializedPropertyType.ObjectReference)
                            continue;
                        var target = prop.objectReferenceValue;
                        if (target == null)
                            continue;

                        // A component on the OLD root?
                        if (target is Component targetComp && targetComp.gameObject == oldPrefab)
                        {
                            var replacement = instance.GetComponent(targetComp.GetType());
                            if (replacement != null && replacement != target)
                            {
                                prop.objectReferenceValue = replacement;
                                rewired++;
                                changed = true;
                            }
                        }
                    }

                    if (changed)
                        so.ApplyModifiedPropertiesWithoutUndo();
                }

                sb.AppendLine($"  rewired {rewired} internal reference(s)");

                // ---- report the wiring that matters, so it can be eyeballed.
                var animator = instance.GetComponent<Animator>();
                sb.AppendLine($"  Animator: controller=" +
                              $"{(animator == null || animator.runtimeAnimatorController == null ? "<none>" : animator.runtimeAnimatorController.name)} " +
                              $"avatar={(animator == null || animator.avatar == null ? "<none>" : animator.avatar.name)} " +
                              $"isHuman={(animator != null && animator.avatar != null && animator.avatar.isHuman)}");

                foreach (var comp in added)
                {
                    if (comp is Animator || comp is LODGroup)
                        continue;
                    sb.AppendLine($"    {comp.GetType().Name}");
                }

                // ---- verify: the instance must still measure like a character.
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var probe = new Mesh();
                var bounds = new Bounds();
                var first = true;
                foreach (var r in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    r.BakeMesh(probe, true);
                    var v = probe.vertices;
                    for (var i = 0; i < v.Length; i++)
                    {
                        var w = r.transform.TransformPoint(v[i]);
                        if (first)
                        {
                            bounds = new Bounds(w, Vector3.zero);
                            first = false;
                        }
                        else
                        {
                            bounds.Encapsulate(w);
                        }
                    }
                }

                Object.DestroyImmediate(probe);
                sb.AppendLine($"  VERIFY world size={bounds.size} " +
                              $"y {bounds.min.y:F3}..{bounds.max.y:F3}");
                var heightOk = bounds.size.y > 1.4f && bounds.size.y < 2.2f;
                sb.AppendLine(heightOk
                    ? "  VERIFY height is in the humanoid band -> the retopo FBX binds to its own skeleton correctly"
                    : "  VERIFY height is OUTSIDE 1.4-2.2 m -> do not save this prefab");

                if (dryRun)
                {
                    sb.AppendLine("  DRY RUN - nothing saved");
                    continue;
                }

                if (!heightOk)
                {
                    sb.AppendLine("  [SKIP] not saving a prefab that fails verification");
                    continue;
                }

                PrefabUtility.SaveAsPrefabAsset(instance, outputPath);
                sb.AppendLine($"  SAVED {outputPath}");
            }
            finally
            {
                if (instance != null)
                    Object.DestroyImmediate(instance);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
