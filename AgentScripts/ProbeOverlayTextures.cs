// ProbeOverlayTextures.cs
// Report the size and ALPHA statistics of the textures the produced overlay binds.
//
// WHY. The worn render shows irregular torn patches on the chest through which the body is visible, and the
// garment's placement is now measured to within 1.3 cm of UMA's own hoodie, so interpenetration is a weak
// explanation for patches that large. The other candidate is the overlay's own albedo: this item has no
// source texture (the stock prefab's SkinnedMeshRenderer carries no material), so BuildOverlay GENERATES one,
// and an alpha channel below 1 in that generated image would punch exactly this kind of hole while every
// count-based check still passed.
//
// Read-only.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeOverlayTextures.cs --entry ProbeOverlayTextures.Run --project-path A:\Zombera

using System.Globalization;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeOverlayTextures
{
    private const string MineOverlay =
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_RT/UMA_MaleHoodie_RT/MaleHoodie_RT_Overlay.asset";

    private const string StockOverlay = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Overlay.asset";

    public static string Run()
    {
        var report = new StringBuilder();
        Inspect(report, "MINE ", MineOverlay);
        Inspect(report, "STOCK", StockOverlay);
        return report.ToString();
    }

    private static void Inspect(StringBuilder report, string label, string path)
    {
        report.AppendLine("=== " + label + " " + path + " ===");
        var overlay = AssetDatabase.LoadAssetAtPath<OverlayDataAsset>(path);
        if (overlay == null)
        {
            report.AppendLine("  MISSING");
            return;
        }

        if (overlay.textureList == null || overlay.textureList.Length == 0)
        {
            report.AppendLine("  no textures");
            return;
        }

        for (var i = 0; i < overlay.textureList.Length; i++)
        {
            var texture = overlay.textureList[i];
            if (texture == null)
            {
                report.AppendLine("  [" + i + "] <null>");
                continue;
            }

            var assetPath = AssetDatabase.GetAssetPath(texture);
            var readableCandidate = texture as Texture2D;
            report.AppendLine("  [" + i + "] '" + texture.name + "' " + texture.width + "x" + texture.height
                              + " format=" + (readableCandidate != null ? readableCandidate.format.ToString() : "n/a")
                              + " path=" + assetPath);
            if (readableCandidate == null || !readableCandidate.isReadable)
            {
                report.AppendLine("       not CPU readable - alpha not measured");
                continue;
            }

            var readable = readableCandidate;

            Color32[] pixels;
            try
            {
                pixels = readable.GetPixels32();
            }
            catch (System.Exception exception)
            {
                report.AppendLine("       GetPixels32 failed: " + exception.Message);
                continue;
            }

            var transparent = 0;
            var partial = 0;
            var minAlpha = 255;
            long alphaSum = 0;
            foreach (var pixel in pixels)
            {
                alphaSum += pixel.a;
                if (pixel.a < minAlpha)
                {
                    minAlpha = pixel.a;
                }

                if (pixel.a == 0)
                {
                    transparent++;
                }
                else if (pixel.a < 250)
                {
                    partial++;
                }
            }

            var total = Mathf.Max(1, pixels.Length);
            report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "       alpha min={0} mean={1:F1} | fully transparent {2:F2}% | partial {3:F2}%",
                minAlpha, (double)alphaSum / total, 100.0 * transparent / total, 100.0 * partial / total));
        }
    }
}
