using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Settles <c>hpLow</c> / <c>hpFull</c> on every portrait strip: white where the fill wears art, the flat
    ///     colour pair where the fill IS the colour.
    /// </summary>
    /// <remarks>
    ///     THE TINT WAS THE COLOUR UNTIL THE ART ARRIVED. <c>TickBars</c> sets
    ///     <c>slot.hpFill.color = Color.Lerp(hpLow, hpFull, frac)</c>. Over a flat colour block that lerp WAS the bar -
    ///     green at full health, red as it falls. Over a fill that wears a plate it MULTIPLIES the art, so the glossy
    ///     red health plate comes out dark: the red channel is cut to 0.22 by the green end of the lerp, which is
    ///     what "the health looks dark again" means.
    ///     <para>
    ///         SO THE ANSWER IS PER STRIP, NOT PER HUD. <c>BottomBar/PortraitStrip</c> wears <c>Bar_Health_Fill</c>
    ///         and wants white on both ends, which makes the lerp a no-op at every fraction. The squad panel, the
    ///         inventory selector and the roster modal wear Unity's built-in flat sprite and their bars are the
    ///         colour - painting those white would erase them.
    ///     </para>
    ///     <para>
    ///         THIS TOOL USED TO WRITE WHITE TO THE FIRST STRIP IT FOUND, which is the same
    ///         <c>GetComponentInChildren</c> mistake that put the squad tab plates and the formation flag on the
    ///         wrong strip. It whitened the squad panel's bars, which are flat fills, AND left the one strip with
    ///         art still lerping - so it broke one strip and did not fix the other. That is why this version decides
    ///         per strip and REPORTS what it decided.
    ///     </para>
    /// </remarks>
    public static class WorldHudHealthFillTint
    {
        public const string JobName = "hud-health-fill-tint";

        private static readonly string[] Fields = { "hpLow", "hpFull" };

        /// <summary>The flat pair, restored on any strip whose fill is Unity's built-in sprite.</summary>
        /// <remarks>
        ///     These are the code defaults on <c>SquadPortraitStrip</c>. They are restated here because the tool has
        ///     to put back what it took: the previous run whitened them on three strips, and a flat fill painted
        ///     white draws nothing at all.
        /// </remarks>
        private static readonly Color FlatLow = new(0.72f, 0.22f, 0.12f, 1f);

        private static readonly Color FlatFull = new(0.22f, 0.65f, 0.30f, 1f);

        [MenuItem("Tools/World/HUD — Untint Health Fill", priority = -480)]
        public static void ApplyFromMenu()
        {
            var report = Apply(out var ok);
            if (ok) Debug.Log("[WorldHudHealthFillTint] " + report);
            else Debug.LogError("[WorldHudHealthFillTint] " + report);
        }

        /// <summary>MCP entry point, queued: it loads, edits and re-saves the prefab.</summary>
        public static string QueueApply()
        {
            return EditorJobQueue.TryBegin(
                JobName,
                () =>
                {
                    var report = Apply(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("could not settle the health fill tint", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Apply(out bool ok)
        {
            ok = false;

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var strips = prefabRoot.GetComponentsInChildren<SquadPortraitStrip>(true);
                if (strips.Length == 0)
                    return "no SquadPortraitStrip anywhere in " + WorldHudPrefabAsset.Path;

                var builder = new StringBuilder();
                var decisions = new bool[strips.Length];

                for (var i = 0; i < strips.Length; i++)
                {
                    var strip = strips[i];
                    var wearsArt = WearsArt(strip, out var spriteName);
                    decisions[i] = wearsArt;

                    var so = new SerializedObject(strip);
                    var low = so.FindProperty(Fields[0]);
                    var full = so.FindProperty(Fields[1]);
                    if (low == null || full == null)
                        return "SquadPortraitStrip has no '" + Fields[0] + "'/'hpFull' field - have they been renamed?";

                    low.colorValue = wearsArt ? Color.white : FlatLow;
                    full.colorValue = wearsArt ? Color.white : FlatFull;
                    so.ApplyModifiedPropertiesWithoutUndo();

                    builder.AppendLine("  " + Describe(strip));
                    builder.AppendLine("      fill=" + spriteName
                                       + (wearsArt ? "  (art)" : "  (flat - the colour IS the bar)")
                                       + "  -> hpLow/hpFull " + (wearsArt ? "white" : "red/green"));
                }

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                builder.AppendLine(Verify(out ok));
                return builder.ToString().TrimEnd();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     True when the strip's health fill wears real art rather than Unity's built-in flat sprite.
        /// </summary>
        /// <remarks>
        ///     THE TEST IS <c>Assets/</c>, AND IT TOOK A WRONG ANSWER TO FIND IT. The first version asked whether the
        ///     sprite had an asset path at all, on the assumption that a built-in sprite has none. It does:
        ///     Unity's default UI sprite reports <c>Resources/unity_builtin_extra</c>, so every strip came back as
        ///     "art" and the tool whitened the three flat ones - the exact damage it exists to prevent. A built-in
        ///     sprite lives under <c>Resources/</c>; a plate cut from a sheet lives under <c>Assets/</c>. That is the
        ///     distinction, and it needs no name matching, which a renamed copy of the same sprite would defeat.
        /// </remarks>
        private static bool WearsArt(SquadPortraitStrip strip, out string spriteName)
        {
            spriteName = "none";

            var slot = strip.GetComponentInChildren<SquadPortraitSlot>(true);
            var sprite = slot != null && slot.hpFill != null ? slot.hpFill.sprite : null;
            if (sprite == null) return false;

            spriteName = sprite.name;

            var path = AssetDatabase.GetAssetPath(sprite);
            return !string.IsNullOrEmpty(path) && path.StartsWith("Assets/", System.StringComparison.Ordinal);
        }

        // ── Verifying ─────────────────────────────────────────────────────────

        /// <summary>
        ///     White on the art strips and the flat pair on the others, re-read from the saved asset.
        /// </summary>
        /// <remarks>
        ///     BOTH HALVES ARE CHECKED, which the previous version did not do. It asserted only that the strip it had
        ///     written was white, so it passed while the strip with the art was still darkening and three flat strips
        ///     had been erased. A check that cannot fail on the strip that matters is not a check.
        /// </remarks>
        private static string Verify(out bool ok)
        {
            var builder = new StringBuilder();
            var problems = 0;

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            var strips = asset != null ? asset.GetComponentsInChildren<SquadPortraitStrip>(true) : null;
            if (strips == null || strips.Length == 0)
            {
                ok = false;
                return "verify FAIL: no SquadPortraitStrip after save";
            }

            var artStrips = 0;
            var flatStrips = 0;

            foreach (var strip in strips)
            {
                var so = new SerializedObject(strip);
                var low = so.FindProperty(Fields[0]);
                var full = so.FindProperty(Fields[1]);
                if (low == null || full == null)
                {
                    ok = false;
                    return "verify FAIL: the fields are gone after save";
                }

                if (WearsArt(strip, out _))
                {
                    artStrips++;
                    if (low.colorValue == Color.white && full.colorValue == Color.white) continue;

                    builder.AppendLine("verify FAIL: " + Describe(strip) + " wears art and is still tinted ("
                                       + low.colorValue + " / " + full.colorValue + "), so its fill is multiplied down");
                    problems++;
                    continue;
                }

                flatStrips++;
                if (low.colorValue == FlatLow && full.colorValue == FlatFull) continue;

                builder.AppendLine("verify FAIL: " + Describe(strip) + " is a flat fill at ("
                                   + low.colorValue + " / " + full.colorValue
                                   + "), so its bar is no longer the colour it was designed to be");
                problems++;
            }

            if (artStrips == 0)
            {
                builder.AppendLine("verify FAIL: no strip wears a health plate, so nothing was actually untinted");
                problems++;
            }

            ok = problems == 0;
            if (!ok)
            {
                builder.AppendLine("verify result: " + problems + " problem(s)");
                return builder.ToString().TrimEnd();
            }

            builder.Append("verify : OK - " + artStrips + " art strip(s) white, " + flatStrips
                           + " flat strip(s) left their own colour");
            return builder.ToString().TrimEnd();
        }

        private static string Describe(SquadPortraitStrip strip)
        {
            if (strip == null) return "<null strip>";

            var path = strip.gameObject.name;
            var parent = strip.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }

            return path;
        }
    }
}
