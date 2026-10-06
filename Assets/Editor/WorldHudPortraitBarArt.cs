using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Editor.CharacterCreatorUI;
using Object = UnityEngine.Object;
using Tile = Zombera.Editor.CharacterCreatorUI.CharacterCreatorAtlasSlicer.Tile;

namespace Zombera.Editor
{
    /// <summary>
    ///     The portrait slot's two bars, cut from <c>healthstamina.png</c> and bound to every slot.
    /// </summary>
    /// <remarks>
    ///     REAL ALPHA, SO NOTHING IS KEYED. This sheet is 32bpp with genuine transparency, so the four bars separate
    ///     into four clean components with no threshold to tune - unlike <c>Charactersloticons</c>, whose
    ///     checkerboard is baked in and needs the backdrop key.
    ///     <para>
    ///         THE FILL IS PLACED, NOT TRUSTED. The sheet's fill sprite starts at x=156, only 46 px inside the
    ///         track's x=110 - but the badge runs to roughly x=250, where the red is still full strength. Drawn at
    ///         its own coordinates the fill would paint straight over the heart. It is therefore anchored to the
    ///         measured channel instead: see the three insets below.
    ///     </para>
    /// </remarks>
    public static class WorldHudPortraitBarArt
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/healthstamina.png";
        public const string RectsPath = "artifacts/hud/portrait-bar-rects.txt";
        public const string JobName = "hud-portrait-bar-slice";

        /// <summary>Named in the order the sheet reads: both tracks, then both fills.</summary>
        private static readonly string[] Names =
        {
            "Bar_Health_Track", "Bar_Stamina_Track",
            "Bar_Health_Fill", "Bar_Stamina_Fill"
        };

        /// <summary>Where the channel sits inside the track sprite, as a fraction of it.</summary>
        /// <remarks>
        ///     MEASURED OFF THE ART. The track is 1948x172 and its badge occupies the left ~160 px; the fill is
        ///     1862x107 sitting 46 px in from the track's left and 40 px inside its right. Taking the fill's own
        ///     sheet position would overlap the badge, so the channel is described as fractions of the track and the
        ///     fill is anchored to those - which also makes it resolution-independent.
        /// </remarks>
        private const float ChannelLeft = 0.082f;

        private const float ChannelRight = 0.021f;

        private const float ChannelVertical = 0.189f;

        private const int MaxTextureSize = 4096;

        private const int MinTile = 20;

        private static readonly Dictionary<string, Sprite> Cache = new();

        [MenuItem("Tools/World/HUD — Slice Portrait Bars", priority = -491)]
        public static void SliceFromMenu()
        {
            var report = Slice(out var ok);
            if (ok) Debug.Log("[WorldHudPortraitBarArt] " + report);
            else Debug.LogError("[WorldHudPortraitBarArt] " + report);
        }

