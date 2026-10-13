using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Works out which end of a toilet prefab is the TANK and which is the BOWL, from the geometry alone.
/// </summary>
/// <remarks>
///     <para>
///     WHY GEOMETRY AND NOT A MARKER PART. The front datum for every other fixture here was read off a part
///     that cannot be symmetric — a vanity's drawer, a towel rail's plate. A toilet's seat and lid are both
///     near the middle of the footprint and neither says which way the thing faces, so reading their offset
///     gave the wrong answer and the toilet was reported correct while facing backwards twice.
///     </para>
///     <para>
///     THE TANK IS THE TALL END. A toilet is 0.79 m tall at the tank and about 0.40 m at the bowl rim, so the
///     half of the footprint with the higher maximum Y is the back. That is a property of the object rather
///     than of its naming, and it holds for every toilet in the set.
///     </para>
///     <para>
///     Read in the prefab's own frame from RENDERER BOUNDS, so it needs no scene and changes nothing.
///     </para>
/// </remarks>
public static class MeasureToiletFacing
{
    private static readonly string[] Toilets =
    {
        "Assets/02_Shared/Prefabs/Props/Bathroom/Toilet01.prefab",
        "Assets/02_Shared/Prefabs/Props/Bathroom/Toilet02.prefab",
        "Assets/02_Shared/Prefabs/Props/Bathroom/Toilet03.prefab",
        "Assets/02_Shared/Prefabs/Props/Bathroom/Toilet04.prefab",
        "Assets/02_Shared/Prefabs/Props/Bathroom/Toilet05.prefab",
        "Assets/02_Shared/Prefabs/Props/Bathroom/Toilet06.prefab",
        "Assets/02_Shared/Prefabs/Props/Bathroom/Toilet07.prefab",
    };

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        foreach (var path in Toilets)
            Append(sb, path);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        if (prefab == null)
        {
            sb.AppendLine($"{name}: MISSING");
            return;
        }

        var renderers = prefab.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            sb.AppendLine($"{name}: no renderers");
            return;
        }

        var toLocal = prefab.transform.worldToLocalMatrix;
        var bounds = default(Bounds);
        var count = 0;
        for (var i = 0; i < renderers.Length; i++)
        {
            var local = LocalBounds(toLocal, renderers[i].bounds);
            bounds = count == 0 ? local : Encapsulate(bounds, local);
            count++;
        }

        // Split the footprint in half across DEPTH (local Z) and take the tallest geometry in each half.
        var midZ = bounds.center.z;
        var backTop = float.MinValue;
        var frontTop = float.MinValue;
        var backZ = 0f;
        var frontZ = 0f;

        for (var i = 0; i < renderers.Length; i++)
        {
            var local = LocalBounds(toLocal, renderers[i].bounds);
            if (local.center.z < midZ)
            {
                if (local.max.y > backTop)
                {
                    backTop = local.max.y;
                    backZ = local.center.z;
                }
            }
            else if (local.max.y > frontTop)
            {
                frontTop = local.max.y;
                frontZ = local.center.z;
            }
        }

        var tankAtNegativeZ = backTop >= frontTop;
        sb.AppendLine();
        sb.AppendLine($"{name}   footprint z=[{bounds.min.z:F3}..{bounds.max.z:F3}]  " +
                      $"height {bounds.max.y:F3}  pivot z={prefab.transform.position.z:F3}");
        sb.AppendLine($"    -Z half: tallest y={backTop:F3} at z={backZ:F3}      " +
                      $"+Z half: tallest y={frontTop:F3} at z={frontZ:F3}");
        sb.AppendLine($"    => TANK is at local {(tankAtNegativeZ ? "-Z" : "+Z")}, " +
                      $"so the FRONT (bowl) faces local {(tankAtNegativeZ ? "+Z" : "-Z")}" +
                      $"   => frontIsNegativeZ should be {(tankAtNegativeZ ? "false" : "true")}");

        // Per-part, so the reading can be checked rather than trusted.
        for (var i = 0; i < renderers.Length; i++)
        {
            var local = LocalBounds(toLocal, renderers[i].bounds);
            sb.AppendLine($"      {renderers[i].transform.name,-24} " +
                          $"z=[{local.min.z,6:F3}..{local.max.z,6:F3}] " +
                          $"y=[{local.min.y,6:F3}..{local.max.y,6:F3}]");
        }
    }

    /// <summary>A world bounds expressed in the prefab's own frame, as an axis-aligned box.</summary>
    private static Bounds LocalBounds(Matrix4x4 toLocal, in Bounds world)
    {
        var centre = toLocal.MultiplyPoint3x4(world.center);
        var half = world.extents;
        var extents = new Vector3(
            Mathf.Abs(toLocal.m00) * half.x + Mathf.Abs(toLocal.m01) * half.y + Mathf.Abs(toLocal.m02) * half.z,
            Mathf.Abs(toLocal.m10) * half.x + Mathf.Abs(toLocal.m11) * half.y + Mathf.Abs(toLocal.m12) * half.z,
            Mathf.Abs(toLocal.m20) * half.x + Mathf.Abs(toLocal.m21) * half.y + Mathf.Abs(toLocal.m22) * half.z);

        return new Bounds(centre, extents * 2f);
    }

    private static Bounds Encapsulate(in Bounds a, in Bounds b)
    {
        var result = a;
        result.Encapsulate(b);
        return result;
    }
}
