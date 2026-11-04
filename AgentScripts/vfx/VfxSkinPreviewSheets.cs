using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>P6i sheet builder; reads the grey P6 shots and writes the three before/after sheets.</summary>
    public static class VfxSkinPreviewSheets
    {
        private const string ArtifactFolder = @"A:\Zombera\artifacts\vfx\p6";
        private const string ShotFolder = ArtifactFolder + @"\shots";
        private const int Cell = 512, Width = 1024, Height = 1024;
        private static readonly string[] Twins = {
            "Zombie_HumanMale_20261027", "Zombie_HumanMale_20261028", "Zombie_HumanMale_20261029",
            "Zombie_HumanFemale_20262027", "Zombie_HumanFemale_20262028", "Zombie_HumanFemale_20262029"
        };
        private static readonly string[] ViewNames = {"game", "front", "close"};

        public static string Build()
        {
            var errors = new List<string>();
            for (var v = 0; v < ViewNames.Length; v++) BuildView(ViewNames[v], errors);
            var sb = new StringBuilder();
            sb.Append("{\"ok\":").Append(errors.Count == 0 ? "true" : "false");
            sb.Append(",\"missing\":["); for (var i = 0; i < errors.Count; i++)
            { if (i > 0) sb.Append(','); sb.Append('"').Append(errors[i]).Append('"'); }
            sb.Append("],\"sheetGame\":\"").Append(Path.Combine(ArtifactFolder, "sheet-game.png")).Append('"');
            sb.Append(",\"sheetFront\":\"").Append(Path.Combine(ArtifactFolder, "sheet-front.png")).Append('"');
            sb.Append(",\"sheetClose\":\"").Append(Path.Combine(ArtifactFolder, "sheet-close.png")).Append("\"}");
            return sb.ToString();
        }

        private static void BuildView(string view, List<string> errors)
        {
            var sheet = NewSheet();
            for (var t = 0; t < Twins.Length; t++)
            {
                var before = ReadShot(Twins[t] + "_before_" + view + ".png", errors);
                var after = ReadShot(Twins[t] + "_after_" + view + ".png", errors);
                if (before != null) DownsampleTo(before, sheet, Twins.Length * Cell, t * Cell, Cell);
                if (after != null) DownsampleTo(after, sheet, Twins.Length * Cell, t * Cell, 0);
            }
            WriteSheet(sheet, Path.Combine(ArtifactFolder, "sheet-" + view + ".png"));
        }

        private static Color32[] NewSheet() => new Color32[Twins.Length * Cell * 2 * Cell];

        private static Color32[] ReadShot(string name, List<string> errors)
        {
            var path = Path.Combine(ShotFolder, name); Texture2D texture = null;
            try
            {
                if (!File.Exists(path)) { errors.Add(name); return null; }
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                if (!texture.LoadImage(File.ReadAllBytes(path))) { errors.Add(name); return null; }
                if (texture.width != Width || texture.height != Height) { errors.Add(name); return null; }
                return texture.GetPixels32();
            }
            catch { errors.Add(name); return null; }
            finally { if (texture != null) UnityEngine.Object.DestroyImmediate(texture); }
        }

        private static void DownsampleTo(Color32[] source, Color32[] target, int targetWidth, int x0, int y0)
        {
            for (var y = 0; y < Cell; y++)
            {
                var sourceRow = y * 2 * Width; var targetRow = (y0 + y) * targetWidth + x0;
                for (var x = 0; x < Cell; x++)
                { var i = sourceRow + x * 2; target[targetRow + x] = Average(source[i], source[i + 1], source[i + Width], source[i + Width + 1]); }
            }
        }

        private static Color32 Average(Color32 a, Color32 b, Color32 c, Color32 d) => new Color32(
            (byte)((a.r + b.r + c.r + d.r) / 4), (byte)((a.g + b.g + c.g + d.g) / 4),
            (byte)((a.b + b.b + c.b + d.b) / 4), (byte)((a.a + b.a + c.a + d.a) / 4));

        private static void WriteSheet(Color32[] pixels, string path)
        {
            var texture = new Texture2D(Twins.Length * Cell, 2 * Cell, TextureFormat.RGBA32, false, false);
            try
            {
                texture.SetPixels32(pixels); texture.Apply(false, false);
                Directory.CreateDirectory(ArtifactFolder); File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
    }
}
