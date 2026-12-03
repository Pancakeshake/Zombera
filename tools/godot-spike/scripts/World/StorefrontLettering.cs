// Printed faces share the kit mesh, UV stream and material. The atlas contains one fascia and one projecting mark per trade.
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class KitSignFace
    {
        public string Id { get; set; }
        public string Kind { get; set; }
        public string Profile { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Nx { get; set; }
        public float Nz { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
    }

    internal static class StorefrontLettering
    {
        internal const string Artwork = "res://assets/house_surfaces/shop-lettering.png";
        private const int AtlasW = 4096, AtlasH = 2048, CellW = 512, CellH = 128, FasciaW = 384;
        internal static string MetricFingerprint { get; private set; }
        private static readonly Dictionary<string, float[]> Profiles = ReadProfiles();
        static StorefrontLettering() { }

        private static Dictionary<string, float[]> ReadProfiles()
        {
            var json = FileAccess.GetFileAsString("res://assets/house_surfaces/shop-lettering.json");
            var notices = FileAccess.GetFileAsString("res://assets/house_surfaces/building-notices.json");
            MetricFingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json + notices)));
            return JsonSerializer.Deserialize<Dictionary<string, float[]>>(json) ?? new();
        }

        internal static Rect2I Region(string profile, bool blade)
        {
            if (profile == null || !Profiles.TryGetValue(profile, out var metric)) return default;
            int index = (int)metric[0];
            var pos = new Vector2I(index % 8 * CellW + (blade ? FasciaW : 0), index / 8 * CellH);
            return new Rect2I(pos, new Vector2I(blade ? CellW - FasciaW : FasciaW, CellH));
        }

        internal static void Append(KitSignFace sign, string kit, List<Vector3> verts, List<Vector3> normals,
            List<Color> colors, List<Vector2> uvs, List<Vector2> keys, List<int> indices)
        {
            bool blade = sign.Kind == "blade";
            string profile = sign.Profile != null && Profiles.ContainsKey(sign.Profile) ? sign.Profile : kit;
            var art = Region(profile, blade);
            if (!art.HasArea() || sign.Width <= 0 || sign.Height <= 0) return;
            var normal = new Vector3(sign.Nx, 0, sign.Nz).Normalized();
            var right = Vector3.Up.Cross(normal);
            var center = new Vector3(sign.X, sign.Y, sign.Z) + normal * 0.003f;
            float w = sign.Width, h = sign.Height;
            float aspect = blade ? 1f : Profiles[profile][1];
            float inkH = Mathf.Min(h, w / aspect), inkW = aspect * inkH;
            var lo = ((Vector2)art.Position + new Vector2(1.5f, 1.5f)) / new Vector2(AtlasW, AtlasH);
            var hi = ((Vector2)art.End - new Vector2(1.5f, 1.5f)) / new Vector2(AtlasW, AtlasH);

            // Extend only the edge pigment into unused board space, preserving the letter aspect.
            Quad(-inkW/2, inkW/2, -inkH/2, inkH/2, lo, hi);
            if (w - inkW > 0.0001f)
            {
                Quad(-w/2, -inkW/2, -h/2, h/2, lo, new Vector2(lo.X, hi.Y));
                Quad(inkW/2, w/2, -h/2, h/2, new Vector2(hi.X, lo.Y), hi);
            }
            if (h - inkH > 0.0001f)
            {
                Quad(-w/2, w/2, inkH/2, h/2, lo, new Vector2(hi.X, lo.Y));
                Quad(-w/2, w/2, -h/2, -inkH/2, new Vector2(lo.X, hi.Y), hi);
            }

            void Quad(float left, float rightEdge, float bottom, float top, Vector2 uv0, Vector2 uv1)
            {
                int n = verts.Count;
                Vertex(left, bottom, uv0.X, uv1.Y);
                Vertex(left, top, uv0.X, uv0.Y);
                Vertex(rightEdge, top, uv1.X, uv0.Y);
                Vertex(rightEdge, bottom, uv1.X, uv1.Y);
                indices.Add(n); indices.Add(n+1); indices.Add(n+2);
                indices.Add(n); indices.Add(n+2); indices.Add(n+3);
            }
            void Vertex(float x, float y, float u, float v)
            {
                verts.Add(center + right * x + Vector3.Up * y);
                normals.Add(normal);
                colors.Add(new Color(1, 1, 1, 0));
                uvs.Add(new Vector2(u,v));
                keys.Add(new Vector2((int)GodotKitLibrary.Finish.FlatPaint + 1, 18));
            }
        }
    }
}
