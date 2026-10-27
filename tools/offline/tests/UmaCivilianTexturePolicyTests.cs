// UmaCivilianTexturePolicy tests: the three pixel-level rules the crowd atlas needs, linked out of
// Assets/Editor/UmaExport/UmaCivilianBaker.AtlasPolicy.cs so they run without Unity.
//
// 1. A generated UMA atlas channel is a LINEAR RenderTexture. The DIFFUSE channel is colour, so its
//    linear values are gamma-encoded to sRGB before the PNG write and imported sRGB; the shader then
//    decodes them exactly once. Data channels (normal, metallic/smoothness, masks) stay linear bytes
//    imported linear. The channel -> colour-space decision table is proven here.
// 2. UMA leaves unused atlas texels transparent black. The imported atlas is mipmapped, and that
//    background is averaged into the islands - a 4x4 white shirt albedo becomes flat black. Padding
//    every transparent texel with its nearest opaque colour removes the bleed, and must run in
//    LINEAR space, before the diffuse channel is encoded.
// 3. The channel -> colour-space decision table itself: only the crowd diffuse is encoded/imported
//    sRGB; every data channel stays linear; the legacy path is untouched.
//
// Only the real Unity import + bake can confirm the resulting material count and that the render matches
// the NoAtlas one; these tests pin the pixel maths.

