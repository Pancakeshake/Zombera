using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Sets the retopo FBX to Humanoid and reports what Unity actually made of it - avatar validity, the
///     auto-mapped bone table, and the model's ORIENTATION IN UNITY'S OWN SPACE. The original
///     <c>Nurse_Zombie.fbx</c> is measured the same way and printed alongside, so the new asset can be
///     compared to the one that is known to work rather than judged on its own.
/// </summary>
/// <remarks>
///     The orientation half is the point. The upside-down export was invisible to every Blender-side check
///     (Blender's FBX importer applies its own axis conversion and hid it), and it was only caught by
///     decoding the FBX node tree by hand. This measures it where it matters instead: after Unity's
///     importer has done its conversion, is the head above the feet, and does the mesh stand on y=0?
/// </remarks>
public static class CheckHumanoidRetopo
{
    private const string RetopoPath = "Assets/00_Inbox/Models/Nurse_Retopo.fbx";
    private const string ReferencePath = "Assets/01_Game/04_Zombies/Assets/Nurse/Nurse_Zombie.fbx";

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        SetHumanoid(RetopoPath, sb);

        Report(RetopoPath, sb, "NEW retopo (Data Transfer rig)");
        Report(ReferencePath, sb, "REFERENCE Nurse_Zombie (known good)");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void SetHumanoid(string path, StringBuilder sb)
    {
        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null)
        {
            sb.AppendLine($"[FAIL] no ModelImporter at {path}");
            return;
        }

        sb.AppendLine($"importer {path}");
        sb.AppendLine($"  before: animationType={importer.animationType} " +
                      $"avatarSetup={importer.avatarSetup} importAnimation={importer.importAnimation} " +
                      $"globalScale={importer.globalScale} useFileScale={importer.useFileScale}");

        // Humanoid, with an avatar CREATED from this model. CreateFromThisModel is what makes Unity build
        // the avatar here instead of copying one from another asset, which is the only option that works
        // for a rig whose bone names are its own.
        var changed = false;
        if (importer.animationType != ModelImporterAnimationType.Human)
        {
            importer.animationType = ModelImporterAnimationType.Human;
            changed = true;
        }

        if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
        {
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            changed = true;
        }

        if (!changed)
        {
            sb.AppendLine("  already Humanoid + CreateFromThisModel; reimporting anyway to re-read the file");
        }

        importer.SaveAndReimport();
        sb.AppendLine("  SaveAndReimport() done");
    }

    private static void Report(string path, StringBuilder sb, string label)
    {
        sb.AppendLine();
        sb.AppendLine($"=== {label} ===");
        sb.AppendLine($"  {path}");

        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null)
        {
            sb.AppendLine("  [FAIL] not imported");
            return;
        }

        sb.AppendLine($"  animationType={importer.animationType}  avatarSetup={importer.avatarSetup}");

        var assets = AssetDatabase.LoadAllAssetsAtPath(path);
        var avatar = assets.OfType<Avatar>().FirstOrDefault();
        var mesh = assets.OfType<Mesh>().FirstOrDefault();

        if (avatar == null)
        {
            sb.AppendLine("  [FAIL] no Avatar sub-asset - Unity could not build one");
        }
        else
        {
            sb.AppendLine($"  avatar '{avatar.name}'  isValid={avatar.isValid}  isHuman={avatar.isHuman}");
            var hd = avatar.humanDescription;
            var mapped = hd.human.Where(h => !string.IsNullOrEmpty(h.boneName)).ToArray();
            sb.AppendLine($"  human bones mapped: {mapped.Length}   skeleton entries: {hd.skeleton.Length}");
            sb.AppendLine("  mapping: " + string.Join(", ",
                mapped.Select(h => $"{h.humanName}<-{h.boneName}")));

            // The bone names Unity did NOT map are how a subtly-wrong rig shows itself: a rig missing
            // LeftHand still reports isHuman=true because the fingers are optional, so the optional set
            // has to be listed rather than assumed.
            var required = HumanTrait.RequiredBoneCount;
            var missingRequired = Enumerable.Range(0, HumanTrait.BoneCount)
                .Where(i => HumanTrait.RequiredBone(i))
                .Select(i => HumanTrait.BoneName[i])
                .Except(mapped.Select(h => h.humanName))
                .ToArray();
            sb.AppendLine($"  required bones={required}  unmapped required={missingRequired.Length}" +
                          (missingRequired.Length > 0 ? " -> " + string.Join(", ", missingRequired) : ""));
        }

        if (mesh == null)
        {
            sb.AppendLine("  [FAIL] no Mesh sub-asset");
        }
        else
        {
            var b = mesh.bounds;
            sb.AppendLine($"  mesh '{mesh.name}' verts={mesh.vertexCount} " +
                          $"bounds center={b.center} size={b.size}");
        }

        // Orientation, measured through the model's own hierarchy the way Unity assembled it.
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (root == null)
        {
            sb.AppendLine("  [FAIL] no model prefab");
            return;
        }

        var smr = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault();
        if (smr != null)
        {
            var b = smr.bounds;
            sb.AppendLine($"  skinned bounds center={b.center} size={b.size}");
            sb.AppendLine($"     y range = {b.min.y:F4} .. {b.max.y:F4}   height={b.size.y:F4}");
            sb.AppendLine(b.max.y <= 0.01f
                ? "     [FAIL] mesh is entirely BELOW y=0 -> flipped about the origin / upside down"
                : b.min.y > 0.25f * b.size.y
                    ? $"     [WARN] mesh sits at y={b.min.y:F4}, not on the ground plane"
                    : "     [OK] mesh stands on the ground plane");
        }
        else
        {
            sb.AppendLine("  [WARN] no SkinnedMeshRenderer in the model");
        }

        // Named landmarks decide upright vs upside down; a bounding box cannot.
        var head = Find(root.transform, "head");
        var foot = Find(root.transform, "foot");
        if (head != null && foot != null)
        {
            sb.AppendLine($"  bone 'head' y={head.position.y:F4}   bone 'foot' y={foot.position.y:F4}");
            sb.AppendLine(head.position.y > foot.position.y
                ? "     [OK] head is ABOVE the feet -> upright in Unity"
                : "     [FAIL] head is BELOW the feet -> UPSIDE DOWN in Unity");
        }
        else
        {
            sb.AppendLine($"  landmark bones not found (head={(head != null)} foot={(foot != null)})");
        }

        var boneNames = root.GetComponentsInChildren<Transform>(true).Select(t => t.name).ToArray();
        sb.AppendLine($"  transforms={boneNames.Length}");
        sb.AppendLine("  [bones] " + string.Join(", ", boneNames));
    }

    /// <summary>First transform whose name contains <paramref name="fragment" />, case-insensitively.</summary>
    private static Transform Find(Transform root, string fragment)
    {
        return root.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(t => t.name.ToLowerInvariant().Contains(fragment));
    }
}
