#if UNITY_EDITOR
// UmaCivilianBaker.TextureWrite.cs
// The texture-writing half of UmaCivilianBaker: read a generated atlas channel back to the CPU, pad its
// transparent texels, gamma-encode the diffuse channel to sRGB, write the PNG, and import it with the
// bytes preserved (linear data stays linear, colour is sRGB).
//
// SPLIT OUT OF UmaCivilianBaker.Assets.cs to stay under the repo's 500-line rule (AGENTS.md section 2).
// These are PRIVATE helpers of the same partial class, moved verbatim: no call site changed.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        /// <summary>
        ///     Returns an asset-backed texture. A texture that is already a project asset is reused
        ///     untouched - that is most of the point of baking, since every later character then shares
        ///     it instead of generating another one. A RenderTexture or in-memory Texture2D is read back.
        /// </summary>
        private static Texture SaveTextureAsset(
            Texture texture, string propertyName, int rendererIndex, int materialIndex,
            CivilianBakeRequest request, StringBuilder report)
        {
            var existingPath = AssetDatabase.GetAssetPath(texture);
            if (!string.IsNullOrEmpty(existingPath))
            {
                request.ReusedTextureCount++;
                report.AppendLine("      tex[" + propertyName + "] reused asset " + existingPath);
                return texture;
            }

            var name = "CivilianTex_" + request.AssetId + "_" +
                       rendererIndex.ToString(CultureInfo.InvariantCulture) + "_" +
                       materialIndex.ToString(CultureInfo.InvariantCulture) + "_" + Sanitise(propertyName);
            var path = request.TargetFolder + "/" + name + ".png";
            var isNormal = IsNormalProperty(propertyName);

            // A CROWD BAKE MAY NOT WRITE A TEXTURE BIGGER THAN ITS ATLAS. Legacy (cap 0) keeps the old
            // behaviour byte for byte: no resize, and an unreadable Texture2D still fails the same way.
            var writeCap = request.IsCrowd ? UmaCivilianAtlasPolicy.MaxTextureSize(request.AtlasSize) : 0;
            var sourceWidth = texture.width;
            var sourceHeight = texture.height;

            // A crowd atlas channel is a LINEAR RenderTexture (UMA's TextureProcessPro asks for
            // RenderTextureReadWrite.Linear for every channel), so the bytes read back are linear values.
            // The DIFFUSE channel is COLOUR: its linear values are gamma-encoded to sRGB before the PNG
            // write and imported sRGB, so the shader's single decode recovers what UMA rendered. Every
            // DATA channel (normal, metallic/smoothness, masks) keeps linear bytes and imports linear.
            // Legacy does neither, keeping its old verbatim write + sRGB declaration byte-identical.
            // See UmaCivilianTexturePolicy for the measurement and the decision table.
            var encodeSrgb = UmaCivilianTexturePolicy.EncodeSrgbOnWrite(request.IsCrowd, propertyName);
            var linearBytes = UmaCivilianTexturePolicy.WrittenBytesAreLinear(request.IsCrowd, propertyName);

            // A generated atlas leaves every unused texel transparent black; mipmapping averages that
            // into the islands (measured: a 4x4 white shirt albedo becomes flat black). Pad the
            // transparent texels with their nearest opaque colour before writing - in LINEAR space,
            // i.e. before the diffuse channel is gamma-encoded.
            var padTransparent = request.IsCrowd;

            if (!TryWritePng(
                    texture, path, writeCap, isNormal, linearBytes, padTransparent, encodeSrgb,
                    out var writtenWidth, out var writtenHeight))
            {
                // Naming the property is the difference between "the model looks dark" and a one-line fix.
                report.AppendLine("      tex[" + propertyName + "] FAILED to read back (" + texture.GetType().Name + ")");
                return texture;
            }

            long pngBytes = 0;
            try
            {
                pngBytes = new FileInfo(path).Length;
            }
            catch (Exception)
            {
                // Size accounting must never fail a bake; the report simply loses the byte count.
            }

            request.TextureBudget.Add(pngBytes, writtenWidth, writtenHeight);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            ConfigureImporter(path, isNormal, request.AtlasSize, linearBytes);

            var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            report.AppendLine("      tex[" + propertyName + "] saved " + name + ".png " +
                              writtenWidth + "x" + writtenHeight +
                              (writtenWidth != sourceWidth || writtenHeight != sourceHeight
                                  ? " (capped from " + sourceWidth + "x" + sourceHeight + ")"
                                  : string.Empty) +
                              (isNormal ? " (normal)" : ""));

            return loaded != null ? loaded : texture;
        }

        /// <summary>
        ///     Applies import settings that preserve the generated bytes.
        /// </summary>
        /// <remarks>
        ///     DELIBERATELY <c>Default</c>, never <c>NormalMap</c>, even for <c>_BumpMap</c>. UMA stores
        ///     normals SWIZZLED for its own shaders and these materials keep those shaders, so the pixel
        ///     data must survive untouched; <c>TextureImporterType.NormalMap</c> re-encodes to BC5 and
        ///     mangles a swizzled normal into a subtly wrong one that no count would catch.
        ///     <para>
        ///         <paramref name="linearBytes" /> declares a DATA map linear - a normal, metallic/
        ///         smoothness or mask channel whose bytes came out of a linear RenderTexture. Declaring
        ///         those sRGB would make the shader gamma-decode them a second time (the measured round-2
        ///         darkening). The crowd DIFFUSE channel is the opposite case: it was gamma-encoded to
        ///         sRGB on write, so it arrives here with <paramref name="linearBytes" /> false and is
        ///         imported as colour, exactly as the legacy path's albedo is.
        ///     </para>
        /// </remarks>
        private static void ConfigureImporter(string path, bool isNormal, int atlasSize, bool linearBytes)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;

            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = !isNormal && !linearBytes;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            // A CROWD BAKE IS CAPPED AT ITS ATLAS; the old Max(2048, atlasSize) floor could not shrink a
            // 2048 source for a 1024 request. Legacy (atlasSize <= 0) still resolves to the same 2048.
            importer.maxTextureSize = UmaCivilianAtlasPolicy.MaxTextureSize(atlasSize);
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        /// <summary>
        ///     Reads a texture back to PNG, optionally downscaling it so neither dimension exceeds
        ///     <paramref name="maxDimension" />. A non-positive cap means "write it as-is" (legacy).
        /// </summary>
        /// <param name="linearData">The texture is data (normal/metallic), so keep it linear.</param>
        /// <param name="linearBytes">
        ///     The bytes written for this channel are linear DATA and must be imported linear - see
        ///     <see cref="UmaCivilianTexturePolicy" />. False for a crowd DIFFUSE channel, whose bytes
        ///     are gamma-encoded to sRGB before the write.
        /// </param>
        /// <param name="padTransparent">
        ///     Replace transparent atlas texels with their nearest opaque colour so mipmaps do not average
        ///     the atlas background into an island. Runs on the linear bytes, before gamma encoding.
        /// </param>
        /// <param name="encodeSrgb">
        ///     Gamma-encode the linear read-back to sRGB before writing (the crowd DIFFUSE channel only).
        ///     The read-back itself is still taken as linear values, so the curve is applied exactly once
        ///     here rather than by the GPU on the way out.
        /// </param>
        private static bool TryWritePng(
            Texture texture, string path, int maxDimension, bool linearData, bool linearBytes,
            bool padTransparent, bool encodeSrgb, out int width, out int height)
        {
            width = texture.width;
            height = texture.height;
            Directory.CreateDirectory(Path.GetDirectoryName(path));

            // Every crowd channel is read back from a linear RenderTexture; a diffuse channel then gets
            // only the encode below, in CPU code that a test can pin.
            var readLinear = linearBytes || encodeSrgb;

            var downscale = UmaCivilianAtlasPolicy.NeedsDownscale(width, height, maxDimension);
            if (downscale)
                UmaCivilianAtlasPolicy.FitWithin(width, height, maxDimension, out width, out height);

            // RenderTexture is the common case: every generated UMA atlas is one, and
            // AssetDatabase.CreateAsset on it throws rather than converting.
            if (texture is RenderTexture renderTexture)
            {
                var previous = RenderTexture.active;
                Texture2D readable = null;
                RenderTexture scaled = null;
                try
                {
                    var source = renderTexture;
                    if (downscale)
                    {
                        scaled = RenderTexture.GetTemporary(
                            width, height, 0, renderTexture.format, RenderTextureReadWrite.Linear);
                        Graphics.Blit(renderTexture, scaled);
                        source = scaled;
                    }

                    RenderTexture.active = source;
                    readable = new Texture2D(width, height, TextureFormat.RGBA32, false, readLinear);
                    readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    readable.Apply();
                    return WriteReadback(readable, path, padTransparent, encodeSrgb);
                }
                finally
                {
                    RenderTexture.active = previous;
                    if (readable != null) UnityEngine.Object.DestroyImmediate(readable);
                    if (scaled != null) RenderTexture.ReleaseTemporary(scaled);
                }
            }

            if (texture is Texture2D texture2D)
            {
                if (!downscale)
                {
                    if (!texture2D.isReadable) return false;

                    // Crowd channels still need padding/conversion even when they fit the cap; only
                    // RGBA32/ARGB32 raw data is four bytes a texel, so other formats keep the old write.
                    if (padTransparent || encodeSrgb)
                    {
                        if (texture2D.format == TextureFormat.RGBA32 || texture2D.format == TextureFormat.ARGB32)
                            return WriteReadback(texture2D, path, padTransparent, encodeSrgb);
                    }

                    File.WriteAllBytes(path, texture2D.EncodeToPNG());
                    return true;
                }

                // The capped path blits, so it also works for an unreadable source - which is the
                // ordinary case for a 2048 authored map. Data maps and the linear colours stay linear;
                // a legacy albedo is treated as colour, so neither is gamma-shifted by the resize.
                var readWrite = linearData || readLinear
                    ? RenderTextureReadWrite.Linear
                    : RenderTextureReadWrite.Default;
                return TryWriteDownscaled(
                    texture, width, height, path, readWrite, padTransparent, encodeSrgb);
            }

            return false;
        }

        /// <summary>
        ///     Pads and/or gamma-encodes a read-back atlas, then writes it. Both passes run on the RAW
        ///     RGBA32 bytes, so it is the same array the PNG encoder sees - padding first, in linear
        ///     space, then the colour conversion. Returns false only if the padded buffer could not be
        ///     reloaded, so a bake still reports the write instead of silently dropping a texture.
        /// </summary>
        private static bool WriteReadback(
            Texture2D readable, string path, bool padTransparent, bool encodeSrgb)
        {
            if (padTransparent || encodeSrgb)
            {
                var raw = readable.GetRawTextureData();

                // ORDER MATTERS: the fill copies neighbouring bytes, so it must see the linear values the
                // atlas rendered. Encoding first would spread gamma-encoded colours and double-encode.
                if (padTransparent)
                    UmaCivilianTexturePolicy.PadTransparentPixels(raw, readable.width, readable.height);
                if (encodeSrgb)
                    UmaCivilianTexturePolicy.EncodeLinearToSrgb(raw, readable.width, readable.height);

                readable.LoadRawTextureData(raw);
                readable.Apply();
            }

            File.WriteAllBytes(path, readable.EncodeToPNG());
            return true;
        }

        /// <summary>Blits a texture through a temporary RenderTexture at the computed size and writes it.</summary>
        private static bool TryWriteDownscaled(
            Texture texture, int width, int height, string path, RenderTextureReadWrite readWrite,
            bool padTransparent, bool encodeSrgb)
        {
            var previous = RenderTexture.active;
            RenderTexture scaled = null;
            Texture2D readable = null;
            try
            {
                scaled = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, readWrite);
                Graphics.Blit(texture, scaled);
                RenderTexture.active = scaled;

                readable = new Texture2D(width, height, TextureFormat.RGBA32, false,
                    readWrite == RenderTextureReadWrite.Linear);
                readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                readable.Apply();
                return WriteReadback(readable, path, padTransparent, encodeSrgb);
            }
            finally
            {
                RenderTexture.active = previous;
                if (readable != null) UnityEngine.Object.DestroyImmediate(readable);
                if (scaled != null) RenderTexture.ReleaseTemporary(scaled);
            }
        }

        private static bool IsNormalProperty(string propertyName)
        {
            var lower = propertyName.ToLowerInvariant();
            return lower.Contains("bump") || lower.Contains("normal");
        }

        private static string Sanitise(string value)
        {
            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                builder.Append(char.IsLetterOrDigit(c) ? c : '_');
            }

            return builder.ToString();
        }
    }
}
#endif
