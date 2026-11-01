// E5c importer for the 17 trade-window PNGs only. Check is read-only, Apply reimports each listed
// file with AssetImporter.SaveAndReimport (never AssetDatabase.SaveAssets), Verify reloads the Sprite
// and its border. Every entry refuses if one of the 17 is missing or if a path outside the list is
// passed to it. Never calls HudPreviewRun.Cut.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class ImportTradeSprites
{
    private const string Folder = "Assets/02_Shared/Art/UI/HudPreview/Sprites";
    private const int MaxSize = 2048;
    private const float PixelsPerUnit = 100f;

    private static readonly string[] Names =
    {
        "Trade_Window_Large", "Trade_Window_Medium", "Trade_Frame_Title_L",
        "Trade_Bar_Header_A", "Trade_Bar_Header_B", "Trade_Divider_Long",
        "Trade_Scrollbar_A", "Trade_ScrollThumb_Red", "Trade_Btn_Cancel",
        "Trade_Btn_Close_Red", "Trade_Btn_ConfirmTrade_Red", "Trade_Btn_Lock",
        "Trade_Btn_Minus_Red", "Trade_Btn_Swap", "Trade_CashField_Add_Large_Blank",
        "Trade_Dot_Yellow", "Trade_Hazard_Strip",
    };

    private static readonly Dictionary<string, Vector4> Borders = new Dictionary<string, Vector4>
    {
        { "Trade_Window_Large", new Vector4(44f, 44f, 44f, 44f) },
        { "Trade_Window_Medium", new Vector4(34f, 34f, 34f, 34f) },
        { "Trade_Frame_Title_L", new Vector4(30f, 26f, 30f, 26f) },
        { "Trade_Bar_Header_A", new Vector4(25f, 10f, 25f, 10f) },
        { "Trade_Bar_Header_B", new Vector4(25f, 10f, 25f, 10f) },
        { "Trade_Divider_Long", new Vector4(20f, 8f, 20f, 8f) },
        { "Trade_Scrollbar_A", new Vector4(8f, 24f, 8f, 24f) },
    };

    /// <summary>Read-only: the 17 exist and are imported; reports settings/borders that need Apply.</summary>
    public static string Check()
    {
        var problems = new List<string>();
        foreach (var name in Names)
        {
            var path = RequireListed(name);
            var importer = LoadImporter(path);
            Describe(importer, name, problems);
        }

        return Report("CHECK", problems, "files=" + Names.Length);
    }

    /// <summary>
    ///     Writes the settings only where they differ, reimports those files one at a time, and verifies all
    ///     17. A file whose meta already conforms is skipped, so no importer is written for it.
    /// </summary>
    public static string Apply()
    {
        EnsureAllPresent();
        var changed = 0;
        foreach (var name in Names)
        {
            var path = RequireListed(name);
            var importer = LoadImporter(path);
            var problems = new List<string>();
            Describe(importer, name, problems);
            if (problems.Count == 0) continue;

            ApplySpriteSettings(importer, name);
            ApplyTextureSettings(importer);
            importer.SaveAndReimport();
            changed++;
        }

        var verified = Verify();
        return changed == 0
            ? "APPLY NOOP files=" + Names.Length + " changed=0 " + verified
            : "APPLY PASS files=" + Names.Length + " changed=" + changed + " " + verified;
    }

    /// <summary>Read-only: settings, Sprite asset and 9-slice borders match the plan.</summary>
    public static string Verify()
    {
        var problems = new List<string>();
        var sprites = 0;
        var bordered = 0;
        foreach (var name in Names)
        {
            var path = RequireListed(name);
            var importer = LoadImporter(path);
            Describe(importer, name, problems);

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
            {
                problems.Add(name + ": Sprite asset did not load");
                continue;
            }

            sprites++;
            if (!Borders.TryGetValue(name, out var expected)) continue;
            bordered++;
            if (Vector4.Distance(sprite.border, expected) > 0.01f)
                problems.Add(name + ": sprite.border=" + sprite.border + " expected=" + expected);
        }

        return Finish("VERIFY", problems,
            "sprites=" + sprites + " bordered=" + bordered);
    }

    private static void EnsureAllPresent()
    {
        foreach (var name in Names) RequireListed(name);
    }

    private static string RequireListed(string name)
    {
        var path = Folder + "/" + name + ".png";
        if (Array.IndexOf(Names, name) < 0)
            throw new InvalidOperationException("Refusing to touch an unlisted path: " + path);
        if (!File.Exists(Path.GetFullPath(path)))
            throw new InvalidOperationException("One of the 17 is missing: " + path);
        return path;
    }

    private static TextureImporter LoadImporter(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) throw new InvalidOperationException("No TextureImporter for " + path);
        return importer;
    }

    private static void ApplySpriteSettings(TextureImporter importer, string name)
    {
        var settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        importer.SetTextureSettings(settings);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = PixelsPerUnit;
        importer.spriteBorder = Borders.TryGetValue(name, out var border) ? border : Vector4.zero;
        importer.alphaIsTransparency = true;
    }

    private static void ApplyTextureSettings(TextureImporter importer)
    {
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Bilinear;
        importer.anisoLevel = 1;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.maxTextureSize = MaxSize;
        importer.sRGBTexture = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.isReadable = false;
    }

    private static void Describe(TextureImporter importer, string name, List<string> problems)
    {
        Add(problems, importer.textureType != TextureImporterType.Sprite,
            name + ": textureType=" + importer.textureType);
        Add(problems, importer.spriteImportMode != SpriteImportMode.Single,
            name + ": spriteImportMode=" + importer.spriteImportMode);
        var settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        Add(problems, settings.spriteMeshType != SpriteMeshType.FullRect,
            name + ": spriteMeshType=" + settings.spriteMeshType);
        Add(problems, Mathf.Abs(importer.spritePixelsPerUnit - PixelsPerUnit) > 0.01f,
            name + ": spritePixelsPerUnit=" + importer.spritePixelsPerUnit);
        Add(problems, !importer.alphaIsTransparency, name + ": alphaIsTransparency=false");
        Add(problems, importer.mipmapEnabled, name + ": mipmaps=true");
        Add(problems, importer.filterMode != FilterMode.Bilinear,
            name + ": filterMode=" + importer.filterMode);
        Add(problems, importer.anisoLevel != 1, name + ": anisoLevel=" + importer.anisoLevel);
        Add(problems, importer.textureCompression != TextureImporterCompression.Uncompressed,
            name + ": compression=" + importer.textureCompression);
        Add(problems, importer.maxTextureSize != MaxSize, name + ": maxTextureSize=" + importer.maxTextureSize);
        Add(problems, !importer.sRGBTexture, name + ": sRGB=false");
        Add(problems, importer.wrapMode != TextureWrapMode.Clamp, name + ": wrap=" + importer.wrapMode);
        Add(problems, importer.isReadable, name + ": isReadable=true");

        var expected = Borders.TryGetValue(name, out var border) ? border : Vector4.zero;
        Add(problems, Vector4.Distance(importer.spriteBorder, expected) > 0.01f,
            name + ": spriteBorder=" + importer.spriteBorder + " expected=" + expected);
    }

    private static void Add(List<string> problems, bool bad, string detail)
    {
        if (bad) problems.Add(detail);
    }

    private static string Finish(string tag, List<string> problems, string detail)
    {
        if (problems.Count == 0) return tag + " PASS " + detail;
        var text = tag + " FAIL " + detail + " problems=" + problems.Count;
        for (var i = 0; i < problems.Count; i++) text += "\n  " + problems[i];
        throw new InvalidOperationException(text);
    }

    /// <summary>Check reports instead of throwing, so Apply can run even before the settings are written.</summary>
    private static string Report(string tag, List<string> problems, string detail)
    {
        if (problems.Count == 0) return tag + " PASS " + detail;
        var text = tag + " NEEDS_APPLY " + detail + " problems=" + problems.Count;
        for (var i = 0; i < problems.Count; i++) text += "\n  " + problems[i];
        return text;
    }
}
