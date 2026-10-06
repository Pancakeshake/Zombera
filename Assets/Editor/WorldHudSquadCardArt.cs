using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>
    ///     Keys the baked checkerboard out of <c>Charactersloticons.png</c>, publishes its tiles as named sprites,
    ///     and puts the frame on every portrait slot.
    /// </summary>
    /// <remarks>
    ///     THE PIXELS HAVE TO BE REWRITTEN BEFORE ANYTHING CAN BE CUT. The sheet is 24bpp with the transparency
    ///     checkerboard baked in as pixels, so a sub-sprite cut straight from it would carry the checkerboard as
    ///     part of the art - and a sub-sprite shares its texture, so there is no per-tile way to give one region
    ///     alpha and not another. The key therefore produces a NEW texture, and the tiles are cut from that.
    ///     <para>
    ///         THE KEY IS BRIGHT AND COLOURLESS, FLOOD-FILLED FROM THE BORDER ONLY. That is the same test proven on
    ///         <c>Squadbar.png</c>: it is safe because every element is dark or saturated, and filling only from
    ///         outside means an enclosed white highlight - the helmet, the backpack, the silhouette - cannot be
    ///         eaten, because it is not reachable from the border.
    ///     </para>
    ///     <para>
    ///         THE RECTS ARE DECLARED, NOT MEASURED. This sheet's 22 elements were inventoried once and the layout is
    ///         fixed, so a name-to-rect table is clearer than re-deriving components every run - and it lets the
    ///         names say what the art is.
    ///     </para>
    /// </remarks>
    public static class WorldHudSquadCardArt
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/Charactersloticons.png";
        public const string KeyedPath = "Assets/02_Shared/Art/UI/HUD/SquadCard.png";
        public const string RectsPath = "artifacts/hud/squad-card-rects.txt";
        public const string JobName = "hud-squad-card-slice";

        private const int MinLuminance = 190;
        private const int MaxSaturation = 30;
        private const int MaxTextureSize = 4096;

        /// <summary>Name, x, yTop, width, height - in the sheet's own top-down pixels.</summary>
        private static readonly object[][] Tiles =
        {
            new object[] { "Card_Frame", 60, 29, 498, 389 },
            new object[] { "Card_Frame_Selected", 591, 28, 504, 394 },
            new object[] { "Card_Crown", 1136, 31, 152, 140 },
            new object[] { "Card_Crown_Selected", 1310, 31, 150, 140 },
            new object[] { "Card_Helmet", 1505, 28, 157, 139 },
            new object[] { "Card_Helmet_Selected", 1684, 28, 154, 139 },
            new object[] { "Card_Pack", 1858, 27, 142, 139 },
            new object[] { "Card_Pack_Selected", 2016, 27, 145, 140 },
            new object[] { "Card_Silhouette", 1134, 189, 302, 246 },
            new object[] { "Card_Silhouette_Selected", 1485, 188, 310, 249 },
            new object[] { "Card_Chip", 1681, 443, 128, 112 },
            new object[] { "Card_Chip_Selected", 1889, 442, 129, 113 },
            new object[] { "Card_ChipB", 1681, 561, 128, 126 },
            new object[] { "Card_ChipB_Selected", 1889, 562, 129, 126 },
            new object[] { "Card_Square", 72, 474, 101, 99 },
            new object[] { "Card_Square_Selected", 227, 474, 100, 100 }
        };

        private static readonly Dictionary<string, Sprite> Cache = new();

        [MenuItem("Tools/World/HUD — Slice Squad Card Art", priority = -489)]
        public static void SliceFromMenu()
        {
            var report = Slice(out var ok);
            if (ok) Debug.Log("[WorldHudSquadCardArt] " + report);
            else Debug.LogError("[WorldHudSquadCardArt] " + report);
        }

        /// <summary>MCP entry point, queued: it decodes a 1.5M-pixel sheet, flood-fills it and writes a texture.</summary>
        public static string QueueSlice()
        {
            return EditorJobQueue.TryBegin(
                JobName,
                () =>
                {
                    var report = Slice(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("squad card slice or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        [MenuItem("Tools/World/HUD — Apply Squad Card Frame", priority = -488)]
        public static void FrameFromMenu()
        {
            var report = ApplyFrame(out var ok);
            if (ok) Debug.Log("[WorldHudSquadCardArt] " + report);
            else Debug.LogError("[WorldHudSquadCardArt] " + report);
        }

        public static string QueueApplyFrame()
        {
            return EditorJobQueue.TryBegin(
                "hud-squad-card-frame",
                () =>
                {
                    var report = ApplyFrame(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("squad card frame or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        // ── Slicing ───────────────────────────────────────────────────────────

        private static string Slice(out bool ok)
        {
            ok = false;

            var full = Path.GetFullPath(SheetPath);
            if (!File.Exists(full)) return "no sheet at " + full;

            var source = new Texture2D(2, 2);
            Color32[] pixels;
            int width, height;
            try
            {
                if (!source.LoadImage(File.ReadAllBytes(full))) return "could not decode " + full;
                width = source.width;
                height = source.height;
                pixels = source.GetPixels32();
            }
            finally
            {
                Object.DestroyImmediate(source);
            }

            var keyed = KeyBackdrop(pixels, width, height, out var keyedCount);

            if (!TryWriteKeyed(pixels, keyed, width, height, out var error)) return error;
            if (!TrySlice(width, height, out error)) return error;

            var builder = new StringBuilder();
            builder.AppendLine("sheet  : " + SheetPath + "  " + width + "x" + height + "  (24bpp, checkerboard baked in)");
            builder.AppendLine("keyed  : " + keyedCount + " px of backdrop to alpha  ->  " + KeyedPath);
            builder.AppendLine("tiles  : " + Tiles.Length + " declared rects");
            builder.AppendLine(VerifyTiles(width, height, out ok));
            WriteReport(builder, ok);
            return builder.ToString().TrimEnd();
        }

        /// <summary>Backdrop = bright AND colourless, reached from the border.</summary>
        private static bool[] KeyBackdrop(Color32[] pixels, int width, int height, out int keyedCount)
        {
            var backdrop = new bool[pixels.Length];
            for (var i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                var high = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                var low = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                var luminance = (c.r * 299 + c.g * 587 + c.b * 114) / 1000;
                backdrop[i] = luminance >= MinLuminance && high - low <= MaxSaturation;
            }

            var outside = new bool[pixels.Length];
            var stack = new Stack<int>();

            for (var x = 0; x < width; x++)
            {
                Seed(stack, outside, backdrop, x);
                Seed(stack, outside, backdrop, (height - 1) * width + x);
            }

            for (var y = 0; y < height; y++)
            {
                Seed(stack, outside, backdrop, y * width);
                Seed(stack, outside, backdrop, y * width + width - 1);
            }

            while (stack.Count > 0)
            {
                var i = stack.Pop();
                var x = i % width;
                var y = i / width;

                if (x > 0) Seed(stack, outside, backdrop, i - 1);
                if (x < width - 1) Seed(stack, outside, backdrop, i + 1);
                if (y > 0) Seed(stack, outside, backdrop, i - width);
                if (y < height - 1) Seed(stack, outside, backdrop, i + width);
            }

            keyedCount = 0;
            foreach (var flag in outside)
                if (flag) keyedCount++;

            return outside;
        }

        private static void Seed(Stack<int> stack, bool[] outside, bool[] backdrop, int i)
        {
            if (outside[i] || !backdrop[i]) return;
            outside[i] = true;
            stack.Push(i);
        }

        private static bool TryWriteKeyed(Color32[] pixels, bool[] keyed, int width, int height, out string error)
        {
            error = null;

            var output = new Color32[pixels.Length];
            for (var i = 0; i < pixels.Length; i++)
            {
                var pixel = pixels[i];
                if (keyed[i]) pixel.a = 0;
                output[i] = pixel;
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(output);
                texture.Apply();

                var directory = Path.GetDirectoryName(KeyedPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                File.WriteAllBytes(KeyedPath, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            AssetDatabase.Refresh();
            return true;
        }

        private static bool TrySlice(int width, int height, out string error)
        {
            error = null;

            if (!(AssetImporter.GetAtPath(KeyedPath) is TextureImporter importer))
            {
                error = "no TextureImporter for " + KeyedPath;
                return false;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = MaxTextureSize;

            var sheet = new List<SpriteMetaData>(Tiles.Length);
            foreach (var tile in Tiles)
            {
                var w = (int)tile[3];
                var h = (int)tile[4];

                // The rect table is written in the sheet's TOP-DOWN pixels because that is how it was measured;
                // Unity sprite rects count upward from the bottom. Converting here keeps the table readable instead
                // of pre-flipping sixteen numbers into something nobody can check against the art.
                var unityY = height - (int)tile[2] - h;

                sheet.Add(new SpriteMetaData
                {
                    name = (string)tile[0],
                    rect = new Rect((int)tile[1], unityY, w, h),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                });
            }

            importer.spritesheet = sheet.ToArray();

            // AFTER the sheet, never before: assigning spritesheet re-normalises spriteImportMode, and on a
            // single-element sheet Unity collapses it back to Single and drops the array.
            importer.spriteImportMode = SpriteImportMode.Multiple;

            importer.SaveAndReimport();
            Cache.Clear();
            return true;
        }

        private static string VerifyTiles(int width, int height, out bool ok)
        {
            var builder = new StringBuilder();
            var found = new Dictionary<string, Sprite>();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(KeyedPath))
                if (asset is Sprite sprite) found[sprite.name] = sprite;

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(KeyedPath);
            var native = texture != null && texture.width == width && texture.height == height;
            builder.AppendLine("import : " + (texture == null ? "null" : texture.width + "x" + texture.height)
                               + (native ? "  native" : "  CRUSHED, expected " + width + "x" + height));

            var problems = native ? 0 : 1;
            foreach (var tile in Tiles)
            {
                var name = (string)tile[0];
                if (found.ContainsKey(name)) continue;
                builder.AppendLine("  MISSING " + name);
                problems++;
            }

            ok = problems == 0;
            builder.AppendLine("result : " + (ok ? "OK - " + found.Count + " sub-sprites" : problems + " problem(s)"));
            return builder.ToString().TrimEnd();
        }

        // ── Framing ───────────────────────────────────────────────────────────

        private static string ApplyFrame(out bool ok)
        {
            ok = false;

            var frame = Sprite("Card_Frame");
            if (frame == null)
                return "no 'Card_Frame' sprite on " + KeyedPath + " - run Slice Squad Card Art first.";

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var strip = prefabRoot.transform.Find("BottomBar/PortraitStrip");
                if (strip == null) return "no BottomBar/PortraitStrip in " + WorldHudPrefabAsset.Path;

                var framed = 0;
                for (var i = 0; i < strip.childCount; i++)
                {
                    var slot = strip.GetChild(i);
                    if (!slot.name.StartsWith("Portrait_")) continue;

                    if (!TryFrameSlot(slot, frame, out var slotError)) return slot.name + ": " + slotError;
                    framed++;
                }

                if (framed == 0) return "PortraitStrip holds no Portrait_* slots";

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                return "framed " + framed + " portrait slot(s)\n" + VerifyFrames(out ok);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     Adds the frame as the slot's FIRST child, stretched over the whole slot.
        /// </summary>
        /// <remarks>
        ///     FIRST CHILD, AND THAT IS THE LAYERING. uGUI draws siblings in order, so index 0 is behind every other
        ///     child - which is what a border has to be, since it encloses the portrait, the badges and the bars. A
        ///     later index would bury the very things it is meant to frame.
        /// </remarks>
        private static bool TryFrameSlot(Transform slot, Sprite frame, out string error)
        {
            error = null;

            var border = slot.Find("Border");
            if (border == null)
            {
                var created = new GameObject("Border", typeof(RectTransform), typeof(Image));
                border = created.transform;
                border.SetParent(slot, false);
            }

            var image = border.GetComponent<Image>();
            if (image == null) image = border.gameObject.AddComponent<Image>();
            image.sprite = frame;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.white;
            image.raycastTarget = false;

            var rect = border as RectTransform;
            if (rect == null)
            {
                error = "Border has no RectTransform";
                return false;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            // Conditional, because an unconditional move swaps the border and whatever sits at index 0 on the
            // second run - correct once, wrong every time after.
            if (border.GetSiblingIndex() != 0) border.SetSiblingIndex(0);
            return true;
        }

        private static string VerifyFrames(out bool ok)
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
            var slots = 0;

            for (var i = 0; i < strip.childCount; i++)
            {
                var slot = strip.GetChild(i);
                if (!slot.name.StartsWith("Portrait_")) continue;

                slots++;
                var border = slot.Find("Border");
                var image = border != null ? border.GetComponent<Image>() : null;

                if (image == null || image.sprite == null)
                {
                    builder.AppendLine("  " + slot.name + " has no border");
                    problems++;
                    continue;
                }

                if (border.GetSiblingIndex() != 0)
                {
                    builder.AppendLine("  " + slot.name + " border is at sibling " + border.GetSiblingIndex()
                                       + ", so it draws over the portrait instead of behind it");
                    problems++;
                }
            }

            builder.AppendLine("verify : " + slots + " slot(s), " + problems + " problem(s)");
            ok = problems == 0 && slots > 0;
            return builder.ToString().TrimEnd();
        }

        private static void WriteReport(StringBuilder builder, bool ok)
        {
            var directory = Path.GetDirectoryName(RectsPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            File.WriteAllText(RectsPath, "state=" + (ok ? "ok" : "failed") + "\n" + builder);
        }

        /// <summary>Loads a published card sprite by name.</summary>
        public static Sprite Sprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Cache.TryGetValue(name, out var cached) && cached != null) return cached;

            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(KeyedPath))
            {
                if (asset is not Sprite sprite || sprite.name != name) continue;
                Cache[name] = sprite;
                return sprite;
            }

            return null;
        }
    }
}
