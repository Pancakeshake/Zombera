// GodotStreetscapeDiskCache.SelfTest.cs — Headless roundtrip, mismatch, corruption & LRU
// verification for GodotStreetscapeDiskCache (ZSTR1, EXP-038).

using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct StreetCacheSelfTestReport(bool Ok, int Props, int Panels, int Wires, int Lamps, string Error)
    {
        public string FormatSmokeLine() =>
            $"[StreetCache] SelfTest={(Ok ? "PASS" : "FAIL")} Props={Props} Panels={Panels} Wires={Wires} Lamps={Lamps}" +
            (Ok ? "" : $" Error={Error}");
    }

    public static partial class GodotStreetscapeDiskCache
    {
        public static StreetCacheSelfTestReport RunHeadlessSelfTest()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"zombera-zstr1-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var fp = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
                var orig = BuildSelfTestSnapshot();

                if (!Save(tempDir, fp, orig, out _, out _))
                    return new StreetCacheSelfTestReport(false, 0, 0, 0, 0, "Save returned false");
                FastHitCache.Invalidate(GetCachePath(tempDir, fp));
                if (!TryLoad(tempDir, fp, out var loaded, out _))
                    return new StreetCacheSelfTestReport(false, 0, 0, 0, 0, "TryLoad disk miss on valid cache");
                if (!VerifyRoundtripEqual(orig, loaded))
                    return new StreetCacheSelfTestReport(false, 0, 0, 0, 0, "Roundtrip data mismatch");
                if (!TryLoad(tempDir, fp, out var fastHit, out var fastMs) || fastMs > 1 || !VerifyRoundtripEqual(orig, fastHit))
                    return new StreetCacheSelfTestReport(false, 0, 0, 0, 0, $"Fast cache hit failed (ms={fastMs})");
                if (TryLoad(tempDir, "ffffffffffffffff0123456789abcdef0123456789abcdef0123456789abcdef", out _, out _))
                    return new StreetCacheSelfTestReport(false, 0, 0, 0, 0, "Accepted mismatched fingerprint");

                var savedFile = GetCachePath(tempDir, fp);
                var raw = File.ReadAllBytes(savedFile);
                File.WriteAllBytes(savedFile, raw.AsSpan(0, Math.Max(1, raw.Length - 12)).ToArray());
                if (TryLoad(tempDir, fp, out _, out _))
                    return new StreetCacheSelfTestReport(false, 0, 0, 0, 0, "Accepted truncated cache file");

                for (var k = 0; k < 6; k++)
                {
                    var kFp = $"{k:D16}0123456789abcdef0123456789abcdef0123456789abcdef";
                    Save(tempDir, kFp, orig, out _, out _);
                }
                if (Directory.GetFiles(tempDir, "street-*.zstr1").Length > MaxCacheFiles)
                    return new StreetCacheSelfTestReport(false, 0, 0, 0, 0, "LRU pruning exceeded cap");

                return new StreetCacheSelfTestReport(true, loaded.TotalProps, loaded.Cells[0].Panels.Length, loaded.Cells[0].WireFloats.Length / 3, loaded.LampHeads.Length, "");
            }
            catch (Exception ex)
            {
                return new StreetCacheSelfTestReport(false, 0, 0, 0, 0, ex.Message);
            }
            finally
            {
                if (Directory.Exists(tempDir)) { try { Directory.Delete(tempDir, recursive: true); } catch { } }
            }
        }

        private static StreetCacheSnapshot BuildSelfTestSnapshot() => new()
        {
            FenceStyleNames = new[] { "SM_Fence_Paling", "SM_Fence_Chainlink" },
            ProtoNames = new[] { "SM_Tree_Street", "svp_sedan1", "FencePost_SM_Fence_Paling" },
            LampHeads = new[] { new Vector3(10.5f, 6.2f, -3.25f), new Vector3(42f, 5.8f, 18.75f) },
            TotalProps = 2,
            Cells = new[]
            {
                new StreetCacheCell
                {
                    Key = (5L << 32) | 9u,
                    Props = new[]
                    {
                        new StreetCacheProp { Proto = 0, X = 1.5f, Y = 2.25f, Z = 3.75f, Yaw = 1.2f, Sx = 1f, Sy = 1.1f, Sz = 1f },
                        new StreetCacheProp { Proto = 1, X = 9.0f, Y = 0.5f, Z = -4.0f, Yaw = 3.14f, Sx = 1f, Sy = 1f, Sz = 1f },
                    },
                    Panels = new[]
                    {
                        new StreetCachePanel { Style = 0, Ax = 0f, Ay = 1f, Az = 2f, Bx = 3f, By = 1f, Bz = 5f },
                    },
                    WireFloats = new[] { 1f, 7f, 2f, 8f, 7f, 9f },
                }
            }
        };

        private static bool VerifyRoundtripEqual(StreetCacheSnapshot orig, StreetCacheSnapshot loaded) =>
            loaded.FenceStyleNames.Length == 2 && loaded.ProtoNames.Length == 3 && loaded.LampHeads.Length == 2 &&
            loaded.Cells.Length == 1 && loaded.Cells[0].Key == orig.Cells[0].Key &&
            loaded.Cells[0].Props.Length == 2 && loaded.Cells[0].Props[1].Yaw == orig.Cells[0].Props[1].Yaw &&
            loaded.Cells[0].Panels.Length == 1 && loaded.Cells[0].Panels[0].Bx == 3f &&
            loaded.Cells[0].WireFloats.Length == 6 && loaded.Cells[0].WireFloats[5] == 9f &&
            loaded.LampHeads[1] == orig.LampHeads[1];
    }
}
