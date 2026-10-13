// Renames the kitchen cabinets so their STANCE is in the name, and repairs the palette data that a rename would
// otherwise leave stale.
//
// Stance is read from the geometry, not from a list: a base cabinet's geometry sits ABOVE its origin (the pivot
// is on the floor, y 0..0.917), a wall cabinet's sits BELOW it (the pivot is the hanging rail, y -0.630..0).
//
// It also re-measures `frontIsNegativeZ`, the datum that decides which way a prop faces when seated against a
// wall. Two published measurements get this wrong on these assets and both are corrected here:
//   * the shipped probe picks its marker by TRANSFORM POSITION, and these GLB models have the geometry baked
//     into the mesh with every transform at the origin, so it reads ~0 and can never come out negative;
//   * picking the marker by its BOUNDS CENTRE reads a drawer's box, which spans back into the carcass, and
//     calls a -Z cabinet "+Z".
// The signal used instead is WHICH EXTREME OF THE CABINET the front-side part touches.
//
// Plan() writes nothing; Apply() does the work. Both write artifacts/kitchen-rename.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RenameKitchenCabinets
{
    private const string KitchenFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";
    private const string OutFile = "artifacts/kitchen-rename.txt";

    private const string OldPrefix = "Cabinet";
    private const string VariantSuffix = " Variant";
    private const string BasePrefix = "CabinetBase_";
    private const string WallPrefix = "CabinetWall_";

    /// <summary>Geometry within this of the origin counts as touching it.</summary>
    private const float OriginTolerance = 0.02f;

    /// <summary>How close a part's edge must be to the cabinet's own extreme to count as touching it.</summary>
    private const float ExtremeTolerance = 0.005f;

    /// <summary>Front-side parts, most specific first. Same list the project already uses.</summary>
    private static readonly string[] FrontMarkers =
        { "Drawer", "Seat", "Cover", "Lid", "Handle", "Knob", "Door" };

    /// <summary>The A-family split the rename is checked against, so a mis-read stance cannot pass silently.</summary>
    private static readonly string[] ExpectedWall =
        { "CabinetA05", "CabinetA06", "CabinetA07", "CabinetACorner02" };

    private static readonly string[] ExpectedBase =
    {
        "CabinetA01", "CabinetA02", "CabinetA03", "CabinetA04", "CabinetA_Sink", "CabinetACorner01",
    };

    public static string Plan() => Execute(false);

    public static string Apply() => Execute(true);

    private static string Execute(bool apply)
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine(apply ? "=== APPLY ===" : "=== PLAN (nothing is written) ===");

        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { KitchenFolder });
        var plans = new List<RenamePlan>(guids.Length);

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null || !prefab.name.StartsWith(OldPrefix, System.StringComparison.Ordinal)) continue;
            if (prefab.name.StartsWith(BasePrefix, System.StringComparison.Ordinal) ||
                prefab.name.StartsWith(WallPrefix, System.StringComparison.Ordinal)) continue;

            if (!TryStance(prefab.transform, out var wall))
            {
                sb.AppendLine($"  SKIP {prefab.name}: geometry touches neither the origin nor hangs below it");
                continue;
            }

            var rest = prefab.name.Substring(OldPrefix.Length);
            if (rest.EndsWith(VariantSuffix, System.StringComparison.Ordinal))
                rest = rest.Substring(0, rest.Length - VariantSuffix.Length);

            var newName = (wall ? WallPrefix : BasePrefix) + rest + VariantSuffix;

            plans.Add(new RenamePlan
            {
                Guid = guid,
                OldPath = path,
                OldName = prefab.name,
                NewName = newName,
                NewPath = path.Substring(0, path.Length - prefab.name.Length - ".prefab".Length) + newName +
                          ".prefab",
                Wall = wall,
                FrontIsNegativeZ = MeasureFrontIsNegativeZ(prefab),
                FrontMarker = s_lastMarker,
            });
        }

        plans.Sort((a, b) => string.CompareOrdinal(a.OldName, b.OldName));

        sb.AppendLine($"cabinets found: {plans.Count}");
        sb.AppendLine();
        sb.AppendLine("old name | stance | front evidence | front | new name");

        var validation = new StringBuilder(1024);
        var unknownFront = new List<string>(8);

        foreach (var p in plans)
        {
            sb.AppendLine($"{p.OldName,-30} {(p.Wall ? "WALL" : "BASE")}  " +
                          $"{p.FrontMarker ?? "(no informative part)",-34} " +
                          $"{Describe(p.FrontIsNegativeZ),-3}  {p.NewName}");

            if (!p.FrontIsNegativeZ.HasValue) unknownFront.Add(p.OldName);
            ValidateA(p, validation);
        }

        sb.AppendLine();
        sb.AppendLine("=== VALIDATION against the stated A-family split ===");
        sb.Append(validation.Length > 0 ? validation.ToString() : "  all A-family stances agree\n");

        sb.AppendLine();
        sb.AppendLine($"=== front NOT determinable on {unknownFront.Count} prefabs (flag left untouched) ===");
        foreach (var name in unknownFront) sb.AppendLine("  " + name);

        if (!apply)
        {
            Write(sb);
            return sb.ToString();
        }

        var renamed = RenameAll(plans, sb);
        SyncPalette(plans, sb);

        sb.AppendLine();
        sb.AppendLine($"renamed={renamed} of {plans.Count}");
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Write(sb);
        return sb.ToString();
    }

    private static string Describe(bool? front) =>
        front == true ? "-Z" : front == false ? "+Z" : "?";

    /// <summary>Checks the measured stance of the A family against the split that was stated by hand.</summary>
    private static void ValidateA(RenamePlan p, StringBuilder validation)
    {
        foreach (var expected in ExpectedWall)
            if (Matches(p.OldName, expected))
            {
                if (!p.Wall) validation.AppendLine($"  MISMATCH {p.OldName}: stated WALL, measured BASE");
                return;
            }

        foreach (var expected in ExpectedBase)
            if (Matches(p.OldName, expected))
            {
                if (p.Wall) validation.AppendLine($"  MISMATCH {p.OldName}: stated BASE, measured WALL");
                return;
            }
    }

    private static bool Matches(string name, string expected) =>
        name == expected || name == expected + VariantSuffix;

    private struct RenamePlan
    {
        public string Guid;
        public string OldPath;
        public string OldName;
        public string NewName;
        public string NewPath;
        public bool Wall;
        public bool? FrontIsNegativeZ;
        public string FrontMarker;
    }

    private static int RenameAll(List<RenamePlan> plans, StringBuilder sb)
    {
        var renamed = 0;

        foreach (var p in plans)
        {
            var error = AssetDatabase.MoveAsset(p.OldPath, p.NewPath);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"  RENAME FAILED {p.OldName} -> {p.NewName}: {error}");
                continue;
            }

            // A prefab VARIANT carries its own root-name override, and renaming the file does not touch it, so
            // the asset would end up named one thing on disk and another in the Project window.
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(p.NewPath);
            if (prefab != null && prefab.name != p.NewName)
            {
                var contents = PrefabUtility.LoadPrefabContents(p.NewPath);
                if (contents != null)
                {
                    contents.name = p.NewName;
                    PrefabUtility.SaveAsPrefabAsset(contents, p.NewPath, out _);
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }

            renamed++;
        }

        return renamed;
    }

    /// <summary>
    ///     Re-points the palette at the renamed assets BY GUID, and repairs <c>frontIsNegativeZ</c> from the
    ///     measured geometry. Renaming preserves a GUID, so the entries can be found without guessing names.
    /// </summary>
    private static void SyncPalette(List<RenamePlan> plans, StringBuilder sb)
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette?.entries == null)
        {
            sb.AppendLine("  palette missing or empty — names not synced");
            return;
        }

        var byGuid = new Dictionary<string, RenamePlan>(plans.Count);
        foreach (var p in plans) byGuid[p.Guid] = p;

        var names = 0;
        var flips = 0;

        foreach (var entry in palette.entries)
        {
            if (entry == null || string.IsNullOrEmpty(entry.guid)) continue;
            if (!byGuid.TryGetValue(entry.guid, out var plan)) continue;

            if (entry.prefabName != plan.NewName)
            {
                entry.prefabName = plan.NewName;
                names++;
            }

            if (plan.FrontIsNegativeZ.HasValue && entry.frontIsNegativeZ != plan.FrontIsNegativeZ.Value)
            {
                sb.AppendLine($"  frontIsNegativeZ {entry.prefabName}: {entry.frontIsNegativeZ} -> " +
                              $"{plan.FrontIsNegativeZ.Value}  ({plan.FrontMarker})");
                entry.frontIsNegativeZ = plan.FrontIsNegativeZ.Value;
                flips++;
            }
        }

        EditorUtility.SetDirty(palette);
        sb.AppendLine($"  palette: {names} names synced, {flips} frontIsNegativeZ corrected");
    }

    private static bool TryStance(Transform root, out bool wall)
    {
        wall = false;
        if (!TryBoundsInRoot(root, out var min, out var max)) return false;

        var above = min.y >= -OriginTolerance;
        var below = max.y <= OriginTolerance && min.y < -OriginTolerance;

        if (above == below) return false;
        wall = below;
        return true;
    }

    private static string s_lastMarker;

    /// <summary>
    ///     Which local Z the prop's FRONT is on, measured from a part that only exists on the front face.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     MEASURED FROM WHICH EXTREME THE PART TOUCHES, NOT FROM ITS CENTRE. The centre was tried first and
    ///     gave the wrong answer on the drawer units: a drawer's bounds are the drawer BOX, which spans from
    ///     the front face all the way back into the carcass, so its centre lands near the middle of the
    ///     cabinet and reads +Z on a cabinet whose front is -Z. Its front EDGE is unambiguous, and a part that
    ///     touches one extreme of the cabinet and not the other is what says which end is which.
    ///     </para>
    ///     <para>
    ///     Read from RENDERER BOUNDS, not from the transform, unlike the shipped probe. These models are GLB
    ///     imports with the geometry baked into the mesh and every transform at the origin, so a
    ///     transform-position read returns ~0 for every part and can never come out negative.
    ///     </para>
    ///     <para>
    ///     A part touching BOTH extremes (a carcass) or NEITHER (an inset drawer box) is skipped and the next
    ///     marker is tried. A prop with no informative part returns null and its flag is left alone, which is
    ///     the honest answer — a wrong front is invisible to every clearance check.
    ///     </para>
    /// </remarks>
    private static bool? MeasureFrontIsNegativeZ(GameObject prefab)
    {
        s_lastMarker = null;
        var root = prefab.transform;

        if (!TryBoundsInRoot(root, out var cabinetMin, out var cabinetMax)) return null;

        foreach (var token in FrontMarkers)
            foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.name.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!TryBoundsInRoot(renderer, root, out var min, out var max)) continue;

                var touchesFrontExtreme = Mathf.Abs(min.z - cabinetMin.z) <= ExtremeTolerance;
                var touchesBackExtreme = Mathf.Abs(max.z - cabinetMax.z) <= ExtremeTolerance;

                // Spans both ends, or sits clear of both: this part cannot answer the question.
                if (touchesFrontExtreme == touchesBackExtreme) continue;

                s_lastMarker = $"{renderer.name} Z=[{min.z:F3},{max.z:F3}]";
                return touchesFrontExtreme;
            }

        return null;
    }

    private static bool TryBoundsInRoot(Transform root, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return false;

        var toRoot = root.worldToLocalMatrix;
        foreach (var renderer in renderers)
            Encapsulate(renderer, toRoot, ref min, ref max);

        return true;
    }

    private static bool TryBoundsInRoot(Renderer renderer, Transform root, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        Encapsulate(renderer, root.worldToLocalMatrix, ref min, ref max);
        return true;
    }

    private static void Encapsulate(Renderer renderer, Matrix4x4 toRoot, ref Vector3 min, ref Vector3 max)
    {
        var local = renderer.localBounds;
        var matrix = toRoot * renderer.transform.localToWorldMatrix;

        for (var corner = 0; corner < 8; corner++)
        {
            var point = new Vector3(
                (corner & 1) == 0 ? local.min.x : local.max.x,
                (corner & 2) == 0 ? local.min.y : local.max.y,
                (corner & 4) == 0 ? local.min.z : local.max.z);

            var inRoot = matrix.MultiplyPoint3x4(point);
            min = Vector3.Min(min, inRoot);
            max = Vector3.Max(max, inRoot);
        }
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
