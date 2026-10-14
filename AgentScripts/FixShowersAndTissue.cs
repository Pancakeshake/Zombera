// Turns the shower columns onto the pack's axis, turns the tissue holders round, and then RE-ASSERTS every
// per-entry setting that has been settled — because measuring the palette rebuilds the entries and silently resets
// them, which has already undone a correction once in this project.
//
// WHY THE SHOWERS ARE ROTATED RATHER THAN GIVEN A YAW OFFSET. `FacingYaw` can only add 0 or 180 degrees, so a
// quarter-turn prop has no way to be expressed — and adding a 90 degree offset would be worse than useless, because
// the placer reserves its wall space from `MinAlongRun`/`MaxAlongRun`, which are measured on the prop's LOCAL X.
// Turning a prop 90 degrees maps its local X onto the wall's DEPTH axis, so it would reserve its depth as its run
// and every footprint would be wrong. The prop's geometry is what is off-convention, so the geometry is what moves.
//
// THE PACK'S CONVENTION, from the placer's own docs: a prop faces the room along its own +Z, so its run is local X
// and its depth local Z. A shower column authored a quarter turn from that breaks the convention for every consumer,
// and this put it back.
//
// The rotation is -90 degrees about Y, which corrects a prop that is +90 out. If it comes out a quarter turn the
// other way, the sign is the single number to change.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class FixShowersAndTissue
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/shower-tissue-fix.txt";

    private const float Rotation = -90f;

    // The turn is done by RepairShowerRotation, which verifies it against the extents. Left off so that
    // re-running this only re-measures and re-asserts, and cannot rotate an already-corrected column again.
    private const bool RotateShowers = false;

    /// <summary>
    ///     What each kind has been settled to, re-applied after every re-measure.
    /// </summary>
    /// <remarks>
    ///     THE MEASURER REBUILDS THE ENTRIES, so anything authored by hand on one — its height, its seating flags,
    ///     which way it faces — is reset the moment the folder is scanned again. That is not hypothetical: a
    ///     re-measure is what put the towel racks back on the floor after they had been mounted. Keeping the whole
    ///     settled state in one table and re-asserting it after measuring makes the setup idempotent, so running it
    ///     twice cannot differ from running it once.
    /// </remarks>
    private static readonly Dictionary<string, (bool Front, float Mount, bool Clutter)> Settled = new()
    {
        // Floor fixtures: facings established from the depth profile and confirmed in the scene.
        { "Toilet", (true, 0f, false) },
        { "BathroomVanity", (true, 0f, false) },
        { "WashBasin", (true, 0f, false) },
        // Untouched by the user's reports; both are level-profiled and neither has been confirmed either way.
        { "BathTub", (false, 0f, false) },
        { "ShowerSystem", (false, 0f, false) },
        // Wall clutter, at the heights asked for. The racks face the room; the holders were reported 180 out.
        { "TowelHanger", (true, 1.20f, true) },
        { "TissueHanger", (true, 0.70f, true) },
    };

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        sb.AppendLine("== SHOWER AXIS + TISSUE FACING ==");
        sb.AppendLine();

        // ── 1. TURN THE SHOWER COLUMNS ONTO THE PACK'S AXIS ───────────────────────────────────────────────────
        var rotated = 0;

        foreach (var guid in RotateShowers ? AssetDatabase.FindAssets("ShowerSystem t:Prefab", new[] { Folder }) : System.Array.Empty<string>())
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var before = Axis(path);
            if (!before.HasValue)
                continue;

            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null)
                continue;

            var moved = 0;
            try
            {
                foreach (var child in contents.transform)
                {
                    var childTransform = (Transform)child;
                    if (childTransform.GetComponentsInChildren<Renderer>(true).Length == 0)
                        continue;

                    childTransform.localRotation *= Quaternion.Euler(0f, Rotation, 0f);
                    moved++;
                }

                if (moved > 0)
                {
                    contents.name = Path.GetFileNameWithoutExtension(path);
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }

            if (moved == 0)
                continue;

            rotated++;
            var after = Axis(path);
            sb.AppendLine($"{Path.GetFileNameWithoutExtension(path),-34} " +
                          $"XxZ {before.Value.x:F3}x{before.Value.y:F3} -> {after?.x:F3}x{after?.y:F3}");
        }

        AssetDatabase.Refresh();
        sb.AppendLine();
        sb.AppendLine($"shower columns rotated {Rotation} degrees about Y: {rotated}");
        sb.AppendLine();

        // ── 2. RE-MEASURE, THEN RE-ASSERT EVERYTHING SETTLED ──────────────────────────────────────────────────
        var problems = new List<string>(8);
        var measured = RoomPropMeasure.MeasureFolder(palette.roomPropFolder, palette.entries, problems);
        palette.entries.Clear();
        palette.entries.AddRange(measured);

        sb.AppendLine($"re-measured {measured.Count} prop(s)");
        foreach (var problem in problems)
            sb.AppendLine($"    NOTE {problem}");

        var reasserted = 0;

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null)
                continue;

            if (!Settled.TryGetValue(KindOf(entry.prefabName), out var settled))
                continue;

            entry.frontIsNegativeZ = settled.Front;

            if (settled.Clutter)
            {
                if (Mathf.Abs(entry.mountHeight - settled.Mount) > 0.001f)
                    reasserted++;

                entry.mountHeight = settled.Mount;
                entry.wallBacked = true;
                entry.freestanding = false;
            }
        }

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        sb.AppendLine($"per-entry settings re-asserted: {reasserted}");
        sb.AppendLine();

        // ── 3. READ BACK ──────────────────────────────────────────────────────────────────────────────────────
        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        sb.AppendLine($"{"prefab",-38} {"role",-10} {"run",6} {"depth",6} {"mount",6} {"front",5}");
        sb.AppendLine(new string('-', 84));

        foreach (var entry in reread.entries)
        {
            if (entry?.prefabName == null)
                continue;

            var kind = KindOf(entry.prefabName);
            if (kind != "ShowerSystem" && kind != "TissueHanger" && kind != "TowelHanger")
                continue;

            sb.AppendLine($"{entry.prefabName,-38} {entry.role,-10} {entry.run,6:F3} {entry.protrusion,6:F3} " +
                          $"{entry.mountHeight,6:F2} {(entry.frontIsNegativeZ ? 1 : 0),5}");
        }

        var validation = reread.Validate();
        sb.AppendLine();
        sb.AppendLine($"validation: {(validation.Count == 0 ? "clean" : string.Join(" | ", validation))}");

        Write(sb);
        return sb.ToString();
    }

    /// <summary>A prefab's own X and Z extents, in its root's local space.</summary>
    private static Vector2? Axis(string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            return null;

        var renderers = prefab.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return null;

        var has = false;
        var total = new Bounds();

        foreach (var renderer in renderers)
        {
            var matrix = prefab.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
            var local = renderer.localBounds;
            var centre = matrix.MultiplyPoint3x4(local.center);
            var e = local.extents;
            var size = new Vector3(
                AbsAxis(matrix, e, 0), AbsAxis(matrix, e, 1), AbsAxis(matrix, e, 2));

            var box = new Bounds(centre, size * 2f);
            if (!has) { total = box; has = true; }
            else total.Encapsulate(box);
        }

        return new Vector2(total.size.x, total.size.z);
    }

    private static float AbsAxis(Matrix4x4 matrix, Vector3 extents, int axis)
    {
        var x = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        var y = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        var z = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
        return Mathf.Abs(x[axis]) + Mathf.Abs(y[axis]) + Mathf.Abs(z[axis]);
    }

    private static string KindOf(string name)
    {
        var cut = name.IndexOf('_');
        return cut > 0 ? name.Substring(0, cut) : name;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
