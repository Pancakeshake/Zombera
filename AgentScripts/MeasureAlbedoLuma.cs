// Neutral proof of which albedo texture is actually darker, independent of any shader:
// mean / percentiles / fraction-of-black and the linear-space mean, plus colour space
// and sRGB flags for both the retopo atlas and the original nurse texture.
var paths = new string[]
{
    @"Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_basecolor_2048.png",
    @"Assets/01_Game/04_Zombies/Assets/Nurse/Image_0.jpg"
};

var sb = new global::System.Text.StringBuilder();

foreach (var path in paths)
{
    var tex = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(path);
    if (tex == null) { sb.Append(path).Append(" -> MISSING\n"); continue; }

    var px = tex.GetPixels32();

    long dark = 0, veryDark = 0, opaque = 0;
    double sum = 0, sumLinear = 0, sumAlpha = 0;
    double minL = 255, maxL = 0;
    for (int i = 0; i < px.Length; i++)
    {
        float l = (0.2126f * px[i].r + 0.7152f * px[i].g + 0.0722f * px[i].b);
        sum += l;
        sumLinear += global::UnityEngine.Mathf.LinearToGammaSpace(l / 255f) * 255.0;
        sumAlpha += px[i].a;
        if (l < 1f) dark++;
        if (l < 8f) veryDark++;
        if (px[i].a > 250) opaque++;
        if (l < minL) minL = l;
        if (l > maxL) maxL = l;
    }

    double n = px.Length;
    sb.Append("== ").Append(path).Append('\n');
    sb.Append("   size=").Append(tex.width).Append('x').Append(tex.height)
      .Append(" format=").Append(tex.format)
      .Append(" linear=").Append(tex.isDataSRGB ? "sRGB" : "linear")
      .Append(" readable=").Append(tex.isReadable)
      .Append('\n');
    sb.Append("   lumaMean=").Append((sum / n).ToString("0.##"))
      .Append("  lumaMeanGammaCorrected=").Append((sumLinear / n).ToString("0.##"))
      .Append("  alphaMean=").Append((sumAlpha / n).ToString("0.##"))
      .Append('\n');
    sb.Append("   lumaMin=").Append(minL.ToString("0.#")).Append(" lumaMax=").Append(maxL.ToString("0.#"))
      .Append("  fracNearBlack(<1)=").Append((100.0 * dark / n).ToString("0.##")).Append('%')
      .Append("  fracVeryDark(<8)=").Append((100.0 * veryDark / n).ToString("0.##")).Append('%')
      .Append('\n');
    sb.Append("   fracOpaque=").Append((100.0 * opaque / n).ToString("0.##")).Append("%\n\n");
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\texture-luma.txt", sb.ToString());
return sb.ToString();