using System;
using NUnit.Framework;
using Zombera.Editor;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class UmaCivilianTexturePolicyTests
    {
        private static byte[] TransparentImage(int width, int height) => new byte[width * height * 4];

        private static void SetPixel(byte[] rgba, int width, int x, int y, byte r, byte g, byte b, byte a)
        {
            var offset = (y * width + x) * 4;
            rgba[offset] = r;
            rgba[offset + 1] = g;
            rgba[offset + 2] = b;
            rgba[offset + 3] = a;
        }

        private static byte[] Pixel(byte[] rgba, int width, int x, int y)
        {
            var offset = (y * width + x) * 4;
            return new[] { rgba[offset], rgba[offset + 1], rgba[offset + 2], rgba[offset + 3] };
        }

        /// <summary>What the shader's sRGB sample does to an imported byte, to prove the round trip.</summary>
        private static byte ShaderDecodeSrgb(byte encoded)
        {
            var v = encoded / 255.0;
            var linear = v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return (byte)Math.Round(linear * 255.0, MidpointRounding.AwayFromZero);
        }

        [Test]
        public void LinearToSrgbByte_KnownValues()
        {
            Assert.AreEqual(0, UmaCivilianTexturePolicy.LinearToSrgbByte(0));
            Assert.AreEqual(255, UmaCivilianTexturePolicy.LinearToSrgbByte(255));

            // 55/255 = 0.2140 linear -> 0.5016 sRGB -> byte 128.
            Assert.That(Math.Abs(UmaCivilianTexturePolicy.LinearToSrgbByte(55) - 128),
                Is.LessThanOrEqualTo(1));
            // The toe is linear there: 1/255 -> 0.0039*12.92 -> about 13.
            Assert.That(Math.Abs(UmaCivilianTexturePolicy.LinearToSrgbByte(1) - 13),
                Is.LessThanOrEqualTo(1));
        }

        [Test]
        public void EncodeLinearToSrgb_ConvertsColourAndLeavesAlphaAlone()
        {
            // Alpha is coverage, not colour: a cutout mask's alpha must survive byte for byte.
            var pixels = new byte[] { 210, 131, 84, 17, 0, 0, 0, 0 };

            var count = UmaCivilianTexturePolicy.EncodeLinearToSrgb(pixels, 2, 1);

            Assert.AreEqual(2, count);
            CollectionAssert.AreEqual(new byte[] { 234, 190, 155, 17, 0, 0, 0, 0 }, pixels);
        }

        [Test]
        public void DiffuseSkinTriadRoundTripsThroughTheShaderDecode()
        {
            // The report's male skin: linear (210,131,84) after the profile tint. Writing those bytes
            // and declaring them sRGB made the shader decode them to (164,58,23) - the measured
            // (166,57,22). Encoding to sRGB first gives bytes the same shader decodes back to the source.
            var pixels = new byte[] { 210, 131, 84, 255 };

            UmaCivilianTexturePolicy.EncodeLinearToSrgb(pixels, 1, 1);

            Assert.AreEqual(new byte[] { 234, 190, 155, 255 }, pixels, "linear -> sRGB PNG bytes");
            Assert.That(Math.Abs(ShaderDecodeSrgb(pixels[0]) - 210), Is.LessThanOrEqualTo(1),
                "red must decode back to the source");
            Assert.That(Math.Abs(ShaderDecodeSrgb(pixels[1]) - 131), Is.LessThanOrEqualTo(1),
                "green must decode back to the source");
            Assert.That(Math.Abs(ShaderDecodeSrgb(pixels[2]) - 84), Is.LessThanOrEqualTo(1),
                "blue must decode back to the source");
        }

        [Test]
        public void EncodeLinearToSrgb_RejectsAnEmptyOrTruncatedBuffer()
        {
            Assert.AreEqual(0, UmaCivilianTexturePolicy.EncodeLinearToSrgb(null, 4, 4));
            Assert.AreEqual(0, UmaCivilianTexturePolicy.EncodeLinearToSrgb(new byte[8], 0, 4));
            Assert.AreEqual(0, UmaCivilianTexturePolicy.EncodeLinearToSrgb(new byte[8], 4, 4),
                "a buffer shorter than width*height*4 must not be read out of bounds");
        }

        [TestCase("_BaseMap", (int)UmaCivilianTextureChannel.Diffuse)]
        [TestCase("_MainTex", (int)UmaCivilianTextureChannel.Diffuse)]
        [TestCase("DiffuseTexture", (int)UmaCivilianTextureChannel.Diffuse)]
        [TestCase("_Albedo", (int)UmaCivilianTextureChannel.Diffuse)]
        [TestCase("_Albedo_Mask", (int)UmaCivilianTextureChannel.Mask)]
        [TestCase("_BumpMap", (int)UmaCivilianTextureChannel.Normal)]
        [TestCase("_NormalMap", (int)UmaCivilianTextureChannel.Normal)]
        [TestCase("_MetallicGlossMap", (int)UmaCivilianTextureChannel.MetallicSmoothness)]
        [TestCase("_Smoothness", (int)UmaCivilianTextureChannel.MetallicSmoothness)]
        [TestCase("_MaskMap", (int)UmaCivilianTextureChannel.Mask)]
        [TestCase("_OcclusionMap", (int)UmaCivilianTextureChannel.Mask)]
        [TestCase("_Unknown", (int)UmaCivilianTextureChannel.Other)]
        [TestCase("", (int)UmaCivilianTextureChannel.Other)]
        public void ClassifyChannel_NamesTheChannel(string propertyName, int expected)
        {
            Assert.AreEqual((UmaCivilianTextureChannel)expected,
                UmaCivilianTexturePolicy.ClassifyChannel(propertyName));
        }

        [TestCase("_BaseMap", true)]
        [TestCase("DiffuseTexture", true)]
        [TestCase("_BumpMap", false)]
        [TestCase("_MetallicGlossMap", false)]
        [TestCase("_MaskMap", false)]
        [TestCase("_Unknown", false)]
        public void EncodeSrgbOnWrite_OnlyTheCrowdDiffuse(string propertyName, bool expected)
        {
            Assert.AreEqual(expected, UmaCivilianTexturePolicy.EncodeSrgbOnWrite(true, propertyName));
            Assert.IsFalse(UmaCivilianTexturePolicy.EncodeSrgbOnWrite(false, propertyName),
                "the legacy path must never gamma-encode");
        }

        [TestCase("_BaseMap", false)]
        [TestCase("_BumpMap", true)]
        [TestCase("_MetallicGlossMap", true)]
        [TestCase("_MaskMap", true)]
        [TestCase("_Unknown", true)]
        public void WrittenBytesAreLinear_CrowdDataOnly(string propertyName, bool expected)
        {
            Assert.AreEqual(expected, UmaCivilianTexturePolicy.WrittenBytesAreLinear(true, propertyName));

            // Legacy keeps its old sRGB declaration for every channel, including the diffuse slot.
            Assert.IsFalse(UmaCivilianTexturePolicy.WrittenBytesAreLinear(false, propertyName),
                "the legacy path must stay byte-identical");
        }

        [Test]
        public void PadTransparentPixels_FillsEveryTexelFromTheNearestOpaqueOne()
        {
            const int width = 5;
            const int height = 5;
            var pixels = TransparentImage(width, height);
            SetPixel(pixels, width, 2, 2, 255, 255, 255, 255);

            var filled = UmaCivilianTexturePolicy.PadTransparentPixels(pixels, width, height);

            Assert.AreEqual(width * height - 1, filled);
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var pixel = Pixel(pixels, width, x, y);
                    Assert.AreEqual(255, pixel[3], "every texel must be opaque after padding");
                    Assert.AreEqual(new byte[] { 255, 255, 255, 255 }, pixel, "this island is all white");
                }
            }
        }

        [Test]
        public void PadTransparentPixels_EachBackgroundRunTakesItsOwnIslandsColour()
        {
            const int width = 8;
            const int height = 3;
            var pixels = TransparentImage(width, height);
            SetPixel(pixels, width, 0, 1, 255, 0, 0, 255);
            SetPixel(pixels, width, 7, 1, 0, 0, 255, 255);

            UmaCivilianTexturePolicy.PadTransparentPixels(pixels, width, height);

            // The two texels either side of each island are the case mip level 0 already averages.
            Assert.AreEqual(new byte[] { 255, 0, 0, 255 }, Pixel(pixels, width, 1, 1));
            Assert.AreEqual(new byte[] { 0, 0, 255, 255 }, Pixel(pixels, width, 6, 1));
        }

        [Test]
        public void PadTransparentPixels_PreservesAnAlreadyOpaqueAtlas()
        {
            const int width = 4;
            const int height = 4;
            var pixels = new byte[width * height * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 10;
                pixels[i + 1] = 20;
                pixels[i + 2] = 30;
                pixels[i + 3] = 255;
            }

            var copy = (byte[])pixels.Clone();
            var filled = UmaCivilianTexturePolicy.PadTransparentPixels(pixels, width, height);

            Assert.AreEqual(0, filled);
            Assert.AreEqual(copy, pixels, "an atlas with no transparent texels must not be rewritten");
        }

        [Test]
        public void PadTransparentPixels_AllTransparentImageIsNotFlooded()
        {
            // Nothing is opaque: there is no colour to spread, so the image must come back untouched
            // rather than being flooded with an arbitrary colour.
            var pixels = TransparentImage(2, 2);
            Assert.AreEqual(0, UmaCivilianTexturePolicy.PadTransparentPixels(pixels, 2, 2));
            Assert.AreEqual(new byte[16], pixels);
        }

        [Test]
        public void PadTransparentPixels_RejectsAnEmptyOrTruncatedBuffer()
        {
            Assert.AreEqual(0, UmaCivilianTexturePolicy.PadTransparentPixels(null, 4, 4));
            Assert.AreEqual(0, UmaCivilianTexturePolicy.PadTransparentPixels(new byte[8], 0, 4));
            Assert.AreEqual(0, UmaCivilianTexturePolicy.PadTransparentPixels(new byte[8], 4, 4),
                "a buffer shorter than width*height*4 must not be read out of bounds");
        }
    }
}
