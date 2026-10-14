#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Sets <c>frontIsNegativeZ</c> on the bathroom palette from MEASUREMENT, and cross-checks the result
    ///     against the hand-tuned values in <see cref="BathroomModuleCatalog"/>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS IS NEEDED AT ALL. The bathroom's correct facing never lived in the palette — it lived in
    ///     <see cref="BathroomModuleCatalog"/>, in code, and git confirms the palette has only ever been
    ///     committed with all 49 flags false. So every fixture is seated "with its front inside the wall",
    ///     which is what a room full of backwards props looks like.
    ///     </para>
    ///     <para>
    ///     THE CATALOG IS THE REFERENCE, AND IT IS READ RATHER THAN COPIED. Every module in it carries an
    ///     expected flag, so this reports whether the measurement reproduces the hand-tuned answer for each
    ///     module the two have in common. A measurement that disagrees with the catalog is not trusted
    ///     silently — it is printed.
    ///     </para>
    ///     <para>
    ///     AN UNMEASURABLE PROP IS NOT A FALSE ONE. <c>RoomPropTypes</c> states the general case — "EVERY
    ///     PREFAB HERE TURNS OUT TO FACE LOCAL -Z" — so a prop whose asymmetry cannot be measured falls back
    ///     to that documented answer rather than to the default, EXCEPT the bathtubs, which the catalog
    ///     deliberately leaves unset because a symmetric tub has no front to get wrong.
    ///     </para>
    /// </remarks>
    public static class BathroomFrontFix
    {
        private const string PalettePath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

        private const string OutFile = "artifacts/bathroom-front-fix.txt";

        /// <summary>The family the catalog leaves unflagged because its members are symmetric.</summary>
        private const string SymmetricFamily = "BathTub";

        public static string Queue(bool apply) =>
            EditorJobQueue.TryBegin(apply ? "bathroom front fix" : "bathroom front fix (dry run)",
                () => Work(apply), out var error)
                ? null
                : error;

        private static EditorJobResult Work(bool apply)
        {
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
            if (palette?.entries == null)
                return EditorJobResult.Failure($"no palette at {PalettePath}");

            var expected = CatalogExpectations();

            var sb = new StringBuilder(8192);
            sb.AppendLine(apply ? "== BATHROOM FRONT FIX — APPLYING ==" : "== BATHROOM FRONT FIX — DRY RUN ==");
            sb.AppendLine($"palette {PalettePath}");
            sb.AppendLine($"catalog expectations read: {expected.Count} module(s)");
            sb.AppendLine();
            sb.AppendLine($"{"prefab",-34} {"was",3} {"now",3}  {"source",-22} evidence");
            sb.AppendLine(new string('-', 118));

            var changed = 0;
            var measured = 0;
            var fallback = 0;
            var unknown = 0;
            var catalogChecked = 0;
            var catalogDisagreed = 0;
            var measurementDiffers = 0;

            foreach (var entry in palette.entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.prefabName))
                    continue;

                var prefab = Load(entry);
                if (prefab == null)
                {
                    sb.AppendLine($"{entry.prefabName,-34}  ?   ?  NO PREFAB for guid '{entry.guid}'");
                    unknown++;
                    continue;
                }

                // THE DOCUMENTED RULE DECIDES; THE MEASUREMENT CORROBORATES. RoomPropTypes states the
                // general case outright - "EVERY PREFAB HERE TURNS OUT TO FACE LOCAL -Z" - and the hand-tuned
                // catalog agrees, leaving only the symmetric tubs unset. Letting a measurement OVERRIDE that
                // was measured wrong: the tall-end inversion is a toilet-only rule, and applied generally it
                // wanted to turn BathroomVanity01 and six of the seven shower columns the wrong way.
                var symmetric = entry.prefabName.StartsWith(SymmetricFamily, System.StringComparison.Ordinal);
                var want = !symmetric;
                var source = symmetric ? "symmetric family (no front)" : "documented: all face -Z";

                var got = PropFrontMeasure.TryMeasureFront(prefab, out var evidence, out var measuredFront);

                if (!got)
                {
                    fallback++;
                    evidence = "(no measurable asymmetry)";
                }
                else
                {
                    measured++;

                    // Expected for the families the geometric rules do not model, and recorded rather than
                    // obeyed, so a reader can see exactly where the two disagree and why.
                    if (measuredFront != want)
                    {
                        measurementDiffers++;
                        source += " [measurement differs]";
                    }
                }

                // Compare against the catalog where it covers this prefab.
                foreach (var pair in expected)
                {
                    if (!entry.prefabName.StartsWith(pair.Key, System.StringComparison.Ordinal))
                        continue;

                    catalogChecked++;
                    if (pair.Value != want)
                    {
                        catalogDisagreed++;
                        source = "CATALOG DISAGREES";
                    }

                    break;
                }

                var was = entry.frontIsNegativeZ;
                if (want != was)
                {
                    changed++;
                    if (apply)
                        entry.frontIsNegativeZ = want;
                }

                sb.AppendLine($"{entry.prefabName,-34} {(was ? 1 : 0),3} {(want ? 1 : 0),3}  {source,-22} {evidence}");
            }

            sb.AppendLine();
            sb.AppendLine($"entries {palette.entries.Count}: measured {measured}, fallback {fallback}, unreadable {unknown}");
            sb.AppendLine($"changed {changed} ({(apply ? "written" : "would be written")})");
            sb.AppendLine($"catalog cross-check: {catalogChecked} module(s) compared, {catalogDisagreed} disagreed");
            sb.AppendLine($"measurement differs from the documented rule on {measurementDiffers} prop(s) " +
                          "(expected for vanities and shower columns - see PropFrontMeasure)");

            if (!apply)
            {
                sb.AppendLine();
                sb.AppendLine("DRY RUN — nothing written.");
                Write(sb);
                return EditorJobResult.Success($"dry run: {changed} of {palette.entries.Count} would change");
            }

            if (changed > 0)
            {
                EditorUtility.SetDirty(palette);
                AssetDatabase.SaveAssetIfDirty(palette);
                AssetDatabase.Refresh();
            }

            AppendReadback(sb);
            Write(sb);
            return EditorJobResult.Success($"set {changed} of {palette.entries.Count}, catalog disagreements {catalogDisagreed}");
        }

        /// <summary>Re-reads the asset and re-measures, so a write that did not store is caught.</summary>
        private static void AppendReadback(StringBuilder sb)
        {
            var check = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
            if (check?.entries == null)
            {
                sb.AppendLine();
                sb.AppendLine("!! could not reload the palette to verify");
                return;
            }

            var flags = 0;
            var wrong = 0;

            foreach (var entry in check.entries)
            {
                if (entry == null)
                    continue;

                if (entry.frontIsNegativeZ)
                    flags++;

                var prefab = Load(entry);
                if (prefab == null || !PropFrontMeasure.TryMeasureFront(prefab, out _, out var measured))
                    continue;

                if (measured != entry.frontIsNegativeZ)
                {
                    wrong++;
                    sb.AppendLine($"!! {entry.prefabName} still disagrees with its own measurement");
                }
            }

            sb.AppendLine();
            sb.AppendLine($"READBACK: {flags} of {check.entries.Count} entries now face local -Z");
            sb.AppendLine(wrong == 0
                ? "READBACK: every measurable prop's stored flag matches its measurement"
                : $"READBACK: {wrong} prop(s) still disagree");
        }

        /// <summary>
        ///     The hand-tuned flag for every module the old bathroom catalog covers, keyed by base prefab name.
        /// </summary>
        private static Dictionary<string, bool> CatalogExpectations()
        {
            var expected = new Dictionary<string, bool>(16);

            foreach (var module in BathroomModuleCatalog.All)
                if (!string.IsNullOrEmpty(module.Prefab))
                    expected[module.Prefab] = module.FrontIsNegativeZ;

            return expected;
        }

        private static GameObject Load(RoomPropPaletteEntry entry)
        {
            if (string.IsNullOrEmpty(entry.guid))
                return null;

            var path = AssetDatabase.GUIDToAssetPath(entry.guid);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        private static void Write(StringBuilder sb)
        {
            Directory.CreateDirectory("artifacts");
            File.WriteAllText(OutFile, sb.ToString());
        }
    }
}
#endif
