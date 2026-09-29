using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Fails the pipeline when the runtime build has replaced or dropped artwork the builder assigned.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. Every fault found in this panel has had one shape: a later pass wrote over the art the
    ///     builder had just put there, and the only detector was a person looking at a screenshot. A button was filled
    ///     with a flat tint over its atlas tile; a gender button asked for a sprite name that was never extracted and
    ///     drew a plain quad; the name field was forced to white; an icon slot resolved to null and showed as a pale
    ///     square. All four were silent, and one assertion catches all four - "did everything that had authored art
    ///     still have it once the runtime had run?".
    ///     <para>
    ///         THE TEST IS WHETHER THE SPRITE IS AN ASSET, not which sprite it is. Anything the runtime generates is
    ///         backed by a bare <c>Texture2D</c> and has no asset path, so a surface that carried an authored sprite
    ///         and now carries a path-less one has been painted over. Comparing sprite NAMES would not do: swapping
    ///         <c>Gender_Male_Default</c> for <c>Gender_Male_Selected</c> is the runtime doing exactly its job, and
    ///         both are authored.
    ///     </para>
    ///     <para>
    ///         IT RUNS LAST, AFTER THE CAPTURE. A failed check must not cost the screenshot that explains it - the
    ///         capture and the geometry probe are the two things worth having when this fires, and both have already
    ///         been written by the time <see cref="Verify" /> throws.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorDriftCheck
    {
        public const string ReportPath = "artifacts/character-creator/art-drift.txt";

        private const string PanelName = "CharacterCreatorPanel";

        /// <summary>One surface as it stood before the runtime build.</summary>
        private struct Authored
        {
            public string Path;
            public string Sprite;
            public bool HadEffect;
            public Color Rendered;
        }

        private static readonly List<Authored> Before = new List<Authored>();

        /// <summary>Records every authored sprite in the panel, keyed by hierarchy path.</summary>
        public static void Snapshot()
        {
            Before.Clear();

            var panel = GameObject.Find(PanelName);
            if (panel == null) return;

            foreach (var image in panel.GetComponentsInChildren<Image>(true))
            {
                var path = PathOf(panel.transform, image.transform);
                if (string.IsNullOrEmpty(path) || !IsAuthored(image.sprite)) continue;

                Before.Add(new Authored
                {
                    Path = path,
                    Sprite = image.sprite.name,
                    HadEffect = image.GetComponent<Shadow>() != null,
                    Rendered = RenderedTint(image)
                });
            }
        }

        /// <summary>
        ///     Re-reads the panel and reports anything that lost its art, throwing when something did.
        /// </summary>
        public static void Verify()
        {
            var sb = new StringBuilder();
            sb.AppendLine("authored-art drift check");
            sb.AppendLine("before the runtime build: " + Before.Count + " surfaces carried an authored sprite");

            // AN EMPTY SNAPSHOT PASSES EVERYTHING. That is the failure mode this whole check exists to prevent - a
            // green run that proves nothing - so it is called out rather than reported as five zeros. It means the
            // scene's panel never received the builder's work, which on its own is worth knowing.
            if (Before.Count == 0)
            {
                sb.AppendLine();
                sb.AppendLine("FAIL - nothing was recorded before the runtime build, so this check proved nothing.");
                sb.AppendLine("       The panel in the scene carries no authored sprites; the layout step writes to the "
                              + "prefab and the scene has not picked it up.");
                Write(sb);

                throw new InvalidOperationException(
                    "[CharacterCreatorDriftCheck] The pre-build snapshot was empty, so no drift could be detected. "
                    + "The scene's panel has no authored art to protect - see " + ReportPath);
            }

            var panel = GameObject.Find(PanelName);
            if (panel == null)
            {
                sb.AppendLine("the panel is not in the open scene, so nothing could be checked");
                Write(sb);
                return;
            }

            var now = new Dictionary<string, Image>();
            foreach (var image in panel.GetComponentsInChildren<Image>(true))
            {
                var path = PathOf(panel.transform, image.transform);
                if (!string.IsNullOrEmpty(path)) now[path] = image;
            }

            var present = new HashSet<string>();
            foreach (var image in now.Values)
                if (IsAuthored(image.sprite)) present.Add(image.sprite.name);

            var lost = new List<string>();
            var removed = new List<string>();
            var relocated = new List<string>();
            var effects = new List<string>();
            var swapped = new List<string>();
            var tints = new List<string>();

            foreach (var was in Before)
            {
                if (!now.TryGetValue(was.Path, out var image))
                {
                    // The object is gone. That is only a loss if its art went with it.
                    if (present.Contains(was.Sprite)) relocated.Add("  " + was.Path + "   object removed, " + was.Sprite + " still present elsewhere");
                    else removed.Add("  " + was.Path + "   (was " + was.Sprite + ")");
                    continue;
                }

                var current = image.sprite;
                if (!IsAuthored(current))
                {
                    // MOVED IS NOT LOST. Some passes deliberately take a sprite off one object and put it on another
                    // - the customization root hands its UI_Panel to a PanelBackgroundImage child and keeps a tint
                    // plate itself. The art is still on screen, so reporting that as a failure would train the
                    // reader to ignore this check, which is worse than not having it. A loss is a sprite that is not
                    // anywhere in the panel any more.
                    if (present.Contains(was.Sprite))
                        relocated.Add("  " + was.Path + "   " + was.Sprite + " moved to another object");
                    else
                        lost.Add("  " + was.Path + "   was " + was.Sprite + ", now "
                                 + (current == null ? "NULL" : "'" + current.name + "' - generated, not an asset"));
                    continue;
                }

                if (current.name != was.Sprite)
                    swapped.Add("  " + was.Path + "   " + was.Sprite + " -> " + current.name);

                // A border or drop shadow added over art that already has its own bevel.
                if (!was.HadEffect && image.GetComponent<Shadow>() != null)
                    effects.Add("  " + was.Path + "   gained an Outline/Shadow over its art");

                // THE MULTIPLIER IS NOT Image.color. A Selectable drives the CanvasRenderer, and that colour is
                // multiplied into the sprite - so a button can read white on its Image and still render blue. The
                // gender toggle did exactly that: gold tile times a stale blue colour block came out olive, and no
                // check of Image.color could see it. Art that was rendering untinted must still render untinted.
                var rendered = RenderedTint(image);
                if (IsNear(was.Rendered, Color.white) && !IsNear(rendered, Color.white))
                    tints.Add("  " + was.Path + "   art is being multiplied by " + rendered);
            }

            Append(sb, "LOST ITS ART", lost);
            Append(sb, "REMOVED", removed);
            Append(sb, "GAINED AN EFFECT OVER ITS ART", effects);
            Append(sb, "TINTED OVER ITS ART", tints);
            Append(sb, "RELOCATED - the sprite still exists, on another object", relocated);
            Append(sb, "SWAPPED - expected when the runtime is showing a state", swapped);

            var faults = lost.Count + removed.Count + effects.Count + tints.Count;
            sb.AppendLine();
            sb.AppendLine(faults == 0
                ? "PASS - every authored surface survived the runtime build."
                : "FAIL - " + faults + " surface(s) did not survive the runtime build.");

            Write(sb);
            Debug.Log("[CharacterCreatorDriftCheck] " + (faults == 0
                ? "No authored art was lost across the runtime build."
                : faults + " surface(s) lost their art. See " + ReportPath));

            if (faults == 0) return;

            throw new InvalidOperationException(
                "[CharacterCreatorDriftCheck] " + faults + " authored surface(s) were overwritten or removed by the "
                + "runtime build. Something is writing a static property the editor already owns. Full list: "
                + ReportPath);
        }

        private static void Append(StringBuilder sb, string heading, List<string> lines)
        {
            if (lines.Count == 0) return;

            sb.AppendLine();
            sb.AppendLine("-- " + heading + " (" + lines.Count + ")");
            foreach (var line in lines) sb.AppendLine(line);
        }

        private static void Write(StringBuilder sb)
        {
            var dir = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ReportPath, sb.ToString());
        }

        /// <summary>
        ///     The colour actually multiplied into a surface: the CanvasRenderer's, not the Image's.
        /// </summary>
        /// <remarks>
        ///     A <c>Selectable</c> writes its tint here, through <c>canvasRenderer.SetColor</c>, and never touches
        ///     <c>Image.color</c>. Reading the Image therefore reports white for a button that renders solid blue.
        /// </remarks>
        private static Color RenderedTint(Image image)
        {
            var renderer = image.GetComponent<CanvasRenderer>();
            return renderer != null ? renderer.GetColor() : image.color;
        }

        private static bool IsNear(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) < 0.02f
                   && Mathf.Abs(a.g - b.g) < 0.02f
                   && Mathf.Abs(a.b - b.b) < 0.02f
                   && Mathf.Abs(a.a - b.a) < 0.02f;
        }

        /// <summary>
        ///     Whether a sprite came from the project rather than from a runtime call.
        /// </summary>
        /// <remarks>
        ///     A generated sprite - the solid fill every composite surface uses - has no asset path, which is what
        ///     separates "the editor put this here" from "something drew this at runtime".
        /// </remarks>
        private static bool IsAuthored(Sprite sprite)
        {
            return sprite != null && !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(sprite));
        }

        /// <summary>The hierarchy path from the panel down to a transform, or empty for the panel itself.</summary>
        private static string PathOf(Transform root, Transform target)
        {
            var parts = new List<string>();
            var walk = target;
            while (walk != null && walk != root)
            {
                parts.Add(walk.name);
                walk = walk.parent;
            }

            if (walk != root) return string.Empty;

            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