        /// <summary>MCP entry point, queued: it decodes a 1.5M-pixel sheet and reimports a texture.</summary>
        public static string QueueSlice()
        {
            return EditorJobQueue.TryBegin(
                JobName,
                () =>
                {
                    var report = Slice(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("portrait bar slice or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        [MenuItem("Tools/World/HUD — Bind Portrait Bars", priority = -490)]
        public static void BindFromMenu()
        {
            var report = Bind(out var ok);
            if (ok) Debug.Log("[WorldHudPortraitBarArt] " + report);
            else Debug.LogError("[WorldHudPortraitBarArt] " + report);
        }

        public static string QueueBind()
        {
            return EditorJobQueue.TryBegin(
                "hud-portrait-bar-bind",
                () =>
                {
                    var report = Bind(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("portrait bar binding or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        // ── Slicing ───────────────────────────────────────────────────────────

        private static string Slice(out bool ok)
        {
            ok = false;

            if (!TryReadSheet(out var pixels, out var width, out var height, out var error)) return error;

            var tiles = CharacterCreatorAtlasSlicer.Measure(pixels, width, height);
            var ordered = new List<Tile>();
            foreach (var tile in tiles)
                if (tile.W >= MinTile && tile.H >= MinTile)
                    ordered.Add(tile);

            if (ordered.Count != Names.Length)
                return "measured " + ordered.Count + " bars on " + SheetPath + ", expected " + Names.Length
                       + ". The sheet has been re-exported with a different layout.";

            // Reading order: the sheet runs top to bottom, and Unity's y counts upward, so sorting by y DESCENDING
            // is what puts the health track first. Sorting the other way names the whole sheet upside down, which
            // looks plausible in the prefab and swaps health for stamina on screen.
            ordered.Sort((a, b) => b.YTop.CompareTo(a.YTop));

            var builder = new StringBuilder();
            builder.AppendLine("sheet : " + SheetPath + "  " + width + "x" + height + "  (real alpha, nothing keyed)");
            for (var i = 0; i < ordered.Count; i++)
                builder.AppendLine(string.Format("  {0,-18} x {1,4} y {2,4} w {3,4} h {4,3}",
                    Names[i], ordered[i].XTop, ordered[i].YTop, ordered[i].W, ordered[i].H));

            if (!TryPublish(ordered, out error)) return error;

            builder.AppendLine(VerifyPublished(width, height, out ok));
            WriteReport(builder, ok);
            return builder.ToString().TrimEnd();
        }

        private static bool TryReadSheet(out Color32[] pixels, out int width, out int height, out string error)
        {
            pixels = null;
            width = 0;
            height = 0;
            error = null;

            var full = Path.GetFullPath(SheetPath);
            if (!File.Exists(full))
            {
                error = "no sheet at " + full;
                return false;
            }

            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(full)))
                {
                    error = "could not decode " + full;
                    return false;
                }

                width = texture.width;
                height = texture.height;
                pixels = texture.GetPixels32();
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            return true;
        }

        private static bool TryPublish(List<Tile> ordered, out string error)
        {
            error = null;

            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceUpdate);

            if (!(AssetImporter.GetAtPath(SheetPath) is TextureImporter importer))
            {
                error = "no TextureImporter for " + SheetPath;
                return false;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = MaxTextureSize;

            var sheet = new List<SpriteMetaData>(ordered.Count);
            for (var i = 0; i < ordered.Count; i++)
                sheet.Add(new SpriteMetaData
                {
                    name = Names[i],
                    rect = new Rect(ordered[i].XTop, ordered[i].YTop, ordered[i].W, ordered[i].H),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                });

            importer.spritesheet = sheet.ToArray();

            // AFTER the sheet, never before: assigning spritesheet re-normalises spriteImportMode.
            importer.spriteImportMode = SpriteImportMode.Multiple;

            importer.SaveAndReimport();
            Cache.Clear();
            return true;
        }

        private static string VerifyPublished(int width, int height, out bool ok)
        {
            var builder = new StringBuilder();

            var found = new Dictionary<string, Sprite>();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(SheetPath))
                if (asset is Sprite sprite) found[sprite.name] = sprite;

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(SheetPath);
            var native = texture != null && texture.width == width && texture.height == height;
            builder.AppendLine("imported : " + (texture == null ? "null" : texture.width + "x" + texture.height)
                               + (native ? "  native" : "  CRUSHED, expected " + width + "x" + height));

            var problems = native ? 0 : 1;
            foreach (var name in Names)
            {
                if (!found.ContainsKey(name))
                {
                    builder.AppendLine("  MISSING " + name);
                    problems++;
                }
            }

            ok = problems == 0;
            builder.AppendLine("result   : " + (ok ? "OK - " + found.Count + " sub-sprites" : problems + " problem(s)"));
            return builder.ToString().TrimEnd();
        }

        // ── Binding ───────────────────────────────────────────────────────────

        private static string Bind(out bool ok)
        {
            ok = false;

            var track = new[] { Sprite("Bar_Health_Track"), Sprite("Bar_Stamina_Track") };
            var fill = new[] { Sprite("Bar_Health_Fill"), Sprite("Bar_Stamina_Fill") };
            foreach (var sprite in track)
                if (sprite == null) return "no sub-sprite '" + Names[0] + "'/' Bar_Stamina_Track' - slice the bars first.";
            foreach (var sprite in fill)
                if (sprite == null) return "no fill sub-sprite - slice the bars first.";

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var strip = prefabRoot.transform.Find("BottomBar/PortraitStrip");
                if (strip == null) return "no BottomBar/PortraitStrip in " + WorldHudPrefabAsset.Path;

                var bound = 0;
                for (var i = 0; i < strip.childCount; i++)
                {
                    var slot = strip.GetChild(i);
                    if (!slot.name.StartsWith("Portrait_")) continue;

                    if (!TryDressSlot(slot, track, fill, out var slotError))
                        return slot.name + ": " + slotError;

                    bound++;
                }

                if (bound == 0) return "PortraitStrip holds no Portrait_* slots";

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                return "dressed " + bound + " portrait slot(s)\n" + VerifySlots(out ok);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static bool TryDressSlot(Transform slot, Sprite[] track, Sprite[] fill, out string error)
        {
            error = null;

            var backgrounds = new[] { "HPBarBG", "StaminaBarBG" };
            var fills = new[] { "HPFill", "StaminaFill" };

            for (var i = 0; i < backgrounds.Length; i++)
            {
                var background = slot.Find(backgrounds[i]);
                if (background == null)
                {
                    error = "no " + backgrounds[i];
                    return false;
                }

                var image = background.GetComponent<Image>();
                if (image == null)
                {
                    error = backgrounds[i] + " has no Image";
                    return false;
                }

                image.sprite = track[i];
                image.type = Image.Type.Simple;
                image.preserveAspect = false;
                image.color = Color.white;
                image.raycastTarget = false;

                var fillTransform = background.Find(fills[i]);
                if (fillTransform == null)
                {
                    error = backgrounds[i] + " has no child " + fills[i];
                    return false;
                }

                if (!TryDressFill(fillTransform, fill[i], out error)) return false;
            }

            return true;
        }

        /// <summary>
        ///     Anchors the fill onto the track's channel and makes it crop by percentage.
        /// </summary>
        /// <remarks>
        ///     THE OFFSETS ARE NOT COSMETIC. The fill sprite is a badge-free rectangle, and the track carries the
        ///     badge; putting the fill at the sprite's own origin would draw it over the icon. Anchoring to the
        ///     measured channel keeps the two registered at any size, and <c>Filled/Horizontal</c> is what turns the
        ///     existing runtime code's single fillAmount into the visible bar.
        /// </remarks>
        private static bool TryDressFill(Transform fillTransform, Sprite sprite, out string error)
        {
            error = null;

            var image = fillTransform.GetComponent<Image>();
            if (image == null)
            {
                error = fillTransform.name + " has no Image";
                return false;
            }

            image.sprite = sprite;
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillOrigin = (int)Image.OriginHorizontal.Left;
            image.preserveAspect = false;
            image.color = Color.white;
            image.raycastTarget = false;

            // FULL BY DEFAULT, AND THIS IS NOT COSMETIC. These fills were Simple images until this tool ran, so
            // whatever fillAmount was serialized on them was IGNORED and they always drew full. Switching the type
            // to Filled makes that stored number real - and a stored 0 renders an empty bar that the runtime only
            // corrects while a unit is bound and its health is readable. Seeding it to full keeps the prefab and the
            // Scene View honest, and leaves the runtime as the only thing that ever drains it.
            image.fillAmount = 1f;

            var rect = fillTransform as RectTransform;
            if (rect == null)
            {
                error = fillTransform.name + " has no RectTransform";
                return false;
            }

            rect.anchorMin = new Vector2(ChannelLeft, ChannelVertical);
            rect.anchorMax = new Vector2(1f - ChannelRight, 1f - ChannelVertical);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            return true;
        }

        private static string VerifySlots(out bool ok)
        {
            var builder = new StringBuilder();
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            var strip = asset != null ? asset.transform.Find("BottomBar/PortraitStrip") : null;

            if (strip == null)
            {
                ok = false;
                return "verify FAIL: no BottomBar/PortraitStrip after save";
            }

            var problems = 0;
            var checkedSlots = 0;

            for (var i = 0; i < strip.childCount; i++)
            {
                var slot = strip.GetChild(i);
                if (!slot.name.StartsWith("Portrait_")) continue;

                checkedSlots++;
                problems += VerifyOne(slot, builder);
            }

            builder.AppendLine("verify   : " + checkedSlots + " slot(s), " + problems + " problem(s)");
            ok = problems == 0 && checkedSlots > 0;
            return builder.ToString().TrimEnd();
        }

        private static int VerifyOne(Transform slot, StringBuilder builder)
        {
            var problems = 0;
            var pairs = new[]
            {
                new[] { "HPBarBG", "HPFill", "Bar_Health_Track", "Bar_Health_Fill" },
                new[] { "StaminaBarBG", "StaminaFill", "Bar_Stamina_Track", "Bar_Stamina_Fill" }
            };

            foreach (var pair in pairs)
            {
                var background = slot.Find(pair[0]);
                var image = background != null ? background.GetComponent<Image>() : null;
                if (image == null || image.sprite == null || image.sprite.name != pair[2])
                {
                    builder.AppendLine("  " + slot.name + " " + pair[0] + " is not wearing " + pair[2]);
                    problems++;
                }

                var fillTransform = background != null ? background.Find(pair[1]) : null;
                var fillImage = fillTransform != null ? fillTransform.GetComponent<Image>() : null;
                if (fillImage == null || fillImage.sprite == null || fillImage.sprite.name != pair[3])
                {
                    builder.AppendLine("  " + slot.name + " " + pair[1] + " is not wearing " + pair[3]);
                    problems++;
                    continue;
                }

                if (fillImage.type != Image.Type.Filled || fillImage.fillMethod != Image.FillMethod.Horizontal)
                {
                    builder.AppendLine("  " + slot.name + " " + pair[1] + " is not a horizontal fill, so nothing "
                                       + "would drive its length");
                    problems++;
                }
            }

            return problems;
        }

        private static void WriteReport(StringBuilder builder, bool ok)
        {
            var directory = Path.GetDirectoryName(RectsPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            File.WriteAllText(RectsPath, "state=" + (ok ? "ok" : "failed") + "\n" + builder);
        }

        /// <summary>Loads a published bar by name. A tile cut through the importer is a SUB-asset.</summary>
        public static Sprite Sprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Cache.TryGetValue(name, out var cached) && cached != null) return cached;

            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(SheetPath))
            {
                if (asset is not Sprite sprite || sprite.name != name) continue;
                Cache[name] = sprite;
                return sprite;
            }

            return null;
        }
    }
}
