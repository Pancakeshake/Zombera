// GodotWorldSceneData.cs — Track A reads the scene.json fields the WorldSim loader drops:
// per-building district/use/rect for kit matching, the water mask + water surface grids, and lot outlines.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Zombera.GodotSpike
{
    public struct SceneBuildingRec
    {
        public float RectX, RectZ, W, D, Y, YawRad, H;
        public int UseId, District, Floors;
        public float Cx => RectX + W * 0.5f;
        public float Cz => RectZ + D * 0.5f;
    }

    public sealed partial class GodotWorldSceneData
    {
        public SceneBuildingRec[] Buildings = Array.Empty<SceneBuildingRec>();
        public byte[] WaterMask;
        public float[] WaterSurface;
        public List<float[]> LotOutlines = new();
        public int GridW, GridH;
        public float Cell = 15f, OriginX, OriginZ;

        internal ResidentialStreetAccess ResidentialAccess { get; set; }

        public bool HasWater => WaterMask != null && WaterMask.Length == GridW * GridH;

        public static GodotWorldSceneData Load(string sceneJsonPath)
        {
            var data = new GodotWorldSceneData();
            if (string.IsNullOrEmpty(sceneJsonPath) || !File.Exists(sceneJsonPath)) return data;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(sceneJsonPath));
            var root = doc.RootElement;
            data.ReadGrid(root);
            data.Buildings = ReadBuildings(root);
            data.WaterMask = DecodeBytes(root, "water");
            var surf = DecodeBytes(root, "waterSurface");
            if (surf != null && surf.Length == data.GridW * data.GridH * 4)
            {
                data.WaterSurface = new float[data.GridW * data.GridH];
                Buffer.BlockCopy(surf, 0, data.WaterSurface, 0, surf.Length);
            }
            data.ReadLots(root);
            data.ReadInlandWater(root);
            data.ReadCrossings(root);
            data.ReadRail(root);
            data.ReadTransit(root);
            return data;
        }

        partial void ReadInlandWater(JsonElement root);
        partial void ReadCrossings(JsonElement root);
        partial void ReadRail(JsonElement root);

        public int CellIndex(float x, float z)
        {
            var gx = (int)MathF.Floor((x - OriginX) / Cell);
            var gz = (int)MathF.Floor((z - OriginZ) / Cell);
            if (gx < 0 || gz < 0 || gx >= GridW || gz >= GridH) return -1;
            return gz * GridW + gx;
        }

        public bool IsWater(float x, float z)
        {
            if (!HasWater) return false;
            var i = CellIndex(x, z);
            return i >= 0 && WaterMask[i] > 0;
        }

        public float WaterY(float x, float z, float fallback)
        {
            if (WaterSurface == null) return fallback;
            var i = CellIndex(x, z);
            return i < 0 || float.IsNaN(WaterSurface[i]) ? fallback : WaterSurface[i];
        }

        private void ReadGrid(JsonElement root)
        {
            if (!root.TryGetProperty("crop", out var crop)) return;
            GridW = GetInt(crop, "width");
            GridH = GetInt(crop, "height");
            Cell = GetFloat(crop, "cellSizeMeters", 15f);
            if (crop.TryGetProperty("originXZ", out var o) && o.GetArrayLength() >= 2)
            {
                OriginX = o[0].GetSingle();
                OriginZ = o[1].GetSingle();
            }
        }

        private static SceneBuildingRec[] ReadBuildings(JsonElement root)
        {
            if (!root.TryGetProperty("buildings", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return Array.Empty<SceneBuildingRec>();
            var list = new List<SceneBuildingRec>(arr.GetArrayLength());
            foreach (var b in arr.EnumerateArray())
            {
                if (!b.TryGetProperty("rect", out var r) || r.GetArrayLength() < 4) continue;
                list.Add(new SceneBuildingRec
                {
                    RectX = r[0].GetSingle(), RectZ = r[1].GetSingle(), W = r[2].GetSingle(), D = r[3].GetSingle(),
                    Y = GetFloat(b, "y", 0f), YawRad = GetFloat(b, "yaw", 0f), H = GetFloat(b, "heightMeters", 4.5f),
                    UseId = BuildingKitMatcher.UseIdOf(GetString(b, "use")),
                    District = GetInt(b, "district"), Floors = GetInt(b, "floors"),
                });
            }
            return list.ToArray();
        }

        private void ReadLots(JsonElement root)
        {
            if (!root.TryGetProperty("lots", out var arr) || arr.ValueKind != JsonValueKind.Array) return;
            foreach (var lot in arr.EnumerateArray())
            {
                if (!lot.TryGetProperty("outline", out var o) || o.ValueKind != JsonValueKind.Array) continue;
                var pts = new float[o.GetArrayLength() * 2];
                var i = 0;
                foreach (var p in o.EnumerateArray())
                {
                    pts[i++] = p[0].GetSingle();
                    pts[i++] = p[p.GetArrayLength() >= 3 ? 2 : 1].GetSingle();
                }
                LotOutlines.Add(pts);
            }
        }

        private static byte[] DecodeBytes(JsonElement root, string key)
        {
            if (!root.TryGetProperty(key, out var el) || el.ValueKind != JsonValueKind.Object) return null;
            var s = GetString(el, "data");
            return string.IsNullOrEmpty(s) ? null : Convert.FromBase64String(s);
        }

        private static string GetString(JsonElement el, string key) =>
            el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";

        private static int GetInt(JsonElement el, string key) =>
            el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : 0;

        private static float GetFloat(JsonElement el, string key, float fallback) =>
            el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : fallback;
    }
}
